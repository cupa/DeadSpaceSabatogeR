using System;
using DeadSpace.Animation;
using DeadSpace.Audio;
using DeadSpace.Gameplay.Combat;
using DeadSpace.Gameplay.Navigation;
using DeadSpace.Gameplay.Player;
using UnityEngine;
using Random = UnityEngine.Random;

namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>
    /// The brute (GameObjectBrute, ai::ActionDecideBrute). Its front is armour: hits from in front of it do a quarter of
    /// their damage (GameObjectBrute::preDamageReceived, Tweaks 0x63c / 0x640), so it has to be flanked, or held in
    /// stasis while Isaac gets behind it.
    /// <para>
    /// It hunts him (ActionChasePlayer): walking, running (AC_RUN) while he is more than 4 m off (0x5e4), roaring now and
    /// then (its chase sound every 1-3.5 s, 0x634 / 0x638). Within 2 m (0x5e8) it swings an arm for 50 (75 for an uber;
    /// 0x5f8 / 0x5fc). If it hasn't reached him in 5 s (0x5dc) it charges (ActionDecideBrute::startAttack, beyond 2 m,
    /// 0x5ec; canCharge: legs and arms whole, him in sight): it lowers its head and roars (PREPARE_T0_CHARGE), then
    /// runs at him at 8 m/s (0x58c), steering only for the first 800 ms (0x5c8), for up to 8 s (0x5c4), cut to half a
    /// second once it has gone past him (ai::ActionCharge). Reaching him it rams him (CHARGE_SUCCESS) and bowls him over
    /// for 75 (100, 0x5d0 / 0x5d4; <see cref="PlayerKnockdown"/>); otherwise it pulls up (HIT_FRONT_BODY). Then it turns
    /// round to him if he is behind it (TURN_180_LEFT / RIGHT) and hunts on.
    /// </para>
    /// With a leg gone it drags itself along and spits at him from range (GameObjectProjectileBrute: 12 m/s under
    /// gravity, 25 a hit; 0x610-0x618). It dies when its body is spent or both arms are gone.
    /// Placed with the "brute" or "brute_apparition" spawn mode it bursts in (<see cref="PlaySpawnSequence"/>); an
    /// apparition is a hallucination nothing can hurt. With "brute_intro" it plays its entrance cutscene
    /// (<see cref="PlayIntro"/>).
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class BruteBrain : MonoBehaviour
    {
        // ActionChasePlayer's walk and run (Tweaks 0x588, 0x590: their clips carry no travel, so these are metres a
        // second) and ActionCharge's speed (0x58c).
        [SerializeField] private float walkSpeed = 3.5f;
        [SerializeField] private float runSpeed = 6f;
        [SerializeField] private float chargeSpeed = 8f;
        // ActionChasePlayerCrawlingBrute: the crawl clip's own travel (1.53 m/s) times 1.5 (0x594).
        [SerializeField] private float crawlSpeed = 2.3f;
        // 2 radians a second (0x598).
        [SerializeField] private float turnSpeed = 2f * Mathf.Rad2Deg;
        [SerializeField] private float aggroRange = 25f;
        [SerializeField] private float gravity = 20f;

        private const float FrontDamageFactor = 0.25f;
        private const float AttackRange = 2f;
        private const float AttackArcDegrees = 70f;
        // It runs if he is farther off than this (0x5e4) as a chase starts, or at one of the looks it takes every 4 s
        // (ActionChasePlayer +0x58); once running it runs until the chase ends (+0x51), however near he gets.
        private const float RunBeyond = 4f, RunCheckSeconds = 4f;
        private const float ChaseSeconds = 5f;
        private const float ChaseSoundMin = 1f, ChaseSoundMax = 3.5f;
        private const float ChargeBeyond = 6f;
        private const float ChargeSteerSeconds = 0.8f, ChargeMaxSeconds = 8f, ChargePassedSeconds = 0.5f;
        private const float ChargeTurnDegrees = 150f;
        private const float ChargeHitDistance = 2.2f, ChargeHitCone = 60f;
        // The intro's camera node in the brute's model, and its sound (ai::ActionIntroSequenceBrute).
        private const string IntroCamera = "brute_intro";
        private const string IntroSound = "deadspace/cinematics/brute_intro";
        private const string CorpseIntro = "AC_BRUTE_INTRO", CorpseIntroEnd = "AC_BRUTE_INTRO_END_LOOP";
        private const string FovWindow = "fov:";
        private const float SpitRange = 15f, SpitCooldown = 2.5f;
        private const float AttackHitPoint = 0.5f;
        // GameObjectNecromorph::aiSuppressHitReaction: every hit starts a reaction (ai::Action::onDamageInterrupt), a
        // new one cutting short an attack, a spit or the last reaction, until it has spent the threshold reacting
        // (time in DAMAGE_REACTION, which drains away again while it does anything else: onUpdate). Then hits don't
        // stagger it for the cooldown. GameObjectBrute: 1000 ms / 2000 ms (Tweaks 0x984 / 0x9ac), uber 750 / 3000
        // (0x988 / 0x9b0).
        private float ReactionThreshold => IsUber ? 0.75f : 1f;
        private float ReactionSuppression => IsUber ? 3f : 2f;
        // ai::ActionSpawnSequenceBrute: 7 m straight ahead (Tweaks 0x644) at 6.25 m/s (0x648).
        private const float EntranceDistance = 7f, EntranceSpeed = 6.25f;
        // The entrance's camera cut (04_food_02): straight in (Tweaks 0x650: 0 ms), back over 1.5 s (0x654).
        private const float CutBackSeconds = 1.5f;

        private enum State { Idle, Chase, PrepareCharge, Charge, ChargeHit, ChargeEnd, Turn, Attack, Spit, React, Intro, Entrance, Dead }

        private CharacterAnimator _animator;
        private NecromorphBody _body;
        private PathFollower _path;
        private PlayerHealth _target;
        private CharacterController _controller;
        private SoundPlayer _sounds;
        private Stasis _stasis;
        private Func<Vector3, Vector3, bool> _spit;
        private Transform _mouth;
        private State _state;
        private bool _crawling;
        private bool _attackLanded;
        private float _verticalSpeed;
        private float _timer;
        private float _chargeCooldown;
        private float _spitCooldown;
        private float _reacting, _suppressed;
        private float _ambientIn;
        private Vector3 _entranceFrom, _entranceTo;
        private PlayerController _heldPlayer;
        private float _chaseTime, _chaseSoundIn, _runCheckIn;
        private bool _running;
        private DeadSpace.Animation.RootMotion _rootMotion;
        private float _travelled;
        private CharacterAnimator _corpse;
        private bool _fovSet;

        /// <summary>The model's root motion (locator_offset: PREPARE_T0_CHARGE and CHARGE_SUCCESS carry it).</summary>
        public DeadSpace.Animation.RootMotion RootMotion { set => _rootMotion = value; }

        /// <summary>Makes the body its intro tears into (GameObjectCorpse, corpse.m3g), at a place; set by the game.</summary>
        public Func<Transform, CharacterAnimator> MakeCorpse { get; set; }

        public bool IsUber { get; set; }
        public bool IsDead => _state == State.Dead;

        /// <summary>
        /// A hallucination's brute (spawn mode brute_apparition, GameObjectNecromorph +0x1ac): invincible
        /// (isInvincible), and offers no slash or stomp (updateSlash/StompEnvironmentFlag).
        /// </summary>
        public bool IsApparition { get; private set; }

        public void Initialize(CharacterAnimator animator, NecromorphBody body, PathFollower path, PlayerHealth target,
            SoundPlayer sounds, Func<Vector3, Vector3, bool> spit)
        {
            _animator = animator;
            _body = body;
            _path = path;
            _target = target;
            _sounds = sounds;
            _spit = spit;
            _controller = GetComponent<CharacterController>();
            _stasis = GetComponent<Stasis>();
            if (_stasis != null) _stasis.CanApply = () => _state != State.Dead;
            _mouth = FindDeep(animator.transform, "Head");
            _ambientIn = Random.Range(3f, 8f);
            // Its front is armour.
            _body.DamageModifier = hit =>
            {
                var fromAttacker = -hit.Direction;
                fromAttacker.y = 0f;
                return fromAttacker.sqrMagnitude > 1e-6f && Vector3.Dot(fromAttacker.normalized, transform.forward) > 0f
                    ? FrontDamageFactor : 1f;
            };
            _body.Damaged += OnDamaged;
            _body.Severed += OnSevered;
            _body.Died += OnDied;
            Enter(State.Idle);
        }

        /// <summary>
        /// An attack's slot (ActionAttack::start). An apparition never asks: GameObjectBrute::initPostSpawn sets the
        /// flag that skips the request for one spawned as "brute_apparition".
        /// </summary>
        private bool TakeSlot(AttackKind kind) => IsApparition || AttackSlots.TryTake(this, kind);

        private void OnDestroy()
        {
            AttackSlots.Free(this);
            ReleaseCutCamera();
            if (_body == null) return;
            _body.Damaged -= OnDamaged;
            _body.Severed -= OnSevered;
            _body.Died -= OnDied;
        }

        /// <summary>
        /// Its entrance cutscene (spawn mode brute_intro, ai::ActionIntroSequenceBrute): it stands on the level's brute
        /// locator (the nearest) over a body (GameObjectCorpse playing its own BRUTE_INTRO), the camera cuts to the
        /// animated brute_intro node in its model (mode 15, Tweaks 0x650: at once) with the clip's field of view
        /// ("fov:37"), Isaac is held (setFreezeFlag) and deadspace/cinematics/brute_intro plays. When the clip ends the
        /// camera goes back behind Isaac over 1.5 s (0x654), he is let go and it hunts.
        /// </summary>
        /// <param name="cutscene">False in Survival: ActionIntroSequenceBrute::start takes neither the camera nor Isaac's
        /// controls in game mode 3, so it plays its entrance where it stands while the fight goes on.</param>
        public void PlayIntro(Transform locator, bool cutscene = true)
        {
            if (_state == State.Dead || _animator.Set.IndexOf(BruteRig.Clips.Intro) < 0) return;
            if (locator != null)
            {
                _controller.enabled = false;
                transform.SetPositionAndRotation(locator.position, DeadSpace.World.SceneFacing.Of(locator));
                _controller.enabled = true;
                _corpse = MakeCorpse?.Invoke(locator);
                _corpse?.Play(CorpseIntro, 0f, restart: true);
            }
            _state = State.Intro;
            _animator.Play(BruteRig.Clips.Intro, 0f, restart: true);
            _sounds?.Play(IntroSound, transform.position);
            var player = _target != null ? _target.GetComponent<PlayerController>() : null;
            var camera = FindDeep(_animator.transform, IntroCamera);
            if (cutscene && player != null && player.ViewCamera != null && camera != null)
            {
                _heldPlayer = player;
                player.Frozen = true;
                player.ViewCamera.BlendTo(camera, 0f);
            }
        }

        // The intro clip's "fov:from:to" window sets the camera's field of view (onAnimWindowStart / Update / End).
        private void UpdateIntroFieldOfView()
        {
            var camera = _heldPlayer != null ? _heldPlayer.ViewCamera : null;
            if (camera == null) return;
            float? fov = null;
            if (_state == State.Intro)
            {
                var definition = _animator.Set.DefinitionOf(_animator.Set.IndexOf(_animator.CurrentClip));
                var time = _animator.ClipTime;
                if (definition != null)
                    foreach (var window in definition.Windows)
                    {
                        if (!window.Id.StartsWith(FovWindow, StringComparison.Ordinal) || !window.Contains(time)) continue;
                        var values = window.Id.Substring(FovWindow.Length).Split(':');
                        if (values.Length > 0 && float.TryParse(values[0], System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out var from)) fov = from;
                    }
            }
            if (fov == null && !_fovSet) return;
            camera.FieldOfViewOverride = fov;
            _fovSet = fov != null;
        }

        /// <summary>
        /// Its entrance through a barricade (spawn modes "brute" and "brute_apparition", ai::ActionSpawnSequenceBrute):
        /// it turns to Isaac, roars and runs 7 m straight on through anything (no collision), smashing the nearest
        /// brute blocker, then plays its charge hit and hunts.
        /// </summary>
        /// <param name="cutscene">Shown from the blocker's camera with Isaac held: only 04_food_02
        /// (ActionSpawnSequenceBrute::start compares the level's name), never in Survival.</param>
        public void PlaySpawnSequence(bool apparition, bool cutscene = true)
        {
            if (_state == State.Dead) return;
            if (apparition)
            {
                IsApparition = true;
                _body.Invincible = true;
                _body.Slashable = false;
            }
            if (_target != null)
            {
                var toTarget = _target.transform.position - transform.position;
                toTarget.y = 0f;
                if (toTarget.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(toTarget);
            }
            _entranceFrom = transform.position;
            _entranceTo = _entranceFrom + transform.forward * EntranceDistance;
            _timer = 0f;
            _state = State.Entrance;
            _controller.enabled = false;
            _animator.Play(_animator.Set.IndexOf(BruteRig.Clips.Run) >= 0 ? BruteRig.Clips.Run : BruteRig.Clips.Walk, 0f, restart: true);
            _sounds?.PlayAttached(BruteRig.Sounds.Roar, transform);
            // The blocker breaks as it sets off (Tweaks 0x64c: 0 ms).
            var blocker = Level.BruteBlocker.Nearest(_entranceFrom);
            blocker?.Smash();
            // Where the blocker has a camera, Isaac is held while the scene is shown from it (setFreezeFlag).
            var player = _target != null ? _target.GetComponent<PlayerController>() : null;
            if (cutscene && blocker != null && blocker.CutCamera != null && player != null && player.ViewCamera != null)
            {
                _heldPlayer = player;
                player.Frozen = true;
                player.ViewCamera.BlendTo(blocker.CutCamera, 0f);
            }
        }

        /// <summary>ActionSpawnSequenceBrute::onAnimEnd: the camera goes back to Isaac and he can move again.</summary>
        private void ReleaseCutCamera()
        {
            if (_heldPlayer == null) return;
            if (_fovSet && _heldPlayer.ViewCamera != null) _heldPlayer.ViewCamera.FieldOfViewOverride = null;
            _fovSet = false;
            _heldPlayer.Frozen = false;
            _heldPlayer.ViewCamera?.BlendTo(null, CutBackSeconds);
            _heldPlayer = null;
        }

        private void UpdateEntrance(float dt)
        {
            _timer += dt;
            var t = Mathf.Clamp01(_timer * EntranceSpeed / EntranceDistance);
            transform.position = Vector3.Lerp(_entranceFrom, _entranceTo, t);
            if (t < 1f) return;
            // The run goes through anything; where it ends inside a wall or a door frame (Isaac off to one side of
            // the barricade), it is put back out of it first, or its body would stay caught there and grind.
            PushOutOfLevel();
            _controller.enabled = true;
            _state = State.ChargeHit;
            _animator.Play(BruteRig.Clips.ChargeHit, 0.1f, restart: true);
        }

        private readonly Collider[] _overlaps = new Collider[16];

        /// <summary>Moves its body out of any level collision it overlaps (a few passes, sideways only).</summary>
        private void PushOutOfLevel()
        {
            if (_controller == null) return;
            var radius = _controller.radius;
            for (var pass = 0; pass < 4; pass++)
            {
                var centre = transform.TransformPoint(_controller.center);
                var half = Mathf.Max(0f, _controller.height * 0.5f - radius);
                // Clear of the floor it stands on: only what it is inside from the side.
                var bottom = centre - Vector3.up * (half - _controller.stepOffset);
                var top = centre + Vector3.up * half;
                var count = Physics.OverlapCapsuleNonAlloc(bottom, top, radius, _overlaps, GameLayers.EnemyObstacleMask, QueryTriggerInteraction.Ignore);
                var push = Vector3.zero;
                for (var i = 0; i < count; i++)
                {
                    var other = _overlaps[i];
                    if (other == null || other.transform.IsChildOf(transform) || Physics.GetIgnoreCollision(_controller, other)) continue;
                    if (Physics.ComputePenetration(_controller, transform.position, transform.rotation, other, other.transform.position,
                            other.transform.rotation, out var direction, out var distance))
                    {
                        direction.y = 0f;
                        if (direction.sqrMagnitude > 1e-6f) push += direction.normalized * distance;
                    }
                }
                if (push.sqrMagnitude < 1e-6f) return;
                transform.position += push;
            }
        }

        private void LateUpdate()
        {
            if (_state == State.Intro) UpdateIntroFieldOfView();
            if (_heldPlayer != null && _state is not (State.Entrance or State.Intro) && (_state != State.ChargeHit || _animator.IsFinished))
                ReleaseCutCamera();
            // The body it tore into stays as it was left (BRUTE_INTRO_END_LOOP).
            if (_corpse != null && _corpse.CurrentClip == CorpseIntro && _corpse.IsFinished) _corpse.Play(CorpseIntroEnd, 0.1f);
        }

        private void Update()
        {
            if (_animator == null || _state == State.Dead) return;
            var timeScale = _stasis != null ? _stasis.TimeScale : 1f;
            var dt = Time.deltaTime * timeScale;
            _animator.Speed = timeScale;
            _chargeCooldown -= dt;
            _spitCooldown -= dt;
            _reacting = _state == State.React ? _reacting + dt : Mathf.Max(0f, _reacting - dt);
            _suppressed -= dt;
            _ambientIn -= dt;
            // A slot is held only for the swing or spit it was taken for.
            if (_state == State.Attack) AttackSlots.FreeUnless(this, AttackKind.Melee);
            else if (_state == State.Spit) AttackSlots.FreeUnless(this, AttackKind.Ranged);
            else AttackSlots.Free(this);
            // Its idle sound while it waits; hunting, it roars (its chase sound) instead.
            if (_ambientIn <= 0f && _state is State.Idle)
            {
                _ambientIn = Random.Range(4f, 9f);
                _sounds?.PlayAttached(BruteRig.Sounds.Idle, transform);
            }

            switch (_state)
            {
                case State.Idle:
                    ApplyGravity(dt);
                    if (TargetAlive && Distance() < aggroRange) Decide();
                    break;
                case State.Intro:
                    if (_animator.IsFinished) EndIntro();
                    break;
                case State.Entrance:
                    UpdateEntrance(dt);
                    break;
                case State.Chase:
                    UpdateChase(dt);
                    break;
                case State.PrepareCharge:
                    FaceTowards(_target.transform.position, dt * 2f);
                    ApplyRootMotion(BruteRig.Clips.PrepareCharge, dt);
                    if (_animator.IsFinished) Enter(State.Charge);
                    break;
                case State.Charge:
                    UpdateCharge(dt);
                    break;
                case State.ChargeHit:
                    ApplyRootMotion(BruteRig.Clips.ChargeHit, dt);
                    if (_animator.IsFinished) TurnToTarget();
                    break;
                case State.ChargeEnd:
                    // A miss ("charge hit wall", a failure): it wanders, then hunts him (ActionDecideBrute::resume).
                    ApplyGravity(dt);
                    if (_animator.IsFinished) Enter(State.Chase);
                    break;
                case State.Turn:
                    ApplyGravity(dt);
                    if (_animator.IsFinished) Decide();
                    break;
                case State.React:
                    ApplyGravity(dt);
                    if (_animator.IsFinished) TurnToTarget();
                    break;
                case State.Attack:
                case State.Spit:
                    ApplyGravity(dt);
                    FaceTowards(_target.transform.position, dt);
                    if (!_attackLanded && InDamageWindow()) Strike();
                    if (_animator.IsFinished) TurnToTarget();
                    break;
            }
        }

        private void UpdateChase(float dt)
        {
            if (!HasTarget)
            {
                Enter(State.Idle);
                return;
            }
            var distance = Distance();
            if (distance <= (_crawling ? AttackRange * 0.9f : AttackRange) && OnSameLevel)
            {
                if (TakeSlot(AttackKind.Melee)) Enter(State.Attack);
                // Its turn not come (ActionAttack::start refused a slot): it holds its ground, facing him.
                else
                {
                    ApplyGravity(dt);
                    FaceTowards(_target.transform.position, dt);
                }
                return;
            }
            if (_crawling)
            {
                if (_spitCooldown <= 0f && distance < SpitRange && CanSee() && TakeSlot(AttackKind.Ranged))
                {
                    Enter(State.Spit);
                    return;
                }
                MoveTowards(_target.transform.position, dt, crawlSpeed);
                return;
            }

            // Its chase sound now and then (ActionChasePlayer's sound flag, every 1-3.5 s).
            _chaseSoundIn -= dt;
            if (_chaseSoundIn <= 0f)
            {
                _chaseSoundIn = Random.Range(ChaseSoundMin, ChaseSoundMax);
                _sounds?.PlayAttached(BruteRig.Sounds.Roar, transform);
            }
            // Not on him in time ("time limit hit"): it thinks again, and charges if he is far enough off.
            _chaseTime += dt;
            if (_chaseTime >= ChaseSeconds)
            {
                Decide();
                return;
            }
            _runCheckIn -= dt;
            if (_runCheckIn <= 0f)
            {
                _runCheckIn = RunCheckSeconds;
                if (!_running && ShouldRun()) _running = true;
            }
            var clip = ChaseClip();
            if (_animator.CurrentClip != clip) _animator.Play(clip, 0.2f);
            MoveTowards(_target.transform.position, dt, _running ? runSpeed : walkSpeed);
        }

        private bool ShouldRun() => Distance() > RunBeyond && _animator.Set.IndexOf(BruteRig.Clips.Run) >= 0;

        private string ChaseClip() => _crawling ? BruteRig.Clips.Crawl : _running ? BruteRig.Clips.Run : BruteRig.Clips.Walk;

        /// <summary>ActionDecideBrute::canCharge: legs and arms whole, him more than 6 m off (Tweaks 0x5c0) and in sight.</summary>
        private bool CanCharge() =>
            !_body.IsSevered(BodyZone.LegLeft) && !_body.IsSevered(BodyZone.LegRight) &&
            !(_body.IsSevered(BodyZone.ArmLeft) && _body.IsSevered(BodyZone.ArmRight)) &&
            Distance() > ChargeBeyond && OnSameLevel && CanSee();

        /// <summary>
        /// ActionDecideBrute::startAttack, what it does after everything else (an idle, a turn, a swing, a charge
        /// that hit, a chase that ran out of time): within 2 m it swings (0x5ec); further off it charges if it can,
        /// otherwise hunts him down.
        /// </summary>
        private void Decide()
        {
            if (!HasTarget)
            {
                Enter(State.Idle);
                return;
            }
            if (!_crawling && Distance() < AttackRange && OnSameLevel)
            {
                if (TakeSlot(AttackKind.Melee)) Enter(State.Attack);
                // No slot free: it hunts on and swings once its turn comes (UpdateChase).
                else Enter(State.Chase);
            }
            else if (!_crawling && CanCharge()) Enter(State.PrepareCharge);
            else Enter(State.Chase);
        }

        /// <summary>
        /// ai::ActionCharge: on at 8 m/s, turning to him for the first 800 ms only; rams and bowls him over if it reaches
        /// him in front of it; past him it gives up half a second later; pulls up at a wall or after 8 s.
        /// </summary>
        private void UpdateCharge(float dt)
        {
            _timer += dt;
            if (_timer < ChargeSteerSeconds && HasTarget)
            {
                var to = _target.transform.position - transform.position;
                to.y = 0f;
                if (to.sqrMagnitude > 1e-4f)
                    transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(to), ChargeTurnDegrees * dt);
            }
            var forward = transform.forward;
            _verticalSpeed = _controller.isGrounded ? -1f : _verticalSpeed - gravity * dt;
            var flags = _controller.Move((forward * chargeSpeed + Vector3.up * _verticalSpeed) * dt);
            if (HasTarget)
            {
                var toTarget = _target.transform.position - transform.position;
                toTarget.y = 0f;
                if (toTarget.magnitude < ChargeHitDistance && Vector3.Angle(forward, toTarget) < ChargeHitCone && OnSameLevel)
                {
                    Ram();
                    return;
                }
                // Gone past him: half a second more.
                if (Vector3.Dot(toTarget, forward) < 0f && _timer < ChargeMaxSeconds - ChargePassedSeconds)
                    _timer = ChargeMaxSeconds - ChargePassedSeconds;
            }
            // It pulls up at a wall ("charge hit wall"), not at another necromorph it runs into: those it passes
            // through for the rest of the charge (it used to stop dead and flinch at a slasher of its own wave).
            if (((flags & CollisionFlags.Sides) != 0 && _hitWall) || _timer >= ChargeMaxSeconds) Enter(State.ChargeEnd);
            _hitWall = false;
        }

        private bool _hitWall;
        private readonly System.Collections.Generic.List<Collider> _chargedThrough = new();

        private void OnControllerColliderHit(ControllerColliderHit hit)
        {
            if (_state != State.Charge || hit.collider == null) return;
            if (Mathf.Abs(hit.normal.y) > 0.7f) return; // the floor it runs on
            if (hit.collider.GetComponentInParent<NecromorphBody>() is { } other && other.transform != transform)
            {
                Physics.IgnoreCollision(_controller, hit.collider, true);
                _chargedThrough.Add(hit.collider);
                return;
            }
            // Isaac himself is the ram (UpdateCharge), and a loose prop is shoved, not a wall.
            if (hit.collider.GetComponentInParent<PlayerController>() != null) return;
            if (hit.collider.attachedRigidbody != null && !hit.collider.attachedRigidbody.isKinematic) return;
            _hitWall = true;
        }

        /// <summary>The necromorphs it charged through are solid to it again.</summary>
        private void EndChargeThrough()
        {
            foreach (var other in _chargedThrough)
                if (other != null && _controller != null) Physics.IgnoreCollision(_controller, other, false);
            _chargedThrough.Clear();
        }

        /// <summary>It reaches him: CHARGE_SUCCESS, and he is knocked flat (HitEvent::initKnock).</summary>
        private void Ram()
        {
            Enter(State.ChargeHit);
            if (IsApparition) return;
            var direction = (_target.transform.position - transform.position).normalized;
            _target.TakeHit(new HitInfo(IsUber ? 100f : 75f, _target.transform.position + Vector3.up, -direction, direction, null, Vector3.zero));
            if (!_target.IsDead) _target.GetComponent<PlayerKnockdown>()?.KnockDown(transform.position);
        }

        /// <summary>After a charge (ActionDecideBrute::resume → startQuickTurn): round to him if he is behind it.</summary>
        private void TurnToTarget()
        {
            if (HasTarget)
            {
                var to = _target.transform.position - transform.position;
                to.y = 0f;
                if (to.sqrMagnitude > 1e-4f && Vector3.Dot(to.normalized, transform.forward) < 0f)
                {
                    var right = Vector3.Dot(to, transform.right) > 0f;
                    var clip = right ? BruteRig.Clips.TurnRight : BruteRig.Clips.TurnLeft;
                    if (_animator.Set.IndexOf(clip) >= 0)
                    {
                        _state = State.Turn;
                        _timer = 0f;
                        transform.rotation = Quaternion.LookRotation(to);
                        _animator.Play(clip, 0.1f, restart: true);
                        return;
                    }
                }
            }
            Decide();
        }

        // Then ActionDecideBrute starts: a moment's idle, round to him, and at him (a charge from where it stands).
        private void EndIntro()
        {
            ReleaseCutCamera();
            TurnToTarget();
        }

        /// <summary>The clip's own travel (its locator_offset), forward along the brute's facing.</summary>
        private void ApplyRootMotion(string clip, float dt)
        {
            if (_rootMotion == null || !_controller.enabled)
            {
                ApplyGravity(dt);
                return;
            }
            var definition = _animator.Set.DefinitionOf(_animator.Set.IndexOf(clip));
            var travelled = _rootMotion.Forward(definition, _animator.ClipTime);
            var step = travelled - _travelled;
            _travelled = travelled;
            _verticalSpeed = _controller.isGrounded ? -1f : _verticalSpeed - gravity * dt;
            _controller.Move(transform.forward * step + Vector3.up * (_verticalSpeed * dt));
        }

        private void Enter(State state)
        {
            if (_state == State.Charge && state != State.Charge) EndChargeThrough();
            _state = state;
            _timer = 0f;
            _travelled = 0f;
            switch (state)
            {
                case State.Idle:
                    _animator.Play(_crawling ? BruteRig.Clips.CrawlIdle : BruteRig.Clips.Idle, 0.2f);
                    break;
                case State.Chase:
                    _chaseTime = 0f;
                    // ActionChasePlayer::start: a walk or a run is settled here, so thinking again mid-chase (its 5 s
                    // time limit) goes on in the same stride unless he has come near.
                    _runCheckIn = RunCheckSeconds;
                    _running = !_crawling && HasTarget && ShouldRun();
                    if (_animator.CurrentClip != ChaseClip()) _animator.Play(ChaseClip(), 0.2f);
                    break;
                case State.PrepareCharge:
                    // ActionCharge: its charge sound as it lowers its head.
                    _animator.Play(BruteRig.Clips.PrepareCharge, 0.15f, restart: true);
                    _sounds?.PlayAttached(BruteRig.Sounds.Roar, transform);
                    break;
                case State.Charge:
                    _animator.Play(BruteRig.Clips.Run, 0.1f);
                    break;
                case State.ChargeHit:
                    _animator.Play(BruteRig.Clips.ChargeHit, 0.1f, restart: true);
                    break;
                case State.ChargeEnd:
                    _animator.Play(BruteRig.Clips.HitFront, 0.1f, restart: true);
                    break;
                case State.Attack:
                    _attackLanded = false;
                    var left = _body.IsSevered(BodyZone.ArmRight) || (!_body.IsSevered(BodyZone.ArmLeft) && Random.value < 0.5f);
                    _animator.Play(_crawling ? BruteRig.Clips.CrawlAttack : left ? BruteRig.Clips.AttackLeft : BruteRig.Clips.AttackRight,
                        0.1f, restart: true);
                    _sounds?.PlayAttached(BruteRig.Sounds.Attack, transform);
                    break;
                case State.Spit:
                    _attackLanded = false;
                    _spitCooldown = SpitCooldown;
                    _animator.Play(BruteRig.Clips.CrawlShoot, 0.1f, restart: true);
                    break;
            }
        }

        private void Strike()
        {
            _attackLanded = true;
            if (!HasTarget) return;
            if (_state == State.Spit)
            {
                var from = (_mouth != null ? _mouth.position : transform.position + Vector3.up) + transform.forward * 0.5f;
                _spit?.Invoke(from, _target.transform.position + Vector3.up * 1.1f);
                return;
            }
            if (!TargetAlive) return;
            var toTarget = _target.transform.position - transform.position;
            toTarget.y = 0f;
            if (toTarget.magnitude > AttackRange + 0.6f || Vector3.Angle(transform.forward, toTarget) > AttackArcDegrees) return;
            var direction = toTarget.normalized;
            _target.TakeHit(new HitInfo(IsUber ? 75f : 50f, _target.transform.position + Vector3.up * 1.2f, -direction, direction, null, Vector3.zero));
        }

        private bool InDamageWindow()
        {
            var definition = _animator.Set.DefinitionOf(_animator.Set.IndexOf(_animator.CurrentClip));
            if (definition != null && definition.TryGetWindow(BruteRig.DamageWindow, out _))
                return _animator.IsInWindow(BruteRig.DamageWindow);
            return _animator.NormalizedTime >= AttackHitPoint;
        }

        private void OnDamaged(BodyZone zone, float damage)
        {
            // ActionCharge::isInvincible / ignoreDamageInterrupts: a charge isn't stopped by a hit.
            if (_state is State.Dead or State.Intro or State.Entrance or State.PrepareCharge or State.Charge or State.ChargeHit or State.ChargeEnd) return;
            if (_state == State.Idle) Enter(State.Chase);
            if (_suppressed > 0f || _reacting >= ReactionThreshold)
            {
                if (_suppressed <= 0f) _suppressed = ReactionSuppression;
                // A hit that cuts a limb off (HitEvent flag 0x4000) staggers it all the same: OnSevered follows.
                _heldOffFrame = Time.frameCount;
                return;
            }
            React(zone);
        }

        private int _heldOffFrame = -1;

        private void React(BodyZone zone)
        {
            // ai::ActionDamageReaction::start: the reaction brings its damage sound (sound flag 0x20).
            _sounds?.PlayAttached(BruteRig.Sounds.Hit, transform);
            var fromBehind = Vector3.Dot(_body.LastHitPoint - transform.position, transform.forward) < 0f;
            string clip;
            if (_crawling) clip = BruteRig.Clips.HitCrawling;
            else if (!fromBehind) clip = BruteRig.Clips.HitFront;
            else
                clip = zone switch
                {
                    BodyZone.ArmLeft => BruteRig.Clips.HitRearLeftArm,
                    BodyZone.ArmRight => BruteRig.Clips.HitRearRightArm,
                    BodyZone.LegLeft => BruteRig.Clips.HitRearLeftLeg,
                    BodyZone.LegRight => BruteRig.Clips.HitRearRightLeg,
                    _ => BruteRig.Clips.HitFront,
                };
            _state = State.React;
            _animator.Play(clip, 0.1f, restart: true);
        }

        private void OnSevered(BodyZone zone)
        {
            if (_state == State.Dead) return;
            if (_body.IsSevered(BodyZone.ArmLeft) && _body.IsSevered(BodyZone.ArmRight))
            {
                _body.Kill();
                return;
            }
            if (zone is BodyZone.LegLeft or BodyZone.LegRight && !_crawling)
            {
                _crawling = true;
                _state = State.React;
                _animator.Play(zone == BodyZone.LegLeft ? BruteRig.Clips.SeverLeftLeg : BruteRig.Clips.SeverRightLeg, 0.1f, restart: true);
                return;
            }
            // GameObjectNecromorph::onDamageReceived marks a dismembering hit (flag 0x4000) and aiSuppressHitReaction
            // lets it through: it reacts even past its reaction budget or while hits are being shrugged off.
            if (_heldOffFrame == Time.frameCount) React(zone);
        }

        private void OnDied()
        {
            AttackSlots.Free(this);
            _state = State.Dead;
            ReleaseCutCamera();
            if (_stasis != null) _stasis.End();
            _animator.Speed = 1f;
            _sounds?.PlayAttached(BruteRig.Sounds.Death, transform);
            _animator.Play(_crawling ? BruteRig.Clips.CrawlDeath : BruteRig.Clips.Death, 0.1f, restart: true);
            _controller.enabled = false;
        }

        private bool TargetAlive => _target != null && !_target.IsDead;

        /// <summary>
        /// Someone to go for, dead or alive: nothing it decides asks whether Isaac still lives
        /// (ActionDecideBrute::resume and startAttack), so it goes on at his body.
        /// </summary>
        private bool HasTarget => _target != null;

        private float Distance()
        {
            var d = _target.transform.position - transform.position;
            d.y = 0f;
            return d.magnitude;
        }

        private bool OnSameLevel => Mathf.Abs(_target.transform.position.y - transform.position.y) < 1.5f;

        private bool CanSee()
        {
            var from = transform.position + Vector3.up * 1.5f;
            var to = _target.transform.position + Vector3.up * 1.2f;
            return EnemySight.Clear(from, to, GameLayers.EnemyObstacleMask);
        }

        private void MoveTowards(Vector3 destination, float dt, float speed)
        {
            var goal = _path.Steer(transform.position, destination, dt);
            var direction = goal - transform.position;
            direction.y = 0f;
            if (direction.sqrMagnitude > 1e-4f) FaceTowards(goal, dt);
            var move = direction.sqrMagnitude > 1e-4f ? transform.forward * speed : Vector3.zero;
            _verticalSpeed = _controller.isGrounded ? -1f : _verticalSpeed - gravity * dt;
            _controller.Move((move + Vector3.up * _verticalSpeed) * dt);
        }

        private void ApplyGravity(float dt)
        {
            if (!_controller.enabled) return;
            _verticalSpeed = _controller.isGrounded ? -1f : _verticalSpeed - gravity * dt;
            _controller.Move(Vector3.up * (_verticalSpeed * dt));
        }

        private void FaceTowards(Vector3 point, float dt)
        {
            var direction = point - transform.position;
            direction.y = 0f;
            if (direction.sqrMagnitude < 1e-4f) return;
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(direction), turnSpeed * dt);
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
