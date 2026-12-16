using System.Collections.Generic;
using DeadSpace.Audio;
using DeadSpace.Gameplay.Combat;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// Where a door's opening and closing motions sit on its panels' node tracks, in milliseconds. A range may
    /// run backwards (To &lt; From) to play the track in reverse.
    /// </summary>
    public readonly struct DoorTimeline
    {
        public readonly float OpenFrom, OpenTo, CloseFrom, CloseTo;

        /// <summary>
        /// Where a shut door rests (its "_closed" clip). Some models' closing clip stops short of shut (03_water_01's
        /// env_door_s closes over 560-1160 ms but its panels only meet at 0 / 1209 ms, and its _closed clip is at 0).
        /// </summary>
        public readonly float ClosedAt;

        public DoorTimeline(float openFrom, float openTo, float closeFrom, float closeTo, float? closedAt = null)
        {
            OpenFrom = openFrom;
            OpenTo = openTo;
            CloseFrom = closeFrom;
            CloseTo = closeTo;
            ClosedAt = closedAt ?? closeTo;
        }

        public DoorTimeline WithClosedAt(float closedAt) => new(OpenFrom, OpenTo, CloseFrom, CloseTo, closedAt);

        /// <summary>No clip data: the whole track opens the door, and closing plays it backwards.</summary>
        public static DoorTimeline WholeTrack(float durationMs) => new(0f, durationMs, durationMs, 0f);
    }

    /// <summary>
    /// A level door (env_door_* prefabs): its panels slide on the node tracks authored in the model, its blocker
    /// collision opens with it, and its hologram shows open or locked. A door opens when the player uses it
    /// (GameObjectDoor::onOpen: walking up only brings its hologram in) and closes once they have walked away and
    /// no enemy is at it; each opening fires the door's "use" triggers. Using a locked one plays the fail sound.
    /// </summary>
    public sealed class Door : MonoBehaviour, IInteractable
    {
        /// <summary>Every door in the level.</summary>
        public static readonly List<Door> All = new();

        private void OnEnable()
        {
            All.Add(this);
            Navigation.PathGraph.LinkBlocked ??= Blocks;
        }

        private void OnDisable() => All.Remove(this);

        /// <summary>
        /// Whether the line from <paramref name="a"/> to <paramref name="b"/> runs through a doorway that is shut to
        /// passing (its collision on): enemies on the crawl or walk networks don't path through it, as a closed door
        /// is a wall to them (a lurker in 01_gov_03 crawled through one).
        /// </summary>
        public static bool Blocks(Vector3 a, Vector3 b) => Blocks(a, b, allowUsableDoors: false);

        /// <summary>The locator can guide the player through shut doors they can open.</summary>
        public static bool BlocksLocatorRoute(Vector3 a, Vector3 b) => Blocks(a, b, allowUsableDoors: true);

        private static bool Blocks(Vector3 a, Vector3 b, bool allowUsableDoors)
        {
            var delta = b - a;
            var length = delta.magnitude;
            if (length < 1e-4f) return false;
            var ray = new Ray(a, delta / length);
            foreach (var door in All)
            {
                if (door == null || (allowUsableDoors && !door.IsLocked && !door.IsHazard)) continue;
                foreach (var blocker in door._blockers)
                {
                    if (blocker == null || !blocker.enabled) continue;
                    var box = blocker.bounds;
                    box.Expand(0.05f);
                    if (box.Contains(a) || box.Contains(b)) return true;
                    if (box.IntersectRay(ray, out var hit) && hit <= length) return true;
                }
            }
            return false;
        }

        private const string OpenSound = "deadspace/props/door/door_open";
        private const string OpenedSound = "deadspace/props/door/door_open_complete";
        private const string CloseSound = "deadspace/props/door/door_close";
        private const string ClosedSound = "deadspace/props/door/door_close_complete";
        private const string LockedSound = "deadspace/ui/fail";
        // Where Interact aims when the door has no blocker collision: the middle of the doorway.
        private const float DoorwayHeight = 1.2f;

        private enum Phase { Closed, Opening, Open, Closing }

        // GameObjectDoor::onUpdate state 5 (open): the door shuts as soon as the player is 3 m or more from it (3D,
        // Tweaks 0xd28, no delay) and no enemy is within 3 m of the doorway, counting how far it moves while the
        // door would be closing. Airlock chambers rely on this: from the middle of one the door behind is just out
        // of range, so it closes and the airlock lifts the lockdown on the door ahead.
        private const float CloseDistance = 3f;
        private const float EnemyClearance = 3f;

        private readonly List<NodeTrackPlayer> _panels = new();
        private readonly List<Collider> _blockers = new();
        private readonly List<Renderer> _openSigns = new();
        private readonly List<Renderer> _lockedSigns = new();
        private LockState _lock;
        private LevelTriggers _triggers;
        private SoundPlayer _sounds;
        private Transform _player;
        private bool _permanentlyClosed;
        private bool _lockdown;
        private DoorTimeline _timeline;
        private Vector3 _doorwayCentre;

        private Phase _phase = Phase.Closed;
        private float _progress;    // 0..1 through the current opening or closing motion
        private bool _wantOpen;

        // Malfunctioning ("environmental hazard") door, GameObjectDoor state 7.
        private bool _hazard;
        private bool _hazardOpening;
        private float _hazardSpeed;          // panel speed, m/s
        private float _hazardTravel = 1f;    // how far a panel moves, m
        private Vector2 _hazardOpenSpeeds, _hazardCloseSpeeds;
        private Bounds _doorway;
        private Stasis _stasis;
        // The slam is heard when the player is this close (GameObjectDoor::updateHazardDoorAnimation).
        private const float HazardSoundRange = 15f;
        // GameObjectDoor::getStasisEffectPos / getStasisEffectScaleFactor: the stasis cloud 1.2 m up, twice the size.
        private const float StasisEffectHeight = 1.2f;
        private const float StasisEffectScale = 2f;
        // The doorway lets Isaac through once the panels are this far open (the gap is then wider than he is).
        private const float PassableOpenness = 0.6f;
        private readonly List<(Vector3 Closed, Vector3 Open)> _panelTravel = new();

        /// <summary>Malfunctioning: slams open and shut by itself until stasis slows it (env hazard script).</summary>
        public bool IsHazard => _hazard;

        public bool IsOpen => _phase == Phase.Open;

        /// <summary>Fully shut: nothing can be seen through the doorway (Portal open flag, PortalCulling).</summary>
        public bool IsShut => _phase == Phase.Closed;

        /// <summary>Opening or open (its doorway glow fades out).</summary>
        public bool IsOpening => _phase is Phase.Opening or Phase.Open;
        public bool IsLocked => _permanentlyClosed || _lockdown || (_lock != null && _lock.IsLocked);

        /// <summary>
        /// A script (quarantine) shuts the door and holds it locked until it lifts the lockdown, even with the
        /// player standing in the doorway.
        /// </summary>
        public void SetLockdown(bool lockdown)
        {
            if (_lockdown == lockdown) return;
            _lockdown = lockdown;
            if (lockdown) _wantOpen = false;
            ShowLockState();
        }

        public void Initialize(LockState lockState, LevelTriggers triggers, SoundPlayer sounds, Transform player,
            IEnumerable<NodeTrackPlayer> panels, DoorTimeline timeline, IEnumerable<Collider> blockers,
            IEnumerable<Renderer> openSigns, IEnumerable<Renderer> lockedSigns, bool permanentlyClosed)
        {
            _lock = lockState;
            _triggers = triggers;
            _sounds = sounds;
            _player = player;
            _permanentlyClosed = permanentlyClosed;
            _panels.AddRange(panels);
            _timeline = timeline;
            _blockers.AddRange(blockers);
            _openSigns.AddRange(openSigns);
            _lockedSigns.AddRange(lockedSigns);

            MeasurePanels();
            _doorwayCentre = transform.position + Vector3.up * DoorwayHeight;
            var shut = new Bounds();
            var any = false;
            foreach (var c in _blockers)
            {
                if (c == null) continue;
                if (any) shut.Encapsulate(c.bounds);
                else shut = c.bounds;
                any = true;
            }
            if (any) _doorwayCentre = shut.center;
            if (_lock != null) _lock.Changed += _ => ShowLockState();
            ShowLockState();
            Pose();
        }

        public Vector3 InteractPosition => _doorwayCentre;
        public Transform Owner => transform;
        public InteractPrompt Prompt => new(IsLocked ? "PROMPT_LOCKED" : "PROMPT_OPEN");
        public bool CanInteract => !_hazard && _phase is Phase.Closed or Phase.Closing;

        /// <summary>GameObjectDoor::onOpen: an unlocked door opens; a locked one only sounds the fail tone.</summary>
        public void Interact()
        {
            if (!CanInteract) return;
            if (IsLocked)
            {
                _sounds?.Play(LockedSound, transform.position);
                return;
            }
            _wantOpen = true;
        }

        /// <summary>
        /// GameObjectDoor::setEnvHazardMode: the panels slam shut and spring open again at random speeds
        /// (Tweaks 0xd48-0xd54 for the government door: open 3-6 m/s, shut 5-10 m/s). Stasis slows them to a
        /// fifth (0xd68). Anything in the doorway as it closes throws it open again.
        /// </summary>
        public void SetHazard(Vector2 openSpeeds, Vector2 closeSpeeds)
        {
            _hazard = true;
            _hazardOpenSpeeds = openSpeeds;
            _hazardCloseSpeeds = closeSpeeds;
            _hazardTravel = PanelTravel();
            _doorway = new Bounds(transform.position + Vector3.up, Vector3.zero);
            foreach (var c in _blockers)
                if (c != null) _doorway.Encapsulate(c.bounds);
            _doorway.Expand(new Vector3(0.2f, 0f, 0.2f));
            _stasis = gameObject.GetComponent<Stasis>() ?? gameObject.AddComponent<Stasis>();
            _stasis.Factor = 0.2f;
            _stasis.EffectOffset = Vector3.up * StasisEffectHeight;
            _stasis.EffectScale = StasisEffectScale;
            _stasis.CanApply = () => _hazard;
            StartHazardOpening();
        }

        private float PanelTravel()
        {
            var travel = 0f;
            foreach (var panel in _panels)
            {
                if (panel.Target == null) continue;
                panel.Apply(_timeline.OpenFrom);
                var closed = panel.Target.position;
                panel.Apply(_timeline.OpenTo);
                travel = Mathf.Max(travel, Vector3.Distance(closed, panel.Target.position));
            }
            return Mathf.Max(0.1f, travel);
        }

        /// <summary>Where each panel sits shut and open, to tell how far open the doorway looks.</summary>
        private void MeasurePanels()
        {
            _panelTravel.Clear();
            foreach (var panel in _panels)
            {
                if (panel.Target == null) continue;
                panel.Apply(_timeline.ClosedAt);
                var closed = panel.Target.localPosition;
                panel.Apply(_timeline.OpenTo);
                _panelTravel.Add((closed, panel.Target.localPosition));
            }
        }

        /// <summary>
        /// Whether the doorway is shut to Isaac: until the panels have visibly opened far enough for him to fit.
        /// The clips ease the panels, so this follows where they are drawn rather than the time into the clip.
        /// </summary>
        private bool Blocking(float fallbackProgress)
        {
            if (_panelTravel.Count == 0) return fallbackProgress < 0.5f;
            var openness = 1f;
            var index = 0;
            foreach (var panel in _panels)
            {
                if (panel.Target == null) continue;
                var (closed, open) = _panelTravel[index++];
                var travel = Vector3.Distance(closed, open);
                if (travel < 1e-4f) continue;
                openness = Mathf.Min(openness, Vector3.Distance(closed, panel.Target.localPosition) / travel);
            }
            return openness < PassableOpenness;
        }

        private void StartHazardOpening()
        {
            _hazardOpening = true;
            _hazardSpeed = Random.Range(_hazardOpenSpeeds.x, _hazardOpenSpeeds.y);
        }

        private void UpdateHazard()
        {
            var scale = _stasis != null ? _stasis.TimeScale : 1f;
            var step = _hazardSpeed / _hazardTravel * scale * Time.deltaTime;
            if (_hazardOpening)
            {
                _progress = Mathf.Min(1f, _progress + step);
                if (_progress >= 1f)
                {
                    _hazardOpening = false;
                    _hazardSpeed = Random.Range(_hazardCloseSpeeds.x, _hazardCloseSpeeds.y);
                }
            }
            else
            {
                // Something in the way as the panels close bounces them back (GameObjectDoor::contactAdded).
                if (_player != null && _doorway.Contains(_player.position + Vector3.up)) StartHazardOpening();
                _progress = Mathf.Max(0f, _progress - step);
                if (_progress <= 0f)
                {
                    StartHazardOpening();
                    if (_player != null && (_player.position - transform.position).sqrMagnitude < HazardSoundRange * HazardSoundRange)
                        _sounds?.Play(ClosedSound, transform.position);
                }
            }
            // GameObjectDoor::updateHazardDoorAnimation: the panels are drawn on the opening clip while they open
            // and on the closing clip while they slam shut, at how far along their travel they are.
            var timeMs = _hazardOpening
                ? Mathf.Lerp(_timeline.OpenFrom, _timeline.OpenTo, _progress)
                : Mathf.Lerp(_timeline.CloseFrom, _timeline.CloseTo, 1f - _progress);
            foreach (var panel in _panels) panel.Apply(timeMs);
            var blocking = Blocking(_progress);
            foreach (var c in _blockers)
                if (c != null) c.enabled = blocking;
            _phase = _progress >= 1f ? Phase.Open : _progress <= 0f ? Phase.Closed : _hazardOpening ? Phase.Opening : Phase.Closing;
        }

        private void Update()
        {
            if (_player == null) return;
            if (_hazard)
            {
                UpdateHazard();
                return;
            }
            UpdateWantOpen();

            switch (_phase)
            {
                case Phase.Closed when _wantOpen:
                    _sounds?.Play(OpenSound, transform.position);
                    if (_triggers != null) _triggers.Fire(TriggerKind.Use);
                    Begin(Phase.Opening, 0f);
                    break;
                case Phase.Open when !_wantOpen:
                    _sounds?.Play(CloseSound, transform.position);
                    Begin(Phase.Closing, 0f);
                    break;
                case Phase.Opening when !_wantOpen:
                    Begin(Phase.Closing, 1f - _progress);
                    break;
                case Phase.Closing when _wantOpen:
                    Begin(Phase.Opening, 1f - _progress);
                    break;
            }

            if (_phase != Phase.Opening && _phase != Phase.Closing) return;

            var opening = _phase == Phase.Opening;
            var lengthMs = opening
                ? Mathf.Abs(_timeline.OpenTo - _timeline.OpenFrom)
                : Mathf.Abs(_timeline.CloseTo - _timeline.CloseFrom);
            _progress = lengthMs > 0f ? Mathf.Min(1f, _progress + Time.deltaTime * 1000f / lengthMs) : 1f;

            if (_progress >= 1f)
            {
                _phase = opening ? Phase.Open : Phase.Closed;
                _sounds?.Play(opening ? OpenedSound : ClosedSound, transform.position);
            }
            Pose();
        }

        private void UpdateWantOpen()
        {
            if (_lockdown)
            {
                _wantOpen = false;
                return;
            }
            // State 4 (opening) always plays through; only the open door (state 5) checks whether to shut.
            if (!_wantOpen || _phase != Phase.Open) return;
            if ((_player.position - transform.position).sqrMagnitude < CloseDistance * CloseDistance) return;
            if (IsLocked || !EnemyNear()) _wantOpen = false;
        }

        /// <summary>An enemy at the doorway, or one that would reach it in the time the door takes to close.</summary>
        private bool EnemyNear()
        {
            var closeSeconds = Mathf.Abs(_timeline.CloseTo - _timeline.CloseFrom) / 1000f;
            var doorway = transform.position;
            foreach (var enemy in Enemies.NecromorphBody.All)
            {
                if (enemy == null || enemy.IsDead) continue;
                var travel = enemy.Velocity.magnitude * closeSeconds;
                if (Vector3.Distance(doorway, enemy.transform.position) - travel < EnemyClearance) return true;
            }
            return false;
        }

        private void Begin(Phase phase, float progress)
        {
            _phase = phase;
            _progress = progress;
            MotionStarted?.Invoke(phase == Phase.Opening);
        }

        /// <summary>The door has started opening (true) or closing (false): GameObjectDoor states 4 and 6.</summary>
        public event System.Action<bool> MotionStarted;

        private void Pose()
        {
            float timeMs;
            switch (_phase)
            {
                case Phase.Opening:
                case Phase.Open:
                    timeMs = Mathf.Lerp(_timeline.OpenFrom, _timeline.OpenTo, _phase == Phase.Open ? 1f : _progress);
                    break;
                case Phase.Closing:
                    timeMs = Mathf.Lerp(_timeline.CloseFrom, _timeline.CloseTo, _progress);
                    break;
                default:
                    timeMs = _timeline.ClosedAt;
                    break;
            }
            foreach (var panel in _panels) panel.Apply(timeMs);

            var blocking = _phase switch
            {
                Phase.Open => false,
                Phase.Closed => true,
                _ => Blocking(_phase == Phase.Opening ? _progress : 1f - _progress),
            };
            foreach (var c in _blockers)
                if (c != null) c.enabled = blocking;
        }

        private void ShowLockState()
        {
            var locked = IsLocked;
            foreach (var r in _openSigns)
                if (r != null) r.enabled = !locked;
            foreach (var r in _lockedSigns)
                if (r != null) r.enabled = locked;
        }
    }
}
