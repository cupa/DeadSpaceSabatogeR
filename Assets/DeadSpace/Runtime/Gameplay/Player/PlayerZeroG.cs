using System;
using DeadSpace.Animation;
using DeadSpace.Audio;
using DeadSpace.Gameplay.Camera;
using DeadSpace.Gameplay.Level;
using UnityEngine;

namespace DeadSpace.Gameplay.Player
{
    /// <summary>
    /// Isaac in zero gravity (GameObject::isInZeroGEnvironment): his magnetic boots hold him to whatever surface he
    /// stands on, floor, wall or ceiling, and he walks on it with that surface as "up" (GameObject flag 0x40000,
    /// movement in the plane of the up at +0xf0). Aiming at a surface and pressing Jump launches him across to it
    /// (GameObjectPlayable::tryJump2 / updateJumping / stateTransitionJumping):
    /// <list type="bullet">
    /// <item>The first thing along the crosshair must be floor (the player's collision mask 0x120 is 1, the group of
    /// the level's "mat_col_floor_*" collision; walls, ceilings and props don't count), 4 to 1000 m away (Tweaks
    /// 0x320 / 0x324), and flat where he would land: eight probes on a 0.45 m circle (0x1c) must find the same plane
    /// (normals within 0.95, within 0.5 m). A surface facing the same way as the one he stands on and nearly
    /// straight ahead of him (both within 0.95) is refused too. Otherwise the jump fails with a warning
    /// (onJumpFailure).</item>
    /// <item>The same test runs every frame while he stands (tryJump2(0)): the crosshair shows, green (Tweaks
    /// 0x400/0x404), whenever there is somewhere to jump to (Hud 0x1f0).</item>
    /// <item>He tips over until his head points at the target (stateTransitionJumping(1): aiOrientTo the jump
    /// direction, the shortest way, at Tweaks 0x3c; AC_ZEROGRAV_PREJUMP, TAKEOFF) and dives across head first at
    /// 4 m/s (0x38; DRIFTLOOP), rolling about his body to face the surface ahead (aiFaceTowards). A metre out he
    /// swings round the shortest way to stand on it (state 3: aiOrientTo its normal; AC_ZEROGRAV_LAND). Touching another
    /// surface on the way lands him there instead (contactAdded, normal against his up below -0.8).</item>
    /// <item>The camera keeps the frame he left while he flies; as he lands it takes a snapshot of the view and
    /// eases from it to behind him on the new surface over a second (takeSnapshot, setModeInterp(1, 1000)), so
    /// landing on a ceiling turns the whole view round.</item>
    /// </list>
    /// He leaves zero gravity by walking out of it with his feet on a floor.
    /// While active the CharacterController (always upright) is off and a capsule turned with him stands in for it.
    /// </summary>
    public sealed class PlayerZeroG : MonoBehaviour
    {
        private enum State { Off, Standing, Turning, Flying, Landing }

        public const string PrejumpClip = "AC_ZEROGRAV_PREJUMP";
        public const string TakeoffClip = "AC_ZEROGRAV_TAKEOFF";
        public const string DriftClip = "AC_ZEROGRAV_DRIFTLOOP";
        public const string LandClip = "AC_ZEROGRAV_LAND";
        private const string JumpSound = "deadspace/player/movement/zero_g_jump";
        private const string LandSound = "deadspace/player/movement/zero_g_land";
        private const string FailSound = "deadspace/ui/fail";

        private const float MinJumpDistance = 4f;     // Tweaks 0x320
        private const float MaxJumpDistance = 1000f;  // Tweaks 0x324
        private const string FloorSurface = "mat_col_floor";
        private const string WallSurface = "mat_col_wall";
        private const float FlightSpeed = 4f;          // 0x38
        private const float FootprintRadius = 0.45f;   // 0x1c
        private const float FlatEnough = 0.95f;
        private const float BodyRadius = 0.35f, BodyHeight = 1.6f;
        // How far a surface may fall away under him as he walks (over a seam or a small step) and still hold him.
        private const float SurfaceProbe = 0.6f;
        // Floor rising ahead by up to this much is walked up onto rather than run into (a corner sharper than that is
        // a wall to him).
        private const float MaxClimb = 60f;
        private const float TurnSeconds = 0.25f;
        // GameObject::aiOrientTo's rate for the jump (Tweaks 0x3c, 3.14 radians a second): tipping over at take-off
        // and swinging round to the surface on landing.
        private const float TurnRate = 180f;
        // His middle flies to this far off the surface (the original's centre stops at Tweaks 0x18 x 0.5 = 1 m; a
        // little more here so his head stays clear), then he swings round about it and settles onto the surface
        // (stateTransitionJumping(3)).
        private const float SettleHeight = 1.1f;
        private bool _settling;
        private Quaternion _landRotation;
        private float _settleAngle;
        // The view's ease from the flight to behind him on the new surface (setModeInterp(1, 1000)).
        private const float LandingCameraSeconds = 1f;

