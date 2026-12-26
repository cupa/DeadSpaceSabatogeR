using System.Collections.Generic;
using DeadSpace.Audio;
using DeadSpace.Input;
using UnityEngine;

namespace DeadSpace.Gameplay.Player
{
    /// <summary>A swarm creature that can cling to Isaac.</summary>
    public interface ISwarmling
    {
        /// <summary>Torn off him (it is thrown and dies).</summary>
        void ThrowOff();
        bool IsDead { get; }

        /// <summary>Clinging on (not still leaping at him).</summary>
        bool IsAttached { get; }
    }

    /// <summary>
    /// Swarm creatures clinging to Isaac (GameObjectPlayable::attachSwarm / updateGrappleSwarm): up to eight, one at each
    /// of his SwarmLocator bones. While any cling on they drain 1 health a second plus 2 for each of them (Tweaks
    /// 0x748 / 0x74c), suckling noisily. On the phone he taps them to tear them off (<see cref="TearAt"/>); on the other devices each press of
    /// Interact or Stomp tears one off.
    /// <para>
    /// The first to cling puts him in their grip (player state 10, stateTransitionGrappleSwarm): he lowers his weapon
    /// and stands, struggling (AC_SWARM_ATTACHED_START, then _LOOP), the camera close in (mode 5,
    /// locator_camera_position_knockback, 250 ms). Once none are left he pulls the last off and throws it down
    /// (AC_SWARM_ATTACHED_END) and is himself again, with 5 s before any can cling again (Tweaks 0xbbc). Killed in
    /// their grip he falls with AC_SWARM_ATTACHED_DEATH.
    /// </para>
    /// </summary>
    public sealed class PlayerSwarm : MonoBehaviour
    {
        private const int SlotCount = 8;
        private const string LocatorPrefix = "SwarmLocator";
        private const float BaseDrain = 1f, DrainPerSwarm = 2f;
        private const string SuckleSound = "deadspace/swarm/suckle";

        private readonly Transform[] _slots = new Transform[SlotCount];
        private readonly ISwarmling[] _held = new ISwarmling[SlotCount];
        private GameInput _input;
        private PlayerHealth _health;
        private PlayerController _controller;
        private SoundPlayer _sounds;
        private float _suckleIn;

        private const string GripCamera = "locator_camera_position_knockback";
        private const float CameraSeconds = 0.25f;
        private const float GraceSeconds = 5f;

        private enum Grip { None, Start, Loop, End }
        private Grip _grip;
        private float _graceUntil;

        // The one he throws down: it rides Swarm_Grab_locator, whose own tracks (ModelTimelineTracks) follow his hand in
        // END; his stomp lands about 2.15 s in.
        private const float StompSeconds = 2.15f;
        private const string HeldClip = "AC_ATTACH_LOOP";
        private const string DeathSound = "deadspace/swarm/death";
        private const string GrabLocator = "Swarm_Grab_locator";
        private Transform _grabLocator;
        private float _endTime;
        private DeadSpace.Animation.CharacterAnimator _prop;
        private Transform _propRoot;

        /// <summary>Makes the stand-in swarm creature he throws down, on the given node (set by the game).</summary>
        public System.Func<Transform, DeadSpace.Animation.CharacterAnimator> MakeGrabProp { get; set; }

        /// <summary>Where the stomped one bursts.</summary>
        public DeadSpace.Gameplay.Effects.ParticleEffects Effects { get; set; }

        /// <summary>He is in the swarm's grip (struggling, or pulling the last one off).</summary>
        public bool InGrip => _grip != Grip.None;

        public int Count
        {
            get
            {
                var n = 0;
                foreach (var s in _held)
                    if (s != null) n++;
                return n;
            }
        }

        public void Initialize(GameInput input, PlayerHealth health, SoundPlayer sounds)
        {
            _input = input;
            _health = health;
            _sounds = sounds;
            for (var i = 0; i < SlotCount; i++) _slots[i] = FindDeep(transform, LocatorPrefix + (i + 1));
        }

        /// <summary>His controller (added after this component, so found when first needed).</summary>
        private PlayerController Controller
        {
            get
            {
                if (_controller != null) return _controller;
                _controller = GetComponent<PlayerController>();
                if (_controller != null) _controller.SequenceEnded += OnSequenceEnded;
                return _controller;
            }
        }

        private void OnDestroy()
        {
            if (_controller != null) _controller.SequenceEnded -= OnSequenceEnded;
        }

