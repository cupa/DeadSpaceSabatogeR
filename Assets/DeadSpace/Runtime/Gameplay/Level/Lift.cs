using System;
using System.Collections.Generic;
using DeadSpace.Audio;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// A floor a lift serves (env_liftbase): its shaft door blocker and its call panel, whose screen reads
    /// "activate" or, while the lift is locked, "offline" (GameObjectLiftStop::applyLockedState).
    /// </summary>
    public sealed class LiftStop
    {
        public Transform Root { get; }
        public Transform CallPanel { get; }
        public IReadOnlyList<Collider> Blockers { get; }

        /// <summary>The stop's own "use" triggers (02_mines_01's elevator_scare), fired when its panel calls the lift.</summary>
        public LevelTriggers Triggers { get; }
        public float Height => Root.position.y;

        /// <summary>Where the stop is along the car's line of travel.</summary>
        internal float At(Vector3 axis) => Vector3.Dot(Root.position, axis);
        internal GameObject Available { get; set; }
        internal GameObject Offline { get; set; }
        internal GameObject Hologram { get; set; }

        // A gondola's tube doorway (GameObjectLiftStop, gondola stop): its doors, shut until the gondola first leaves
        // from here, then open for good (openDoor: env_tube_doorway_dooropen, once; onAnimEnd sets it open).
        internal List<NodeTrackPlayer> DoorParts { get; } = new();
        internal float DoorOpenFromMs { get; set; }
        internal float DoorOpenToMs { get; set; }
        internal bool DoorOpen { get; set; }
        internal bool HasDoor => DoorParts.Count > 0 && DoorOpenToMs > DoorOpenFromMs;

        internal void PoseDoor(float timeMs)
        {
            foreach (var part in DoorParts) part.Apply(timeMs);
        }

        public LiftStop(Transform root, Transform callPanel, IReadOnlyList<Collider> blockers, LevelTriggers triggers = null)
        {
            Triggers = triggers;
            Root = root;
            CallPanel = callPanel != null ? callPanel : root;
            Blockers = blockers;
        }
    }

    /// <summary>
    /// A lift car (intobj_lift) running between the stops stacked above and below it. The panel inside sends
    /// it to the next stop and each stop's panel calls it there. The car doors close, the car travels, the
    /// doors open; a stop's shaft door is passable only while the car stands there with its doors open.
    /// The player rides along when standing in the car. The car's screen shows its state like
    /// GameObjectLift::applyLockedState: the up / down arrow for where it can go, "activate" when it can be used,
    /// "offline" when it is locked or has been taken out of service.
    /// A gondola (intobj_gondola, GameObjectLift::isGondola) is the same car running sideways along a tube between
    /// its doorways, started by its own use trigger: up to 5 m/s, slowing to 1 m/s within 5 m of either end
    /// (Tweaks 0xdf0-0xdf8). A lift climbs at 1 m/s (0xde4).
    /// </summary>
    [DefaultExecutionOrder(-100)] // move before the player so it walks on the car's new floor
    public sealed class Lift : MonoBehaviour
    {
        private const string OpenSound = "deadspace/props/elevator/elevator_open";
        private const string CloseSound = "deadspace/props/elevator/elevator_close";
        private const string StartSound = "deadspace/props/elevator/elevator_start";
        private const string LoopSound = "deadspace/props/elevator/elevator_loop";
        private const string StopSound = "deadspace/props/elevator/elevator_stop";
        private const string GondolaStartSound = "deadspace/props/gondola/start";
        private const string GondolaLoopSound = "deadspace/props/gondola/loop";
        private const string StopDoorSound = "deadspace/props/cargo_door";
        private const string GondolaStopSound = "deadspace/props/gondola/stop";
        private const float GondolaSpeed = 5f, GondolaMinSpeed = 1f, GondolaEaseDistance = 5f;

        private enum Phase { Idle, Closing, StopDoor, Moving, Opening }

        /// <summary>Every lift and gondola in the level.</summary>
        public static readonly List<Lift> All = new();

        private void OnEnable() => All.Add(this);
        private void OnDisable() => All.Remove(this);

        /// <summary>
        /// Whether <paramref name="point"/> lies in this lift's shaft (inside the car's floor plan, at any height):
        /// something placed there belongs in the car.
        /// </summary>
        public bool InShaft(Vector3 point)
        {
            if (_gondola) return false;
            var car = CarBounds;
            return point.x > car.min.x && point.x < car.max.x && point.z > car.min.z && point.z < car.max.z;
        }

        /// <summary>The height of the car's floor where it is now.</summary>
        public float FloorHeight => CarBounds.min.y;

        private Bounds CarBounds => new Bounds(_car.center + transform.position, _car.size);

        // Tweaks 0xde4.
        [SerializeField] private float speed = 1f;

        private Vector3 _axis = Vector3.up;
        private bool _gondola;
        private float _departedAt;

        /// <summary>Makes this a gondola running along <paramref name="axis"/> (call before <see cref="Initialize"/>).</summary>
        public void MakeGondola(Vector3 axis)
        {
            _gondola = true;
            _axis = axis.normalized;
        }

        private readonly List<LiftStop> _stops = new();
        private readonly List<NodeTrackPlayer> _doors = new();
        private readonly List<Collider> _doorBlockers = new();
        private readonly List<IInteractable> _buttons = new();
        private DoorTimeline _timeline;
        private Bounds _car;            // the car's volume relative to the lift's position
        private Transform _panel;
        private LockState _lock;
        private SoundPlayer _sounds;
        private Transform _player;
        private CharacterController _playerBody;

        private Phase _phase = Phase.Idle;
        private float _progress;
        private int _stop;
        private int _target;
        private bool _offlineOnArrival;
        private SoundHandle _loop;
        private GameObject _arrowUp, _arrowDown, _available, _offline, _hologram;
        private Color _hologramColor = Color.clear;

        public int CurrentStop => _stop;
        public int StopCount => _stops.Count;
        public bool IsMoving => _phase != Phase.Idle;
        public bool IsLocked => IsOffline || _lockdown || (_lock != null && _lock.IsLocked);

        private bool _lockdown;

        /// <summary>A script holds the lift (a quarantine or scare listing it as a member door).</summary>
        public void SetLockdown(bool lockdown)
        {
            if (_lockdown == lockdown) return;
            _lockdown = lockdown;
            ShowScreen();
        }

        /// <summary>Out of service for good (the lift that brought the player into the level).</summary>
        public bool IsOffline { get; private set; }

        /// <summary>The panel in the car, then one call panel per stop.</summary>
        public IReadOnlyList<IInteractable> Buttons => _buttons;

        public void Initialize(IEnumerable<LiftStop> stops, IEnumerable<NodeTrackPlayer> doors, DoorTimeline timeline,
            IEnumerable<Collider> doorBlockers, Bounds carWorldBounds, Transform panel, LockState lockState,
            SoundPlayer sounds, Transform player)
        {
            _stops.AddRange(stops);
            _stops.Sort((a, b) => a.At(_axis).CompareTo(b.At(_axis)));
            _doors.AddRange(doors);
            _timeline = timeline;
            _doorBlockers.AddRange(doorBlockers);
            _car = new Bounds(carWorldBounds.center - transform.position, carWorldBounds.size);
            _panel = panel != null ? panel : transform;
            _lock = lockState;
            _sounds = sounds;
            _player = player;
            _playerBody = player != null ? player.GetComponent<CharacterController>() : null;

            if (!_gondola)
                _buttons.Add(new Button(() => _panel.position, () => _stops.Count > 1, () => Request((_stop + 1) % _stops.Count), this, new InteractPrompt("PROMPT_USE_LIFT")));
            for (var i = 0; i < _stops.Count && !_gondola; i++)
            {
                var index = i;
                var stop = _stops[i];
                // GameObjectLiftStop::onOpen: comeTo first, and only if the lift set off, the stop's "use" triggers. A scare
                // started by them locks the lift down, but it is already on its way and still arrives.
                _buttons.Add(new Button(() => stop.CallPanel.position, () => _stop != index,
                    () => { if (Request(index)) stop.Triggers?.Fire(TriggerKind.Use); }, this, new InteractPrompt("PROMPT_CALL_LIFT")));
            }

            _arrowUp = FindNode(transform, "hologram_arrow_up");
            _arrowDown = FindNode(transform, "hologram_arrow_down");
            _available = FindNode(transform, "hologram_layer_activate");
            _offline = FindNode(transform, "hologram_layer_offline");
            _hologram = FindNode(transform, "hol_scale_ani");
            foreach (var stop in _stops)
            {
                stop.Hologram = FindNode(stop.Root, "hol_scale_ani");
                stop.Available = FindNode(stop.Root, "hologram_layer_activate");
                stop.Offline = FindNode(stop.Root, "hologram_layer_offline");
            }

            _stop = NearestStop(Vector3.Dot(transform.position, _axis));
            Pose();
        }

        /// <summary>Whether the player is standing in the car.</summary>
        public bool Carries(Transform player) => player == _player && PlayerInCar();

        /// <summary>
        /// Takes the player up to the next stop whatever the locks, then goes offline: the arrival lift at the start of
        /// 01_gov_02 / 01_gov_03 (GameObjectLift::initPostLevel's gotoStop(1)).
        /// </summary>
        public void ArriveAtNextStop()
        {
            if (IsMoving || _stop + 1 >= _stops.Count) return;
            _target = _stop + 1;
            _offlineOnArrival = true;
            // The level opens mid-ride: doors already shut, the car already climbing.
            Begin(Phase.Moving);
            Pose();
        }

        /// <summary>As <see cref="ArriveAtNextStop"/>, but the ride is long over: the car stands open at the stop, out of service.</summary>
        public void SettleAtNextStop()
        {
            if (IsMoving || _stop + 1 >= _stops.Count) return;
            _stop = _target = _stop + 1;
            transform.position += _axis * (_stops[_stop].At(_axis) - Vector3.Dot(transform.position, _axis));
            Physics.SyncTransforms();
            IsOffline = true;
            Begin(Phase.Idle);
            Pose();
        }

        /// <summary>A gondola's own use trigger: on to the next doorway along the tube.</summary>
        public void RequestNext() => Request((_stop + 1) % Math.Max(1, _stops.Count));

        /// <summary>Sends the car to a stop. Ignored (false) while it is moving, locked, or already there.</summary>
        public bool Request(int stop)
        {
            if (IsLocked || IsMoving || stop == _stop || stop < 0 || stop >= _stops.Count) return false;
            _target = stop;
            _departedAt = Vector3.Dot(transform.position, _axis);
            _sounds?.Play(CloseSound, transform.position);
            Begin(Phase.Closing);
            return true;
        }

        private void Update()
        {
            SyncPathNodes();
            switch (_phase)
            {
                case Phase.Closing:
                    CollectRiders();
                    if (Advance(_timeline.CloseFrom, _timeline.CloseTo))
                    {
                        BoardPlayer();
                        // GameObjectLift::gotoStop: a gondola leaving a doorway whose doors are still shut opens them
                        // (state 2) and sets off once they are open (onPreUpdate: isOpen, state 5).
                        var leaving = _stops[_stop];
                        if (_gondola && leaving.HasDoor && !leaving.DoorOpen)
                        {
                            _sounds?.Play(StopDoorSound, leaving.Root.position);
                            Begin(Phase.StopDoor);
                        }
                        else SetOff();
                    }
                    break;
                case Phase.StopDoor:
                    CollectRiders();
                    var doorway = _stops[_stop];
                    _progress += Time.deltaTime * 1000f;
                    doorway.PoseDoor(Mathf.Min(doorway.DoorOpenFromMs + _progress, doorway.DoorOpenToMs));
                    if (doorway.DoorOpenFromMs + _progress >= doorway.DoorOpenToMs)
                    {
                        doorway.DoorOpen = true;
                        SetOff();
                    }
                    break;
                case Phase.Moving:
                    Travel();
                    break;
                case Phase.Opening:
                    _held.Clear();
                    if (Advance(_timeline.OpenFrom, _timeline.OpenTo)) Begin(Phase.Idle);
                    break;
            }
            Pose();
        }

        private void SetOff()
        {
            _sounds?.Play(_gondola ? GondolaStartSound : StartSound, transform.position);
            _loop = _sounds != null ? _sounds.PlayAttached(_gondola ? GondolaLoopSound : LoopSound, transform) : default;
            Begin(Phase.Moving);
        }

        private void Travel()
        {
            // The hum carries on for the whole ride (and starts once the listener is in range).
            if (_sounds != null && !_sounds.IsPlaying(_loop)) _loop = _sounds.PlayAttached(_gondola ? GondolaLoopSound : LoopSound, transform);
            var goal = _stops[_target].At(_axis);
            var at = Vector3.Dot(transform.position, _axis);
            var rate = speed;
            if (_gondola)
            {
                // GameObjectLift::onPreUpdate: full speed in the tube, easing in and out near either end.
                var near = Mathf.Min(Mathf.Abs(at - _departedAt), Mathf.Abs(goal - at));
                rate = Mathf.Lerp(GondolaMinSpeed, GondolaSpeed, Mathf.Clamp01(near / GondolaEaseDistance));
            }
            var next = Mathf.MoveTowards(at, goal, rate * Time.deltaTime);
            var delta = _axis * (next - at);
            CollectRiders();
            if (_gondola) CollectCreaturesAboard();
            if (_gondola) CollectLooseAboard();

            // Going up, lift whoever is aboard first so the floor doesn't rise into them; going down (or along),
            // move the floor first.
            if (delta.y > 0f) foreach (var rider in _riders) rider.Move(delta);
            transform.position += delta;
            Physics.SyncTransforms();
            if (delta.y <= 0f) foreach (var rider in _riders) rider.Move(delta);
            foreach (var creature in _creatures) Carry(creature, delta);
            foreach (var item in _loose) if (item != null) item.position += delta;
            _riding.Clear();
            foreach (var body in _looseBodies) CarryBody(body, delta);
            RestoreSmoothing(_riding);
            SyncPathNodes();

            if (!Mathf.Approximately(next, goal)) return;
            RestoreSmoothing(null);
            _stop = _target;
            if (_sounds != null) _sounds.Stop(_loop);
            _sounds?.Play(_gondola ? GondolaStopSound : StopSound, transform.position);
            _sounds?.Play(OpenSound, transform.position);
            if (_offlineOnArrival) IsOffline = true;
            Begin(Phase.Opening);
        }

        private readonly List<CharacterController> _riders = new();
        // Creatures aboard for this ride, where they stand in the car: the original's lifts carry their path nodes
        // (GameObjectLift::offsetPathNodes), so one chasing Isaac upstairs waits in the car rather than walking off.
        private readonly Dictionary<CharacterController, Vector3> _held = new();
        private readonly Collider[] _aboard = new Collider[16];

        /// <summary>
        /// Who rides the car this step: Isaac when he is in it, and any creature standing in it (the lift a scare
        /// brings up with a pregnant aboard).
        /// </summary>
        private void CollectRiders()
        {
            _riders.Clear();
            if (PlayerInCar()) _riders.Add(_playerBody);
            var car = CarBounds;
            var count = Physics.OverlapBoxNonAlloc(car.center, car.extents + new Vector3(0f, 1f, 0f), _aboard, Quaternion.identity,
                ~0, QueryTriggerInteraction.Ignore);
            // A gondola's creatures are carried by CollectCreaturesAboard instead, and stay free to move.
            for (var i = 0; i < count && !_gondola; i++)
            {
                if (_aboard[i] is not CharacterController body || body == _playerBody || !body.enabled || _riders.Contains(body)) continue;
                var feet = body.transform.position;
                if (feet.x > car.min.x && feet.x < car.max.x && feet.z > car.min.z && feet.z < car.max.z
                    && feet.y > car.min.y - 0.5f && feet.y < car.min.y + 1f)
                {
                    _riders.Add(body);
                    if (!_held.ContainsKey(body)) _held[body] = feet - transform.position;
                }
            }
        }

        // How far beside the car a creature still counts as aboard (one climbing over the rail stands
        // outside it, its body off, until its clip brings it in).
        private const float RailReach = 2.5f;
        private readonly List<Transform> _creatures = new();

        /// <summary>
        /// The creatures on a gondola, or climbing onto it: the original fights its lockdown on the moving car (its
        /// path nodes ride with it, GameObjectLift::offsetPathNodes), so they move with the car and are otherwise
        /// free to come at Isaac, unlike a lift's, which wait where they stand.
        /// </summary>
        private void CollectCreaturesAboard()
        {
            _creatures.Clear();
            var car = CarBounds;
            foreach (var body in DeadSpace.Gameplay.Enemies.NecromorphBody.All)
            {
                if (body == null) continue;
                var feet = body.transform.position;
                if (feet.x > car.min.x - RailReach && feet.x < car.max.x + RailReach
                    && feet.z > car.min.z - RailReach && feet.z < car.max.z + RailReach
                    && feet.y > car.min.y - 1.5f && feet.y < car.min.y + 3f)
                    _creatures.Add(body.transform);
            }
        }

        private readonly List<Transform> _loose = new();
        private readonly List<Rigidbody> _looseBodies = new();
        private readonly Collider[] _overlaps = new Collider[128];

        /// <summary>
        /// What else lies in a moving gondola: dropped pickups (in flight or at rest) and loose physics bodies (severed
        /// limbs, props), which ride with the car rather than being left in the tube behind it. A creature's own
        /// bodies go with the creature.
        /// </summary>
        private void CollectLooseAboard()
        {
            _loose.Clear();
            _looseBodies.Clear();
            var car = CarBounds;
            var min = new Vector3(car.min.x, car.min.y - 0.5f, car.min.z);
            var max = new Vector3(car.max.x, car.min.y + 3f, car.max.z);
            foreach (var pickup in Pickup.All)
            {
                if (pickup == null || pickup.IsCollected || pickup.transform.IsChildOf(transform)) continue;
                var at = pickup.transform.position;
                if (at.x > min.x && at.x < max.x && at.y > min.y && at.y < max.y && at.z > min.z && at.z < max.z)
                    _loose.Add(pickup.transform);
            }
            // A line gun mine thrown in the car flies on with it, and so does its blast if it went off against an
            // enemy (once down, it sticks to what it landed on).
            foreach (var mine in DeadSpace.Gameplay.Weapons.LineGunMine.All)
            {
                if (mine == null || !mine.Unanchored) continue;
                var at = mine.transform.position;
                if (at.x > min.x && at.x < max.x && at.y > min.y && at.y < max.y && at.z > min.z && at.z < max.z)
                    _loose.Add(mine.transform);
            }
            // A shot fired aboard (a corer core, a ripper blade) flies on with the car: from Isaac's point of view it
            // goes where he aimed rather than sliding off sideways as the car moves under it.
            foreach (var shot in DeadSpace.Gameplay.Weapons.FlyingShots.All)
            {
                if (shot == null) continue;
                var at = shot.position;
                if (at.x > min.x && at.x < max.x && at.y > min.y && at.y < max.y + 2f && at.z > min.z && at.z < max.z)
                    _loose.Add(shot);
            }
            var count = Physics.OverlapBoxNonAlloc((min + max) * 0.5f, (max - min) * 0.5f, _overlaps, Quaternion.identity,
                Physics.AllLayers, QueryTriggerInteraction.Ignore);
            for (var i = 0; i < count; i++)
            {
                var body = _overlaps[i].attachedRigidbody;
                if (body == null || body.isKinematic || body.transform.IsChildOf(transform) || _looseBodies.Contains(body)) continue;
                if (body.GetComponentInParent<DeadSpace.Gameplay.Enemies.NecromorphBody>() != null) continue;
                // A jointed limb's segments are its root body's children: the root carries them all, once.
                while (body.transform.parent != null && body.transform.parent.GetComponentInParent<Rigidbody>() is { } outer)
                    body = outer;
                if (body.isKinematic || _looseBodies.Contains(body)) continue;
                if (body.TryGetComponent<KinesisObject>(out var prop) && prop.IsHeld) continue;
                _looseBodies.Add(body);
            }
        }

        private readonly List<Rigidbody> _segments = new();

        /// <summary>
        /// Moves a loose body and every body jointed under it by <paramref name="delta"/>, each once, body and
        /// transform together (parents first, so a child is never moved twice). A smoothed (interpolated) body, a
        /// severed limb's, is drawn a little behind where it is: it rides unsmoothed, else writing its transform
        /// would pull the body back and tear the limb's joints apart, and it would stutter against the car. Its
        /// smoothing comes back when it leaves the car or the car stops.
        /// </summary>
        private void CarryBody(Rigidbody body, Vector3 delta)
        {
            if (body == null) return;
            body.GetComponentsInChildren(_segments);
            foreach (var segment in _segments)
            {
                if (segment.interpolation != RigidbodyInterpolation.None)
                {
                    _smoothed[segment] = segment.interpolation;
                    segment.interpolation = RigidbodyInterpolation.None;
                    segment.transform.SetPositionAndRotation(segment.position, segment.rotation);
                }
                _riding.Add(segment);
                var to = segment.position + delta;
                segment.position = to;
                segment.transform.position = to;
            }
        }

        private readonly Dictionary<Rigidbody, RigidbodyInterpolation> _smoothed = new();
        private readonly HashSet<Rigidbody> _riding = new();
        private readonly List<Rigidbody> _unsmooth = new();

        /// <summary>Gives smoothing back to bodies no longer riding (all of them when <paramref name="riding"/> is null).</summary>
        private void RestoreSmoothing(HashSet<Rigidbody> riding)
        {
            if (_smoothed.Count == 0) return;
            _unsmooth.Clear();
            foreach (var pair in _smoothed)
                if (riding == null || !riding.Contains(pair.Key)) _unsmooth.Add(pair.Key);
            foreach (var body in _unsmooth)
            {
                if (body != null) body.interpolation = _smoothed[body];
                _smoothed.Remove(body);
            }
        }

        private DeadSpace.Gameplay.Navigation.PathGraph _paths;
        private List<int> _pathNodes;

        /// <summary>
        /// GameObjectLift::initPostLevel files the path nodes inside the car (PathFinder::findNodesInside), and a
        /// gondola moves them with it as it travels (offsetPathNodes): creatures aboard route across the car, not
        /// back to where it set off.
        /// </summary>
        public void CarryPathNodes(DeadSpace.Gameplay.Navigation.PathGraph paths)
        {
            if (!_gondola || paths == null) return;
            var car = CarBounds;
            car.Expand(new Vector3(0f, 2f, 0f));
            _paths = paths;
            _pathNodes = paths.NodesInside(car);
            _pathNodesAt = transform.position;
        }

        private Vector3 _pathNodesAt;

        /// <summary>The car's path nodes follow wherever it now is (a ride, or a checkpoint putting it at a stop).</summary>
        private void SyncPathNodes()
        {
            if (_pathNodes == null || transform.position == _pathNodesAt) return;
            _paths.Offset(_pathNodes, transform.position - _pathNodesAt);
            _pathNodesAt = transform.position;
        }

        private static void Carry(Transform creature, Vector3 delta)
        {
            if (creature == null) return;
            var body = creature.GetComponent<CharacterController>();
            var enabled = body != null && body.enabled;
            if (enabled) body.enabled = false;
            creature.position += delta;
            if (enabled) body.enabled = true;
        }

        /// <summary>After everyone has moved this frame: creatures aboard are back where they stood in the car.</summary>
        private void LateUpdate()
        {
            if (_held.Count == 0) return;
            if (_phase is not (Phase.Closing or Phase.Moving))
            {
                _held.Clear();
                return;
            }
            _stale.Clear();
            foreach (var (body, offset) in _held)
            {
                if (body == null || !body.enabled)
                {
                    _stale.Add(body);
                    continue;
                }
                var at = body.transform.position;
                var keep = transform.position + offset;
                keep.y = at.y;
                if ((keep - at).sqrMagnitude < 1e-6f) continue;
                body.enabled = false;
                body.transform.position = keep;
                body.enabled = true;
            }
            foreach (var body in _stale) _held.Remove(body);
        }

        private readonly List<CharacterController> _stale = new();

        /// <summary>
        /// Whether the player is aboard: any of him over the car's floor (standing on the threshold counts), at its
        /// height.
        /// </summary>
        private bool PlayerInCar()
        {
            if (_player == null || _playerBody == null) return false;
            var car = CarBounds;
            var feet = _player.position;
            var r = _playerBody.radius;
            return feet.x > car.min.x - r && feet.x < car.max.x + r && feet.z > car.min.z - r && feet.z < car.max.z + r
                   && feet.y > car.min.y - 0.5f && feet.y < car.min.y + 1f;
        }

        /// <summary>
        /// The doors have shut with the player aboard but on the threshold: he is set wholly inside the car, so
        /// neither the doors nor the edge of the shaft catch him as it moves.
        /// </summary>
        private void BoardPlayer()
        {
            if (_gondola || !PlayerInCar()) return;
            var car = CarBounds;
            var r = _playerBody.radius + 0.02f;
            var feet = _player.position;
            var inside = new Vector3(
                Mathf.Clamp(feet.x, Mathf.Min(car.min.x + r, car.center.x), Mathf.Max(car.max.x - r, car.center.x)),
                feet.y,
                Mathf.Clamp(feet.z, Mathf.Min(car.min.z + r, car.center.z), Mathf.Max(car.max.z - r, car.center.z)));
            if ((inside - feet).sqrMagnitude < 1e-6f) return;
            var wasEnabled = _playerBody.enabled;
            _playerBody.enabled = false;
            _player.position = inside;
            _playerBody.enabled = wasEnabled;
            Physics.SyncTransforms();
        }

        /// <summary>Moves through a door motion. Returns true when it completes.</summary>
        private bool Advance(float fromMs, float toMs)
        {
            var lengthMs = Mathf.Abs(toMs - fromMs);
            _progress = lengthMs > 0f ? Mathf.Min(1f, _progress + Time.deltaTime * 1000f / lengthMs) : 1f;
            return _progress >= 1f;
        }

        private void Begin(Phase phase)
        {
            _phase = phase;
            _progress = 0f;
        }

        private void Pose()
        {
            var timeMs = _phase switch
            {
                Phase.Idle => _timeline.OpenTo,
                Phase.Closing => Mathf.Lerp(_timeline.CloseFrom, _timeline.CloseTo, _progress),
                Phase.Moving => _timeline.CloseTo,
                _ => Mathf.Lerp(_timeline.OpenFrom, _timeline.OpenTo, _progress),
            };
            foreach (var door in _doors) door.Apply(timeMs);

            var open = _phase switch
            {
                Phase.Idle => true,
                Phase.Closing => _progress < 0.5f,
                Phase.Opening => _progress >= 0.5f,
                _ => false,
            };
            foreach (var c in _doorBlockers)
                if (c != null) c.enabled = !open;
            ShowScreen();
            for (var i = 0; i < _stops.Count; i++)
            {
                var passable = open && i == _stop;
                // Indexed: a foreach over the read-only list would box its enumerator every frame.
                var blockers = _stops[i].Blockers;
                for (var b = 0; b < blockers.Count; b++)
                    if (blockers[b] != null) blockers[b].enabled = !passable;
            }
        }

        private void ShowScreen()
        {
            var moving = IsMoving;
            var heading = moving ? _target : _stop;
            SetVisible(_arrowUp, !IsLocked && (moving ? heading > _stop : _stop < _stops.Count - 1));
            SetVisible(_arrowDown, !IsLocked && (moving ? heading < _stop : _stop > 0));
            SetVisible(_available, !IsLocked && !moving);
            SetVisible(_offline, IsLocked);
            foreach (var stop in _stops)
            {
                SetVisible(stop.Available, !IsLocked);
                SetVisible(stop.Offline, IsLocked);
            }

            // GameObjectLift / GameObjectLiftStop::applyLockedState: orange while it can't be used
            // (offline, locked or on the move), cyan otherwise.
            var color = IsLocked || moving ? HologramTint.Unusable : HologramTint.Usable;
            if (color == _hologramColor) return;
            _hologramColor = color;
            HologramTint.Apply(_hologram, color);
            foreach (var stop in _stops) HologramTint.Apply(stop.Hologram, color);
        }

        private Mesh _ownedMesh;

        /// <summary>A mesh made for this car alone (its closed underside), destroyed with it.</summary>
        internal void OwnMesh(Mesh mesh)
        {
            if (mesh != null) _ownedMesh = mesh;
        }

        private void OnDestroy()
        {
            if (_ownedMesh != null) Destroy(_ownedMesh);
        }

        private static void SetVisible(GameObject node, bool visible)
        {
            if (node != null && node.activeSelf != visible) node.SetActive(visible);
        }

        private static GameObject FindNode(Transform root, string name)
        {
            if (root.name == name) return root.gameObject;
            foreach (Transform child in root)
            {
                var found = FindNode(child, name);
                if (found != null) return found;
            }
            return null;
        }

        private int NearestStop(float at)
        {
            var best = 0;
            for (var i = 1; i < _stops.Count; i++)
                if (Mathf.Abs(_stops[i].At(_axis) - at) < Mathf.Abs(_stops[best].At(_axis) - at)) best = i;
            return best;
        }

        private sealed class Button : IInteractable
        {
            private readonly Func<Vector3> _position;
            private readonly Func<bool> _available;
            private readonly Action _press;
            private readonly Lift _lift;

            public Button(Func<Vector3> position, Func<bool> available, Action press, Lift lift, InteractPrompt prompt)
            {
                _position = position;
                _available = available;
                _press = press;
                _lift = lift;
                Prompt = prompt;
            }

            public Vector3 InteractPosition => _position();
            public Transform Owner => _lift.transform;
            public InteractPrompt Prompt { get; }
            public bool CanInteract => _lift != null && !_lift.IsLocked && !_lift.IsMoving && _available();
            public void Interact() => _press();
        }
    }
}