        private CharacterController _body;
        private CapsuleCollider _capsule;
        private CharacterAnimator _animator;
        private ThirdPersonCamera _camera;
        private SoundPlayer _sounds;
        private int _worldMask;
        private State _state;
        private Vector3 _up = Vector3.up;
        private Vector3 _target, _targetUp, _fromUp;
        private Quaternion _startRotation, _diveRotation;
        private bool _reframed, _bumped;
        // How far below him (along the aimed-at surface's normal) a bumped flight looks for somewhere to settle.
        private const float BumpSettle = 2f;
        // CameraController mode 6: locator_camera_position_zerogravjump, a fixed point on Isaac's model behind his
        // feet looking along his body, which the view rides while he flies (blended in over 1 s).
        private const string FlightCameraLocator = "locator_camera_position_zerogravjump";
        private const float FlightCameraSeconds = 1f;
        private Transform _flightCamera;
        // Where the view stood when he began the jump (mode 0, held still while he tips over).
        private Transform _heldView;
        private float _flightDistance, _timer;
        private readonly RaycastHit[] _hits = new RaycastHit[16];

        /// <summary>In zero gravity (standing on a surface or in a jump).</summary>
        public bool Active => _state != State.Off;

        /// <summary>Jumping: no walking, aiming or other actions meanwhile.</summary>
        public bool InFlight => _state is State.Turning or State.Flying or State.Landing;

        /// <summary>The jump's stage, for diagnostics.</summary>
        public string StateName => _state.ToString();

        /// <summary>Isaac's up: the surface he stands on (world up out of zero gravity).</summary>
        public Vector3 Up => _state == State.Off ? Vector3.up : _up;

        /// <summary>Standing, with somewhere to jump to under the crosshair (it shows green).</summary>
        public bool CanJump => _canJump && _previewFrame >= Time.frameCount - 1;

        private bool _canJump;
        private int _previewFrame = -1;

        /// <summary>
        /// tryJump2(0), every frame he stands in zero gravity: whether the surface along the view could be jumped to.
        /// </summary>
        public void PreviewJump(Vector3 viewOrigin, Vector3 viewDirection)
        {
            _previewFrame = Time.frameCount;
            _canJump = _state == State.Standing && FindLanding(viewOrigin, viewDirection, out _, out _);
        }

        /// <summary>A jump couldn't be made (the crosshair flashes).</summary>
        public event Action JumpFailed;

        /// <summary>A jump began (the zero-G tutorial's flag 8, tryJump2).</summary>
        public event Action Jumped;

        /// <summary>He came into zero gravity, or left it.</summary>
        public event Action<bool> ActiveChanged;

        public void Initialize(CharacterAnimator animator, ThirdPersonCamera camera, SoundPlayer sounds, int worldMask)
        {
            _body = GetComponent<CharacterController>();
            _animator = animator;
            _camera = camera;
            _sounds = sounds;
            _worldMask = worldMask & GameLayers.PlayerFloorMask;
            var holder = new GameObject("ZeroGBody");
            holder.layer = gameObject.layer;
            holder.transform.SetParent(transform, worldPositionStays: false);
            _capsule = holder.AddComponent<CapsuleCollider>();
            _capsule.radius = BodyRadius;
            _capsule.height = BodyHeight;
            _capsule.center = new Vector3(0f, BodyHeight * 0.5f, 0f);
            _capsule.enabled = false;
        }

        /// <summary>Switches in or out of zero gravity as he crosses into or out of it. Called each frame by the controller.</summary>
        /// <param name="supported">The walking controller has floor under him even if its body reports no ground
        /// contact (standing over a gap in the floor's collision, where it holds him up without touching).</param>
        public void UpdateEnvironment(bool supported = false)
        {
            var environment = LevelEnvironment.Current;
            if (environment == null) return;
            var chest = transform.position + Up;
            if (_state == State.Off)
            {
                if (environment.IsZeroG(chest) && (_body == null || _body.isGrounded || supported || !_body.enabled)) Enter();
            }
            else if (_state == State.Standing && !environment.IsZeroG(chest) && Vector3.Angle(_up, Vector3.up) < 5f)
            {
                Exit();
            }
        }

