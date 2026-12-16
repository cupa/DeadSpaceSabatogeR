using System;
using System.Collections.Generic;
using DeadSpace.Audio;
using DeadSpace.Gameplay.Combat;
using DeadSpace.Gameplay.Player;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// A power box (intobj_powercable_*): wall-mounted ones are shot; the ones at chest height are opened (a
    /// shielded box slides its shield up first, the model's AC_intobj_powercable_shield_* clip) and then cut with
    /// the plasma saw. Either way it fires its "use" triggers once, which takes it out of its team ("Destroy the
    /// 3 Power Boxes"), and switches its cables to their dead look with a burst of sparks (GameObjectShootSwitch's
    /// TexFrameAnim: 16 frames of an 8x8 flipbook, 55 ms each, played once). Its cables run across
    /// (cables_hori) or up and down (cables_vert), and a plasma cutter shot only breaks it with the beam turned
    /// the same way (GameObjectShootSwitch::onHit); otherwise the hit beeps and the crosshair flashes red.
    /// </summary>
    public sealed class PowerBox : MonoBehaviour, IDamageable, IInteractable
    {
        private const string PowerDownSound = "deadspace/props/power_down";
        private const string SparksSound = "deadspace/props/sparks";
        private const string ShieldSound = "deadspace/props/control_panels/activate";
        private const string WrongBeamSound = "deadspace/ui/fail";
        private const int SparkFrames = 16;
        private const int SparkColumns = 8, SparkRows = 8;
        private const float SparkFrameSeconds = 0.055f;
        private static readonly int BaseMapST = Shader.PropertyToID("_BaseMap_ST");

        private readonly List<Renderer> _live = new();
        private readonly List<Renderer> _dead = new();
        private readonly List<Renderer> _shield = new();
        private LevelTriggers _triggers;
        private SoundPlayer _sounds;
        private bool _destroyed;
        private PlayerController _player;
        private Transform _panel;
        private NodeTrackPlayer _shieldTrack;
        private float _shieldFromMs, _shieldToMs, _shieldMs;
        private bool _shieldOpening, _shieldOpen = true;
        private Renderer _sparks;
        private MaterialPropertyBlock _sparkBlock;
        private float _sparkTime = -1f;

        public bool IsDestroyed => _destroyed;

        /// <summary>
        /// A plasma cutter shot was turned the wrong way (WeaponPlasmaCutter::onPostHitEvent): the HUD flashes the
        /// crosshair and shows the rotate hint. Set by the game.
        /// </summary>
        public static Action CutterRefused { get; set; }

        private bool _verticalCables;

        // Up close it is cut open with the plasma saw (Interact): the box breaks when the blade connects.
        public Vector3 InteractPosition => _panel != null ? _panel.position : transform.position;
        public Transform Owner => transform;
        public InteractPrompt Prompt => _shieldOpen ? new("PROMPT_CUT", "ITM_PLASMASAW") : new("PROMPT_OPEN");

        public bool CanInteract => !_destroyed && !_shieldOpening && _player != null && _triggers.Has(TriggerKind.Use)
                                   && (_triggers.Lock == null || !_triggers.Lock.IsLocked)
                                   && (!_shieldOpen || _player.CanSlash);

        /// <summary>Interact would cut it open with the saw now (the HUD's slash flag, GameObjectShootSwitch).</summary>
        public bool WillCut => _shieldOpen && CanInteract;

        public void Interact()
        {
            if (!CanInteract) return;
            if (!_shieldOpen)
            {
                _shieldOpening = true;
                _sounds?.Play(ShieldSound, transform.position);
                return;
            }
            _player.TrySlash(InteractPosition, () => _triggers.Fire(TriggerKind.Use));
        }

        /// <summary>The shield in front of the box and where its opening motion sits on its track.</summary>
        public void SetShield(NodeTrackPlayer track, float fromMs, float toMs)
        {
            if (track == null) return;
            _shieldTrack = track;
            _shieldFromMs = _shieldMs = fromMs;
            _shieldToMs = toMs;
            _shieldOpen = false;
            _shieldTrack.Apply(_shieldMs);
        }

        private void Update()
        {
            UpdateSparks();
            if (!_shieldOpening) return;
            _shieldMs = Mathf.MoveTowards(_shieldMs, _shieldToMs, Time.deltaTime * 1000f);
            _shieldTrack.Apply(_shieldMs);
            if (!Mathf.Approximately(_shieldMs, _shieldToMs)) return;
            _shieldOpening = false;
            _shieldOpen = true;
        }

        /// <summary>Where the box is reached: its interaction marker, else its collision box.</summary>
        private Transform FindPanel()
        {
            Transform box = null;
            foreach (Transform part in transform)
            {
                if (part.name.StartsWith("locator_interactive", StringComparison.OrdinalIgnoreCase)) return part;
                if (part.name.Contains("collision")) box = part;
            }
            return box;
        }

        public void Initialize(LevelTriggers triggers, SoundPlayer sounds, PlayerController player)
        {
            _triggers = triggers;
            _player = player;
            _panel = FindPanel();
            _sounds = sounds;
            foreach (Transform part in transform)
            {
                var name = part.name;
                if (name.StartsWith("cables_vert", StringComparison.OrdinalIgnoreCase)) _verticalCables = true;
                if (name.StartsWith("cables_", StringComparison.OrdinalIgnoreCase) && name.EndsWith("_off", StringComparison.OrdinalIgnoreCase))
                    _dead.AddRange(part.GetComponentsInChildren<Renderer>(includeInactive: true));
                else if (name.StartsWith("cables_", StringComparison.OrdinalIgnoreCase) && !name.Contains("collision"))
                    _live.AddRange(part.GetComponentsInChildren<Renderer>(includeInactive: true));
                else if (name.StartsWith("shield", StringComparison.OrdinalIgnoreCase))
                    _shield.AddRange(part.GetComponentsInChildren<Renderer>(includeInactive: true));
            }
            foreach (var r in _dead)
            {
                if (r == null || r.transform.parent == null || !r.transform.parent.name.StartsWith("sparks", StringComparison.OrdinalIgnoreCase)) continue;
                _sparks = r;
                break;
            }
            if (_sparks != null) _dead.Remove(_sparks);
            // Interact goes through the triggers directly; show the result whichever way it happened.
            _triggers.Fired += kind => { if (kind == TriggerKind.Use) ShowDestroyed(); };
            Show(_dead, false);
            if (_sparks != null) _sparks.enabled = false;
        }

        public void TakeHit(in HitInfo hit)
        {
            if (_destroyed) return;
            if (hit.Source == DamageSource.PlasmaCutter && hit.CutAxis != Vector3.zero && !BeamFits(hit.CutAxis))
            {
                _sounds?.Play(WrongBeamSound, hit.Point);
                CutterRefused?.Invoke();
                return;
            }
            if (!_triggers.Fire(TriggerKind.Use)) return; // still locked, or already done
            _sounds?.Play(SparksSound, hit.Point);
        }

        /// <summary>The beam's line runs along the cables: up and down for vertical ones, across otherwise.</summary>
        private bool BeamFits(Vector3 cutAxis)
        {
            var upright = Mathf.Abs(Vector3.Dot(cutAxis.normalized, transform.up)) > 0.7071f;
            return upright == _verticalCables;
        }

        private void ShowDestroyed()
        {
            if (_destroyed) return;
            _destroyed = true;
            Show(_live, false);
            if (_shieldTrack == null) Show(_shield, false);
            Show(_dead, true);
            _sounds?.Play(PowerDownSound, transform.position);
            if (_sparks != null) _sparkTime = 0f;
        }

        /// <summary>Steps the sparks through their flipbook frames, then hides them.</summary>
        private void UpdateSparks()
        {
            if (_sparkTime < 0f) return;
            var frame = (int)(_sparkTime / SparkFrameSeconds);
            _sparkTime += Time.deltaTime;
            if (frame >= SparkFrames)
            {
                _sparks.enabled = false;
                _sparkTime = -1f;
                return;
            }
            _sparkBlock ??= new MaterialPropertyBlock();
            // The mesh maps one cell; each frame moves it one cell on (rows run down the image, so V goes down).
            _sparkBlock.SetVector(BaseMapST, new Vector4(1f, 1f, (frame % SparkColumns) / (float)SparkColumns,
                -(frame / SparkColumns) / (float)SparkRows));
            _sparks.SetPropertyBlock(_sparkBlock);
            _sparks.enabled = true;
        }

        private static void Show(List<Renderer> renderers, bool visible)
        {
            foreach (var r in renderers)
                if (r != null) r.enabled = visible;
        }
    }
}
