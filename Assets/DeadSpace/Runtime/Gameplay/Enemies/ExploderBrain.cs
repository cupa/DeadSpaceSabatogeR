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
        // The walk and crawl are slow (the clips' foot travel); it doesn't run at Isaac like a slasher.
        [SerializeField] private float walkSpeed = 1.3f;
        [SerializeField] private float crawlSpeed = 0.8f;
        [SerializeField] private float turnSpeed = 240f;
        [SerializeField] private float aggroRange = 20f;
        [SerializeField] private float gravity = 20f;
        [SerializeField] private Vector2 ambientInterval = new(3f, 7f);

        private const float AttackRange = 2f;
        private const float CrawlAttackRange = 1.4f;
        private const float AttackArcDegrees = 75f;
        private const float GimpArmChance = 0.4f;
        private const float AttackHitPoint = 0.5f;
        // HitEvent::initExplosion from GameObjectExploder::explode: 100 at the sack, 2.5 m across (Tweaks 0x6d4).
        private const float BlastDamage = 100f;
        private const float BlastRadius = 2.5f;
        private const float HitReactionCooldown = 1.2f;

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
        private float _reactionCooldown;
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
            _animator.Speed = timeScale;
            var dt = Time.deltaTime * timeScale;
            _reactionCooldown -= dt;
            UpdateAmbient(dt);
            if (_state != State.Attack) AttackSlots.Free(this);

            switch (_state)
            {
                case State.Idle:
                    ApplyGravity(dt);
                    if (TargetAlive && Distance() < aggroRange) Enter(State.Chase);
                    break;
                case State.Chase:
                    if (!TargetAlive)
                    {
                        Enter(State.Idle);
                        break;
                    }
                    if (Distance() <= (_crawling ? CrawlAttackRange : AttackRange) && OnSameLevel)
                    {
                        // Its slam is an attack (ActionAttackExploder, melee slot): with no slot free it holds its
                        // ground facing Isaac until its turn comes.
                        if (AttackSlots.TryTake(this)) Enter(State.Attack);
                        else
                        {
                            ApplyGravity(dt);
                            FaceTowards(_target.transform.position, dt);
                        }
                    }
                    else MoveTowards(_target.transform.position, dt);
                    break;
                case State.Attack:
                    ApplyGravity(dt);
                    FaceTowards(_target.transform.position, dt);
                    if (!_attackLanded && InDamageWindow()) LandAttack();
                    if (_state == State.Attack && _animator.IsFinished) Enter(State.Chase);
                    break;
                case State.React:
                    ApplyGravity(dt);
                    if (_animator.IsFinished) Enter(State.Chase);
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
                    _animator.Play(_crawling ? ExploderRig.Clips.Crawl : ExploderRig.Clips.Walk, 0.2f);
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
            // GameObjectExploder::onDamageReceived: a blast, or something thrown into it, sets the sack off where it
            // hangs; anything else on the sack cuts it loose (below).
            if (zone == BodyZone.ArmLeft && HasSack &&
                _body.LastSource is DamageSource.Explosion or DamageSource.ExplosiveCan or DamageSource.Kinesis)
            {
                Explode();
                return;
            }
            if (_state is State.Spawn) return;
            if (_state == State.Idle) Enter(State.Chase);
            if (_state is State.Attack or State.React || _reactionCooldown > 0f) return;
            _reactionCooldown = HitReactionCooldown;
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
            // A dead exploder's sack still goes off when shot (DismembermentComponent::onHit), not by stasis.
            if (HasSack)
            {
                _body.KeepHittableAfterDeath(BodyZone.ArmLeft);
                _body.HitAfterDeath += (_, hit) => { if (hit.Source != DamageSource.None) Explode(); };
            }
            _state = State.Dead;
            if (_stasis != null) _stasis.End();
            _animator.Speed = 1f;
            _sounds?.PlayAttached(ExploderRig.Sounds.Death, transform);
            _animator.Play(_crawling ? ExploderRig.Clips.CrawlDeath : ExploderRig.Clips.Death, 0.1f, restart: true);
            _controller.enabled = false;
            Died?.Invoke(this);
        }

        private bool TargetAlive => _target != null && !_target.IsDead;

        private float Distance()
        {
            var d = _target.transform.position - transform.position;
            d.y = 0f;
            return d.magnitude;
        }

        private bool OnSameLevel => Mathf.Abs(_target.transform.position.y - transform.position.y) < 1.5f;

        private void MoveTowards(Vector3 destination, float dt)
        {
            var goal = _path.Steer(transform.position, destination, dt);
            var direction = goal - transform.position;
            direction.y = 0f;
            if (direction.sqrMagnitude > 1e-4f) FaceTowards(goal, dt);
            var move = direction.sqrMagnitude > 1e-4f ? transform.forward * (_crawling ? crawlSpeed : walkSpeed) : Vector3.zero;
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