        private void Enter()
        {
            _state = State.Standing;
            _up = Vector3.up;
            if (_body != null) _body.enabled = false;
            _capsule.enabled = true;
            if (Ray(transform.position + Vector3.up * 0.5f, Vector3.down, 1.5f, out var floor))
                transform.position = floor.point;
            ActiveChanged?.Invoke(true);
        }

        /// <summary>Back to gravity (walked out, or the level is going).</summary>
        public void Exit()
        {
            if (_state == State.Off) return;
            ReleaseView();
            _state = State.Off;
            _canJump = false;
            _up = Vector3.up;
            _capsule.enabled = false;
            transform.rotation = Quaternion.LookRotation(Flat(transform.forward, Vector3.up), Vector3.up);
            if (_body != null) _body.enabled = true;
            if (_camera != null) _camera.Up = Vector3.up;
            ActiveChanged?.Invoke(false);
        }

        /// <summary>Walks him over the surface he stands on by <paramref name="velocity"/> (in that surface's plane).</summary>
        public void Walk(Vector3 velocity, float dt)
        {
            if (_state != State.Standing) return;
            _camera.Up = _up;
            var step = Vector3.ProjectOnPlane(velocity, _up) * dt;
            if (step.sqrMagnitude < 1e-8f) return;
            var position = transform.position;
            var distance = step.magnitude;
            var direction = step / distance;
            if (CastBody(position, direction, distance + 0.02f, out var block))
            {
                if (Climbable(block))
                {
                    // A surface rising ahead that he can walk up (a ramp, the curve of the walkway round the room, or the
                    // lip of the hull at an airlock's outer door, which is wall collision lying nearly flat): he walks on
                    // up it. Only floor collision becomes his footing (below); anything else is crossed like a gap.
                    step = Vector3.ProjectOnPlane(step, block.normal).normalized * distance;
                }
                else
                {
                    // Slide along whatever else is in the way.
                    var allowed = Mathf.Max(0f, block.distance - 0.02f);
                    var rest = Vector3.ProjectOnPlane(step - direction * allowed, block.normal);
                    step = direction * allowed + Vector3.ProjectOnPlane(rest, _up);
                    if (step.sqrMagnitude > 1e-8f && CastBody(position, step.normalized, step.magnitude + 0.02f, out _)) step = direction * allowed;
                }
            }
            step = Unobstructed(position, step);
            var next = position + step;
            // GameObject::snapToFloor: the boots keep to the floor under the new spot, whatever way it faces, and
            // its normal becomes his up.
            if (!FloorAt(next, out var ground))
            {
                // No floor right under the new spot. The original's ray just misses there and he loses his footing for
                // that moment (flag 0x40000 off) while he keeps going, so a seam in the floor collision is crossed: the
                // airlock door's floor stops a metre short of the hull's (06_titan_01). He carries on over a gap with
                // floor beyond it within a stride, heading straight for that floor so he meets it at its own height
                // (the hull outside 06_titan_01's airlock slopes at 30 degrees; carrying on along it took him under
                // the door's floor and popped him up onto it); at a real edge he stays put.
                if (FloorAhead(position, direction, out var ahead))
                {
                    var toward = ahead.point - position;
                    transform.position = position + Unobstructed(position, toward.normalized * Mathf.Min(step.magnitude, toward.magnitude));
                }
                return;
            }
            transform.position = ground.point;
            _up = Vector3.Slerp(_up, ground.normal, 0.5f).normalized;
        }

        /// <summary>
        /// Something he can walk up rather than be stopped by: not a loose prop, not a shut door (however it leans:
        /// the outer airlock door tilts with the hull), and facing within <see cref="MaxClimb"/> of his up.
        /// </summary>
        private bool Climbable(RaycastHit hit) =>
            !IsLoose(hit) && !IsDoorBlocker(hit.collider) && Vector3.Angle(hit.normal, _up) < MaxClimb;

