using DeadSpace.Input;
using UnityEngine;

namespace DeadSpace.Gameplay.Camera
{
    /// <summary>
    /// Over-the-shoulder orbit camera. Mouse / right stick orbit freely (or, with <see cref="LockedBehind"/>, turn
    /// Isaac with the camera behind him); holding Aim pulls the camera in
    /// closer over the shoulder with a narrower field of view. Pulls in front of walls instead of clipping.
    /// </summary>
    [DefaultExecutionOrder(75)] // follow animated camera locators after they have been posed
    [RequireComponent(typeof(UnityEngine.Camera))]
    public sealed class ThirdPersonCamera : MonoBehaviour
    {
        [System.Serializable]
        public struct Framing
        {
            [Tooltip("Pivot height above the target's feet.")] public float height;
            [Tooltip("Sideways offset; positive = right shoulder.")] public float shoulder;
            public float distance;
            public float fieldOfView;
        }

        [SerializeField] private Framing explore = new() { height = 1.55f, shoulder = 0.67f, distance = 1.49f, fieldOfView = 60f };
        // Aiming keeps the 50 degree view (Weapon::getAimFOV / getAimHoldFOV, Tweaks 0x210-0x22c, all 50); only the
        // framing closes in over the shoulder.
        [SerializeField] private Framing aim = new() { height = 1.5f, shoulder = 0.55f, distance = 0.9f, fieldOfView = 50f };
        [SerializeField] private float mouseSensitivity = 0.12f;
        [SerializeField] private float stickTurnRate = 180f;
        [SerializeField] private float aimSensitivityScale = 0.6f;
        [SerializeField] private float framingSharpness = 12f;
        [SerializeField] private float minPitch = -75f;
        [SerializeField] private float maxPitch = 80f;
        [SerializeField] private float collisionRadius = 0.2f;
        // After being pushed in by a wall the camera eases back out at this speed (m/s) instead of snapping.
        [SerializeField] private float releaseSpeed = 2.5f;

        /// <summary>
        /// The field of view setting against the original's (Options > Graphics): widens or narrows the camera in
        /// play, aiming in step; scripted camera moments keep their own.
        /// </summary>
        public static float FieldOfViewScale = 1f;

        /// <summary>
        /// Accessibility > Camera shoulder: 0 the swap button picks the side (<see cref="SwapShoulder"/>), 1 always the
        /// right shoulder, 2 always the left. Only the camera moves over: Isaac and the controls stay as they are.
        /// </summary>
        public static int ShoulderMode { get; set; }

        private static bool _swappedToLeft;

        /// <summary>The swap button: over to his other shoulder (when the setting leaves it to the button).</summary>
        public static void SwapShoulder()
        {
            if (ShoulderMode == 0) _swappedToLeft = !_swappedToLeft;
        }

        /// <summary>Whether the camera looks over his left shoulder now.</summary>
        public static bool OnLeftShoulder => ShoulderMode == 2 || (ShoulderMode == 0 && _swappedToLeft);

        // -1 the left shoulder .. 1 the right; it slides across over about a third of a second.
        private float _side = 1f;
        private const float ShoulderSwapRate = 6f;

        private GameInput _input;
        private Transform _target;
        private UnityEngine.Camera _camera;
        private int _collisionMask;
        private float _yaw;
        private float _pitch;
        private float _aimBlend;
        private float _boomLength = -1f;
        private readonly RaycastHit[] _hits = new RaycastHit[16];
        // How far the camera keeps from a surface it was pulled in by (more than the near clip plane).
        private const float SurfaceGap = 0.1f;

        /// <summary>Horizontal look direction; the player moves and aims relative to this.</summary>
        public Quaternion YawRotation => _frame * Quaternion.Euler(0, _yaw, 0);

        /// <summary>Full look direction (aim ray direction).</summary>
        public Vector3 Forward => _frame * Quaternion.Euler(_pitch, _yaw, 0) * Vector3.forward;