        /// <summary>The first to cling on: he is in their grip (stateTransition 10, GrappleSwarm 0).</summary>
        private void EnterGrip()
        {
            if (_grip != Grip.None || Controller == null) return;
            if (!_controller.TryPlayFullBody(IsaacRig.Clips.SwarmAttachedStart)) return;
            _grip = Grip.Start;
            var view = _controller.ViewCamera;
            var anchor = FindDeep(transform, GripCamera);
            if (view != null && anchor != null) view.BlendTo(anchor, CameraSeconds);
        }

        private void OnSequenceEnded(string clip)
        {
            if (_grip == Grip.Start && clip == IsaacRig.Clips.SwarmAttachedStart)
            {
                // GameObjectPlayable::onAnimEnd: START over, he struggles on (GrappleSwarm 1).
                _grip = Grip.Loop;
                if (Count > 0) _controller.TryPlayFullBody(IsaacRig.Clips.SwarmAttachedLoop, holdAtEnd: true);
                else PullOffLast();
            }
            else if (_grip == Grip.End && clip == IsaacRig.Clips.SwarmAttachedEnd) LeaveGrip();
        }

        /// <summary>None left on him: he pulls the last off and throws it down (GrappleSwarm 2).</summary>
        private void PullOffLast()
        {
            _grip = Grip.End;
            _endTime = 0f;
            if (!_controller.TryPlayFullBody(IsaacRig.Clips.SwarmAttachedEnd))
            {
                LeaveGrip();
                return;
            }
            if (_grabLocator == null) _grabLocator = FindDeep(transform, GrabLocator);
            if (_grabLocator == null || MakeGrabProp == null) return;
            _prop = MakeGrabProp(_grabLocator);
            if (_prop == null) return;
            _propRoot = _prop.transform;
            while (_propRoot.parent != null && _propRoot.parent != _grabLocator) _propRoot = _propRoot.parent;
            _prop.Play(HeldClip, 0f, restart: true);
        }

        private void LateUpdate()
        {
            if (_grip != Grip.End) return;
            _endTime += Time.deltaTime;
            if (_prop != null && _propRoot.parent == _grabLocator && _endTime >= StompSeconds) Crush();
        }

        /// <summary>
        /// His foot comes down on it (ActionGrappleSwarm::onEvent → GameObjectSwarm::killSwarm): it bursts in a spray
        /// of blood (blood_spatter_02) and is gone.
        /// </summary>
        private void Crush()
        {
            var body = _propRoot;
            var at = body.position;
            if (Physics.Raycast(at + Vector3.up * 0.5f, Vector3.down, out var floor, 1.5f, GameLayers.EnemyObstacleMask,
                    QueryTriggerInteraction.Ignore))
                at = floor.point;
            _sounds?.Play(DeathSound, at);
            Effects?.Play(DeadSpace.Gameplay.Effects.ParticleEffects.BloodSpatter, at + Vector3.up * 0.1f, Vector3.up);
            Destroy(body.gameObject);
            _prop = null;
            _propRoot = null;
        }

        /// <summary>Himself again (GrappleSwarm -1), with a while before any can cling on again.</summary>
        private void LeaveGrip()
        {
            // Cut short before the stomp: the stand-in goes with the scene.
            if (_propRoot != null) Destroy(_propRoot.gameObject);
            _prop = null;
            _propRoot = null;
            _grip = Grip.None;
            _graceUntil = Time.time + GraceSeconds;
            _controller?.ViewCamera?.BlendTo(null, CameraSeconds);
        }

        /// <summary>
        /// A free place on Isaac for <paramref name="swarm"/> (GameObjectPlayable::canAttachSwarm: alive, not held by
        /// something bigger, a slot free), taken at random; null if there is none.
        /// </summary>
        public Transform TryAttach(ISwarmling swarm)
        {
            if (_health == null || _health.IsDead || (Controller != null && _controller.IsGrappled)) return null;
            // Not while he throws the last one down, nor for a while after (attachSwarm's 0x490).
            if (_grip == Grip.End || Time.time < _graceUntil) return null;
            var free = 0;
            for (var i = 0; i < SlotCount; i++)
                if (_held[i] == null && _slots[i] != null) free++;
            if (free == 0) return null;
            var pick = Random.Range(0, free);
            for (var i = 0; i < SlotCount; i++)
            {
                if (_held[i] != null || _slots[i] == null) continue;
                if (pick-- > 0) continue;
                _held[i] = swarm;
                return _slots[i];
            }
            return null;
        }

        /// <summary>How many are clinging on now (the HUD shows the tap prompt while any are).</summary>
        public int AttachedCount
        {
            get
            {
                var n = 0;
                foreach (var s in _held)
                    if (s != null && s.IsAttached) n++;
                return n;
            }
        }

        /// <summary>Whether <paramref name="swarm"/> still has its place on him.</summary>
        public bool Holds(ISwarmling swarm)
        {
            foreach (var s in _held)
                if (s == swarm) return true;
            return false;
        }