        /// <summary><paramref name="move"/> from <paramref name="feet"/>, cut short at the first thing in the way he can't walk up.</summary>
        private Vector3 Unobstructed(Vector3 feet, Vector3 move)
        {
            var length = move.magnitude;
            if (length < 1e-4f) return move;
            var direction = move / length;
            var bottom = feet + _up * (BodyRadius + 0.05f);
            var top = feet + _up * (BodyHeight - BodyRadius);
            var count = Physics.CapsuleCastNonAlloc(bottom, top, BodyRadius * 0.95f, direction, _hits, length + 0.02f, _worldMask, QueryTriggerInteraction.Ignore);
            var allowed = length;
            for (var i = 0; i < count; i++)
            {
                var hit = _hits[i];
                if (hit.collider == _capsule || IsGravityOnly(hit.collider)) continue;
                if (hit.distance <= 0f)
                {
                    // Already touching it (his body leans with the slope he stands on, so it can meet a shut door
                    // that leans the other way before his feet do): he may move away from it but not further in.
                    if (IsLoose(hit) || !IsDoorBlocker(hit.collider)) continue;
                    if (Physics.ComputePenetration(_capsule, _capsule.transform.position, _capsule.transform.rotation,
                            hit.collider, hit.collider.transform.position, hit.collider.transform.rotation, out var apart, out _)
                        && Vector3.Dot(direction, apart) < 0f)
                        allowed = 0f;
                    continue;
                }
                if (Climbable(hit)) continue;
                allowed = Mathf.Min(allowed, Mathf.Max(0f, hit.distance - 0.02f));
            }
            return direction * allowed;
        }

        // The widest gap in the floor he walks over.
        private const float GapStride = 1.2f;

        private bool FloorAt(Vector3 feet, out RaycastHit ground) =>
            Ray(feet + _up * 0.5f, -_up, 0.5f + SurfaceProbe, out ground) && IsFloor(ground) && !IsLoose(ground);

        /// <summary>The nearest floor along <paramref name="direction"/> from his feet, within a stride past the gap.</summary>
        private bool FloorAhead(Vector3 feet, Vector3 direction, out RaycastHit ground)
        {
            for (var d = 0.2f; d <= GapStride + 0.2f; d += 0.2f)
                if (FloorAt(feet + direction * d, out ground)) return true;
            ground = default;
            return false;
        }

        /// <summary>Turns him (about his up) to face <paramref name="direction"/>.</summary>
        public Quaternion Facing(Vector3 direction) => Quaternion.LookRotation(Flat(direction, Up), Up);

        /// <summary>
        /// Jumps at the surface under the crosshair (<paramref name="viewOrigin"/> along <paramref name="viewDirection"/>).
        /// Returns false (and warns) when there is no surface he can land on there.
        /// </summary>
        public bool TryJump(Vector3 viewOrigin, Vector3 viewDirection)
        {
            if (_state != State.Standing) return false;
            if (!FindLanding(viewOrigin, viewDirection, out var point, out var normal))
            {
                _sounds?.PlayUI(FailSound);
                JumpFailed?.Invoke();
                return false;
            }
            _target = point;
            _targetUp = normal;
            _fromUp = _up;
            _flightDistance = Vector3.Distance(transform.position, point);
            _timer = 0f;
            _reframed = false;
            _canJump = false;
            // stateTransitionJumping(1) → aiOrientTo: his up tipped the shortest way until it points at the target.
            // The original's Isaac always faces where its camera looks (turning turns him), so he starts that tip
            // facing the way the view does: with the free camera he is turned to it first. How he lands follows.
            _startRotation = transform.rotation;
            var along = (point - transform.position).normalized;
            var heading = Vector3.ProjectOnPlane(viewDirection, _up);
            var faced = heading.sqrMagnitude > 0.01f ? Quaternion.LookRotation(heading.normalized, _up) : transform.rotation;
            _diveRotation = Swing(faced, along);
            _settling = false;
            _bumped = false;
            HoldView();
            _state = State.Turning;
            _animator.Play(PrejumpClip, 0.1f, restart: true);
            Jumped?.Invoke();
            return true;
        }