        // The camera orbits in a frame whose up is the player's: world up normally; in zero gravity, the surface
        // Isaac's boots hold to (walls, ceilings). The frame turns towards a new up by the shortest rotation, so the
        // view swings over with him instead of spinning.
        private Quaternion _frame = Quaternion.identity;
        private Vector3 _frameUp = Vector3.up;
        private const float FrameTurnSpeed = 240f; // degrees a second at most
        // How quickly the frame closes on a new up (a 45 degree ramp turns most of the way in about half a second).
        private const float FrameEaseRate = 5f;

        /// <summary>
        /// The field-of-view hallucination (DementiaFov, GameObjectPlayable::setDementiaFOV / setRunning): while it
        /// lasts, running throws the view wide open, towards 140 degrees (Tweaks 0x244) at 10 degrees a second (0x248),
        /// so the further he runs down 03_water_01's tunnel the further back the world falls away; stopping eases it
        /// back at 40 a second (0x24c).
        /// </summary>
        public bool DementiaFov { get; set; }

        /// <summary>He is running (GameObjectPlayable::setRunning).</summary>
        public bool IsRunning { get; set; }

        /// <summary>
        /// How far the gun has moved from its rest in the held pose (world space), set by the player while aiming:
        /// the original's aim camera rides the gun, so a shot's kick moves the view (see PlayerController).
        /// </summary>
        public Vector3 GunOffset { get; set; }

        /// <summary>
        /// The ripper's or corer's node its close view rides (null with any other weapon, or none in hand). CameraSourceWeapon::update
        /// / Weapon::getCameraVectors: the view is placed from it afresh every frame, unsmoothed, so it moves with the
        /// gun through shots, reloads and flinches.
        /// </summary>
        public Transform GunNode { get; set; }

        /// <summary><see cref="GunNode"/> is the ripper's: aiming rides it all along, not just while it runs.</summary>
        public bool RidesRipper { get; set; }

        /// <summary>
        /// The ripper's blade is out, or the corer's beam (its alt fire) is on: the view closes in beside the ripper, or
        /// right over the corer, first person (GameObjectPlayable state 4 → camera mode 14).
        /// </summary>
        public bool GunHolds { get; set; }

        /// <summary>The ripper's close views, and the corer's, are wanted (Accessibility; on by default, as in the original).</summary>
        public static bool RipperView = true, CorerView = true;

        // WeaponRipper::getCameraOffset (Tweaks 0x288, 0x280, 0x284 aiming; 0x294, 0x28c, 0x290 holding), from the gun and
        // turned with the aim. The original's space is right-handed: its -x is to the right.
        private static readonly Vector3 RipperAimOffset = new(0.25f, 0.3f, -1.4f);
        private static readonly Vector3 RipperHoldOffset = new(0.41f, -0.03f, -0.69f);
        // WeaponCorer::getCameraOffset holding (Tweaks 0x2b0, 0x2a8, 0x2ac).
        private static readonly Vector3 CorerHoldOffset = new(0f, 0.3f, 0.11f);
        // CameraController::setModeInterp's 500 ms, eased at both ends (AnimTimer::getValueSmooth).
        private const float RipperBlendSeconds = 0.5f;
        private float _ripperAimBlend;
        private float _gunHoldBlend;
        // Which gun the hold view was last for, kept for the way back out.
        private bool _heldRipper = true;
        // The boom was at its full length last frame, no wall holding it in.
        private bool _boomFull;
        // The gun's place against the target, kept for the way back out.
        private Vector3 _gunAt;

        /// <summary>
        /// Where the ripper sits against his feet when aimed at a pitch (degrees, down positive), fitted to his aim pose:
        /// stands in for the gun when the player has turned the aim kick off (Accessibility).
        /// </summary>
        private static Vector3 RipperRest(float pitch) => new(0.32f,
            1.2f - 0.0075f * pitch - 0.00002f * pitch * pitch,
            0.44f + 0.0016f * pitch - 0.000064f * pitch * pitch);

        /// <summary>The same for the corer.</summary>
        private static Vector3 CorerRest(float pitch) => new(0.344f,
            1.07f - 0.00197f * pitch + 0.0000127f * pitch * pitch,
            0.094f + 0.00008f * pitch - 0.0000217f * pitch * pitch);

