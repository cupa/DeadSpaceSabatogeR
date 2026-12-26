using DeadSpace.Animation;
using DeadSpace.Audio;
using DeadSpace.Gameplay.Combat;
using DeadSpace.Gameplay.Navigation;
using DeadSpace.Gameplay.Player;
using UnityEngine;

namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>
    /// Slasher behaviour: wait, chase the player (straight or along the path graph), swipe when in reach,
    /// react to hits and amputations, crawl after losing a leg, and die after losing three limbs or the torso.
    /// Scripted scares can send it running to a vent it dives into (ActionScurry), and spawn zones can bring it
    /// out of a vent first (ActionSpawnSequence: the clip carries it out to where it stands). Some lie among the
    /// corpses playing dead until the player comes close (ActionPlayDead).
    /// Swipes hit during the attack clip's "deal_damage" window. Growls now and then while alive.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class SlasherBrain : MonoBehaviour, IStompable, IGrappler
    {
        // ActionDecideSlasher::startChasePlayer (Tweaks 0x44c, 0x454, 0x450): its clips carry no travel, so these are
        // metres a second.
        [SerializeField] private float walkSpeed = 1.5f;
        [SerializeField] private float runSpeed = 4f;
        [SerializeField] private float crawlSpeed = 1f;
        [SerializeField] private float turnSpeed = 360f;
        [SerializeField] private float aggroRange = 20f;
        [SerializeField] private float attackRange = 1.6f;
        [SerializeField] private float crawlAttackRange = 1.2f;
        [SerializeField] private float attackHeight = 1.5f;
        [SerializeField] private float attackDamage = 15f;
        [SerializeField, Range(0, 1)] private float attackHitPoint = 0.45f; // used only if a clip has no damage window
        [SerializeField] private float attackArcDegrees = 70f;
        [SerializeField] private float gravity = 20f;
        [SerializeField] private float fallOutDepth = 50f;
        [SerializeField] private Vector2 ambientInterval = new(4f, 9f);

        // ActionChasePlayer: it runs if he is farther off than this (0x480) as a chase starts, or at one of the looks it
        // takes every 4 s; once running it runs until the chase ends, however near he gets.
        private const float RunBeyond = 4f, RunCheckSeconds = 4f;
        private bool _running;
        private float _runCheckIn;

        private enum State { Idle, Chase, Attack, React, Scurry, Spawn, IntoVent, PlayDead, Grapple, Strafe, Rage, RagePause, Retreat, Wait, Dead }

        // ---- backing off (ActionDecideSlasher::startRetreat, ai::ActionRetreatSlasher / ActionRetreat) ----
        // The other half of onEndAttack: it backs off, 80% of the time the slasher's own way (into COMBAT_RETREAT,
        // then COMBAT_IDLE for 2-4 s, Tweaks 0x4e8 / 0x4ec, then back to standing), else just the backward hop.
        // The hop lasts 700 ms (0x4e0), backing straight away at 3 m/s (0x4e4) while it turns to face Isaac (0x458).
        private const float SlasherRetreatChance = 0.8f;
        private const float RetreatTime = 0.7f;
        private const float RetreatSpeed = 3f;
        private const float CombatIdleMin = 2f, CombatIdleMax = 4f;
        private enum RetreatPhase { Into, Back, Stand, ToIdle }
        private RetreatPhase _retreatPhase;
        private bool _retreatStands;
        private float _retreatLeft;

        // ---- waiting its turn (ActionDecideSlasher::resume with canAttack false) ----
        // Both attack slots taken: in sight of Isaac it sidesteps for a second; out of sight it idles, and (startIdle's
        // variation) 85% of the time (0x4f4) instead sidesteps (15%, 0x4f8) or backs off. Down on one leg it only
        // idles, 1.5 s (0x4a4).
        private const float WaitStrafeTime = 1f;
        private const float IdleVariationChance = 0.85f, IdleStrafeChance = 0.15f;
        private const float WaitIdleTime = 1f, CrawlWaitIdleTime = 1.5f;
        private float _waitLeft;
        // Port choice: how far beyond its reach a slasher stops to wait when the slots are full.
        private const float WaitTurnMargin = 1f;

        // ---- sidesteps (ActionDecideSlasher::startStrafe, ai::ActionStrafe) ----
        // After a swing it sidesteps half the time (onEndAttack, 0.5) for 2 s, either way at even odds, turning to keep
        // Isaac in front. Close to him it takes one wide combat step (STRAFE_*_COMBAT, to the clip's end) instead of
        // the looping strafe. Never on one leg.
        private const float StrafeAfterAttackChance = 0.5f;
        private const float StrafeAfterAttackTime = 2f;
        // Within this it takes the combat step. The original's range comes from a tweak whose value the decompiler
        // lost (aiInRange with a float argument); 4 m is the slasher block's nearby range (Tweaks 0x454).
        private const float StrafeCombatRange = 4f;
        private bool _strafeLeft;
        private bool _strafeOnce;
        private float _strafeTimeLeft;

        // ---- headless rage (ai::ActionHeadlessRage) ----
        // Its head gone but both legs under it, it lashes about blind: HEADLESS_RAGE_INTRO rooted to the spot, then
        // HEADLESS_RAGE_LOOP stumbling the loop's own way (its offset node, ~1.4 m/s), turning towards a new random
        // heading each lap (Tweaks 0x45c, 1 rad/s). A swipe that connects does 7.5 (15 uber; 0x4c0 / 0x4b8), then it
        // stands in COMBAT_IDLE for 2 s (0x4fc) before raging again.
        private const float RageDamage = 7.5f, UberRageDamage = 15f;
        private const float RageTurnSpeed = 57.3f;
        private const float RagePauseTime = 2f;
        // Without its offset node the loop walks this fast (measured from the model).
        private const float RageFallbackSpeed = 1.42f;
        private Vector3 _rageHeading;
        private float _rageClipTime;
        private float _ragePauseLeft;
        private bool _rageWasInWindow;
        // A rage swipe's arc when its trigger gives none: the ordinary swing's 140 degrees.
        private const float RageSwipeArc = 140f;
        // A headless slasher refused a slot stands 5 s before raging again: the decision has no answer for a refused
        // rage, so the engine's fallback action (ai::ActionBroken) holds it for its fixed 5000 ms.
        private const float RageSlotRetry = 5f;

        // ActionGrappleSlasher: lunge in, hold Isaac (he drives the struggle pose), then its arm is cut off or it
        // finishes him.
        private enum GrapplePhase { Lunge, Hold, Thrown, Finishing }

        // ActionDecideSlasher::startGrapple: tried instead of a swipe when within 2 m (tweak 0x494 = 4 squared) and in
        // sight, a quarter of the time (0x4cc / 0x4d0), on the same floor (up vectors' dot > 0.95).
        private const float GrappleRange = 2f;
        private const float GrappleChance = 0.25f;
        // ActionGrappleSlasher::start: it ends up a metre from Isaac.
        private const float GrappleDistance = 1f;

        // A play-dead slasher gets up when the player is this close (tweak 0x4d8 holds it squared, 6.25)...
        private const float PlayDeadWakeRange = 2.5f;
        // ...and in front of it: the cosine of the angle between its facing and the player (tweak 0x4dc).
        private const float PlayDeadWakeFacing = 0.75f;

        // Within this distance of its scurry point the slasher dives into the vent (ActionScurry's 1 m).
        private const float ScurryArrivalDistance = 1f;
        // If it makes no headway for this long it dives in where it is rather than run on the spot.
        private const float ScurryStuckDistance = 0.3f;
        private const float ScurryStuckTime = 3f;
        // The scurry clips are authored in place: ActionScurry moves the slasher by their root motion
        // (locator_offset, about 4.5 m/s for AC_SCURRY_FORWARDS) times tweak 0x448 (1.0). Tweak 0x458 is its turn rate.
        private const float ScurryRootMotionScale = 1f;

        private CharacterAnimator _animator;
        private NecromorphBody _body;
        private PathFollower _path;
        private PlayerHealth _target;
        private CharacterController _controller;
        private SoundPlayer _sounds;

        private State _state;
        private bool _crawling;
        private bool _attackLanded;
        private bool _nextAttackLeft;
        // Down on a lost leg: only a blast shakes it out of the fall (ActionDamageReactionSlasher::suppressHitReaction).
        private bool _fallReaction;
        private float _verticalSpeed;
        private float _fallOutHeight;
        private float _ambientTimer;
        private bool _noticedTarget;
        private Vector3 _scurryPoint;
        // Scurrying out of a vent (GameObjectSlasher::scurryOutTo, ActionScurry flag 1): hunts on arrival instead of diving in.
        private bool _scurryingOut;
        private bool _scurryAfterSpawn;
        private Vector3 _scurryCheckPosition;
        private float _scurryCheckTimer;
        private string[] _spawnClips;
        private int _spawnClip;
        private Vector3 _ventFrom, _ventTo;

        /// <summary>
        /// Down on the ground and alive: the only time a stomp can hurt it (GameObjectSlasher::isStompable: a leg
        /// gone, so it crawls).
        /// </summary>
        public bool IsStompable => _crawling && _state != State.Dead && _state != State.IntoVent;

        public bool IsDead => _state == State.Dead;

        /// <summary>An uber slasher: it overpowers Isaac faster in a grapple.</summary>
        public bool IsUber { get; set; }

        /// <summary>
        /// Whether it may grab Isaac at all. GameObjectSlasher::canGrapple rules it out in the first level (01_gov_01).
        /// </summary>
        public bool CanGrab { get; set; } = true;

        // ---- IGrappler ----
        GrappleKind IGrappler.GrappleKind => GrappleKind.Slasher;
        CharacterAnimator IGrappler.Animator => _animator;
        bool IGrappler.GrappleLeadInDone => _state == State.Grapple && _grapplePhase == GrapplePhase.Lunge && _animator.IsFinished;
        Vector3 IGrappler.SwipePoint => _swipeA != null && _swipeB != null ? (_swipeA.position + _swipeB.position) * 0.5f : transform.position + Vector3.up * 1.4f;
        // GameObjectSlasher::getGrappleSwipeAngleRad: 45°, down along its left arm (the swipe counts at 12-78°).
        float IGrappler.SwipeAngle => Mathf.PI * 0.25f;

        private PlayerGrapple _playerGrapple;
        private PlayerController _playerControl;
        private GrapplePhase _grapplePhase;
        // Where it holds Isaac from and where its lunge began, both relative to him.
        private Vector3 _grappleSpot;
        private Vector3 _grappleFrom;
        private Vector3 GrappleSpot => (_target != null ? _target.transform.position : Vector3.zero) + _grappleSpot;
        private float _grappleTime, _grappleDuration;
        private bool _grappleFromPlayDead;
        private Transform _swipeA, _swipeB;

        /// <summary>It died (its corpse stays).</summary>
        public event System.Action<SlasherBrain> Died;

        /// <summary>
        /// Lies as a corpse (ai::ActionPlayDead, AC_PLAY_DEAD) until the player comes within 2.5 m in front of it or
        /// hurts it; then a stinger plays and it gets up (AC_PLAY_DEAD_GETUP) and fights. The original can also grab
        /// the player from the floor (ActionGrappleSlasher), which isn't built: it always gets up.
        /// </summary>
        /// <summary>
        /// Lying locked (ActionPlayDead's LOCKED state: its DSLock not yet released): Isaac coming close doesn't wake it,
        /// though hurting it still does.
        /// </summary>
        public System.Func<bool> WakeLocked { get; set; }

        public void PlayDead()
        {
            if (_state == State.Dead) return;
            _noticedTarget = true;
            Enter(State.PlayDead);
        }
        private float _ventTime, _ventDuration;
        private RootMotion _rootMotion;
        private Stasis _stasis;
        private float _rootTravelled;

        /// <summary>
        /// A scare (ScriptScurry): run past the player to a point and dive into the vent there. Straight at it
        /// when it can see it, along the paths otherwise. It shrugs off hits on the way (ActionScurry suppresses
        /// hit reactions); only killing it stops it.
        /// </summary>
        public void Scurry(Vector3 point)
        {
            if (_state == State.Dead) return;
            _scurryingOut = false;
            _scurryPoint = point;
            _scurryCheckPosition = transform.position;
            _scurryCheckTimer = ScurryStuckTime;
            _noticedTarget = true;
            Enter(State.Scurry);
        }

        /// <summary>
        /// The other way (ScriptScurry "script_scurry_out", GameObjectSlasher::scurryOutTo): it appears at the vent
        /// <paramref name="vent"/>, climbs out of the grate (AC_SCURRY_EXIT_GRATE) and scurries to
        /// <paramref name="point"/>, then hunts.
        /// </summary>
        public void ScurryOut(Transform vent, Vector3 point)
        {
            if (_state == State.Dead) return;
            if (vent != null)
            {
                transform.position = vent.position;
                var toPoint = point - vent.position;
                toPoint.y = 0f;
                transform.rotation = toPoint.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(toPoint) : vent.rotation;
            }
            _scurryPoint = point;
            _scurryingOut = true;
            if (_animator.Set.IndexOf(SlasherRig.Clips.ScurryExitGrate) >= 0)
            {
                _scurryAfterSpawn = true;
                PlaySpawn(SlasherRig.Clips.ScurryExitGrate);
            }
            else BeginScurryOut();
        }

        private void BeginScurryOut()
        {
            _scurryCheckPosition = transform.position;
            _scurryCheckTimer = ScurryStuckTime;
            _noticedTarget = true;
            Enter(State.Scurry);
        }

        /// <summary>
        /// GameObjectNecromorph::initPostSpawn: a slasher from a spawn zone screams as it appears (getSpawnSFX is the
        /// same "deadspace/slasher/charge" cry as its charge).
        /// </summary>
        public void Scream() => _sounds?.PlayAttached(SlasherRig.Sounds.Charge, transform);

        /// <summary>
        /// Comes out of a vent: plays <paramref name="clips"/> one after another (they move the body from inside the
        /// vent to where the slasher stands), then hunts the player. Hits don't interrupt it; losing a limb does.
        /// </summary>
        public void PlaySpawn(params string[] clips)
        {
            if (_state == State.Dead || clips == null || clips.Length == 0) return;
            _spawnClips = clips;
            _spawnClip = 0;
            _noticedTarget = true;
            _controller.enabled = false;
            Enter(State.Spawn);
        }

        public void Initialize(CharacterAnimator animator, NecromorphBody body, PathFollower path, PlayerHealth target,
            SoundPlayer sounds, RootMotion rootMotion = null)
        {
            _animator = animator;
            _rootMotion = rootMotion;
            _stasis = GetComponent<Stasis>();
            if (_stasis != null) _stasis.CanApply = () => _state != State.Dead && _state != State.IntoVent;
            _sounds = sounds;
            _ambientTimer = Random.Range(ambientInterval.x, ambientInterval.y);
            _body = body;
            _path = path;
            _target = target;
            _controller = GetComponent<CharacterController>();
            _fallOutHeight = transform.position.y - fallOutDepth;

            _body.Damaged += OnDamaged;
            _body.Severed += OnSevered;
            _body.Died += OnDied;
            _animator.Triggered += OnAnimationTrigger;
            if (_target != null)
            {
                _playerGrapple = _target.GetComponent<PlayerGrapple>();
                _playerControl = _target.GetComponent<PlayerController>();
            }
            // GameObjectSlasher::getGrappleSwipeLocatorA / B: the swipe runs along its left arm.
            _swipeA = FindDeep(animator.transform, SlasherRig.SwipeLocatorA);
            _swipeB = FindDeep(animator.transform, SlasherRig.SwipeLocatorB);
            Enter(State.Idle);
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

        private void OnDestroy()
        {
            AttackSlots.Free(this);
            if (_animator != null) _animator.Triggered -= OnAnimationTrigger;
            if (_state == State.Grapple && _playerGrapple != null) _playerGrapple.Release(this);
            if (_body == null) return;
            _body.Damaged -= OnDamaged;
            _body.Severed -= OnSevered;
            _body.Died -= OnDied;
        }

        private void Update()
        {
            if (_animator == null || _state == State.Dead) return;
            if (transform.position.y < _fallOutHeight)
            {
                // Left the level's collision (e.g. spawned outside it): remove rather than fall forever.
                Destroy(gameObject);
                return;
            }
            // In stasis everything it does runs slowed: moving, animating, its timers (GameObject::startStasis).
            var timeScale = _stasis != null ? _stasis.TimeScale : 1f;
            _animator.Speed = timeScale * (_state == State.Grapple ? 1f : _body.ClipRate);
            var dt = Time.deltaTime * timeScale;
            // GameObjectSlasher::updateSlashEnvironmentFlag: only while on both legs and not lying as a corpse.
            _body.Slashable = !_crawling && _state != State.PlayDead;
            UpdateAmbient(dt);
            // Knocked out of a swing some other way (a limb cut off mid-attack) it lets go of its slot too.
            if (_state is State.Attack or State.Rage) AttackSlots.FreeUnless(this, AttackKind.Melee);
            else if (_state == State.Grapple) AttackSlots.FreeUnless(this, AttackKind.Grapple);
            else AttackSlots.Free(this);

            switch (_state)
            {
                case State.Idle:
                    ApplyGravity(dt);
                    if (TargetAlive && DistanceToTarget() < aggroRange) Enter(State.Chase);
                    break;

                case State.PlayDead:
                    ApplyGravity(dt);
                    if (TargetAlive && !(WakeLocked?.Invoke() ?? false) && PlayerInWakeRange()) GetUp(mayGrab: true);
                    break;

                case State.Chase:
                    if (!HasTarget)
                    {
                        Enter(State.Idle);
                        break;
                    }
                    if (DistanceToTarget() <= (_crawling ? crawlAttackRange : attackRange) && TargetOnSameLevel && CanAttack)
                    {
                        if (!TargetAlive)
                        {
                            NextMove();
                            break;
                        }
                        if (Random.value < GrappleChance && TryGrapple(fromPlayDead: false)) break;
                        if (AttackSlots.TryTake(this)) Enter(State.Attack);
                        else WaitTurn();
                    }
                    // Nearly there with both slots taken, the swingers in its way: it waits its turn rather than
                    // run on the spot behind them.
                    else if (DistanceToTarget() <= (_crawling ? crawlAttackRange : attackRange) + WaitTurnMargin &&
                             TargetOnSameLevel && !AttackSlots.Available(this)) WaitTurn();
                    else Chase(dt);
                    break;

                case State.Retreat:
                    UpdateRetreat(dt);
                    break;

                case State.Wait:
                    ApplyGravity(dt);
                    if (HasTarget) FaceTowards(_target.transform.position, dt);
                    _waitLeft -= dt;
                    if (_waitLeft <= 0f) NextMove();
                    break;

                case State.Grapple:
                    UpdateGrapple(dt);
                    break;

                case State.Attack:
                    ApplyGravity(dt);
                    FaceTowards(_target.transform.position, dt);
                    if (!_attackLanded && InDamageWindow()) TryLandAttack();
                    if (_animator.IsFinished) AfterAttack();
                    break;

                case State.React:
                    ApplyGravity(dt);
                    if (_animator.IsFinished) NextMove();
                    break;

                case State.Strafe:
                    UpdateStrafe(dt);
                    break;

                case State.Rage:
                    UpdateRage(dt);
                    break;

                case State.RagePause:
                    ApplyGravity(dt);
                    _ragePauseLeft -= dt;
                    if (_ragePauseLeft <= 0f) Enter(State.Rage);
                    break;

                case State.Scurry:
                    if (ScurryFinished(dt))
                    {
                        Enter(_scurryingOut ? State.Chase : State.IntoVent);
                        _scurryingOut = false;
                        break;
                    }
                    var speed = ScurrySpeed(dt);
                    if (CanSee(_scurryPoint)) MoveStraight(_scurryPoint, dt, speed);
                    else MoveTowards(_scurryPoint, dt, speed);
                    break;

                case State.Spawn:
                    if (!_animator.IsFinished) break;
                    if (++_spawnClip < _spawnClips.Length) _animator.Play(_spawnClips[_spawnClip], 0.05f, restart: true);
                    else if (_scurryAfterSpawn)
                    {
                        _scurryAfterSpawn = false;
                        _spawnClips = null;
                        _controller.enabled = true;
                        BeginScurryOut();
                    }
                    else EndSpawn(State.Chase);
                    break;

                case State.IntoVent:
                    // Dives in, carried forward by the dive's root motion (3.5 m) or, without it, sliding the rest
                    // of the way into the vent; gone when the dive ends.
                    _ventTime += dt;
                    var dive = CurrentRootMotion();
                    transform.position = dive > 0f
                        ? _ventFrom + transform.forward * dive
                        : Vector3.Lerp(_ventFrom, _ventTo, Mathf.Clamp01(_ventTime / _ventDuration));
                    if (_ventTime >= _ventDuration) Destroy(gameObject);
                    break;
            }
        }

        /// <summary>
        /// GameObjectSlasher::isAlive: besides its torso it needs an arm, and its head once a leg is gone.
        /// </summary>
        private bool LostTooMuch =>
            (_body.IsSevered(BodyZone.ArmLeft) && _body.IsSevered(BodyZone.ArmRight)) ||
            (_body.IsSevered(BodyZone.Head) && (_body.IsSevered(BodyZone.LegLeft) || _body.IsSevered(BodyZone.LegRight)));

        private bool TargetAlive => _target != null && !_target.IsDead;

        /// <summary>
        /// Someone to go for, dead or alive: the original's chase, sidestep and retreat never ask
        /// whether Isaac still lives, only its attacks do (ActionDecideSlasher::canAttack).
        /// </summary>
        private bool HasTarget => _target != null;

        /// <summary>ActionPlayDead::update: within 2.5 m (in 3D) and in front of it.</summary>
        private bool PlayerInWakeRange()
        {
            var toPlayer = _target.transform.position - transform.position;
            var distanceSq = toPlayer.sqrMagnitude;
            if (distanceSq >= PlayDeadWakeRange * PlayDeadWakeRange) return false;
            if (distanceSq < 1e-6f) return true;
            return Vector3.Dot(transform.forward, toPlayer / Mathf.Sqrt(distanceSq)) > PlayDeadWakeFacing;
        }

        /// <summary>
        /// ActionPlayDead: the stinger, then it grabs Isaac from the floor if it can (ActionGrappleSlasher with
        /// PLAY_DEAD_ATTACK), else gets up. Woken by a hit, it only gets up.
        /// </summary>
        private void GetUp(bool mayGrab = false)
        {
            _sounds?.Play(SlasherRig.Sounds.PlayDeadStinger, transform.position);
            if (mayGrab && TryGrapple(fromPlayDead: true)) return;
            PlaySpawn(SlasherRig.Clips.PlayDeadGetUp);
        }

        // ---- grapple (ActionDecideSlasher::startGrapple, ActionGrappleSlasher) ----

        /// <summary>
        /// GameObjectSlasher::canGrapple and the decision's checks: standing with its left arm (the one Isaac cuts
        /// off), not in stasis (GameObjectNecromorph::canGrapple), allowed in this level, Isaac free and on the same
        /// floor, close and in sight. True if it grabbed him.
        /// </summary>
        private bool TryGrapple(bool fromPlayDead)
        {
            if (!CanGrab || _crawling || _body.IsDead || _body.IsHallucination || _body.IsSevered(BodyZone.ArmLeft) || !TargetAlive || !TargetOnSameLevel) return false;
            if (_stasis != null && _stasis.IsActive) return false;
            if (_playerGrapple == null || _playerControl == null || !_playerControl.CanBeGrappled) return false;
            var player = _target.transform.position;
            // From the floor it grabs whatever the distance (ActionPlayDead::startGrapple): its wake range is close enough.
            if ((!fromPlayDead && DistanceToTarget() > GrappleRange) || !CanSee(player)) return false;
            var clip = fromPlayDead ? SlasherRig.Clips.PlayDeadAttack : SlasherRig.Clips.IntoGrapple;
            var index = _animator.Set.IndexOf(clip);
            var duration = index >= 0 ? Mathf.Max(0.1f, _animator.Set.LengthOf(index)) : 0.5f;
            // The grapple slot (EnemyManager slot 1): refused while two attacks are going or another holds him.
            if (!AttackSlots.TryTake(this, AttackKind.Grapple)) return false;
            if (!_playerGrapple.TryStart(this, _playerControl.CanBeGrappled, duration))
            {
                AttackSlots.Free(this);
                return false;
            }

            _grappleFromPlayDead = fromPlayDead;
            _noticedTarget = true;
            Enter(State.Grapple);
            _grapplePhase = GrapplePhase.Lunge;
            _controller.enabled = false;
            _animator.Play(clip, 0.1f, restart: true);
            // It closes to a metre from Isaac over its lunge.
            var away = transform.position - player;
            away.y = 0f;
            _grappleSpot = player + (away.sqrMagnitude > 1e-4f ? away.normalized : -_target.transform.forward) * GrappleDistance;
            _grappleSpot.y = transform.position.y;
            // Kept relative to Isaac, so a moving floor (the gondola) carries both of them together.
            _grappleSpot -= player;
            _grappleFrom = transform.position - player;
            _grappleTime = 0f;
            _grappleDuration = duration;
            _sounds?.PlayAttached(SlasherRig.Sounds.Grab, transform);
            return true;
        }

        private void UpdateGrapple(float dt)
        {
            var player = _target.transform.position;
            switch (_grapplePhase)
            {
                case GrapplePhase.Lunge:
                    _grappleTime += dt;
                    transform.position = player + Vector3.Lerp(_grappleFrom, _grappleSpot, Mathf.Clamp01(_grappleTime / _grappleDuration));
                    FaceTowards(player, dt);
                    break;
                case GrapplePhase.Hold:
                    // Isaac's struggle poses it (PlayerGrapple); it keeps its grip and its spot.
                    transform.position = GrappleSpot;
                    break;
                case GrapplePhase.Thrown:
                case GrapplePhase.Finishing:
                    if (_animator.IsFinished) EndGrapple();
                    break;
            }
        }

        void IGrappler.OnGrappleStruggle()
        {
            if (_state != State.Grapple) return;
            _grapplePhase = GrapplePhase.Hold;
            transform.position = GrappleSpot;
            FaceNow(_target.transform.position);
        }

        void IGrappler.OnGrappleWon()
        {
            if (_state != State.Grapple) return;
            // Isaac shoves it off and his blade takes its left arm (the "amputate_left_arm" trigger).
            _grapplePhase = GrapplePhase.Thrown;
            _animator.Play(SlasherRig.Clips.GrappleThrown, 0.1f, restart: true);
        }

        void IGrappler.OnGrappleLost()
        {
            if (_state != State.Grapple) return;
            _grapplePhase = GrapplePhase.Finishing;
            _animator.Play(SlasherRig.Clips.GrappleKill, 0.1f, restart: true);
        }

        void IGrappler.OnGrappleEnded()
        {
            if (_state == State.Grapple && _grapplePhase is GrapplePhase.Lunge or GrapplePhase.Hold) EndGrapple();
        }

        /// <summary>ActionGrappleSlasher::endAction: back to deciding what to do.</summary>
        private void EndGrapple()
        {
            if (_state != State.Grapple) return;
            transform.position = new Vector3(transform.position.x, GrappleSpot.y, transform.position.z);
            _controller.enabled = true;
            NextMove();
            if (_crawling || !(_body.IsSevered(BodyZone.LegLeft) || _body.IsSevered(BodyZone.LegRight))) return;
            // A leg lost while it held on: it goes down now.
            _crawling = true;
            _state = State.React;
            _fallReaction = true;
            _animator.Play(SlasherRig.Clips.StandToCrawl, 0.1f, restart: true);
        }

        private void OnAnimationTrigger(string id)
        {
            if (_state == State.Rage && id.StartsWith(SlasherRig.DamageTrigger, System.StringComparison.Ordinal))
            {
                OnRageSwipe(id);
                return;
            }
            if (_state != State.Grapple) return;
            if (id == SlasherRig.GrappleAmputateTrigger && !_body.IsSevered(BodyZone.ArmLeft))
            {
                _sounds?.Play(SlasherRig.Sounds.GrappleCut, transform.position);
                _body.RemoveLimb(BodyZone.ArmLeft);
            }
            else if (id == SlasherRig.GrappleFailTrigger)
            {
                _sounds?.PlayAttached(SlasherRig.Sounds.Attack, transform);
            }
        }

        private void FaceNow(Vector3 point)
        {
            var direction = point - transform.position;
            direction.y = 0f;
            if (direction.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(direction);
        }
        private bool CanAttack => !_body.IsSevered(BodyZone.ArmLeft) || !_body.IsSevered(BodyZone.ArmRight);

        private float DistanceToTarget()
        {
            var delta = _target.transform.position - transform.position;
            delta.y = 0;
            return delta.magnitude;
        }

        /// <summary>Close enough in height to swipe at (not on another floor).</summary>
        private bool TargetOnSameLevel => Mathf.Abs(_target.transform.position.y - transform.position.y) <= attackHeight;

        /// <summary>
        /// The scurry point is usually inside the vent the slasher escapes into, so it counts as gone once it is
        /// near, or once the walls stop it getting any closer.
        /// </summary>
        private bool ScurryFinished(float dt)
        {
            var toPoint = _scurryPoint - transform.position;
            toPoint.y = 0;
            if (toPoint.magnitude <= ScurryArrivalDistance) return true;

            _scurryCheckTimer -= dt;
            if (_scurryCheckTimer > 0f) return false;
            var stuck = (transform.position - _scurryCheckPosition).sqrMagnitude < ScurryStuckDistance * ScurryStuckDistance;
            _scurryCheckTimer = ScurryStuckTime;
            _scurryCheckPosition = transform.position;
            return stuck;
        }

        /// <summary>Headless on both legs: every decision it makes is to rage (ActionDecideSlasher's isMissingHead checks).</summary>
        private bool Headless => _body.IsSevered(BodyZone.Head) && !_crawling;

        private void Enter(State state)
        {
            // Whatever it would do next, a headless slasher on its feet rages instead.
            if (Headless && state is State.Idle or State.Chase or State.Attack or State.Strafe or State.Retreat or State.Wait) state = State.Rage;
            // Its swing over (or cut short), the attack slot goes back for the next necromorph.
            if (_state is State.Attack or State.Rage && state is not (State.Attack or State.Rage)) AttackSlots.Free(this);
            // Raging is an attack too: with no slot free it stands a moment and tries again.
            if (state == State.Rage && !AttackSlots.TryTake(this))
            {
                _state = State.RagePause;
                _ragePauseLeft = RageSlotRetry;
                _animator.Play(SlasherRig.Clips.CombatIdle, 0.15f);
                return;
            }
            _state = state;
            _rootTravelled = 0f;
            switch (state)
            {
                case State.Retreat:
                    _retreatPhase = RetreatPhase.Into;
                    if (!_retreatStands || !_animator.Play(SlasherRig.Clips.IdleToCombatRetreat, 0.1f, restart: true))
                        BeginRetreatHop();
                    break;
                case State.Wait:
                    _animator.Play(_crawling ? SlasherRig.Clips.CrawlIdle : SlasherRig.Clips.Idle, 0.2f);
                    break;
                case State.Strafe:
                    _strafeLeft = Random.value < 0.5f;
                    _strafeOnce = HasTarget && DistanceToTarget() <= StrafeCombatRange &&
                                  _animator.Set.IndexOf(SlasherRig.Clips.StrafeLeftCombat) >= 0;
                    _animator.Play(_strafeOnce
                        ? _strafeLeft ? SlasherRig.Clips.StrafeLeftCombat : SlasherRig.Clips.StrafeRightCombat
                        : _strafeLeft ? SlasherRig.Clips.StrafeLeft : SlasherRig.Clips.StrafeRight, 0.15f, restart: true);
                    break;
                case State.Rage:
                    _animator.Play(SlasherRig.Clips.HeadlessRageIntro, 0.1f, restart: true);
                    _rageHeading = transform.forward;
                    _rageClipTime = 0f;
                    _rageWasInWindow = false;
                    break;
                case State.RagePause:
                    _ragePauseLeft = RagePauseTime;
                    _animator.Play(SlasherRig.Clips.CombatIdle, 0.15f);
                    break;
                case State.Idle:
                    _animator.Play(_crawling ? SlasherRig.Clips.CrawlIdle : SlasherRig.Clips.Idle, 0.2f);
                    break;
                case State.PlayDead:
                    _animator.Play(SlasherRig.Clips.PlayDead, 0f, restart: true);
                    break;
                case State.Chase:
                    _runCheckIn = RunCheckSeconds;
                    _running = ShouldRun();
                    _animator.Play(ChaseClip(), 0.2f);
                    if (!_noticedTarget)
                    {
                        _noticedTarget = true;
                        _sounds?.PlayAttached(SlasherRig.Sounds.Charge, transform);
                    }
                    break;
                case State.Scurry:
                    _animator.Play(_crawling ? SlasherRig.Clips.Crawl : ScurryClip(), 0.2f);
                    break;
                case State.Spawn:
                    _animator.Play(_spawnClips[0], 0f, restart: true);
                    break;
                case State.IntoVent:
                    _controller.enabled = false;
                    _ventFrom = transform.position;
                    _ventTime = 0f;
                    var into = _scurryPoint - transform.position;
                    into.y = 0f;
                    if (into.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(into);
                    // Slides through the vent opening, half a metre past its locator, while it dives.
                    _ventTo = new Vector3(_scurryPoint.x, transform.position.y, _scurryPoint.z) +
                              (into.sqrMagnitude > 1e-4f ? into.normalized * 0.5f : Vector3.zero);
                    var dive = _animator.Set.IndexOf(SlasherRig.Clips.ScurryEnterGrate);
                    _ventDuration = dive >= 0 ? _animator.Set.LengthOf(dive) / _body.ClipRate : 0.5f;
                    if (dive >= 0) _animator.Play(SlasherRig.Clips.ScurryEnterGrate, 0.05f, restart: true);
                    break;
                case State.Attack:
                    _attackLanded = false;
                    _animator.Play(AttackClip(), 0.1f, restart: true);
                    _sounds?.PlayAttached(SlasherRig.Sounds.Attack, transform);
                    break;
            }
        }

        /// <summary>
        /// The scurry run's speed this frame: its root motion over the frame, as ActionScurry::update hands
        /// aiFollowPoint. Clips without root motion (crawling, the normal run as a fallback) use their move speed.
        /// </summary>
        private float ScurrySpeed(float dt)
        {
            var travelled = CurrentRootMotion();
            var step = travelled - _rootTravelled;
            _rootTravelled = travelled;
            if (travelled <= 0f || dt <= 0f) return _crawling ? crawlSpeed : runSpeed;
            return Mathf.Max(0f, step) / dt * ScurryRootMotionScale;
        }

        /// <summary>
        /// ActionDecideSlasher::onEndAttack: half the time it sidesteps for 2 s, else it backs off. On one leg it can
        /// do neither and comes on again.
        /// </summary>
        private void AfterAttack()
        {
            if (_crawling || !HasTarget)
            {
                if (HasTarget && !TargetAlive) WaitTurn();
                else Enter(HasTarget ? State.Chase : State.Idle);
                return;
            }
            if (Random.value < StrafeAfterAttackChance) StartStrafe(StrafeAfterAttackTime);
            else StartRetreat(Random.value < SlasherRetreatChance);
        }

        /// <summary>
        /// ActionDecideSlasher::resume once a move is over: after Isaac again while he lives. Over his body it can't
        /// attack (canAttack), so within reach it does as after a swing, and further off it waits as for its turn.
        /// </summary>
        private void NextMove()
        {
            if (!HasTarget) Enter(State.Idle);
            else if (TargetAlive) Enter(State.Chase);
            else if (DistanceToTarget() <= attackRange && TargetOnSameLevel && CanSee(_target.transform.position)) AfterAttack();
            else WaitTurn();
        }

        private void StartStrafe(float seconds)
        {
            _strafeTimeLeft = seconds;
            Enter(State.Strafe);
        }

        /// <summary>startRetreat: the slasher's own retreat stands its ground a while afterwards; the plain one doesn't.</summary>
        private void StartRetreat(bool stand)
        {
            _retreatStands = stand;
            Enter(State.Retreat);
        }

        /// <summary>
        /// In reach but both attack slots are taken (canAttack false in ActionDecideSlasher::resume): in sight it
        /// sidesteps, out of sight it idles or (startIdle's variation) sidesteps or backs off.
        /// </summary>
        private void WaitTurn()
        {
            if (_crawling)
            {
                _waitLeft = CrawlWaitIdleTime;
                Enter(State.Wait);
                return;
            }
            if (CanSee(_target.transform.position))
            {
                StartStrafe(WaitStrafeTime);
                return;
            }
            if (Random.value < IdleVariationChance)
            {
                if (Random.value < IdleStrafeChance) StartStrafe(WaitStrafeTime);
                else StartRetreat(stand: true);
                return;
            }
            _waitLeft = WaitIdleTime;
            Enter(State.Wait);
        }

        private void BeginRetreatHop()
        {
            _retreatPhase = RetreatPhase.Back;
            _retreatLeft = RetreatTime;
            _animator.Play(SlasherRig.Clips.CombatRetreat, 0.1f, restart: true);
        }

        /// <summary>
        /// ActionRetreatSlasher::update / onAnimEnd: into the retreat, the backward hop facing Isaac, then (the slasher's
        /// own retreat) COMBAT_IDLE for its while and COMBAT_IDLE_TO_STANDING_IDLE, then back to deciding.
        /// </summary>
        private void UpdateRetreat(float dt)
        {
            switch (_retreatPhase)
            {
                case RetreatPhase.Into:
                    ApplyGravity(dt);
                    if (HasTarget) FaceTowards(_target.transform.position, dt);
                    if (_animator.IsFinished) BeginRetreatHop();
                    break;
                case RetreatPhase.Back:
                    if (HasTarget) FaceTowards(_target.transform.position, dt);
                    _retreatLeft -= dt;
                    var away = HasTarget ? transform.position - _target.transform.position : -transform.forward;
                    away.y = 0f;
                    away = away.sqrMagnitude > 1e-4f ? away.normalized : -transform.forward;
                    _verticalSpeed = _controller.isGrounded ? -1f : _verticalSpeed - gravity * dt;
                    _controller.Move((away * RetreatSpeed + Vector3.up * _verticalSpeed) * dt);
                    if (_retreatLeft > 0f) break;
                    if (!_retreatStands)
                    {
                        NextMove();
                        break;
                    }
                    _retreatPhase = RetreatPhase.Stand;
                    _retreatLeft = Random.Range(CombatIdleMin, CombatIdleMax);
                    _animator.Play(SlasherRig.Clips.CombatIdle, 0.15f);
                    break;
                case RetreatPhase.Stand:
                    ApplyGravity(dt);
                    _retreatLeft -= dt;
                    if (_retreatLeft > 0f) break;
                    _retreatPhase = RetreatPhase.ToIdle;
                    if (!_animator.Play(SlasherRig.Clips.CombatIdleToStandingIdle, 0.15f, restart: true))
                        NextMove();
                    break;
                case RetreatPhase.ToIdle:
                    ApplyGravity(dt);
                    if (_animator.IsFinished) NextMove();
                    break;
            }
        }

        /// <summary>
        /// ActionStrafe::update: steps sideways as far as the clip's offset node carries it, turning to face Isaac.
        /// The looping strafe ends after its time; the combat step at the clip's end.
        /// </summary>
        private void UpdateStrafe(float dt)
        {
            _strafeTimeLeft -= dt;
            if (!HasTarget || (_strafeOnce ? _animator.IsFinished : _strafeTimeLeft <= 0f))
            {
                NextMove();
                return;
            }
            FaceTowards(_target.transform.position, dt);
            var step = StepAlong(sideways: true, dt, fallbackSpeed: 1.33f);
            var side = _strafeLeft ? -transform.right : transform.right;
            _verticalSpeed = _controller.isGrounded ? -1f : _verticalSpeed - gravity * dt;
            _controller.Move(side * step + Vector3.up * (_verticalSpeed * dt));
        }

        /// <summary>
        /// ai::ActionHeadlessRage: the intro roots it; the loop carries it on its own stride towards a heading picked
        /// at random each lap. Any swipe in the loop's damage window that finds Isaac in front of it hurts him; then it
        /// stands for a while (COMBAT_IDLE) and rages again.
        /// </summary>
        private void UpdateRage(float dt)
        {
            if (_animator.CurrentClip == SlasherRig.Clips.HeadlessRageIntro)
            {
                ApplyGravity(dt);
                if (!_animator.IsFinished) return;
                _animator.Play(SlasherRig.Clips.HeadlessRageLoop, 0.1f, restart: true);
                _rootTravelled = 0f;
                _rageClipTime = 0f;
                return;
            }

            // A new lap (the clip time counts on across loops): a new way to lurch (onAnimEnd's random level direction).
            var loop = _animator.Set.IndexOf(SlasherRig.Clips.HeadlessRageLoop);
            var lapLength = loop >= 0 ? Mathf.Max(0.1f, _animator.Set.LengthOf(loop)) : 3f;
            if (Mathf.Floor(_animator.ClipTime / lapLength) > Mathf.Floor(_rageClipTime / lapLength))
            {
                var angle = Random.Range(0f, Mathf.PI * 2f);
                _rageHeading = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            }
            _rageClipTime = _animator.ClipTime;

            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(_rageHeading), RageTurnSpeed * dt);
            var step = StepAlong(sideways: false, dt, RageFallbackSpeed);
            _verticalSpeed = _controller.isGrounded ? -1f : _verticalSpeed - gravity * dt;
            _controller.Move(transform.forward * step + Vector3.up * (_verticalSpeed * dt));

            // The swipes themselves land on the clip's deal_damage triggers (OnAnimationTrigger).
        }

        /// <summary>
        /// A rage swipe (ActionAttack::onDealDamageTrigger): the rage clips mark each swipe with a "deal_damage:N"
        /// trigger instead of a damage window, six a lap in the loop and two in the intro. N is read as the swipe's
        /// full arc in degrees (the decompiler lost which check it feeds; 90 for a jab up to 200 for the spin). Isaac
        /// in reach and inside that arc is hit, then it stands a while (onDealDamageTriggerSuccessful).
        /// </summary>
        private void OnRageSwipe(string id)
        {
            var arc = RageSwipeArc;
            var colon = id.IndexOf(':');
            if (colon >= 0 && float.TryParse(id.Substring(colon + 1), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var parsed) && parsed > 0f) arc = parsed;
            if (TryLandAttack(IsUber ? UberRageDamage : RageDamage, arc * 0.5f)) Enter(State.RagePause);
        }

        /// <summary>
        /// How far the current clip's offset node moved the slasher this frame (forward or sideways); a clip without
        /// one moves it at <paramref name="fallbackSpeed"/>. A lap's wrap-around counts as no step.
        /// </summary>
        private float StepAlong(bool sideways, float dt, float fallbackSpeed)
        {
            var definition = _animator.Set.DefinitionOf(_animator.Set.IndexOf(_animator.CurrentClip));
            if (_rootMotion == null || definition == null || !definition.UseOffset) return fallbackSpeed * dt;
            var travelled = Mathf.Abs(sideways ? _rootMotion.Sideways(definition, _animator.ClipTime) : _rootMotion.Forward(definition, _animator.ClipTime));
            var step = travelled - _rootTravelled;
            _rootTravelled = travelled;
            return Mathf.Max(0f, step);
        }

        /// <summary>How far the current clip's root motion has carried the slasher since it started (0 if none).</summary>
        private float CurrentRootMotion()
        {
            if (_rootMotion == null) return 0f;
            var definition = _animator.Set.DefinitionOf(_animator.Set.IndexOf(_animator.CurrentClip));
            return _rootMotion.Forward(definition, _animator.ClipTime);
        }

        /// <summary>The scurry run (AC_SCURRY_FORWARDS), or the normal run if the model lacks it.</summary>
        private string ScurryClip() =>
            _animator.Set.IndexOf(SlasherRig.Clips.ScurryForwards) >= 0 ? SlasherRig.Clips.ScurryForwards : SlasherRig.Clips.Run;

        private void EndSpawn(State next)
        {
            _spawnClips = null;
            _controller.enabled = true;
            Enter(next);
        }

        private string AttackClip()
        {
            // Swipe with an arm that's still attached, alternating when both are.
            var left = _nextAttackLeft ? !_body.IsSevered(BodyZone.ArmLeft) : _body.IsSevered(BodyZone.ArmRight);
            _nextAttackLeft = !_nextAttackLeft;
            if (_crawling) return left ? SlasherRig.Clips.CrawlAttackLeft : SlasherRig.Clips.CrawlAttackRight;
            return left ? SlasherRig.Clips.AttackLeft : SlasherRig.Clips.AttackRight;
        }

        /// <summary>The swipe can connect: inside the clip's damage window, or past the fallback point.</summary>
        private bool InDamageWindow()
        {
            var clip = _animator.Set.IndexOf(_animator.CurrentClip);
            var definition = _animator.Set.DefinitionOf(clip);
            if (definition != null && definition.TryGetWindow(SlasherRig.DamageWindow, out _))
                return _animator.IsInWindow(SlasherRig.DamageWindow);
            return _animator.NormalizedTime >= attackHitPoint;
        }

        /// <summary>Hits the target if it is in reach and in front. One hit per swipe; a miss can still connect later in the window.</summary>
        private bool TryLandAttack() => TryLandAttack(attackDamage);

        private bool TryLandAttack(float damage) => TryLandAttack(damage, attackArcDegrees);

        private bool TryLandAttack(float damage, float halfArcDegrees)
        {
            if (!TargetAlive) return false;
            var toTarget = _target.transform.position - transform.position;
            toTarget.y = 0;
            var reach = (_crawling ? crawlAttackRange : attackRange) + 0.4f;
            if (toTarget.magnitude > reach || !TargetOnSameLevel || Vector3.Angle(transform.forward, toTarget) > halfArcDegrees) return false;

            _attackLanded = true;
            var point = _target.transform.position + Vector3.up * 1.2f;
            _target.TakeHit(new HitInfo(damage, point, -toTarget.normalized, toTarget.normalized, null, Vector3.zero));
            return true;
        }

        private void Chase(float dt)
        {
            _runCheckIn -= dt;
            if (_runCheckIn <= 0f)
            {
                _runCheckIn = RunCheckSeconds;
                if (!_running && ShouldRun())
                {
                    _running = true;
                    _animator.Play(ChaseClip(), 0.2f);
                }
            }
            MoveTowards(_target.transform.position, dt, _crawling ? crawlSpeed : _running ? runSpeed : walkSpeed);
        }

        private bool ShouldRun() => !_crawling && HasTarget && DistanceToTarget() > RunBeyond;

        private string ChaseClip() =>
            _crawling ? SlasherRig.Clips.Crawl
            : _running || _animator.Set.IndexOf(SlasherRig.Clips.Walk) < 0 ? SlasherRig.Clips.Run
            : SlasherRig.Clips.Walk;

        private void MoveTowards(Vector3 destination, float dt, float speed)
        {
            var goal = _path.Steer(transform.position, destination, dt);
            var direction = goal - transform.position;
            direction.y = 0;
            if (direction.sqrMagnitude > 1e-4f) FaceTowards(goal, dt);

            var move = direction.sqrMagnitude > 1e-4f ? transform.forward * speed : Vector3.zero;
            _verticalSpeed = _controller.isGrounded ? -1f : _verticalSpeed - gravity * dt;
            _controller.Move((move + Vector3.up * _verticalSpeed) * dt);
        }

        /// <summary>Runs directly at <paramref name="destination"/>, no path finding.</summary>
        private void MoveStraight(Vector3 destination, float dt, float speed)
        {
            FaceTowards(destination, dt);
            _verticalSpeed = _controller.isGrounded ? -1f : _verticalSpeed - gravity * dt;
            _controller.Move((transform.forward * speed + Vector3.up * _verticalSpeed) * dt);
        }

        /// <summary>Nothing solid between the slasher and the point, at waist height.</summary>
        private bool CanSee(Vector3 point)
        {
            var from = transform.position + Vector3.up * 0.8f;
            var to = new Vector3(point.x, from.y, point.z);
            var span = to - from;
            var length = span.magnitude;
            if (length < 1e-3f) return true;
            // Stop short of the point itself: it is often just inside the vent's grille.
            return !Physics.SphereCast(from, 0.25f, span / length, out _, Mathf.Max(0f, length - 0.5f),
                GameLayers.EnemyObstacleMask, QueryTriggerInteraction.Ignore);
        }

        private void ApplyGravity(float dt)
        {
            _verticalSpeed = _controller.isGrounded ? -1f : _verticalSpeed - gravity * dt;
            _controller.Move(Vector3.up * (_verticalSpeed * dt));
        }

        private void FaceTowards(Vector3 point, float dt)
        {
            var direction = point - transform.position;
            direction.y = 0;
            if (direction.sqrMagnitude < 1e-4f) return;
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(direction), turnSpeed * dt);
        }

        private void UpdateAmbient(float dt)
        {
            if (_state is State.Attack or State.PlayDead or State.Grapple) return;
            _ambientTimer -= dt;
            if (_ambientTimer > 0) return;
            _ambientTimer = Random.Range(ambientInterval.x, ambientInterval.y);
            _sounds?.PlayAttached(SlasherRig.Sounds.Ambient, transform);
        }

        private void OnDamaged(BodyZone zone, float damage)
        {
            if (_state == State.PlayDead)
            {
                // Hurting a corpse that is only playing dead gets it up (ActionPlayDead::onEvent).
                if (!_body.IsDead) GetUp();
                return;
            }
            if (_state is State.Spawn or State.IntoVent or State.Scurry or State.Grapple) return;
            if (_state == State.Idle) Enter(State.Chase);
            // GameObjectNecromorph::aiSuppressHitReaction: a slasher has no limit on its reactions (Tweaks 0x9a4 and 0x9a8
            // are -1), and neither its swings nor its headless rage ignore hits, so every hit staggers it afresh.
            if (FallingOnLeg) return;

            _state = State.React;
            _fallReaction = false;
            // ai::ActionDamageReaction::start: its damage sound plays as a reaction starts, not on every hit (sound flag 0x20).
            _sounds?.PlayAttached(SlasherRig.Sounds.Damaged, transform);
            // On the floor it jerks with the clip for a lost head: the original has no other for a crawling hit.
            var clip = _crawling ? SlasherRig.Clips.CrawlSeverHead : zone switch
            {
                BodyZone.LegLeft => SlasherRig.Clips.HitLegLeft,
                BodyZone.LegRight => SlasherRig.Clips.HitLegRight,
                _ => SlasherRig.Clips.HitTorso,
            };
            _animator.Play(clip, 0.1f, restart: true);
        }

        private bool FallingOnLeg => _state == State.React && _fallReaction &&
                                     _body.LastSource is not (DamageSource.Explosion or DamageSource.ExplosiveCan);

        private void OnSevered(BodyZone zone)
        {
            if (_state == State.IntoVent) return;
            if (_state == State.Grapple)
            {
                // Grappling it shrugs off losses (its left arm goes in his escape) unless one finishes it; a lost
                // leg brings it down once the grapple is over (EndGrapple).
                if (LostTooMuch) _body.Kill();
                return;
            }
            if (_state == State.Spawn) EndSpawn(State.Chase);
            if (_state == State.Scurry)
            {
                // Keeps running for the vent unless this finishes it.
                if (LostTooMuch) _body.Kill();
                return;
            }
            if (zone == BodyZone.Head) _sounds?.PlayAttached(SlasherRig.Sounds.Headless, transform);
            if (LostTooMuch)
            {
                _body.Kill();
                return;
            }

            // One leg is enough to bring it down (GameObjectSlasher::isMissingLegs).
            if ((_body.IsSevered(BodyZone.LegLeft) || _body.IsSevered(BodyZone.LegRight)) && !_crawling)
            {
                _crawling = true;
                // The hit that took it has just staggered it, sound and all.
                if (_state != State.React) _sounds?.PlayAttached(SlasherRig.Sounds.Damaged, transform);
                _state = State.React;
                _fallReaction = true;
                _animator.Play(SlasherRig.Clips.StandToCrawl, 0.1f, restart: true);
                return;
            }

            var clip = zone switch
            {
                BodyZone.ArmLeft => _crawling ? SlasherRig.Clips.CrawlSeverArmLeft : SlasherRig.Clips.SeverArmLeft,
                BodyZone.ArmRight => _crawling ? SlasherRig.Clips.CrawlSeverArmRight : SlasherRig.Clips.SeverArmRight,
                BodyZone.Head => _crawling ? SlasherRig.Clips.CrawlSeverHead : SlasherRig.Clips.SeverHead,
                // Already crawling: a second leg changes nothing.
                _ => null,
            };
            if (clip == null || FallingOnLeg) return;
            _state = State.React;
            _fallReaction = false;
            _animator.Play(clip, 0.1f, restart: true);
        }

        private void OnDied()
        {
            var wasGrappling = _state == State.Grapple;
            AttackSlots.Free(this);
            _state = State.Dead;
            if (wasGrappling) _playerGrapple?.Release(this);
            if (_stasis != null) _stasis.End();
            _animator.Speed = _body.ClipRate;
            _sounds?.PlayAttached(SlasherRig.Sounds.Death, transform);
            _animator.Play(_crawling ? SlasherRig.Clips.CrawlDeath : SlasherRig.Clips.Death, 0.1f, restart: true);
            _controller.enabled = false;
            Died?.Invoke(this);
        }
    }
}