        private bool FindLanding(Vector3 origin, Vector3 direction, out Vector3 point, out Vector3 normal)
        {
            point = normal = default;
            // tryJump2 tests only the player's mask (1, floor collision): props, even one hanging right in front of
            // him where he let it go, are looked straight past.
            if (!Ray(origin, direction, MaxJumpDistance, out var hit, skipProps: true) || IsLoose(hit) || !IsFloor(hit))
                return false;
            var toHit = hit.point - transform.position;
            if (toHit.magnitude < MinJumpDistance || toHit.magnitude > MaxJumpDistance) return false;
            // The same way up as where he stands, and dead ahead: not a jump (tryJump2).
            if (Vector3.Dot(hit.normal, _up) > FlatEnough && Vector3.Dot(toHit.normalized, transform.forward) > FlatEnough) return false;
            // A flat patch big enough to stand on (the eight probes of tryJump2).
            var side = Vector3.Cross(hit.normal, Mathf.Abs(hit.normal.y) < 0.9f ? Vector3.up : Vector3.forward).normalized;
            for (var i = 0; i < 8; i++)
            {
                var around = Quaternion.AngleAxis(i * 45f, hit.normal) * side * FootprintRadius;
                if (!Ray(hit.point + around + hit.normal * 0.5f, -hit.normal, 1f, out var probe, skipProps: true)
                    || Vector3.Dot(probe.normal, hit.normal) < FlatEnough
                    || Mathf.Abs(Vector3.Dot(probe.point - hit.point, hit.normal)) > 0.5f) return false;
            }
            // Room for him to stand there. Whatever is in the way across is what he lands on (contactAdded).
            var stand = hit.point + hit.normal * 0.05f;
            var blocking = Physics.OverlapCapsuleNonAlloc(stand + hit.normal * (BodyRadius + 0.05f), stand + hit.normal * (BodyHeight - BodyRadius),
                BodyRadius * 0.9f, _overlaps, _worldMask, QueryTriggerInteraction.Ignore);
            for (var i = 0; i < blocking; i++)
                if (_overlaps[i] != _capsule && !IsGravityOnly(_overlaps[i]) && !IsProp(_overlaps[i])) return false;
            point = hit.point;
            normal = hit.normal;
            return true;
        }

        /// <summary>Drives a jump; true while one is in progress. Called each frame by the controller.</summary>
        public bool UpdateFlight(float dt)
        {
            // While the view rides a point on him, it is kept on his side of whatever he passes.
            if (_camera != null) _camera.AnchorSweepFrom = InFlight ? transform.position + transform.up * (BodyHeight * 0.5f) : null;
            if (!InFlight) return false;
            _timer += dt;
            switch (_state)
            {
                case State.Turning:
                    // Tip over towards where he is going (at Tweaks 0x3c, pi a second), then push off.
                    // He turns about his middle (the original turns its body about the centre), not his feet: tipped
                    // over on his feet, a jump aimed along the floor laid him half into it and he flew on through it.
                    TurnAboutMiddle(Quaternion.RotateTowards(transform.rotation, _diveRotation, TurnRate * dt));
                    if (_timer < TurnSeconds || Quaternion.Angle(transform.rotation, _diveRotation) > 0.5f) break;
                    TurnAboutMiddle(_diveRotation);
                    _state = State.Flying;
                    _timer = 0f;
                    RideFlightCamera();
                    _sounds?.PlayAttached(JumpSound, transform);
                    _animator.Play(TakeoffClip, 0.05f, restart: true);
                    break;
                case State.Flying:
                    if (_animator.CurrentClip == TakeoffClip && _animator.IsFinished) _animator.Play(DriftClip, 0.15f);
                    Fly(dt);
                    break;
                case State.Landing:
                    if (_animator.CurrentClip != LandClip || _animator.IsFinished) _state = State.Standing;
                    break;
            }
            // The view stays in the frame he left until he comes in to land (then it eases round, see Reframe).
            if (!_reframed) _camera.Up = _fromUp;
            return true;
        }

        private void TurnAboutMiddle(Quaternion rotation)
        {
            var middle = transform.position + transform.up * (BodyHeight * 0.5f);
            transform.rotation = rotation;
            transform.position = middle - transform.up * (BodyHeight * 0.5f);
        }