        /// <summary>The aim view kicks with the gun (Accessibility; on by default, as in the original).</summary>
        public static bool GunKick = true;

        private const float DementiaRunFov = 140f;
        private const float DementiaWidenRate = 10f, DementiaNarrowRate = 40f;   // Tweaks 0x248, 0x24c
        // GameObjectPlayable::setRunning: running opens the view to 60 degrees (Tweaks 0x238) at 13.3 a second (0x23c);
        // stopping eases it back to the mode's default at 23.3 a second (0x240).
        private const float RunFov = 60f, RunWidenRate = 13.3f, RunNarrowRate = 23.3f;

        /// <summary>
        /// The view's resting width out of aim (GameMode::getDefaultFOV): 50 degrees on a map or the tram (Tweaks 0x210,
        /// 0x214), 60 in a boss fight (0x218), where running changes nothing.
        /// </summary>
        public float DefaultFieldOfView { get; set; } = 50f;

        /// <summary>Accessibility > Run zoom-out: off, running keeps the resting view (the hallucination still widens it).</summary>
        public static bool RunZoomOut = true;

        // The explore view's width as it eases between the default and running.
        private float _exploreFov = -1f;

        /// <summary>The way up the camera orbits around (the player's up).</summary>
        public Vector3 Up { get; set; } = Vector3.up;

