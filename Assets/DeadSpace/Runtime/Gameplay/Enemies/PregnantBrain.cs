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
    /// The pregnant (GameObjectPregnant, ai::ActionDecidePregnant). A heavy brute of a body carrying a belly full of
    /// swarm: it walks at Isaac and swings (30 a blow, 60 for an uber; Tweaks 0x730 / 0x734). A hit on the belly
    /// bursts it (HIT_STANDING_TORSO_SPAWN, GameObjectPregnant::startSpawning): twenty swarm creatures pour out, one every
    /// 200 ms, flung 5 m/s from the sack (0x70c-0x714), and it fights on. Having lost its left arm but kept the rest it
    /// may (30%, 0x738) burst itself (SUICIDE_SPAWN) and die. A lost leg brings it down to crawl; it dies when its torso
    /// is spent or both arms are gone (GameObjectPregnant::isAlive).
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class PregnantBrain : MonoBehaviour, IStompable
    {
        [SerializeField] private float walkSpeed = 1.2f;
        [SerializeField] private float crawlSpeed = 0.7f;
        [SerializeField] private float turnSpeed = 200f;
        [SerializeField] private float aggroRange = 20f;
        [SerializeField] private float gravity = 20f;

        private const float AttackRange = 2f;
        private const float AttackArcDegrees = 70f;
        private const float AttackHitPoint = 0.5f;
        private const float BellyRadius = 0.45f;
        private const int SwarmCount = 20;
        private const float SwarmInterval = 0.2f;
        private const float SwarmSpeed = 5f;
        private const float SuicideChance = 0.3f;
        private const float HitReactionCooldown = 1.5f;

        private enum State { Idle, Chase, Attack, React, Spawn, Suicide, Dead }

        private CharacterAnimator _animator;
        private NecromorphBody _body;
        private PathFollower _path;
        private PlayerHealth _target;
        private CharacterController _controller;
        private SoundPlayer _sounds;
        private Stasis _stasis;
        private Func<Vector3, Vector3, SwarmBrain> _spawnSwarm;
        private Transform _belly, _spawnPoint;
        private State _state;
        private bool _crawling;
        private bool _burst;
        private int _swarmLeft;
        private float _swarmIn;
        private bool _attackLanded;
        private float _verticalSpeed;
        private float _reactionCooldown;
        private float _ambientIn;
        private string[] _spawnClips;
        private int _spawnClip;

        public bool IsUber { get; set; }
        public bool IsDead => _state == State.Dead;
        public bool IsStompable => _crawling && _state != State.Dead;

        public void Initialize(CharacterAnimator animator, NecromorphBody body, PathFollower path, PlayerHealth target,
            SoundPlayer sounds, Func<Vector3, Vector3, SwarmBrain> spawnSwarm)
        {
            _animator = animator;
            _body = body;
            _path = path;
            _target = target;
            _sounds = sounds;
            _spawnSwarm = spawnSwarm;
            _controller = GetComponent<CharacterController>();
            _stasis = GetComponent<Stasis>();
            if (_stasis != null) _stasis.CanApply = () => _state != State.Dead;
            _belly = FindDeep(animator.transform, PregnantRig.BellyNode);
            _spawnPoint = FindDeep(animator.transform, PregnantRig.SpawnNode) ?? _belly;
            _ambientIn = Random.Range(3f, 8f);
            _body.Damaged += OnDamaged;
            _body.Severed += OnSevered;
            _body.Died += OnDied;
            Enter(State.Idle);
        }

        private void OnDestroy()
        {
            if (_body == null) return;
            _body.Damaged -= OnDamaged;
            _body.Severed -= OnSevered;
            _body.Died -= OnDied;
        }

        /// <summary>Drops in from a ceiling vent (SPAWN_VENT_ABOVE_FALLING, _LAND), then hunts.</summary>
        public void PlaySpawn(params string[] clips)
        {
            if (_state == State.Dead || clips.Length == 0) return;
            _spawnClips = clips;
            _spawnClip = 0;
            _controller.enabled = false;
            _state = State.Spawn;
            _animator.Play(clips[0], 0f, restart: true);
        }

        private void Update()
        {
            if (_animator == null || _state == State.Dead) return;
            var timeScale = _stasis != null ? _stasis.TimeScale : 1f;
            _animator.Speed = timeScale;
            var dt = Time.deltaTime * timeScale;
            _reactionCooldown -= dt;
            UpdateSwarm(dt);
            _ambientIn -= dt;
            if (_ambientIn <= 0f)
            {
                _ambientIn = Random.Range(4f, 9f);
                _sounds?.PlayAttached(Random.value < 0.3f ? PregnantRig.Sounds.Roar : PregnantRig.Sounds.Idle, transform);
            }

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
                    if (Distance() <= AttackRange && OnSameLevel) Enter(State.Attack);
                    else MoveTowards(_target.transform.position, dt);
                    break;
                case State.Attack:
                    ApplyGravity(dt);
                    FaceTowards(_target.transform.position, dt);
                    if (!_attackLanded && InDamageWindow()) LandAttack();
                    if (_animator.IsFinished) Enter(State.Chase);
                    break;
                case State.React:
                    ApplyGravity(dt);
                    if (_animator.IsFinished) AfterReaction();
                    break;
                case State.Suicide:
                    if (_animator.IsFinished || _animator.CurrentClip != PregnantRig.Clips.SuicideSpawn) _body.Kill();
                    break;
                case State.Spawn:
                    if (!_animator.IsFinished) break;
                    if (++_spawnClip < _spawnClips.Length) _animator.Play(_spawnClips[_spawnClip], 0.05f, restart: true);
                    else
                    {
                        _controller.enabled = true;
                        Enter(State.Chase);
                    }
                    break;
            }
        }

        private void Enter(State state)
        {
            _state = state;
            switch (state)
            {
                case State.Idle:
                    _animator.Play(_crawling ? PregnantRig.Clips.CrawlIdle : PregnantRig.Clips.Idle, 0.2f);
                    break;
                case State.Chase:
                    _animator.Play(_crawling ? PregnantRig.Clips.Crawl : PregnantRig.Clips.Walk, 0.2f);
                    break;
                case State.Attack:
                    _attackLanded = false;
                    string clip;
                    if (_crawling) clip = _body.IsSevered(BodyZone.ArmLeft) ? PregnantRig.Clips.CrawlAttackRight : PregnantRig.Clips.CrawlAttackLeft;
                    else clip = _body.IsSevered(BodyZone.ArmLeft) || Random.value < 0.5f ? PregnantRig.Clips.AttackRight : PregnantRig.Clips.AttackBoth;
                    if (!_crawling && _body.IsSevered(BodyZone.ArmRight)) clip = PregnantRig.Clips.AttackBoth;
                    _animator.Play(clip, 0.1f, restart: true);
                    _sounds?.PlayAttached(PregnantRig.Sounds.Attack, transform);
                    break;
            }
        }

        /// <summary>After a flinch: ActionDecidePregnant::resume may have it burst itself.</summary>
        private void AfterReaction()
        {
            if (!_burst && !_crawling && _body.IsSevered(BodyZone.ArmLeft) && !_body.IsSevered(BodyZone.ArmRight) &&
                Random.value < SuicideChance)
            {
                _state = State.Suicide;
                _animator.Play(PregnantRig.Clips.SuicideSpawn, 0.1f, restart: true);
                Burst();
                return;
            }
            Enter(State.Chase);
        }

        private void LandAttack()
        {
            _attackLanded = true;
            if (!TargetAlive) return;
            var toTarget = _target.transform.position - transform.position;
            toTarget.y = 0f;
            if (toTarget.magnitude > AttackRange + 0.4f || Vector3.Angle(transform.forward, toTarget) > AttackArcDegrees) return;
            var direction = toTarget.normalized;
            _target.TakeHit(new HitInfo(IsUber ? 60f : 30f, _target.transform.position + Vector3.up * 1.2f, -direction, direction, null, Vector3.zero));
        }

        private bool InDamageWindow()
        {
            var definition = _animator.Set.DefinitionOf(_animator.Set.IndexOf(_animator.CurrentClip));
            if (definition != null && definition.TryGetWindow(PregnantRig.DamageWindow, out _))
                return _animator.IsInWindow(PregnantRig.DamageWindow);
            return _animator.NormalizedTime >= AttackHitPoint;
        }

        // ---- the swarm ----

        /// <summary>The belly bursts: its swarm starts pouring out.</summary>
        private void Burst()
        {
            if (_burst) return;
            _burst = true;
            GameStats.ReportSacBurst();
            _swarmLeft = SwarmCount;
            _swarmIn = 0f;
            _sounds?.PlayAttached(PregnantRig.Sounds.Roar, transform);
        }

        private void UpdateSwarm(float dt)
        {
            if (_swarmLeft <= 0 || _spawnSwarm == null) return;
            _swarmIn -= dt;
            if (_swarmIn > 0f) return;
            _swarmIn = SwarmInterval;
            _swarmLeft--;
            var from = _spawnPoint != null ? _spawnPoint.position : transform.position + Vector3.up;
            // Out of the sack in a hemisphere about its front.
            var out_ = Quaternion.AngleAxis(Random.Range(-70f, 70f), Vector3.up) * transform.forward;
            var velocity = (out_ + Vector3.up * Random.Range(0.3f, 1f)).normalized * SwarmSpeed;
            _spawnSwarm(from, velocity);
        }

        // ---- hits ----

        private void OnDamaged(BodyZone zone, float damage)
        {
            if (_state is State.Dead or State.Spawn or State.Suicide) return;
            var onBelly = zone == BodyZone.Torso && _belly != null &&
                          (_body.LastHitPoint - _belly.position).sqrMagnitude < BellyRadius * BellyRadius;
            if (onBelly && !_burst && !_crawling)
            {
                Burst();
                _state = State.React;
                _animator.Play(PregnantRig.Clips.HitTorso, 0.1f, restart: true);
                return;
            }
            if (_state == State.Idle) Enter(State.Chase);
            if (_state is State.Attack or State.React || _reactionCooldown > 0f) return;
            _reactionCooldown = HitReactionCooldown;
            _sounds?.PlayAttached(PregnantRig.Sounds.Hit, transform);
            _state = State.React;
            var clip = _crawling ? PregnantRig.Clips.HitCrawling
                : zone is BodyZone.ArmLeft or BodyZone.LegLeft ? PregnantRig.Clips.HitLeft
                : zone is BodyZone.ArmRight or BodyZone.LegRight ? PregnantRig.Clips.HitRight
                : PregnantRig.Clips.HitHead;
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
                if (_state == State.Spawn) _controller.enabled = true;
                _state = State.React;
                _animator.Play(PregnantRig.Clips.SeverLegs, 0.1f, restart: true);
            }
            else if (_state is State.Chase or State.Idle or State.Attack)
            {
                _state = State.React;
                _animator.Play(zone == BodyZone.ArmLeft ? PregnantRig.Clips.HitLeft : PregnantRig.Clips.HitRight, 0.1f, restart: true);
            }
        }

        private void OnDied()
        {
            if (!_burst) GameStats.ReportPregnantKilledWhole();
            // Burst open (by itself or by a shot), whatever is still inside comes out as it falls.
            if (_burst)
                while (_swarmLeft > 0)
                {
                    _swarmIn = 0f;
                    UpdateSwarm(0f);
                }
            _state = State.Dead;
            if (_stasis != null) _stasis.End();
            _animator.Speed = 1f;
            _sounds?.PlayAttached(PregnantRig.Sounds.Death, transform);
            if (_animator.CurrentClip != PregnantRig.Clips.SuicideSpawn)
                _animator.Play(_crawling ? PregnantRig.Clips.CrawlDeath : PregnantRig.Clips.Death, 0.1f, restart: true);
            _controller.enabled = false;
        }

        // ---- movement ----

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