        private void Fly(float dt)
        {
            // The flight is worked out at his middle (the original moves its body's centre): head first, his head
            // is half his height ahead of it, so stopping the centre short of the surface keeps him clear of it, and
            // swinging round about the centre never puts any of him through it.
            var half = BodyHeight * 0.5f;
            var center = transform.position + transform.up * half;
            // Flying: to a point off the surface (Tweaks 0x18 x 0.5 for the original's centre); settling: to where
            // his middle is once he stands on it.
            // Settling, he only comes down as far as the swing round has got, so his head never sweeps the surface.
            var turnLeft = _settling && _settleAngle > 0.5f ? Mathf.Clamp01(Quaternion.Angle(transform.rotation, _landRotation) / _settleAngle) : 0f;
            var goal = _target + _targetUp * (_settling ? Mathf.Lerp(half, SettleHeight, turnLeft) : SettleHeight);
            var toGoal = goal - center;
            var remaining = toGoal.magnitude;
            var step = Mathf.Min(remaining, FlightSpeed * dt);
            var direction = remaining > 1e-4f ? toGoal / remaining : Vector3.zero;
            // Something else in the way, facing him (contactAdded): the flight ends there. He still turns to stand
            // the way the surface he aimed at faces, and settles onto whatever lies that way below him
            // (stateTransitionJumping(3)), or stays where he is. The surface he pushed off from doesn't count.
            if (!_settling && !_bumped && step > 0f && _timer > 0.2f && SphereHit(center, direction, step + FlightProbe + half, out var bump) && !IsLoose(bump)
                && IsWall(bump) && Vector3.Dot(bump.normal, _up) < -0.8f && Vector3.Distance(bump.point, _target) > 0.5f)
            {
                _bumped = true;                _target = Ray(center, -_targetUp, half + BumpSettle, out var below) ? below.point : center - _targetUp * half;
                BeginSettling();
                goal = _target + _targetUp * half;
                toGoal = goal - center;
                remaining = toGoal.magnitude;
                step = Mathf.Min(remaining, FlightSpeed * dt);
                direction = remaining > 1e-4f ? toGoal / remaining : Vector3.zero;
            }
            if (_settling) center += direction * step;
            else if (!Glide(ref center, direction, step, out var blocker))
            {
                // Met head on by something that isn't a wall (a floor bending up across his path): he settles onto
                // it if he can stand there, as on a bump otherwise.
                _bumped = true;                if (IsFloor(blocker))
                {
                    _target = blocker.point;
                    _targetUp = blocker.normal;
                }
                else _target = Ray(center, -_targetUp, half + BumpSettle, out var under) ? under.point : center - _targetUp * half;
                BeginSettling();
                transform.position = center - transform.up * half;
                _up = transform.up;
                return;
            }
            remaining = (goal - center).magnitude;
            if (_settling) transform.rotation = Quaternion.RotateTowards(transform.rotation, _landRotation, TurnRate * dt);
            else
            {
                // updateJumping(2) → aiFaceTowards(position - landing normal): in flight he rolls about his body until
                // his front faces the surface he is heading for, so the swing round lands him facing on across it
                // (onto a door's landing, facing the door).
                var up = transform.up;
                var face = Vector3.ProjectOnPlane(-_targetUp, up);
                if (face.sqrMagnitude > 0.01f)
                    transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(face.normalized, up), TurnRate * dt);
            }
            transform.position = center - transform.up * half;
            _up = transform.up;
            // Head first across, holding the dive; once his middle is off the surface he swings round to stand on it.
            if (!_settling)
            {
                if (remaining <= 0.01f) BeginSettling();
                return;
            }
            if (remaining > 0.01f || Quaternion.Angle(transform.rotation, _landRotation) > 0.5f) return;
            Land();
        }

        // His body in flight, a little fuller than the walking capsule so his arms and legs stay out of what he
        // passes, and the gap kept from it.
        private const float FlightRadius = 0.5f, FlightSkin = 0.05f;
        // Under this much of the move left after sliding along a surface, he has met it head on.
        private const float HeadOn = 0.3f;

        /// <summary>
        /// Moves his middle <paramref name="step"/> along <paramref name="direction"/> as a solid body (the original's
        /// physics body in flight): sliding along a surface he grazes, as he
        /// skims a floor that bends up into a straight line to where he aimed. False, with what stopped him, when he
        /// meets one head on.
        /// </summary>
        private bool Glide(ref Vector3 center, Vector3 direction, float step, out RaycastHit blocker)
        {
            blocker = default;
            var axis = transform.up * (BodyHeight * 0.5f - FlightRadius);
            for (var pass = 0; pass < 3 && step > 1e-4f; pass++)
            {
                if (!FlightHit(center, axis, direction, step + FlightSkin, out var hit))
                {
                    center += direction * step;
                    return true;
                }
                var free = Mathf.Max(0f, hit.distance - FlightSkin);
                center += direction * free;
                step -= free;
                var along = Vector3.ProjectOnPlane(direction, hit.normal);
                if (along.magnitude < HeadOn)
                {
                    blocker = hit;
                    return false;
                }
                step *= along.magnitude;
                direction = along.normalized;
            }
            return true;
        }