        /// <summary>It let go (killed where it clung).</summary>
        public void Release(ISwarmling swarm)
        {
            for (var i = 0; i < SlotCount; i++)
                if (_held[i] == swarm) _held[i] = null;
        }

        private void Update()
        {
            for (var i = 0; i < SlotCount; i++)
                if (_held[i] != null && _held[i].IsDead) _held[i] = null;
            var count = Count;
            if (_health != null && _health.IsDead)
            {
                // Killed in their grip: the death is his (PlayerController plays AC_SWARM_ATTACHED_DEATH).
                if (_grip != Grip.None) _grip = Grip.None;
                return;
            }
            if (AttachedCount > 0) EnterGrip();
            // The last torn off while he struggles: he throws it down.
            if (count == 0 && _grip == Grip.Loop)
            {
                PullOffLast();
                return;
            }
            if (count == 0 || _health == null) return;

            _health.Drain((BaseDrain + DrainPerSwarm * count) * Time.deltaTime);
            _suckleIn -= Time.deltaTime;
            if (_suckleIn <= 0f)
            {
                // A suckle every 0.75-2 s (Tweaks 0x778 / 0x77c).
                _suckleIn = Random.Range(0.75f, 2f);
                _sounds?.PlayAttached(SuckleSound, transform);
            }
            UpdatePrompt();
            if (_input != null && (_input.InteractPressed || _input.StompPressed)) TearOne();
        }

        // The one the tap prompt is over (GameObjectPlayable 0x47c): kept while it clings on, then another of those
        // clinging on taken at random (updateGrappleSwarm).
        private int _prompt = -1;

        /// <summary>The bone the tap prompt sits over (renderGrapple draws it at that swarm's SwarmLocator), or null.</summary>
        public Transform PromptPoint => _prompt >= 0 && IsClinging(_prompt) ? _slots[_prompt] : null;

        private bool IsClinging(int slot) => _held[slot] != null && _held[slot].IsAttached && !_held[slot].IsDead;

        private void UpdatePrompt()
        {
            if (_prompt >= 0 && IsClinging(_prompt)) return;
            _prompt = -1;
            var clinging = 0;
            for (var i = 0; i < SlotCount; i++)
                if (IsClinging(i)) clinging++;
            if (clinging == 0) return;
            var pick = Random.Range(0, clinging);
            for (var i = 0; i < SlotCount; i++)
            {
                if (!IsClinging(i)) continue;
                if (pick-- == 0)
                {
                    _prompt = i;
                    return;
                }
            }
        }

        /// <summary>
        /// Tears one off: the one the tap prompt is over (the phone's tap lands on it), else the last to have latched
        /// on. One still leaping at him can't be grabbed yet (tearing that one used to free its place while it went
        /// on to cling, out of reach and doing no harm).
        /// </summary>
        public void TearOne()
        {
            if (_prompt >= 0 && IsClinging(_prompt))
            {
                var prompted = _held[_prompt];
                _held[_prompt] = null;
                _prompt = -1;
                prompted.ThrowOff();
                return;
            }
            for (var i = SlotCount - 1; i >= 0; i--)
            {
                if (_held[i] == null || !_held[i].IsAttached) continue;
                var swarm = _held[i];
                _held[i] = null;
                swarm.ThrowOff();
                return;
            }
        }

        /// <summary>How near a creature a finger must come down, in the original's reference pixels (Tweaks 0xbb8).</summary>
        public const float TouchReach = 30f;

        /// <summary>
        /// A finger came down (onGrappleSwarmEvent): the creature clinging on nearest to it on screen, no further off
        /// than <paramref name="reach"/> pixels, is torn off, whichever the prompt is over. True if one was.
        /// </summary>
        public bool TearAt(Vector2 screen, UnityEngine.Camera camera, float reach)
        {
            if (camera == null) return false;
            var best = -1;
            var bestDistance = reach;
            for (var i = 0; i < SlotCount; i++)
            {
                if (!IsClinging(i) || _slots[i] == null) continue;
                var at = camera.WorldToScreenPoint(_slots[i].position);
                if (at.z <= 0f) continue;
                var distance = Vector2.Distance(at, screen);
                if (distance > bestDistance) continue;
                best = i;
                bestDistance = distance;
            }
            if (best < 0) return false;
            var swarm = _held[best];
            _held[best] = null;
            if (_prompt == best) _prompt = -1;
            swarm.ThrowOff();
            return true;
        }

        private static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform child in root)
            {
                var found = FindDeep(child, name);
                if (found != null) return found;
            }
            return null;
        }
    }
}
