using DeadSpace.Animation;
using DeadSpace.Audio;
using DeadSpace.Gameplay.Combat;
using DeadSpace.Gameplay.Effects;
using DeadSpace.Gameplay.Navigation;
using DeadSpace.Gameplay.Player;
using UnityEngine;

namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>
    /// The exploder (GameObjectExploder, ai::ActionDecideExploder). It lumbers after Isaac carrying a sack of
    /// explosive on its left arm; in reach (2 m, Tweaks 0x6a4) it slams the sack down, going up with it if it lands
    /// (ActionAttackExploder). A hit on the sack sets it off wherever it stands, hurting whatever is near, other
    /// necromorphs included. Without the sack it swings its other arms (ATTACK_NON_EXPLODING_ARM for 50, or 40% of the
    /// time the gimp arm for 20; 75 and 30 for an uber, 0x6b0-0x6d0). Losing its one leg brings it down to crawl.
    /// It dies when its body is gone, or when it has neither the sack nor its arm, or no sack and no leg
    /// (GameObjectExploder::isAlive).
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class ExploderBrain : MonoBehaviour, IStompable
    {
        // ActionDecideExploder::startChasePlayer: each clip's own travel (1.162, 1.779, 0.614 m/s in exploder.m3g) times
        // 1.5 (Tweaks 0x658, 0x660, 0x65c).
        [SerializeField] private float walkSpeed = 1.743f;
        [SerializeField] private float runSpeed = 2.668f;
        [SerializeField] private float crawlSpeed = 0.922f;
        [SerializeField] private float turnSpeed = 240f;
        [SerializeField] private float aggroRange = 20f;
        [SerializeField] private float gravity = 20f;
        [SerializeField] private Vector2 ambientInterval = new(3f, 7f);

        // ActionChasePlayer: it runs if he is farther off than this (0x68c) as a chase starts, or at one of the looks it
        // takes every 4 s; once running it runs until the chase ends, however near he gets.
        private const float RunBeyond = 8f, RunCheckSeconds = 4f;
        private bool _running;
        private float _runCheckIn;

        private const float AttackRange = 2f;
        private const float CrawlAttackRange = 1.4f;
        private const float AttackArcDegrees = 75f;
        private const float GimpArmChance = 0.4f;
        private const float AttackHitPoint = 0.5f;
        // HitEvent::initExplosion from GameObjectExploder::explode: 100 at the sack, 2.5 m across (Tweaks 0x6d4).
        private const float BlastDamage = 100f;
        private const float BlastRadius = 2.5f;

        private enum State { Idle, Chase, Attack, React, Spawn, Dead }

        private CharacterAnimator _animator;
        private NecromorphBody _body;
        private PathFollower _path;
        private PlayerHealth _target;
        private CharacterController _controller;
        private SoundPlayer _sounds;
        private ParticleEffects _effects;
        private Stasis _stasis;
        private Transform _sack;
        private State _state;
        private bool _crawling;
        private bool _exploded;
        private bool _attackLanded;
        private bool _sackAttack;
        private float _attackDamage;
        private float _verticalSpeed;
        private float _ambientTimer;

        public bool IsUber { get; set; }
        public bool IsDead => _state == State.Dead;

        /// <summary>Down on the ground and alive (GameObjectExploder::isStompable: its leg gone).</summary>
        public bool IsStompable => _crawling && _state != State.Dead;

        public event System.Action<ExploderBrain> Died;

        private bool HasSack => !_body.IsSevered(BodyZone.ArmLeft) && !_exploded;

        public void Initialize(CharacterAnimator animator, NecromorphBody body, PathFollower path, PlayerHealth target,
            SoundPlayer sounds, ParticleEffects effects)
        {
            _animator = animator;
            _body = body;
            _path = path;
            _target = target;
            _sounds = sounds;
            _effects = effects;
            _controller = GetComponent<CharacterController>();
            _stasis = GetComponent<Stasis>();
            if (_stasis != null) _stasis.CanApply = () => _state != State.Dead;
            _sack = FindDeep(animator.transform, ExploderRig.SackNode);
            _ambientTimer = Random.Range(ambientInterval.x, ambientInterval.y);
            _body.Damaged += OnDamaged;
            _body.Severed += OnSevered;
            _body.LimbDropped += OnLimbDropped;
            _body.Died += OnDied;
            Enter(State.Idle);
        }

        private void OnDestroy()
        {
            AttackSlots.Free(this);
            if (_body == null) return;
            _body.Damaged -= OnDamaged;
            _body.Severed -= OnSevered;
            _body.LimbDropped -= OnLimbDropped;
            _body.Died -= OnDied;
        }

        /// <summary>The sack cut off lies as a live explosive (GameObjectLimb, flag 0x244).</summary>
        private void OnLimbDropped(BodyZone zone, SeveredLimb limb)
        {
            if (zone != BodyZone.ArmLeft) return;
            var sounds = _sounds;
            var effects = _effects;
            limb.MakeExplosive(centre => SackBlast(centre, sounds, effects));
        }

        /// <summary>
        /// GameObjectLimb::explode: the sack goes up where it lies, 2.5 m across for 100 (Tweaks 0xda8, 0xdac), hitting
        /// everything in range, Isaac and necromorphs alike.
        /// </summary>
        private static void SackBlast(Vector3 centre, SoundPlayer sounds, ParticleEffects effects)
        {
            sounds?.Play(ExploderRig.Sounds.Explode, centre, priority: true);
            effects?.Play(ParticleEffects.ExploderExplosion, centre, Vector3.up);
            Combat.RangeHit.Explode(centre, BlastRadius, BlastDamage, DamageSource.Explosion, GameLayers.EnemyObstacleMask, null);
        }

        /// <summary>Comes up out of a floor vent (SPAWN_FLOOR), then hunts the player.</summary>
        public void PlaySpawn(string clip)
        {
            if (_state == State.Dead || _animator.Set.IndexOf(clip) < 0) return;
            _controller.enabled = false;
            _state = State.Spawn;
            _animator.Play(clip, 0f, restart: true);
        }

        private void Update()
        {
            if (_animator == null || _state == State.Dead) return;
            var timeScale = _stasis != null ? _stasis.TimeScale : 1f;
            _animator.Speed = timeScale * _body.ClipRate;
            var dt = Time.deltaTime * timeScale;
            UpdateAmbient(dt);
            if (_state != State.Attack) AttackSlots.Free(this);

            switch (_state)
            {
                case State.Idle:
                    ApplyGravity(dt);
                    if (TargetAlive && Distance() < aggroRange) Enter(State.Chase);
                    break;
                case State.Chase:
                    if (!HasTarget)
                    {
                        Enter(State.Idle);
                        break;
                    }
                    if (Distance() <= (_crawling ? CrawlAttackRange : AttackRange) && OnSameLevel)
                    {
                        if (!TargetAlive)
                        {
                            Enter(State.Idle);
                            break;
                        }
                        // Its slam is an attack (ActionAttackExploder, melee slot): with no slot free it holds its
                        // ground facing Isaac until its turn comes.
                        if (AttackSlots.TryTake(this)) Enter(State.Attack);
                        else
                        {
                            ApplyGravity(dt);
                            FaceTowards(_target.transform.position, dt);
                        }
                    }
                    else
                    {
                        UpdateRun(dt);
                        MoveTowards(_target.transform.position, dt);
                    }
                    break;
                case State.Attack:
                    ApplyGravity(dt);
                    FaceTowards(_target.transform.position, dt);
                    if (!_attackLanded && InDamageWindow()) LandAttack();
                    if (_state == State.Attack && _animator.IsFinished) Enter(TargetAlive ? State.Chase : State.Idle);
                    break;
                case State.React:
                    ApplyGravity(dt);
                    if (_animator.IsFinished) Enter(TargetAlive ? State.Chase : State.Idle);
                    break;
                case State.Spawn:
                    if (!_animator.IsFinished) break;
                    _controller.enabled = true;
                    Enter(State.Chase);
                    break;
            }
        }

        private void Enter(State state)
        {
            _state = state;
            switch (state)
            {
                case State.Idle:
                    _animator.Play(_crawling ? ExploderRig.Clips.CrawlIdle : ExploderRig.Clips.Idle, 0.2f);
                    break;
                case State.Chase:
                    _runCheckIn = RunCheckSeconds;
                    _running = ShouldRun();
                    _animator.Play(ChaseClip(), 0.2f);
                    break;
                case State.Attack:
                    _attackLanded = false;
                    _sackAttack = HasSack;
                    string clip;
                    if (_sackAttack) clip = _crawling ? ExploderRig.Clips.AttackSackCrawling : ExploderRig.Clips.AttackSack;
                    else if (!_body.IsSevered(BodyZone.ArmRight) && Random.value >= GimpArmChance)
                    {
                        clip = ExploderRig.Clips.AttackArm;
                        _attackDamage = IsUber ? 75f : 50f;
                    }
                    else
                    {
                        clip = ExploderRig.Clips.AttackGimpArm;
                        _attackDamage = IsUber ? 30f : 20f;
                    }
                    _animator.Play(clip, 0.1f, restart: true);
                    _sounds?.PlayAttached(ExploderRig.Sounds.Attack, transform);
                    break;
            }
        }

        private void LandAttack()
        {
            _attackLanded = true;
            if (!TargetAlive) return;
            var toTarget = _target.transform.position - transform.position;
            toTarget.y = 0f;
            if (toTarget.magnitude > AttackRange + 0.4f || Vector3.Angle(transform.forward, toTarget) > AttackArcDegrees) return;
            // ActionAttackExploder::onDealDamageTriggerSuccessful: the sack goes off only when the swing's attack
            // zone meets Isaac (ActionAttack::dealDamageWithAttackZones); a miss leaves it in the exploder's hand.
            if (_sackAttack)
            {
                Explode();
                return;
            }
            var direction = toTarget.normalized;
            _target.TakeHit(new HitInfo(_attackDamage, _target.transform.position + Vector3.up * 1.2f, -direction, direction, null, Vector3.zero));
        }

        private bool InDamageWindow()
        {
            var definition = _animator.Set.DefinitionOf(_animator.Set.IndexOf(_animator.CurrentClip));
            if (definition != null && definition.TryGetWindow(ExploderRig.DamageWindow, out _))
                return _animator.IsInWindow(ExploderRig.DamageWindow);
            return _animator.NormalizedTime >= AttackHitPoint;
        }

        /// <summary>
        /// GameObjectExploder::explode: the sack bursts at its hand (exploder_explosion_24). Everything within 2.5 m
        /// that the blast can see is hit for 100 (Tweaks 0x6c8, 0x6d4); the exploder dies of it.
        /// </summary>
        private void Explode()
        {
            if (_exploded) return;
            _exploded = true;
            var centre = _sack != null ? _sack.position : transform.position + Vector3.up;
            _sounds?.Play(ExploderRig.Sounds.Explode, centre, priority: true);
            _effects?.Play(ParticleEffects.ExploderExplosion, centre, Vector3.up);
            _body.SetZoneVisible(BodyZone.ArmLeft, false);

            // GameObject::onHitRange: Isaac takes the whole of it, a necromorph each of its parts in range, less
            // further out; the exploder's own blast spares it (it dies of it anyway).
            Combat.RangeHit.Explode(centre, BlastRadius, BlastDamage, DamageSource.Explosion, GameLayers.EnemyObstacleMask, _body);
            if (!_body.IsDead) _body.Kill();
        }

        private void OnDamaged(BodyZone zone, float damage)
        {
            if (_state is State.Dead) return;
            // GameObjectExploder::onDamageReceived: a blast on that arm, or any hit on the sack itself, sets it off where
            // it hangs; a hit further up the arm cuts it loose (below). Something thrown into the arm sets it off too.
            if (zone == BodyZone.ArmLeft && HasSack && (_body.LastHitVolatile ||
                _body.LastSource is DamageSource.Explosion or DamageSource.ExplosiveCan or DamageSource.Kinesis))
            {
                Explode();
                return;
            }
            if (_state is State.Spawn) return;
            if (_state == State.Idle) Enter(State.Chase);
            // Every hit staggers it afresh, mid-swing too: no limit on its reactions (Tweaks 0x98c, 0x990: -1).
            _sounds?.PlayAttached(ExploderRig.Sounds.Hit, transform);
            _state = State.React;
            _animator.Play(_crawling ? ExploderRig.Clips.HitCrawling : ExploderRig.Clips.HitTorso, 0.1f, restart: true);
        }

        private void OnSevered(BodyZone zone)
        {
            if (_state == State.Dead) return;
            if (LostTooMuch)
            {
                _body.Kill();
                return;
            }
            // The sack cut off (it falls as a live explosive): the arm's amputation, and on it fights without it.
            if (zone == BodyZone.ArmLeft && !_crawling && _state != State.Spawn)
            {
                _state = State.React;
                _animator.Play(ExploderRig.Clips.SeverSack, 0.1f, restart: true);
                return;
            }
            if (zone == BodyZone.LegLeft && !_crawling)
            {
                _crawling = true;
                if (_state == State.Spawn) _controller.enabled = true;
                _state = State.React;
                _animator.Play(ExploderRig.Clips.SeverLeg, 0.1f, restart: true);
            }
        }

        /// <summary>GameObjectExploder::isAlive: the sack or the arm, and the sack or the leg.</summary>
        private bool LostTooMuch =>
            !HasSack && (_body.IsSevered(BodyZone.ArmRight) || _body.IsSevered(BodyZone.LegLeft));

        private void OnDied()
        {
            AttackSlots.Free(this);
            // A dead exploder's sack still goes off when shot (DismembermentComponent::onHit), not by stasis nor by a
            // blast.
            if (HasSack)
            {
                _body.KeepHittableAfterDeath(BodyZone.ArmLeft);
                _body.HitAfterDeath += (_, hit) => { if (hit.Source is not (DamageSource.None or DamageSource.Explosion or DamageSource.ExplosiveCan)) Explode(); };
            }
            _state = State.Dead;
            if (_stasis != null) _stasis.End();
            _animator.Speed = _body.ClipRate;
            _sounds?.PlayAttached(ExploderRig.Sounds.Death, transform);
            _animator.Play(_crawling ? ExploderRig.Clips.CrawlDeath : ExploderRig.Clips.Death, 0.1f, restart: true);
            _controller.enabled = false;
            Died?.Invoke(this);
        }

        private bool TargetAlive => _target != null && !_target.IsDead;

        /// <summary>
        /// Someone to go for, dead or alive: a chase under way runs on to Isaac's body, and only then does it
        /// stand idle (ActionDecideExploder::resume).
        /// </summary>
        private bool HasTarget => _target != null;

        private float Distance()
        {
            var d = _target.transform.position - transform.position;
            d.y = 0f;
            return d.magnitude;
        }

        private bool OnSameLevel => Mathf.Abs(_target.transform.position.y - transform.position.y) < 1.5f;

        /// <summary>Every 4 s of a chase, a walking one starts to run if he is far enough off (canRun: on its leg).</summary>
        private void UpdateRun(float dt)
        {
            _runCheckIn -= dt;
            if (_runCheckIn > 0f) return;
            _runCheckIn = RunCheckSeconds;
            if (_running || !ShouldRun()) return;
            _running = true;
            _animator.Play(ChaseClip(), 0.2f);
        }

        private bool ShouldRun() => !_crawling && HasTarget && Distance() > RunBeyond;

        private string ChaseClip() => _crawling ? ExploderRig.Clips.Crawl : _running ? ExploderRig.Clips.Run : ExploderRig.Clips.Walk;

        private void MoveTowards(Vector3 destination, float dt)
        {
            var goal = _path.Steer(transform.position, destination, dt);
            var direction = goal - transform.position;
            direction.y = 0f;
            if (direction.sqrMagnitude > 1e-4f) FaceTowards(goal, dt);
            var move = direction.sqrMagnitude > 1e-4f ? transform.forward * ((_crawling ? crawlSpeed : _running ? runSpeed : walkSpeed) * _body.ClipRate) : Vector3.zero; // its clips carry it, as fast as they play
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

        private void UpdateAmbient(float dt)
        {
            if (_state == State.Attack) return;
            _ambientTimer -= dt;
            if (_ambientTimer > 0f) return;
            _ambientTimer = Random.Range(ambientInterval.x, ambientInterval.y);
            _sounds?.PlayAttached(Random.value < 0.5f ? ExploderRig.Sounds.Idle : ExploderRig.Sounds.Muttering, transform);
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