        private bool FlightHit(Vector3 center, Vector3 axis, Vector3 direction, float distance, out RaycastHit nearest)
        {
            nearest = default;
            var count = Physics.CapsuleCastNonAlloc(center - axis, center + axis, FlightRadius, direction, _hits, distance, _worldMask,
                QueryTriggerInteraction.Ignore);
            var found = false;
            for (var i = 0; i < count; i++)
            {
                var hit = _hits[i];
                if (hit.collider == _capsule || hit.distance <= 0f || IsGravityOnly(hit.collider) || IsLoose(hit) || IsProp(hit.collider)) continue;
                if (found && hit.distance >= nearest.distance) continue;
                nearest = hit;
                found = true;
            }
            return found;
        }

        /// <summary>
        /// GameObject::aiOrientTo:<paramref name=rotation/> turned the shortest way until its up is
        /// <paramref name=up/>; turned head over heels (about its own right) when that is straight behind it.
        /// </summary>
        private static Quaternion Swing(Quaternion rotation, Vector3 up)
        {
            var from = rotation * Vector3.up;
            if (Vector3.Dot(from, up) < -0.999f) return Quaternion.AngleAxis(180f, rotation * Vector3.right) * rotation;
            return Quaternion.FromToRotation(from, up) * rotation;
        }

        /// <summary>
        /// stateTransitionJumping(3): he starts swinging round to the surface (the shortest way from the dive) and
        /// the landing plays; the view eases to where it will sit behind him once he stands there.
        /// </summary>
        private void BeginSettling()
        {
            _settling = true;
            _landRotation = Swing(transform.rotation, _targetUp);
            _settleAngle = Quaternion.Angle(transform.rotation, _landRotation);
            Reframe(_landRotation);
            _sounds?.PlayAttached(LandSound, transform);
            _animator.Play(LandClip, 0.1f, restart: true);
        }

        /// <summary>The view eases from where it is to behind him as he will stand on the surface.</summary>
        private void Reframe(Quaternion landing)
        {
            _reframed = true;
            _camera.EaseBehind(landing * Vector3.up, landing * Vector3.forward, LandingCameraSeconds);
        }

        /// <summary>stateTransitionJumping(1), CameraController mode 0: the view holds where it is while he tips over.</summary>
        private void HoldView()
        {
            if (_camera == null) return;
            if (_heldView == null) _heldView = new GameObject("ZeroGHeldView").transform;
            var view = _camera.transform;
            _heldView.SetPositionAndRotation(view.position, view.rotation);
            _camera.BlendTo(_heldView, 0.01f);
        }

        /// <summary>stateTransitionJumping(2), setModeInterp(6, 1000): the view eases onto the flight locator.</summary>
        private void RideFlightCamera()
        {
            if (_camera == null) return;
            if (_flightCamera == null) _flightCamera = FindPart(transform, FlightCameraLocator);
            if (_flightCamera != null) _camera.BlendTo(_flightCamera, FlightCameraSeconds);
        }

        /// <summary>A jump cut short: the view goes back to following him if it was still held or riding the flight.</summary>
        private void ReleaseView()
        {
            if (_camera == null || _camera.Anchor == null) return;
            if (_camera.Anchor == _heldView || _camera.Anchor == _flightCamera) _camera.BlendTo(null, 0.25f);
        }

        private static Transform FindPart(Transform root, string name)
        {
            if (root.name == name) return root;
            for (var i = 0; i < root.childCount; i++)
            {
                var found = FindPart(root.GetChild(i), name);
                if (found != null) return found;
            }
            return null;
        }

        private void Land()
        {
            _up = _targetUp;
            transform.position = _target;
            transform.rotation = _settling ? _landRotation : Swing(transform.rotation, _targetUp);
            if (!_reframed) Reframe(transform.rotation);
            _settling = false;
            // The landing clip already started as he swung round; he stands once it is over.
            _state = State.Landing;
        }

        /// <summary>Puts him somewhere new (a teleport) standing up again.</summary>
        public void StandUp()
        {
            if (_state == State.Off) return;
            ReleaseView();
            _state = State.Standing;
            _up = Vector3.up;
        }

        private bool CastBody(Vector3 feet, Vector3 direction, float distance, out RaycastHit nearest)
        {
            nearest = default;
            var bottom = feet + _up * (BodyRadius + 0.05f);
            var top = feet + _up * (BodyHeight - BodyRadius);
            var count = Physics.CapsuleCastNonAlloc(bottom, top, BodyRadius * 0.95f, direction, _hits, distance, _worldMask, QueryTriggerInteraction.Ignore);
            var found = false;
            for (var i = 0; i < count; i++)
            {
                var hit = _hits[i];
                if (hit.collider == _capsule || hit.distance <= 0f || IsGravityOnly(hit.collider)) continue;
                if (found && hit.distance >= nearest.distance) continue;
                nearest = hit;
                found = true;
            }
            return found;
        }

