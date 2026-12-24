using System.Collections.Generic;
using DeadSpace.Audio;
using DeadSpace.Gameplay.Player;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// A store (intobj_store, Store) or an upgrade bench (intobj_bench, Bench). Interact opens its screen
    /// (GameObjectPlayable::enterStore / enterBench), which the game shows while play is paused. The model runs one
    /// timeline whose clips the terminal plays itself:
    /// <list type="bullet">
    /// <item>Store: shut (the end of its "leave" clip) until used; Interact plays "approach" (the shutters open on
    /// the screen) and the screen opens when it ends; leaving plays "leave" (Store::stateTransition 1 / 6).</item>
    /// <item>Bench: loops "idle"; the player standing in front of it opens it ("open", then "open_idle"), walking
    /// off shuts it ("closed"), Bench::onUpdate. Interact moves the camera onto it and the screen opens 300 ms
    /// after the camera arrives.</item>
    /// </list>
    /// While used the player stands still and the camera looks at the terminal.
    /// </summary>
    public sealed class ShopTerminal : MonoBehaviour, IInteractable
    {
        public enum Kind { Store, Bench }

        private enum State { Idle, Opening, Open, Closing, Engaging, InUse, Leaving, SuitIn, SuitLight, SuitOut }

        // Isaac's side of it (isaac.bin): he steps up, waits at it, and steps back; the store's new suit scene has
        // him walk in (STORE_ENTER, as long as the store's new_suit_enter) and out again (STORE_EXIT).
        private const string StoreApproachClip = "AC_APPROACH_STORE", StoreIdleClip = "AC_IDLE_AT_STORE", StoreLeaveClip = "AC_STORE_TO_IDLE";
        private const string BenchApproachClip = "AC_APPROACH_BENCH", BenchIdleClip = "AC_IDLE_AT_BENCH", BenchLeaveClip = "AC_BENCH_TO_IDLE";
        private const string SuitEnterClip = "AC_STORE_ENTER", SuitExitClip = "AC_STORE_EXIT";
        private const string SuitEnterSound = "deadspace/props/store_suit_enter";
        private const string SuitExitSound = "deadspace/props/store_suit_exit";
        private const string SuitLightSound = "deadspace/props/store_suit_light";
        // The store camera rides in Isaac's model.
        private const string StoreCameraLocator = "locator_camera_position_store";
        private const string StoreStandPoint = "Store_standing_point";
        private const string BenchStandPoint = "locator_bench";
        private const string FlareClip = "progress_lens_flare";

        private const string StoreUseSound = "deadspace/props/store";
        private const string StoreOpenSound = "deadspace/props/store_open";
        private const string StoreCloseSound = "deadspace/props/store_close";
        private const string BenchUseSound = "deadspace/props/bench";
        private const string BenchOpenSound = "deadspace/props/bench_open";
        private const string BenchCloseSound = "deadspace/props/bench_close";

        // Bench::isPlayerInRange: facing it, within 2.5 m (Tweaks 0xdfc) and 0.75 m of its centre line (0xe00).
        private const float BenchRange = 2.5f, BenchSideRange = 0.75f;
        // CameraController::setModeInterp time for the bench view (Tweaks 0xe14, 1500 ms); the screen follows
        // 300 ms after the camera has arrived (Bench state 3 -> 4 -> 5).
        private const float CameraBlend = 1.5f, ScreenDelay = 0.3f;
        private const float BenchViewHeight = 0.75f, BenchViewDistance = 1.5f, BenchViewSide = 0.2f;
        // The store view comes in during its approach clip.
        private const float StoreCameraBlend = 1f;

        private readonly List<NodeTrackPlayer> _parts = new();
        private Transform _stand;
        private System.Action _wearSuit, _suitDone;
        private readonly Dictionary<string, Vector2> _clips = new();
        private Transform _point;
        private SoundPlayer _sounds;
        private LevelTriggers _triggers;
        private PlayerController _player;
        private Transform _view;
        private State _state;
        private string _clip;
        private float _timeMs, _wait;
        private bool _loop;

        public Kind Type { get; private set; }

        /// <summary>Where the model's timeline is posed now, in milliseconds (its material tracks follow it).</summary>
        public float TimelineMs => _timeMs;

        /// <summary>The terminal is ready: its screen should open.</summary>
        public event System.Action<ShopTerminal> Used;

        public void Initialize(Kind kind, Transform point, SoundPlayer sounds, LevelTriggers triggers, PlayerController player,
            IEnumerable<NodeTrackPlayer> parts, IReadOnlyDictionary<string, Vector2> clipRanges)
        {
            Type = kind;
            _point = point != null ? point : transform;
            _sounds = sounds;
            _triggers = triggers;
            _player = player;
            if (parts != null) _parts.AddRange(parts);
            _stand = FindDeep(transform, Type == Kind.Store ? StoreStandPoint : BenchStandPoint);
            if (clipRanges != null)
                foreach (var pair in clipRanges) _clips[pair.Key] = pair.Value;
            _view = new GameObject("terminal_view").transform;
            _view.SetParent(transform, worldPositionStays: false);
            if (Type == Kind.Store) Hold("leave", atEnd: true);
            else Play("idle", loop: true);
        }

        public Vector3 InteractPosition => _point.position;
        public Transform Owner => transform;
        public InteractPrompt Prompt => new(Type == Kind.Store ? "PROMPT_STORE" : "PROMPT_BENCH");

        // Bench::onInteract only answers while it is opening or open (states 1 and 2).
        public bool CanInteract => Type == Kind.Store ? _state == State.Idle : _state is State.Opening or State.Open;

        public bool IsInUse => _state is State.Engaging or State.InUse;

        public void Interact()
        {
            if (!CanInteract) return;
            _triggers?.Fire(TriggerKind.Use);
            if (_player != null) _player.Frozen = true;
            FrameView();
            PlacePlayer();
            if (Type == Kind.Store)
            {
                _sounds?.Play(StoreUseSound, transform.position);
                _sounds?.Play(StoreOpenSound, transform.position);
                Play("approach", loop: false);
                PlayIsaac(StoreApproachClip, hold: true);
                _player?.ViewCamera?.BlendTo(StoreCamera(), StoreCameraBlend);
                _wait = ClipSeconds("approach");
            }
            else
            {
                _sounds?.Play(BenchUseSound, transform.position);
                PlayIsaac(BenchApproachClip, hold: true);
                _player?.ViewCamera?.BlendTo(_view, CameraBlend);
                _wait = CameraBlend + ScreenDelay;
            }
            _waitingAtIt = false;
            _state = State.Engaging;
        }

        /// <summary>Its screen was closed: the camera goes back to the player and the terminal shuts.</summary>
        public void Leave()
        {
            if (!IsInUse) return;
            _player?.ViewCamera?.BlendTo(null, Type == Kind.Store ? StoreCameraBlend : CameraBlend);
            // He steps back from it, then has his controls again.
            PlayIsaac(Type == Kind.Store ? StoreLeaveClip : BenchLeaveClip);
            if (Type == Kind.Store)
            {
                _sounds?.Play(StoreCloseSound, transform.position);
                Play("leave", loop: false);
            }
            _state = State.Leaving;
        }

        /// <summary>
        /// The store's new suit scene (Store::stateTransition 7-10): Isaac walks into the store as its suit door opens
        /// (new_suit_enter, GameObjectPlayable::upgradeRig); the store lights up behind him (progress_lens_flare and
        /// store_suit_light, the only time its lens flares show); then the suit goes on (<paramref name="wear"/>,
        /// exitRigUpgrade raising the RIG level) and he walks back out in it (new_suit_exit).
        /// <paramref name="done"/> follows (the store's screen comes back). His weapon is out of sight throughout
        /// (the clips' hide_weapon windows).
        /// </summary>
        public void PlaySuitScene(System.Action wear, System.Action done)
        {
            _wearSuit = wear;
            _suitDone = done;
            _sounds?.Play(SuitEnterSound, transform.position);
            Play("new_suit_enter", loop: false);
            // He stays inside, in the clip's last pose, while the store lights up (player state 0x16 until 0x18).
            PlayIsaac(SuitEnterClip, hold: true);
            _state = State.SuitIn;
        }

        private void Update()
        {
            AdvanceClip(Time.deltaTime * 1000f);
            switch (_state)
            {
                case State.Engaging:
                    // The bench's camera takes longer (1.8 s) than his approach (1.08 s): he goes on leaning on it,
                    // rather than standing up and leaning in again as the screen opens.
                    if (!_waitingAtIt && IsaacDone) WaitAtIt();
                    // The screen pauses the game: count in real time so the wait ends either way.
                    _wait -= Time.unscaledDeltaTime;
                    if (_wait > 0f) return;
                    if (!_waitingAtIt) WaitAtIt();
                    _state = State.InUse;
                    Used?.Invoke(this);
                    break;
                case State.Leaving:
                    if (!IsaacDone || (Type == Kind.Store && !ClipDone)) return;
                    _player?.EndFullBody();
                    if (_player != null) _player.Frozen = false;
                    _state = Type == Kind.Store ? State.Idle : State.Open;
                    break;
                case State.SuitIn:
                    if (!ClipDone || !IsaacDone) return;
                    _sounds?.Play(SuitLightSound, transform.position);
                    Play(FlareClip, loop: false);
                    _state = State.SuitLight;
                    break;
                case State.SuitLight:
                    if (!ClipDone) return;
                    _wearSuit?.Invoke();
                    _sounds?.Play(SuitExitSound, transform.position);
                    Play("new_suit_exit", loop: false);
                    PlayIsaac(SuitExitClip);
                    _state = State.SuitOut;
                    break;
                case State.SuitOut:
                    if (!ClipDone || !IsaacDone) return;
                    Hold("approach", atEnd: true);
                    PlayIsaac(StoreIdleClip);
                    _state = State.InUse;
                    _suitDone?.Invoke();
                    break;
                case State.Idle when Type == Kind.Bench:
                    if (!PlayerInFront()) return;
                    _sounds?.Play(BenchOpenSound, transform.position);
                    Play("open", loop: false);
                    _state = State.Opening;
                    break;
                case State.Opening:
                    if (!ClipDone) return;
                    Play("open_idle", loop: true);
                    _state = State.Open;
                    break;
                case State.Open when Type == Kind.Bench:
                    if (PlayerInFront()) return;
                    _sounds?.Play(BenchCloseSound, transform.position);
                    Play("closed", loop: false);
                    _state = State.Closing;
                    break;
                case State.Closing:
                    if (!ClipDone) return;
                    Play("idle", loop: true);
                    _state = State.Idle;
                    break;
            }
        }

        /// <summary>Isaac plays a scripted clip in place (if his model has it).</summary>
        private void PlayIsaac(string clip, bool hold = false)
        {
            if (_player == null || !_player.TryPlayFullBody(clip, hold)) _isaacClip = null;
            else _isaacClip = clip;
        }

        /// <summary>His approach is over: he waits at it (the looping clip) until it is left.</summary>
        private void WaitAtIt()
        {
            _waitingAtIt = true;
            PlayIsaac(Type == Kind.Store ? StoreIdleClip : BenchIdleClip);
        }

        private bool _waitingAtIt;
        private string _isaacClip;

        /// <summary>His clip is over, or held at its end (or he had none).</summary>
        private bool IsaacDone => _isaacClip == null || _player == null || _player.SequenceClip != _isaacClip || _player.SequenceAtEnd;

        // GameObjectPlayable state 0x13 walks Isaac to the bench's (-0.7, 0, 1.2) in its own space (z mirrored here).
        private static readonly Vector2 BenchStandOffset = new(-0.7f, 1.2f);

        /// <summary>
        /// Isaac takes his place at it, turned to it: the store's Store_standing_point (enterStore sets his
        /// transform); at a bench the point the original walks him to in front of it before the approach clip,
        /// clear of the bench (its locator_bench is inside it, where the clip ends).
        /// </summary>
        private void PlacePlayer()
        {
            if (_player == null || _stand == null) return;
            var spot = _stand.position;
            Vector3 into;
            if (Type == Kind.Bench)
            {
                // The side of the bench its locator is on is its front.
                var front = Mathf.Sign(transform.InverseTransformPoint(_stand.position).z);
                if (front == 0f) front = -1f;
                spot = transform.TransformPoint(new Vector3(BenchStandOffset.x, 0f, BenchStandOffset.y * front));
                into = transform.TransformDirection(new Vector3(0f, 0f, -front));
            }
            else
            {
                // The store's point faces out of it: Isaac faces along the point's axis into the store.
                var toTerminal = TerminalCentre() - spot;
                into = Vector3.Dot(_stand.forward, toTerminal) >= 0f ? _stand.forward : -_stand.forward;
            }
            if (Physics.Raycast(spot + Vector3.up, Vector3.down, out var floor, 3f, GameLayers.EnemyObstacleMask, QueryTriggerInteraction.Ignore))
                spot = floor.point;
            into.y = 0f;
            if (into.sqrMagnitude < 0.01f) into = -Facing;
            _player.Teleport(spot, Quaternion.LookRotation(into.normalized));
        }

        private Vector3 TerminalCentre()
        {
            var bounds = new Bounds(transform.position, Vector3.zero);
            foreach (var r in GetComponentsInChildren<MeshRenderer>()) bounds.Encapsulate(r.bounds);
            return bounds.center;
        }

        /// <summary>The store view: the camera locator in Isaac's model, or a view of the store if he has none.</summary>
        private Transform StoreCamera() => _player != null ? FindDeep(_player.transform, StoreCameraLocator) ?? _view : _view;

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

        /// <summary>The way the terminal's front faces (the scene's facing is its model's -Z).</summary>
        private Vector3 Facing => -transform.forward;

        /// <summary>The player stands facing the bench, close and roughly in line with it (Bench::isPlayerInRange).</summary>
        private bool PlayerInFront()
        {
            if (_player == null) return false;
            var offset = _player.transform.position - transform.position;
            offset.y = 0f;
            if (Vector3.Dot(Facing, _player.transform.forward) >= 0f || offset.magnitude >= BenchRange) return false;
            return Mathf.Abs(Vector3.Dot(offset, transform.right)) < BenchSideRange;
        }

        /// <summary>
        /// A view of the terminal from where the player stands: a little behind and above his head, looking at the
        /// panel (the original's store / bench camera sources).
        /// </summary>
        private void FrameView()
        {
            if (Type == Kind.Bench)
            {
                // Bench::stateTransition 3: a fixed camera looking at the bench 0.75 m above its origin, from 1.5 m
                // out along its facing and 0.2 m to its side.
                var look = transform.position + Vector3.up * BenchViewHeight;
                var eyeAt = look + Facing * BenchViewDistance + transform.right * BenchViewSide;
                _view.SetPositionAndRotation(eyeAt, Quaternion.LookRotation(look - eyeAt, Vector3.up));
                return;
            }
            var target = _point.position;
            var from = _player != null ? _player.transform.position : target + Facing;
            var back = from - target;
            back.y = 0f;
            if (back.sqrMagnitude < 0.01f) back = Facing;
            back.Normalize();
            var eye = target + back * (Type == Kind.Store ? 1.9f : 1.6f) + Vector3.up * (Type == Kind.Store ? 0.35f : 0.6f);
            _view.SetPositionAndRotation(eye, Quaternion.LookRotation(target - eye, Vector3.up));
        }

        // ---- the model's timeline ----

        private bool ClipDone => !_loop && _clips.TryGetValue(_clip ?? string.Empty, out var range) && _timeMs >= range.y;

        private float ClipSeconds(string clip) =>
            _clips.TryGetValue(clip, out var range) ? Mathf.Max(0f, range.y - range.x) / 1000f : 0f;

        private void Play(string clip, bool loop)
        {
            _clip = clip;
            _loop = loop;
            _timeMs = _clips.TryGetValue(clip, out var range) ? range.x : 0f;
            Pose();
        }

        private void Hold(string clip, bool atEnd)
        {
            _clip = clip;
            _loop = false;
            _timeMs = _clips.TryGetValue(clip, out var range) ? (atEnd ? range.y : range.x) : 0f;
            Pose();
        }

        private void AdvanceClip(float deltaMs)
        {
            if (_clip == null || !_clips.TryGetValue(_clip, out var range)) return;
            var length = range.y - range.x;
            if (_loop && length > 0f) _timeMs = range.x + Mathf.Repeat(_timeMs - range.x + deltaMs, length);
            else if (_timeMs < range.y) _timeMs = Mathf.Min(range.y, _timeMs + deltaMs);
            else return;
            Pose();
        }

        private void Pose()
        {
            foreach (var part in _parts) part.Apply(_timeMs);
        }
    }
}