        /// <summary>
        /// A new up (walking onto a ramp in zero gravity) turns the frame round gently, and the look is turned back by
        /// as much (GameObjectPlayable::onUpdate → adjustPitch after snapToFloorOrientation), so the view keeps
        /// looking the same way while it swings over with him.
        /// </summary>
        private void UpdateFrame(float dt)
        {
            var up = Up.sqrMagnitude > 1e-6f ? Up.normalized : Vector3.up;
            if (Vector3.Angle(_frameUp, up) < 0.01f) return;
            var look = Forward;
            var eased = Vector3.Slerp(_frameUp, up, 1f - Mathf.Exp(-FrameEaseRate * dt));
            var next = Vector3.RotateTowards(_frameUp, eased, FrameTurnSpeed * Mathf.Deg2Rad * dt, 0f);
            _frame = Quaternion.FromToRotation(_frameUp, next) * _frame;
            _frameUp = next;
            var local = Quaternion.Inverse(_frame) * look;
            if (local.x * local.x + local.z * local.z > 1e-4f) _yaw = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
            _pitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(-local.y, -1f, 1f)) * Mathf.Rad2Deg, minPitch, maxPitch);
        }

        public bool IsAiming { get; set; }

        /// <summary>
        /// A scripted camera position (an animated camera locator in the character model, e.g. the plasma saw
        /// pickup). While set the camera sits on it, looking along its forward axis; null returns to the player.
        /// </summary>
        public Transform Anchor { get; set; }

        /// <summary>
        /// The anchor is kept clear of anything solid (CameraSourcePlayer's collision, on for the weapon pickup
        /// camera): a 0.05 m sphere is swept from Isaac, at the anchor's height, out to it, and the camera stops where
        /// it first touches, never nearer than a quarter of the way (Tweaks 0x1f0 sweep, 0x1f4 radius, 0x1f8).
        /// </summary>
        public bool AnchorCollides { get; set; }

        /// <summary>
        /// Where the anchor is swept out from instead, straight to it, when set: Isaac's middle during a zero-G jump,
        /// whose flight camera (a point on his model) would otherwise go through a floor he skims past. It holds only
        /// for the frame it is set in, so a jump cut short (by death or a cutscene) leaves nothing behind.
        /// </summary>
        public Vector3? AnchorSweepFrom
        {
            get => _sweepFrame == Time.frameCount ? _sweepFrom : null;
            set
            {
                _sweepFrom = value;
                _sweepFrame = Time.frameCount;
            }
        }

        private Vector3? _sweepFrom;
        private int _sweepFrame = -1;

        /// <summary>
        /// Collision the scripted camera passes through: a cinematic object's own walls (GameObjectCinematic2's
        /// room), whose collision group is outside the camera ray's mask (0x37). The control room scene's warning
        /// shots stand behind the room's wall around the hologram.
        /// </summary>
        public void IgnoreForAnchor(Collider collider)
        {
            if (collider != null) _anchorIgnored.Add(collider);
        }

        private readonly System.Collections.Generic.HashSet<Collider> _anchorIgnored = new();

        private const float AnchorSweepRadius = 0.05f;
        private const float AnchorMinFraction = 0.25f;

        private Vector3 SweptAnchor(Vector3 anchor)
        {
            var player = _target.position;
            var from = AnchorSweepFrom ?? new Vector3(player.x, anchor.y, player.z);
            var offset = anchor - from;
            var length = offset.magnitude;
            if (length < 1e-4f) return anchor;
            var direction = offset / length;
            var count = Physics.SphereCastNonAlloc(from, AnchorSweepRadius, direction, _hits, length, _collisionMask,
                QueryTriggerInteraction.Ignore);
            var clear = length;
            for (var i = 0; i < count; i++)
            {
                var hit = _hits[i];
                if (hit.collider.transform.IsChildOf(_target) || _anchorIgnored.Contains(hit.collider)) continue;
                if (hit.distance <= 0f && hit.point == Vector3.zero) continue; // started inside it
                clear = Mathf.Min(clear, hit.distance);
            }
            if (clear >= length) return anchor;
            // From his middle the camera stays short of the surface, however close (he is never inside it).
            if (AnchorSweepFrom.HasValue) return from + direction * Mathf.Max(0f, clear - AnchorSweepRadius);
            return from + offset * Mathf.Max(clear / length, AnchorMinFraction);
        }

        /// <summary>
        /// A field of view a cutscene sets for a while (a clip's "fov:" window, CameraController::setFOV); null
        /// for the camera's own.
        /// </summary>
        public float? FieldOfViewOverride { get; set; }

        /// <summary>The options' look sensitivity, a multiplier on mouse and stick turning.</summary>
        public float Sensitivity { get; set; } = 1f;

        /// <summary>The options' inverted vertical look.</summary>
        public bool InvertY { get; set; }

        /// <summary>
        /// The original's camera (the options' Camera "Original"): turning turns Isaac himself
        /// (GameObjectPlayable::updateFacing → adjustYaw) and the camera stays straight behind him, as it rode a locator
        /// on his model (CameraSourcePlayer); only looking up and down is the camera's own. The player turns by
        /// <see cref="TurnInput"/>.
        /// </summary>
        public bool LockedBehind { get; set; }

        /// <summary>This frame's turn from the look controls, in degrees (what Isaac turns by when locked behind).</summary>
        public float TurnInput => LookInput().x;

        private Vector2 LookInput()
        {
            var look = (_input.LookDelta * mouseSensitivity + _input.LookRate * (stickTurnRate * Time.deltaTime)
                        + _input.TouchLookDegrees) * Sensitivity;
            if (InvertY) look.y = -look.y;
            // The gyro turns the raised weapon by the device's own angle, whatever the look sensitivity.
            return IsAiming ? look * aimSensitivityScale + _input.GyroLookDegrees : look;
        }

        /// <summary>The target's heading in the camera's frame, in degrees.</summary>
        private float TargetYaw()
        {
            var local = Quaternion.Inverse(_frame) * _target.forward;
            // Pointing straight along the frame's up (diving head first at a ceiling): no heading to follow.
            if (local.x * local.x + local.z * local.z < 0.04f) return _yaw;
            return Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
        }

        public void Initialize(GameInput input, Transform target, int collisionMask)
        {
            _input = input;
            _target = target;
            _collisionMask = collisionMask;
            _camera = GetComponent<UnityEngine.Camera>();
            _camera.nearClipPlane = 0.05f;
            _yaw = target.eulerAngles.y;
            _pitch = 10f;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        /// <summary>Puts the camera straight behind the target, level, e.g. after a scripted scene.</summary>
        public void SnapBehindTarget()
        {
            if (_target == null) return;
            // Behind him in his own frame (on a wall in zero gravity too).
            _frameUp = _target.up;
            Up = _frameUp;
            _frame = Quaternion.FromToRotation(Vector3.up, _frameUp);
            _yaw = TargetYaw();
            _pitch = 10f;
            _boomLength = -1f;
        }

        /// <summary>
        /// CameraController::takeSnapshot + setModeInterp(1, ...): from the view as it is now, eases over
        /// <paramref name="seconds"/> to straight behind the player standing with <paramref name="up"/> as up, facing
        /// <paramref name="forward"/> (a zero-G landing: on a ceiling the whole view turns round).
        /// </summary>
        public void EaseBehind(Vector3 up, Vector3 forward, float seconds)
        {
            up = up.sqrMagnitude > 1e-6f ? up.normalized : Vector3.up;
            var flat = Vector3.ProjectOnPlane(forward, up);
            if (flat.sqrMagnitude < 1e-6f) flat = Vector3.ProjectOnPlane(transform.forward, up);
            if (flat.sqrMagnitude < 1e-6f) return;
            var fromPosition = transform.position;
            var fromRotation = transform.rotation;
            var fromFieldOfView = _camera.fieldOfView;
            _frameUp = up;
            Up = up;
            _frame = Quaternion.LookRotation(flat.normalized, up);
            _yaw = 0f;
            _boomLength = -1f;
            BlendTo(null, seconds);
            // He is still moving as he settles: the view it leaves travels on with him, rather than stopping dead
            // where it was and then hurrying after him.
            // (Against where he was when the view was last placed: he may already have moved on this frame.)
            _blendFromPosition = fromPosition - _placedTargetAt;
            _blendCarried = true;
            _blendFromRotation = fromRotation;
            _blendFromFieldOfView = fromFieldOfView;
        }

        /// <summary>
        /// Moves to <paramref name="anchor"/> (or back to following the player, for null) over
        /// <paramref name="seconds"/> of real time, easing in and out (CameraController::setModeInterp).
        /// </summary>
        public void BlendTo(Transform anchor, float seconds)
        {
            _blendFromPosition = transform.position;
            _blendFromRotation = transform.rotation;
            _blendFromFieldOfView = _camera.fieldOfView;
            _blendTime = Mathf.Max(0.01f, seconds);
            _blend = 0f;
            _blendCarried = false;
            Anchor = anchor;
        }

        /// <summary>
        /// A quick turn began: the camera, free or held behind him, swings round after him as he turns, easing in
        /// and out rather than snapping, until it is behind him again. Looking sideways waits till then.
        /// </summary>
        public void FollowTurn()
        {
            if (_target == null) return;
            _turnHeld = true;
            _turning = true;
            _turnVelocity = 0f;
            _turnElapsed = 0f;
        }

        /// <summary>The turn is over (his facing has flipped): the camera settles behind him and is free again.</summary>
        public void EndTurn() => _turnHeld = false;

        // How long the swing lags the body (SmoothDampAngle's smooth time): it eases in as he starts round and out as
        // he stops, rather than snapping onto him.
        private const float TurnSmoothTime = 0.18f;
        // A turn cut short (something else took over) lets the camera go after this long.
        private const float TurnGiveUpSeconds = 3f;

        private bool _turnHeld, _turning;
        private float _turnVelocity, _turnElapsed;

        /// <summary>The camera is swinging round with a quick turn.</summary>
        public bool IsTurning => _turning;

        private void FollowTurnYaw(float dt)
        {
            _turnElapsed += dt;
            var local = Quaternion.Inverse(_frame) * _target.forward;
            var goal = local.x * local.x + local.z * local.z > 0.04f ? Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg : _yaw;
            _yaw = Mathf.SmoothDampAngle(_yaw, goal, ref _turnVelocity, TurnSmoothTime, Mathf.Infinity, Mathf.Max(dt, 1e-4f));
            var settled = !_turnHeld && Mathf.Abs(Mathf.DeltaAngle(_yaw, goal)) < 0.5f && Mathf.Abs(_turnVelocity) < 5f;
            if (settled || _turnElapsed > TurnGiveUpSeconds)
            {
                _turning = false;
                _turnHeld = false;
            }
        }

        private Vector3 _blendFromPosition;
        private Quaternion _blendFromRotation;
        private float _blendFromFieldOfView;
        private float _blendTime, _blend = 1f;
        // The blend's start rides along with the target (an offset from it) rather than staying put.
        private bool _blendCarried;
        // Where the target stood when the view was last placed.
        private Vector3 _placedTargetAt;

        private void LateUpdate()
        {
            if (_target == null) return;
            _placedTargetAt = _target.position;
            if (Anchor != null)
                transform.SetPositionAndRotation(AnchorCollides || AnchorSweepFrom.HasValue ? SweptAnchor(Anchor.position) : Anchor.position, Anchor.rotation);
            else Follow();
            if (FieldOfViewOverride.HasValue) _camera.fieldOfView = FieldOfViewOverride.Value;
            else if (Anchor != null) _camera.fieldOfView = explore.fieldOfView;
            if (_blend >= 1f) return;
            _blend = Mathf.Min(1f, _blend + Time.unscaledDeltaTime / _blendTime);
            var t = Mathf.SmoothStep(0f, 1f, _blend);
            _camera.fieldOfView = Mathf.Lerp(_blendFromFieldOfView, _camera.fieldOfView, t);
            var from = _blendCarried ? _target.position + _blendFromPosition : _blendFromPosition;
            transform.SetPositionAndRotation(Vector3.Lerp(from, transform.position, t),
                Quaternion.Slerp(_blendFromRotation, transform.rotation, t));
        }

        private void Follow()
        {
            var dt = Time.deltaTime;
            UpdateFrame(dt);

            var look = LookInput();
            if (_turning) FollowTurnYaw(dt);
            else if (LockedBehind) _yaw = TargetYaw();
            else _yaw += look.x;
            _pitch = Mathf.Clamp(_pitch - look.y, minPitch, maxPitch);

            _aimBlend = Mathf.MoveTowards(_aimBlend, IsAiming ? 1f : 0f, framingSharpness * 0.5f * dt);
            var t = Mathf.SmoothStep(0, 1, _aimBlend);
            var height = Mathf.Lerp(explore.height, aim.height, t);
            _side = Mathf.MoveTowards(_side, OnLeftShoulder ? -1f : 1f, ShoulderSwapRate * dt);
            var side = Mathf.SmoothStep(0f, 1f, (_side + 1f) * 0.5f) * 2f - 1f;
            var shoulder = Mathf.Lerp(explore.shoulder, aim.shoulder, t) * side;
            var distance = Mathf.Lerp(explore.distance, aim.distance, t);
            var running = IsRunning && !IsAiming;
            var goal = running ? DementiaFov ? DementiaRunFov : RunZoomOut ? RunFov : DefaultFieldOfView : DefaultFieldOfView;
            var rate = running ? DementiaFov ? DementiaWidenRate : RunWidenRate : DementiaFov ? DementiaNarrowRate : RunNarrowRate;
            if (_exploreFov < 0f) _exploreFov = goal;
            _exploreFov = Mathf.MoveTowards(_exploreFov, goal, rate * dt);
            _camera.fieldOfView = Mathf.Lerp(_exploreFov, aim.fieldOfView, t) * FieldOfViewScale;

            var rotation = _frame * Quaternion.Euler(_pitch, _yaw, 0);
            var pivot = _target.position + _frameUp * height + GunOffset * t;
            var shoulderPoint = pivot + YawRotation * Vector3.right * shoulder;
            var desired = shoulderPoint - rotation * Vector3.forward * distance;
            _ripperAimBlend = Mathf.MoveTowards(_ripperAimBlend, GunNode != null && RidesRipper ? 1f : 0f, dt / RipperBlendSeconds);
            if (GunNode != null && GunNode.gameObject.activeInHierarchy)
            {
                if (GunHolds) _heldRipper = RidesRipper;
                if (GunKick) _gunAt = _target.InverseTransformPoint(GunNode.position);
                else
                {
                    // The gun changes hands with the shoulder, so the view goes to its other side with it.
                    var rest = RidesRipper ? RipperRest(_pitch) : CorerRest(_pitch);
                    rest.x *= side;
                    _gunAt = _target.InverseTransformPoint(_target.position + YawRotation * rest);
                }
            }
            if (_ripperAimBlend > 0f)
            {
                var offset = RipperAimOffset;
                offset.x *= side;
                desired = Vector3.Lerp(desired, _target.TransformPoint(_gunAt) + rotation * offset,
                    t * Mathf.SmoothStep(0f, 1f, _ripperAimBlend));
            }

            var position = LockedBehind ? Swept(pivot, desired) : FreeBoom(pivot, shoulderPoint, desired, rotation, dt);

            _gunHoldBlend = Mathf.MoveTowards(_gunHoldBlend, GunHolds ? 1f : 0f, dt / RipperBlendSeconds);
            if (_gunHoldBlend > 0f)
            {
                var hold = _heldRipper ? RipperHoldOffset : CorerHoldOffset;
                hold.x *= side;
                var beside = _target.TransformPoint(_gunAt) + rotation * hold;
                var reach = beside - pivot;
                var length = reach.magnitude;
                // Only a wall there, or within the gap past it, keeps it from its place.
                if (length > 1e-4f)
                    beside = pivot + reach / length * Mathf.Clamp(
                        ClearDistance(pivot, reach / length, length + SurfaceGap) - SurfaceGap, 0f, length);
                if (Blocked(pivot, beside, out var clear)) beside = clear;
                position = Vector3.Lerp(position, beside, Mathf.SmoothStep(0f, 1f, _gunHoldBlend));
            }

            transform.SetPositionAndRotation(position, rotation);
        }

        /// <summary>
        /// The original camera's collision (CameraSourcePlayer::update): one 0.05 m sphere swept from Isaac, at the
        /// camera's own height, straight to its place. It stops where that first touches, never nearer than a quarter
        /// of the way, and is back the moment the way is clear, so nothing ever stands between it and him.
        /// </summary>
        private Vector3 Swept(Vector3 pivot, Vector3 desired)
        {
            _boomLength = -1f; // the free camera's, should he go back to it
            var reach = desired - pivot;
            var length = reach.magnitude;
            if (length < 1e-4f) return desired;
            var direction = reach / length;
            var clear = ClearDistance(pivot, direction, length, AnchorSweepRadius);
            // The engine's sphere passes through a wall it starts against, or meets from behind; a line doesn't.
            var backfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            clear = Mathf.Min(clear, LineDistance(pivot, direction, length));
            Physics.queriesHitBackfaces = backfaces;
            return pivot + reach * Mathf.Max(clear / length, AnchorMinFraction);
        }

        /// <summary>The free camera's boom, over the shoulder and back: pulled in by walls, let out gently.</summary>
        private Vector3 FreeBoom(Vector3 pivot, Vector3 shoulderPoint, Vector3 desired, Quaternion rotation, float dt)
        {
            // Keep the camera on the near side of walls, checking pivot → shoulder → camera.
            shoulderPoint = Unblocked(pivot, shoulderPoint);
            var boom = desired - shoulderPoint;
            var full = boom.magnitude;
            var allowed = full > 1e-4f ? ClearDistance(shoulderPoint, boom / full, full) : 0f;
            // Pull in at once so walls never come between, but let go gently so it doesn't jump back and forth.
            // With the ripper the boom also changes length as the gun moves: with no wall in the way, now or just before,
            // the view keeps up with it.
            var clearOfWalls = allowed >= full - 1e-4f;
            var followsGun = _ripperAimBlend > 0f && clearOfWalls && _boomFull;
            _boomLength = _boomLength < 0f || allowed < _boomLength || followsGun ? allowed : Mathf.MoveTowards(_boomLength, allowed, releaseSpeed * dt);
            _boomFull = clearOfWalls && _boomLength >= full - 1e-4f;
            var position = full > 1e-4f ? shoulderPoint + boom / full * _boomLength : desired;
            // Nor inside a doorway's wall thickness while the player is outside it (see CameraVolumes).
            position = CameraVolumes.KeepOut(pivot, shoulderPoint, position, rotation * Vector3.forward, SurfaceGap);
            return InFrontOfSurfaces(pivot, shoulderPoint, position);
        }

        private Vector3 Unblocked(Vector3 from, Vector3 to)
        {
            var delta = to - from;
            var length = delta.magnitude;
            if (length < 1e-4f) return to;
            // Stop short of the wall: a cast that starts touching it would pass straight through.
            return from + delta / length * Mathf.Max(0f, ClearDistance(from, delta / length, length) - SurfaceGap);
        }

        /// <summary>
        /// The sphere casts miss walls they start against and one-sided level geometry seen from behind, which
        /// put the camera inside walls next to doors (the frame's pillars and the walls beside them vanished).
        /// A line from the pivot through the shoulder to the camera that crosses any face, front or back, pulls
        /// the camera in to just before it.
        /// </summary>
        private Vector3 InFrontOfSurfaces(Vector3 pivot, Vector3 shoulder, Vector3 camera)
        {
            var backfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            if (Blocked(pivot, shoulder, out var stop)) camera = stop;
            else if (Blocked(shoulder, camera, out stop)) camera = stop;
            Physics.queriesHitBackfaces = backfaces;
            return camera;
        }

        private bool Blocked(Vector3 from, Vector3 to, out Vector3 stop)
        {
            stop = to;
            var delta = to - from;
            var length = delta.magnitude;
            if (length < 1e-4f) return false;
            var direction = delta / length;
            var nearest = LineDistance(from, direction, length);
            if (nearest >= length) return false;
            stop = from + direction * Mathf.Max(0f, nearest - SurfaceGap);
            return true;
        }

        private float LineDistance(Vector3 from, Vector3 direction, float length)
        {
            var count = Physics.RaycastNonAlloc(from, direction, _hits, length, _collisionMask, QueryTriggerInteraction.Ignore);
            var nearest = length;
            for (var i = 0; i < count; i++)
            {
                var hit = _hits[i];
                if ((hit.rigidbody != null && !hit.rigidbody.isKinematic) || IsMovingDoor(hit.collider)) continue;
                nearest = Mathf.Min(nearest, hit.distance);
            }
            return nearest;
        }

        /// <summary>
        /// A door on the move (one opening as Isaac comes up) or a malfunctioning one: its panels would pull the camera
        /// in and push it back out. A slamming door is shut for a moment every slam, so it never counts.
        /// </summary>
        private static bool IsMovingDoor(Collider collider)
        {
            var door = collider != null ? collider.GetComponentInParent<Level.Door>() : null;
            return door != null && (!door.IsShut || door.IsHazard);
        }

        /// <summary>
        /// How far the camera can go along a ray before touching the level. Loose physics props (crates, one
        /// held by kinesis) don't count: the camera passing near them shouldn't make it jump.
        /// </summary>
        private float ClearDistance(Vector3 from, Vector3 direction, float length) =>
            ClearDistance(from, direction, length, collisionRadius);

        private float ClearDistance(Vector3 from, Vector3 direction, float length, float radius)
        {
            var count = Physics.SphereCastNonAlloc(from, radius, direction, _hits, length, _collisionMask,
                QueryTriggerInteraction.Ignore);
            var clear = length;
            for (var i = 0; i < count; i++)
            {
                var hit = _hits[i];
                if ((hit.rigidbody != null && !hit.rigidbody.isKinematic) || IsMovingDoor(hit.collider)) continue;
                if (hit.distance <= 0f && hit.point == Vector3.zero) continue; // started inside it
                clear = Mathf.Min(clear, hit.distance);
            }
            return Mathf.Max(0f, clear);
        }

        private void OnDisable()
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }
}