        private readonly Collider[] _overlaps = new Collider[16];
        // How far ahead of his middle a surface stops a drift.
        private const float FlightProbe = 0.8f;

        private bool SphereHit(Vector3 origin, Vector3 direction, float distance, out RaycastHit nearest)
        {
            nearest = default;
            var count = Physics.SphereCastNonAlloc(origin, 0.3f, direction, _hits, distance, _worldMask, QueryTriggerInteraction.Ignore);
            var found = false;
            for (var i = 0; i < count; i++)
            {
                var hit = _hits[i];
                if (hit.collider == _capsule || hit.distance <= 0f || IsGravityOnly(hit.collider)) continue;
                if (found && hit.distance >= nearest.distance) continue;
                nearest = hit;
                found = true;
            }
            return found;
        }

        /// <summary>The nearest thing along a ray that counts in zero gravity.</summary>
        private bool Ray(Vector3 origin, Vector3 direction, float distance, out RaycastHit nearest, bool skipProps = false)
        {
            nearest = default;
            var count = Physics.RaycastNonAlloc(origin, direction, _hits, distance, _worldMask, QueryTriggerInteraction.Ignore);
            var found = false;
            for (var i = 0; i < count; i++)
            {
                var hit = _hits[i];
                if (hit.collider == _capsule || IsGravityOnly(hit.collider)) continue;
                if (skipProps && IsProp(hit.collider)) continue;
                if (found && hit.distance >= nearest.distance) continue;
                nearest = hit;
                found = true;
            }
            return found;
        }

        /// <summary>A door's (or lift's, or gate's) blocker, "collision_door", there while it is shut.</summary>
        private static bool IsDoorBlocker(Collider collider)
        {
            for (var t = collider != null ? collider.transform : null; t != null; t = t.parent)
                if (t.name.StartsWith("collision_door", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>A liftable or drifting prop, not level collision.</summary>
        private static bool IsProp(Collider collider) => collider.GetComponentInParent<DeadSpace.Gameplay.Level.KinesisObject>() != null;

        /// <summary>
        /// Collision that only stands while there is gravity: a zero-G chamber's "collision_normal" mesh, the
        /// barrier at its edge that keeps a walking Isaac from dropping into it.
        /// </summary>
        private static bool IsGravityOnly(Collider collider)
        {
            var part = collider != null ? collider.transform.parent : null;
            return part != null && part.name == "collision_normal";
        }

        /// <summary>
        /// Level collision with a floor surface ("mat_col_floor_*", group 1): what he can jump to and stand on
        /// (GameObject::snapToFloor and tryJump2 both test the player's mask, 1). Props and other collision without
        /// surface names don't count.
        /// </summary>
        private static bool IsFloor(RaycastHit hit)
        {
            if (hit.collider == null || !hit.collider.TryGetComponent<DeadSpace.World.CollisionSurfaces>(out var surfaces)) return false;
            var name = surfaces.NameOf(hit.triangleIndex);
            return name != null && name.StartsWith(FloorSurface, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Wall collision ("mat_col_wall_*", group 2): the only thing that cuts a flight short, and only met head on
        /// (GameObjectPlayable::contactAdded: the other object's group is 2, its normal against his up below -0.8).
        /// </summary>
        private static bool IsWall(RaycastHit hit)
        {
            if (hit.collider == null || !hit.collider.TryGetComponent<DeadSpace.World.CollisionSurfaces>(out var surfaces)) return false;
            var name = surfaces.NameOf(hit.triangleIndex);
            return name != null && name.StartsWith(WallSurface, StringComparison.OrdinalIgnoreCase);
        }

        // Loose props (crates, a prop held by kinesis) aren't surfaces to stand on.
        private static bool IsLoose(RaycastHit hit) => hit.rigidbody != null && !hit.rigidbody.isKinematic;

        private static Vector3 Flat(Vector3 direction, Vector3 up)
        {
            var flat = Vector3.ProjectOnPlane(direction, up);
            if (flat.sqrMagnitude < 1e-6f) flat = Vector3.ProjectOnPlane(Vector3.forward, up);
            if (flat.sqrMagnitude < 1e-6f) flat = Vector3.ProjectOnPlane(Vector3.right, up);
            return flat.normalized;
        }

        private void OnDestroy()
        {
            if (_heldView != null) Destroy(_heldView.gameObject);
            if (_camera != null) _camera.Up = Vector3.up;
        }
    }
}
