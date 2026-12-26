using DeadSpace.Animation;
using DeadSpace.Audio;
using DeadSpace.Gameplay.Combat;
using DeadSpace.Gameplay.Player;
using UnityEngine;

namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>
    /// A swarm creature (GameObjectSwarm, ai::ActionChasePlayerSwarm / ActionJumpSwarm / ActionGrappleSwarm). It scuttles
    /// along the floor on its run cycle (AC_RUN, started at a random point; it moves as far as the clip carries its
    /// locator_offset, Tweaks 0x760 = 1), held to the surface under it (snapToCurrentSurface). Every half second to a
    /// second it picks a new point within 2 m of Isaac while it can see him, otherwise of where it last saw him. Running
    /// off an edge it drops under gravity (ActionJumpSwarm). Once within 2.5 m of Isaac (0x774 = 6.25, squared) and in
    /// sight it leaps at him and clings on (<see cref="PlayerSwarm"/>). Any hit kills it; so does a stomp, or being torn
    /// off.
    /// </summary>
    public sealed class SwarmBrain : MonoBehaviour, IStompable, ISwarmling
    {
        private const float Gravity = 10f;
        private const float LeapRange = 2.5f;
        private const float LeapSeconds = 0.4f;
        // ActionChasePlayerSwarm: a new aim every 500-1000 ms, within 2 m of Isaac.
        private const float MinRetarget = 0.5f, MaxRetarget = 1f, AimSpread = 2f;
        private const float TurnDegreesPerSecond = 540f;
        // How far the floor may rise or fall away under a step before it counts as a wall or an edge.
        private const float SurfaceProbe = 0.6f, StepUp = 0.3f;
        private const float Radius = 0.12f;
        private const float FallbackRunSpeed = 2f;

        private enum State { Spawn, Rest, Run, Fall, Leap, Attached, Thrown, Dead }

        private CharacterAnimator _animator;
        private NecromorphBody _body;
        private PlayerHealth _target;
        private PlayerSwarm _swarm;
        private SoundPlayer _sounds;
        private Stasis _stasis;
        private State _state;
        private float _timer;
        private Vector3 _velocity;
        private Transform _slot;
        private Vector3 _leapFrom;
        private float _ambientIn;
        private float _runSpeed = FallbackRunSpeed;
        private Vector3 _lastSeen;
        private Vector3 _aim;
        private float _pace = 1f;

        public bool IsDead => _state == State.Dead;
        public bool IsAttached => _state == State.Attached;
        // GameObjectSwarm::isStompable: any that is alive.
        public bool IsStompable => _state != State.Dead;

        public event System.Action<SwarmBrain> Died;

        /// <summary>Any swarm creature died, however (SwarmGroup::removeSwarm, which also counts in Survival's combo).</summary>
        public static event System.Action AnyDied;

        /// <summary>Where its death bursts (set by the factory).</summary>
        public DeadSpace.Gameplay.Effects.ParticleEffects Effects { get; set; }

        /// <summary>It leapt at Isaac (ActionJumpSwarm).</summary>
        public event System.Action<SwarmBrain> Leapt;

        /// <param name="runSpeed">Metres a second its run cycle carries it (the clip's root motion); 0 for a default.</param>
        public void Initialize(CharacterAnimator animator, NecromorphBody body, PlayerHealth target, SoundPlayer sounds, float runSpeed = 0f)
        {
            if (runSpeed > 0.1f) _runSpeed = runSpeed;
            _animator = animator;
            _body = body;
            _target = target;
            _swarm = target != null ? target.GetComponent<PlayerSwarm>() : null;
            _sounds = sounds;
            _stasis = GetComponent<Stasis>();
            if (_stasis != null) _stasis.CanApply = () => _state is not (State.Dead or State.Attached);
            _body.Died += OnDied;
            _ambientIn = Random.Range(2f, 6f);
            Rest();
        }

        private void OnDestroy()
        {
            if (_body != null) _body.Died -= OnDied;
            _swarm?.Release(this);
        }

        /// <summary>Drops from a ceiling vent (one of SPAWN_ROOF1-3), then hunts.</summary>
        public void PlaySpawn()
        {
            var clip = SwarmRig.Clips.SpawnRoofPrefix + Random.Range(1, 4);
            if (_animator.Set.IndexOf(clip) < 0) return;
            _state = State.Spawn;
            _animator.Play(clip, 0f, restart: true);
        }

        /// <summary>Flung out (from a pregnant's burst belly): it flies until it lands, then hunts.</summary>
        public void Launch(Vector3 velocity)
        {
            if (_state == State.Dead) return;
            _velocity = velocity;
            var flat = new Vector3(velocity.x, 0f, velocity.z);
            if (flat.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(flat);
            _state = State.Fall;
            _animator.Play(SwarmRig.Clips.LeapLoop, 0.05f);
        }

        private void Update()
        {
            if (_state == State.Dead) return;
            var timeScale = _stasis != null ? _stasis.TimeScale : 1f;
            _animator.Speed = timeScale * (_state == State.Run ? _pace : _body.ClipRate);
            var dt = Time.deltaTime * timeScale;
            _ambientIn -= dt;
            if (_ambientIn <= 0f && _state != State.Attached)
            {
                _ambientIn = Random.Range(3f, 8f);
                _sounds?.PlayAttached(SwarmRig.Sounds.Idle, transform);
            }

            switch (_state)
            {
                case State.Spawn:
                    if (_animator.IsFinished) Rest();
                    break;
                case State.Rest:
                    if (HasTarget) StartRun();
                    break;
                case State.Run:
                    UpdateRun(dt);
                    break;
                case State.Fall:
                case State.Thrown:
                    Fly(dt);
                    break;
                case State.Leap:
                    UpdateLeap(dt);
                    break;
            }
        }

        /// <summary>Someone to run at, dead or alive: ActionChasePlayerSwarm never asks whether Isaac still lives.</summary>
        private bool HasTarget => _target != null;

        /// <summary>Waits where it is, idling.</summary>
        private void Rest()
        {
            _state = State.Rest;
            _animator.Play(SwarmRig.Clips.Idle, 0.1f);
        }

        /// <summary>ActionChasePlayerSwarm::startRunAnimation: the run cycle from a random point (175-340 ms in).</summary>
        private void StartRun()
        {
            _state = State.Run;
            _timer = 0f;
            _lastSeen = _target.transform.position;
            _aim = _lastSeen;
            // ...and at its own pace, 95-105% (the animation player's speed, so its travel too).
            _pace = Random.Range(0.95f, 1.05f);
            _animator.Play(SwarmRig.Clips.Run, 0.1f, restart: true);
            _animator.Seek(Random.Range(0.175f, 0.34f));
        }

        private bool CanSee()
        {
            var eye = transform.position + Vector3.up * 0.2f;
            var to = _target.transform.position + Vector3.up - eye;
            return EnemySight.Clear(eye, eye + to, GameLayers.EnemyObstacleMask);
        }

        private void UpdateRun(float dt)
        {
            if (!HasTarget)
            {
                Rest();
                return;
            }
            var toTarget = _target.transform.position - transform.position;
            if (toTarget.sqrMagnitude < LeapRange * LeapRange && _swarm != null && CanSee())
            {
                Leap();
                if (_state == State.Leap) return;
            }

            _timer -= dt;
            if (_timer <= 0f)
            {
                _timer = Random.Range(MinRetarget, MaxRetarget);
                if (CanSee()) _lastSeen = _target.transform.position;
                var offset = Random.insideUnitCircle * AimSpread;
                _aim = _lastSeen + new Vector3(offset.x, 0f, offset.y);
            }

            // Turns toward its aim as it runs.
            var flat = _aim - transform.position;
            flat.y = 0f;
            if (flat.sqrMagnitude > 0.01f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(flat), TurnDegreesPerSecond * dt);

            var step = transform.forward * (_runSpeed * _pace * dt);
            if (Physics.SphereCast(transform.position + Vector3.up * (StepUp + Radius), Radius, transform.forward, out _,
                    step.magnitude + Radius, GameLayers.EnemyObstacleMask, QueryTriggerInteraction.Ignore))
            {
                // A wall: turn off another way at once.
                var side = Random.value < 0.5f ? -1f : 1f;
                transform.rotation = Quaternion.AngleAxis(side * Random.Range(60f, 120f), Vector3.up) * transform.rotation;
                _aim = transform.position + transform.forward * 2f;
                _timer = Random.Range(MinRetarget, MaxRetarget);
                return;
            }

            // snapToCurrentSurface: onto the floor under the new spot, up or down a slope; with none there, it falls.
            var next = transform.position + step;
            if (Physics.Raycast(next + Vector3.up * StepUp, Vector3.down, out var ground, StepUp + SurfaceProbe,
                    GameLayers.EnemyObstacleMask, QueryTriggerInteraction.Ignore) && ground.normal.y > 0.5f)
            {
                transform.position = ground.point;
                return;
            }
            transform.position = next;
            _velocity = step / Mathf.Max(dt, 1e-4f);
            _state = State.Fall;
            _animator.Play(SwarmRig.Clips.LeapLoop, 0.1f);
        }

        /// <summary>Through the air under gravity until it lands on something (back to resting).</summary>
        private void Fly(float dt)
        {
            _velocity.y -= Gravity * dt;
            var step = _velocity * dt;
            var distance = step.magnitude;
            if (distance > 1e-5f && Physics.Raycast(transform.position + Vector3.up * 0.1f, step / distance, out var hit, distance + 0.1f,
                    GameLayers.EnemyObstacleMask, QueryTriggerInteraction.Ignore))
            {
                if (hit.normal.y > 0.5f)
                {
                    transform.position = hit.point;
                    if (_state == State.Thrown) _body.Kill();
                    else if (HasTarget) StartRun();
                    else Rest();
                    return;
                }
                _velocity = Vector3.Reflect(_velocity, hit.normal) * 0.3f;
                return;
            }
            transform.position += step;
            if (transform.position.y < -1000f) Destroy(gameObject);
        }

        /// <summary>ActionJumpSwarm at Isaac: a short arc onto a free place on him, or a hop past if there is none.</summary>
        private void Leap()
        {
            _slot = _swarm.TryAttach(this);
            // Nowhere left on him to cling: it keeps running about him.
            if (_slot == null) return;
            _state = State.Leap;
            _timer = 0f;
            _leapFrom = transform.position;
            Leapt?.Invoke(this);
            _sounds?.PlayAttached(SwarmRig.Sounds.Attack, transform);
            _animator.Play(SwarmRig.Clips.LeapLoop, 0.05f, restart: true);
        }

        private void UpdateLeap(float dt)
        {
            _timer += dt;
            var t = Mathf.Clamp01(_timer / LeapSeconds);
            if (_slot == null)
            {
                Rest();
                return;
            }
            var goal = _slot.position;
            var position = Vector3.Lerp(_leapFrom, goal, t);
            position.y += Mathf.Sin(t * Mathf.PI) * 0.5f;
            transform.position = position;
            var facing = goal - _leapFrom;
            facing.y = 0f;
            if (facing.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(facing);
            if (t < 1f) return;
            if (!_swarm.Holds(this))
            {
                // Its place went while it was in the air (Isaac died or was grabbed).
                _slot = null;
                Rest();
                return;
            }
            // Clings to him (ActionGrappleSwarm): it rides the bone it holds.
            _state = State.Attached;
            transform.SetParent(_slot, worldPositionStays: true);
            transform.localPosition = Vector3.zero;
            _animator.Play(SwarmRig.Clips.Attached, 0.05f, restart: true);
        }

        /// <summary>Torn off Isaac: flung away, it dies where it lands.</summary>
        public void ThrowOff()
        {
            if (_state != State.Attached) return;
            transform.SetParent(null, worldPositionStays: true);
            _slot = null;
            var away = transform.position - _target.transform.position;
            away.y = 0f;
            away = away.sqrMagnitude > 1e-4f ? away.normalized : -transform.forward;
            _velocity = away * 3f + Vector3.up * 2f;
            _state = State.Thrown;
            _animator.Play(SwarmRig.Clips.Thrown, 0.05f, restart: true);
            _sounds?.PlayAttached(SwarmRig.Sounds.Hit, transform);
        }

        private void OnDied()
        {
            _swarm?.Release(this);
            _state = State.Dead;
            if (_stasis != null) _stasis.End();
            transform.SetParent(null, worldPositionStays: true);
            // GameObjectSwarm::killSwarm (every death: shot, shaken off, stomped, a fall): it bursts in a spray of
            // blood (object type 0x4d, blood_spatter_02, at it along its up) and is gone, leaving no body.
            _sounds?.Play(SwarmRig.Sounds.Death, transform.position);
            Effects?.Play(DeadSpace.Gameplay.Effects.ParticleEffects.BloodSpatter, transform.position + transform.up * 0.1f, transform.up);
            Died?.Invoke(this);
            AnyDied?.Invoke();
            Destroy(gameObject);
        }
    }
}
