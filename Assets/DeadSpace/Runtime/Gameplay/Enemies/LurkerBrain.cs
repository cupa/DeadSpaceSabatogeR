using System.Collections.Generic;
using DeadSpace.Animation;
using DeadSpace.Audio;
using DeadSpace.Gameplay.Combat;
using DeadSpace.Gameplay.Navigation;
using DeadSpace.Gameplay.Player;
using UnityEngine;

namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>
    /// Lurker behaviour (GameObjectLurker, ai::ActionDecideLurker and its actions). It clings to floors, walls and
    /// ceilings, its up axis along the surface normal, and keeps its distance: it crawls along the path nodes to the
    /// one nearest the player that is 4-10 m from it and in its sight (every other time only nodes on the kind of
    /// surface it is on), leaping between surfaces where the path changes plane. There it turns to the player,
    /// brings its three tentacles out and, while the player stays in front and in sight, fires up to two volleys of
    /// barbs, one from each tentacle still attached; then draws the tentacles in and moves on. With no node to shoot
    /// from it runs at the player instead (along the floor). Its tentacles can only be hit while they are out; with
    /// them in, its body takes half damage. Losing all three tentacles, or its body's health, kills it, and how it
    /// dies depends on the surface: on a ceiling or wall it falls off. Near the player it may leap onto him instead
    /// (ActionGrappleLurker, see <see cref="PlayerGrapple"/>).
    /// </summary>
    [RequireComponent(typeof(NecromorphBody))]
    public sealed class LurkerBrain : MonoBehaviour, IStompable, IGrappler
    {
        private enum State { Spawn, Idle, Move, Jump, Chase, Turn, Unfold, Ready, Attack, Fold, React, Grapple, Dead }

        // ai::ActionGrappleLurker: the leap onto Isaac, clinging to him while he struggles, then pushed off and
        // killed, or finishing him.
        private enum GrapplePhase { Leap, Hold, HeldOff, Killed, Finishing }

        private enum JumpPhase { Face, Crouch, Fly, Land }

        // How high on the player the lurker aims and looks (the original uses the body's centre).
        private const float PlayerAimHeight = 1f;
        // Within this many degrees it counts as facing where it turns to.
        private const float FacedDegrees = 5f;
        // How far ahead a surface is searched for when settling onto the one it crawls on.
        private const float SnapReach = 0.5f;
        private static readonly Vector2 GrowlInterval = new(4f, 9f);

        private CharacterAnimator _animator;
        private NecromorphBody _body;
        private CrawlNetwork _network;
        private PlayerHealth _target;
        private SoundPlayer _sounds;
        private LurkerProjectiles _projectiles;
        private Stasis _stasis;
        private Collider _collider;
        private readonly Transform[] _tips = new Transform[3];
        private int _obstacleMask;

        private State _state;
        private float _timer;
        private float _idleTime;
        // GameObjectNecromorph::onUpdate: time spent reacting builds up, and runs down again otherwise.
        private float _reacting, _suppressed;
        private float _growlTimer;

        // ActionDecideLurker: whether the next node search takes any surface, and the node it last chose.
        private bool _anySurface;
        private int _lastChoice = -1;
        // The node it stands on (-1 when off the network).
        private int _node = -1;

        private readonly List<int> _path = new();
        private int _pathIndex;

        private JumpPhase _jumpPhase;
        private int _jumpNode;

        private bool _turnClip;
        private int _volleys;
        private bool _foldAfterReaction;
        private bool _foldNext;

        private int _deathPhase;
        // Killed in a grapple: no death clip, the body keeps the killing move's last pose.
        private const int HeldCorpse = 100;
        private float _fallSpeed;
        private bool _grounded;
        private float _corpseTimer;

        public bool IsDead => _state == State.Dead;

        /// <summary>An uber lurker: it overpowers Isaac faster in a grapple.</summary>
        public bool IsUber { get; set; }

        // ---- IGrappler ----
        GrappleKind IGrappler.GrappleKind => GrappleKind.Lurker;
        CharacterAnimator IGrappler.Animator => _animator;
        bool IGrappler.GrappleLeadInDone => _state == State.Grapple && _grapplePhase == GrapplePhase.Leap &&
                                            _animator.CurrentClip == LurkerRig.Clips.IntoGrappleEnd && ClipDone;
        Vector3 IGrappler.SwipePoint => _swipeA != null && _swipeB != null ? (_swipeA.position + _swipeB.position) * 0.5f : transform.position + Vector3.up;
        // GameObjectLurker::getGrappleSwipeAngleRad: -90°, which the HUD shows as a flat, horizontal arrow.
        float IGrappler.SwipeAngle => -Mathf.PI * 0.5f;

        private PlayerGrapple _playerGrapple;
        private PlayerController _playerControl;
        private GrapplePhase _grapplePhase;
        // Where its leap began and where it clings to Isaac from, both relative to him.
        private Vector3 _grappleFrom, _grappleSpot;
        private Vector3 _finishOffset;
        private Quaternion _finishRotation;
        private float _grappleFlight;
        private Transform _swipeA, _swipeB;

        /// <summary>The action it is on, for tools and tests.</summary>
        public string Activity => _state.ToString();

        /// <summary>The path node it is standing on (-1 when between nodes or off the network).</summary>
        public int CurrentNode => _node;

        /// <summary>Volleys fired in the current attack sequence.</summary>
        public int Volleys => _volleys;

        /// <summary>
        /// Down on the same floor as the player with a tentacle left (GameObjectLurker::isStompable: alive, not missing
        /// all its tentacles, up within 18° of the player's).
        /// </summary>
        public bool IsStompable => _state != State.Dead && _state != State.Spawn && _state != State.Grapple && !MissingAllTentacles &&
                                   Vector3.Dot(transform.up, Vector3.up) > CrawlNetwork.SamePlane;

        /// <summary>It died (it may still be falling).</summary>
        public event System.Action<LurkerBrain> Died;

        public void Initialize(CharacterAnimator animator, NecromorphBody body, CrawlNetwork network, PlayerHealth target,
            SoundPlayer sounds, LurkerProjectiles projectiles)
        {
            _animator = animator;
            _body = body;
            _network = network;
            _target = target;
            _sounds = sounds;
            _projectiles = projectiles;
            _obstacleMask = GameLayers.EnemyObstacleMask;
            _collider = GetComponent<Collider>();
            _stasis = GetComponent<Stasis>();
            if (_stasis != null) _stasis.CanApply = () => _state != State.Dead;
            for (var i = 0; i < _tips.Length; i++) _tips[i] = FindDeep(animator.transform, LurkerRig.TentacleTips[i]);
            _swipeA = FindDeep(animator.transform, LurkerRig.SwipeLocatorA);
            _swipeB = FindDeep(animator.transform, LurkerRig.SwipeLocatorB);
            if (target != null)
            {
                _playerGrapple = target.GetComponent<PlayerGrapple>();
                _playerControl = target.GetComponent<PlayerController>();
            }
            _growlTimer = Random.Range(GrowlInterval.x, GrowlInterval.y);

            _body.Damaged += OnDamaged;
            _body.Severed += OnSevered;
            _body.Died += OnDied;
            _animator.Triggered += OnAnimationTrigger;
            // It starts with its tentacles drawn in (GameObjectLurker::init).
            SetTentaclesOut(false);
            StartIdle(0f);
        }

        /// <summary>Comes out of a vent or the tram (ActionSpawnSequence): the clip carries it out of the surface.</summary>
        public void PlaySpawn(string clip)
        {
            if (_state == State.Dead || _animator.Set.IndexOf(clip) < 0) return;
            Enter(State.Spawn);
            _animator.Play(clip, 0f, restart: true);
            _sounds?.PlayAttached(LurkerRig.Sounds.Taunt, transform);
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
            if (_animator == null) return;
            // In stasis everything it does runs slowed (GameObject::startStasis).
            var timeScale = _stasis != null && _state != State.Dead ? _stasis.TimeScale : 1f;
            _animator.Speed = timeScale * (_state == State.Grapple ? 1f : _body.ClipRate);
            var dt = Time.deltaTime * timeScale;
            _reacting = _state == State.React ? _reacting + dt : Mathf.Max(0f, _reacting - dt);
            _suppressed -= dt;
            _timer += dt;
            // A slot is held only for the volley or the grapple it was taken for.
            if (_state == State.Attack) AttackSlots.FreeUnless(this, AttackKind.Ranged);
            else if (_state == State.Grapple) AttackSlots.FreeUnless(this, AttackKind.Grapple);
            else AttackSlots.Free(this);

            switch (_state)
            {
                case State.Spawn:
                    if (ClipDone) StartIdle(0f);
                    break;
                case State.Idle:
                    if (_timer >= _idleTime) Decide(State.Idle, true);
                    break;
                case State.Move:
                    UpdateMove(dt);
                    break;
                case State.Jump:
                    UpdateJump(dt);
                    break;
                case State.Chase:
                    UpdateChase(dt);
                    break;
                case State.Turn:
                    UpdateTurn(dt);
                    break;
                case State.Unfold:
                    if (ClipDone) Enter(State.Ready);
                    break;
                case State.Ready:
                    if (_timer >= LurkerRig.Tuning.PauseBeforeAttack) NextVolley();
                    break;
                case State.Attack:
                    if (ClipDone) NextVolley();
                    break;
                case State.Fold:
                    if (ClipDone)
                    {
                        SetTentaclesOut(false);
                        Decide(State.Fold, true);
                    }
                    break;
                case State.React:
                    if (!ClipDone) break;
                    if (_foldAfterReaction) Fold();
                    else Decide(State.React, true);
                    break;
                case State.Grapple:
                    UpdateGrapple(dt);
                    break;
                case State.Dead:
                    UpdateDeath(dt);
                    return;
            }
            if (_state is State.Idle or State.Move or State.Chase or State.Turn) UpdateGrowl(dt);
        }

        // ---- ActionDecideLurker ----

        /// <summary>What to do after an action ends (ActionDecideLurker::resume).</summary>
        private void Decide(State ended, bool succeeded)
        {
            if (!HasTarget)
            {
                StartIdle(1f);
                return;
            }
            switch (ended)
            {
                // At its shooting spot, or at the player (a failed move ends the same way): a leap onto the player
                // if he is close (ActionDecideLurker::startGrapple), else attack.
                case State.Move:
                    if (!TryGrapple()) StartAttackSequence();
                    break;
                case State.Chase:
                    if (succeeded && !TryGrapple()) StartAttackSequence();
                    else if (!succeeded) StartIdle(1f);
                    break;
                default:
                    MoveToRangedAttack();
                    break;
            }
        }

        /// <summary>ActionDecideLurker::startMoveToRangedAttack: pick a node to shoot from and go there, or run at the player.</summary>
        private void MoveToRangedAttack()
        {
            var filter = CrawlLink.Any;
            if (!_anySurface)
                filter = Vector3.Dot(transform.up, Vector3.up) > CrawlNetwork.SamePlane ? CrawlLink.Walk : CrawlLink.Crawl;
            _anySurface = !_anySurface;

            var node = _network != null
                ? _network.ClosestVisibleInRange(AimPoint, LurkerRig.Tuning.AttackNodeMin, LurkerRig.Tuning.AttackNodeMax, filter, _lastChoice)
                : -1;
            _lastChoice = node;
            if (node < 0)
            {
                StartChase();
                return;
            }
            StartMove(node);
        }

        private void StartIdle(float seconds)
        {
            _idleTime = seconds;
            Enter(State.Idle);
            _animator.Play(LurkerRig.Clips.PassiveIdle, 0.2f);
        }

        // ---- ActionMoveToPathNodeLurker ----

        private void StartMove(int destination)
        {
            _path.Clear();
            var from = _node >= 0 ? _node : _network.NearestOnSurface(transform.position, transform.up);
            if (from < 0 || !_network.FindPath(from, destination, _path))
            {
                Decide(State.Move, false);
                return;
            }
            // Off the network, it first crawls to the node it is nearest.
            if (from != _node && from != destination) _path.Insert(0, from);
            _pathIndex = 0;
            Enter(State.Move);
            _animator.Play(LurkerRig.Clips.Crawl, 0.2f);
            BeginSegment();
        }

        /// <summary>Starts towards the next node: a leap when the link between the nodes calls for one.</summary>
        private void BeginSegment()
        {
            var next = _path[_pathIndex];
            var leap = _node >= 0
                ? _network.LinkBetween(_node, next) == CrawlLink.Jump
                : Vector3.Dot(_network.NormalOf(next), transform.up) < CrawlNetwork.SamePlane;
            if (leap) StartJump(next);
        }

        private void UpdateMove(float dt)
        {
            var next = _path[_pathIndex];
            var target = _network.PointOf(next);
            var toTarget = target - transform.position;
            // A door shut across the way since the path was planned: it stops and thinks again.
            if (Level.Door.Blocks(transform.position, target))
            {
                Decide(State.Move, false);
                return;
            }
            var step = LurkerRig.Tuning.MoveSpeed * dt;
            TurnTowards(target, dt);
            if (toTarget.magnitude > step)
            {
                transform.position += toTarget.normalized * step;
                SnapToSurface();
                return;
            }
            transform.position = target;
            SetOrientation(_network.NormalOf(next), transform.forward);
            _node = next;
            if (++_pathIndex >= _path.Count)
            {
                Decide(State.Move, true);
                return;
            }
            BeginSegment();
        }

        // ---- ActionJumpLurker ----

        private void StartJump(int node)
        {
            // GameObject::aiCanJump: the flight must be clear.
            var from = transform.position + transform.up * CrawlNetwork.BodyOffset;
            if (Physics.Linecast(from, _network.Centre(node), _obstacleMask, QueryTriggerInteraction.Ignore) ||
                Level.Door.Blocks(from, _network.Centre(node)))
            {
                Decide(State.Move, false);
                return;
            }
            _jumpNode = node;
            _jumpPhase = JumpPhase.Face;
            Enter(State.Jump);
            _animator.Play(LurkerRig.Clips.PassiveIdle, 0.1f);
        }

        private void UpdateJump(float dt)
        {
            var target = _network.PointOf(_jumpNode);
            switch (_jumpPhase)
            {
                case JumpPhase.Face:
                    if (TurnTowards(target, dt) > FacedDegrees) break;
                    _jumpPhase = JumpPhase.Crouch;
                    _animator.Play(LurkerRig.Clips.PreJump, 0.1f, restart: true);
                    break;
                case JumpPhase.Crouch:
                    if (!ClipDone) break;
                    _jumpPhase = JumpPhase.Fly;
                    _animator.Play(LurkerRig.Clips.JumpLaunch, 0.05f, restart: true);
                    break;
                case JumpPhase.Fly:
                {
                    if (_animator.CurrentClip == LurkerRig.Clips.JumpLaunch && ClipDone) _animator.Play(LurkerRig.Clips.JumpIdle, 0.05f);
                    var toTarget = target - transform.position;
                    var step = LurkerRig.Tuning.JumpSpeed * dt;
                    if (toTarget.magnitude > step)
                    {
                        transform.position += toTarget.normalized * step;
                        break;
                    }
                    // Lands taking the surface's orientation (ActionJumpLurker state 4).
                    transform.position = target;
                    SetOrientation(_network.NormalOf(_jumpNode), toTarget.sqrMagnitude > 1e-6f ? toTarget : transform.forward);
                    _jumpPhase = JumpPhase.Land;
                    _animator.Play(LurkerRig.Clips.JumpLand, 0.05f, restart: true);
                    break;
                }
                case JumpPhase.Land:
                    if (!ClipDone) break;
                    _node = _jumpNode;
                    Enter(State.Move);
                    _animator.Play(LurkerRig.Clips.Crawl, 0.1f);
                    if (++_pathIndex >= _path.Count) Decide(State.Move, true);
                    else BeginSegment();
                    break;
            }
        }

        // ---- ActionChasePlayer ----

        private void StartChase()
        {
            // It runs along the floor only; on a wall or ceiling the chase fails at once.
            if (!HasTarget || Vector3.Dot(transform.up, Vector3.up) <= CrawlNetwork.SamePlane)
            {
                Decide(State.Chase, false);
                return;
            }
            Enter(State.Chase);
            _node = -1;
            _animator.Play(LurkerRig.Clips.Bound, 0.2f);
            _sounds?.PlayAttached(LurkerRig.Sounds.Taunt, transform);
        }

        private void UpdateChase(float dt)
        {
            var player = _target.transform.position;
            var flat = Vector3.ProjectOnPlane(player - transform.position, transform.up);
            if (flat.magnitude <= LurkerRig.Tuning.ChaseArrival)
            {
                Decide(State.Chase, true);
                return;
            }
            if (_timer > LurkerRig.Tuning.ChaseTimeout || !HasTarget)
            {
                Decide(State.Chase, false);
                return;
            }
            TurnTowards(player, dt);
            var from = transform.position + transform.up * CrawlNetwork.BodyOffset;
            var step = flat.normalized * (LurkerRig.Tuning.MoveSpeed * dt);
            if (Physics.SphereCast(from, LurkerRig.Radius * 0.8f, step.normalized, out _, step.magnitude + LurkerRig.Radius,
                    _obstacleMask, QueryTriggerInteraction.Ignore) ||
                Level.Door.Blocks(from, from + step.normalized * (step.magnitude + LurkerRig.Radius)))
            {
                Decide(State.Chase, false);
                return;
            }
            transform.position += step;
            SnapToSurface();
        }

        // ---- ActionAttackSequenceLurker ----

        private void StartAttackSequence()
        {
            _volleys = 0;
            _foldAfterReaction = false;
            // ActionQuickTurn: a half turn is a clip; smaller turns are made on the spot.
            var angle = Vector3.SignedAngle(transform.forward, Vector3.ProjectOnPlane(_target.transform.position - transform.position, transform.up), transform.up);
            _turnClip = Mathf.Abs(angle) > 90f;
            Enter(State.Turn);
            if (_turnClip) _animator.Play(angle < 0f ? LurkerRig.Clips.TurnLeft : LurkerRig.Clips.TurnRight, 0.1f, restart: true);
            else _animator.Play(LurkerRig.Clips.PassiveIdle, 0.1f);
        }

        private void UpdateTurn(float dt)
        {
            if (_turnClip)
            {
                if (!ClipDone) return;
                // The clip turns the body round; the creature itself now faces the other way.
                transform.rotation = Quaternion.AngleAxis(180f, transform.up) * transform.rotation;
                _turnClip = false;
                _animator.Play(LurkerRig.Clips.PassiveIdle, 0f);
            }
            if (TurnTowards(_target.transform.position, dt) > FacedDegrees && _timer < 2f) return;
            // ActionAttackSequenceLurker::resume after QUICK_TURN: tentacles out.
            SetTentaclesOut(true);
            Enter(State.Unfold);
            _animator.Play(LurkerRig.Clips.PassiveToAggressive, 0.1f, restart: true);
        }

        private void NextVolley()
        {
            if (!CanAttack())
            {
                Fold();
                return;
            }
            // Each volley is an attack (ActionAttackLurker, ranged slot 2): with another shooter at it, or two attacks
            // already going, or Isaac held, it waits tentacles out and tries again.
            if (!AttackSlots.TryTake(this, AttackKind.Ranged))
            {
                if (_state != State.Ready) Enter(State.Ready);
                return;
            }
            _volleys++;
            Enter(State.Attack);
            _animator.Play(LurkerRig.Clips.Attack, 0.1f, restart: true);
            _sounds?.PlayAttached(LurkerRig.Sounds.Attack, transform);
        }

        /// <summary>ActionAttackSequenceLurker::canAttack: volleys left, the player in front and in sight.</summary>
        private bool CanAttack()
        {
            if (_volleys >= LurkerRig.Tuning.VolleysPerSequence || !HasTarget) return false;
            var toPlayer = AimPoint - transform.position;
            return Vector3.Dot(transform.forward, toPlayer) > 0f && CanSeePlayer();
        }

        /// <summary>Tentacles back in (the unfold clip backwards), then on to the next decision.</summary>
        private void Fold()
        {
            _foldAfterReaction = false;
            Enter(State.Fold);
            _animator.PlayReversed(LurkerRig.Clips.PassiveToAggressive, 0.1f);
        }

        private void OnAnimationTrigger(string id)
        {
            if (_state == State.Grapple)
            {
                OnGrappleTrigger(id);
                return;
            }
            if (id != LurkerRig.FireTrigger || _state != State.Attack) return;
            FireVolley();
        }

        // ---- ActionGrappleLurker ----

        /// <summary>
        /// ActionDecideLurker::startGrapple: a quarter of the time, with all its tentacles, within 4.5 m of the player
        /// on the same plane (floor to floor) and in sight, and the player free: it leaps onto him. True if it did.
        /// </summary>
        private bool TryGrapple()
        {
            if (_body.IsHallucination || Random.value >= LurkerRig.Tuning.GrappleChance || !TargetAlive || MissingAnyTentacle || _body.IsDead) return false;
            // Not while in stasis (GameObjectNecromorph::canGrapple).
            if (_stasis != null && _stasis.IsActive) return false;
            if (_playerGrapple == null || _playerControl == null || !_playerControl.CanBeGrappled) return false;
            var player = _target.transform;
            if (Vector3.Distance(transform.position, player.position) > LurkerRig.Tuning.GrappleRange) return false;
            if (Vector3.Dot(transform.up, player.up) <= LurkerRig.Tuning.GrapplePlane || !CanSeePlayer()) return false;
            var duration = Length(LurkerRig.Clips.IntoGrapple) + Length(LurkerRig.Clips.IntoGrappleAir) +
                           Length(LurkerRig.Clips.IntoGrappleEnd);
            if (!AttackSlots.TryTake(this, AttackKind.Grapple)) return false;
            if (!_playerGrapple.TryStart(this, true, duration))
            {
                AttackSlots.Free(this);
                return false;
            }

            Enter(State.Grapple);
            _grapplePhase = GrapplePhase.Leap;
            _node = -1;
            SetTentaclesOut(true);
            // It lands on him from 2.43 m in front, on his floor (ActionGrappleLurker::start).
            var away = Vector3.ProjectOnPlane(transform.position - player.position, player.up);
            if (away.sqrMagnitude < 1e-4f) away = player.forward;
            // Kept relative to Isaac, so a moving floor (the gondola) carries both of them together.
            _grappleSpot = away.normalized * LurkerRig.Tuning.GrappleDistance;
            _grappleFrom = transform.position - player.position;
            _grappleFlight = 0f;
            SetOrientation(player.up, -_grappleSpot);
            _animator.Play(LurkerRig.Clips.IntoGrapple, 0.1f, restart: true);
            _sounds?.PlayAttached(LurkerRig.Sounds.Grapple, transform);
            return true;
        }

        private void UpdateGrapple(float dt)
        {
            switch (_grapplePhase)
            {
                case GrapplePhase.Leap:
                {
                    // INTO_GRAPPLE (the crouch), _AIR (the flight to its spot), _END (landing on him).
                    var clip = _animator.CurrentClip;
                    if (clip == LurkerRig.Clips.IntoGrapple && ClipDone) _animator.Play(LurkerRig.Clips.IntoGrappleAir, 0.05f, restart: true);
                    else if (clip == LurkerRig.Clips.IntoGrappleAir && ClipDone) _animator.Play(LurkerRig.Clips.IntoGrappleEnd, 0.05f, restart: true);
                    var flight = Length(LurkerRig.Clips.IntoGrapple) + Length(LurkerRig.Clips.IntoGrappleAir);
                    _grappleFlight += dt;
                    transform.position = _target.transform.position + Vector3.Lerp(_grappleFrom, _grappleSpot, flight > 0f ? Mathf.Clamp01(_grappleFlight / flight) : 1f);
                    break;
                }
                case GrapplePhase.Hold:
                case GrapplePhase.HeldOff:
                    // Clinging to him: Isaac's struggle scrubs its clips (PlayerGrapple).
                    transform.position = _target.transform.position + _grappleSpot;
                    break;
                case GrapplePhase.Killed:
                    if (!ClipDone) break;
                    // The killing move is over and it is gone (ai::ActionGrappleLurker::onAnimEnd, state 2: the
                    // owner is destroyed at once), rather than left hanging at the height it clung to Isaac.
                    _body.Kill();
                    Destroy(gameObject);
                    break;
                case GrapplePhase.Finishing:
                    var player = _target.transform;
                    transform.SetPositionAndRotation(player.TransformPoint(_finishOffset), player.rotation * _finishRotation);
                    if (_animator.CurrentClip == LurkerRig.Clips.GrappleKill && ClipDone)
                        _animator.Play(LurkerRig.Clips.GrappleKillLoop, 0.05f);
                    break;
            }
        }

        void IGrappler.OnGrappleStruggle()
        {
            if (_state != State.Grapple) return;
            _grapplePhase = GrapplePhase.Hold;
            transform.position = _target.transform.position + _grappleSpot;
            SetOrientation(_target.transform.up, -_grappleSpot);
        }

        void IGrappler.OnGrappleWon()
        {
            if (_state != State.Grapple) return;
            if (_grapplePhase == GrapplePhase.Hold)
            {
                // Pushed back: it hangs on while Isaac goes for the kill.
                _grapplePhase = GrapplePhase.HeldOff;
                _animator.Play(LurkerRig.Clips.GrappleHeldOff, 0.1f, restart: true);
            }
            else if (_grapplePhase == GrapplePhase.HeldOff)
            {
                _grapplePhase = GrapplePhase.Killed;
                _animator.Play(LurkerRig.Clips.GrappleKilled, 0.1f, restart: true);
            }
        }

        void IGrappler.OnGrappleLost()
        {
            if (_state != State.Grapple) return;
            _grapplePhase = GrapplePhase.Finishing;
            var player = _target.transform;
            _finishOffset = player.InverseTransformPoint(transform.position);
            _finishRotation = Quaternion.Inverse(player.rotation) * transform.rotation;
            _animator.Play(LurkerRig.Clips.GrappleKill, 0.1f, restart: true);
        }

        void IGrappler.OnGrappleEnded()
        {
            if (_state != State.Grapple || _grapplePhase is not (GrapplePhase.Leap or GrapplePhase.Hold or GrapplePhase.HeldOff)) return;
            // Let go before the struggle was decided (e.g. the level is ending).
            SetTentaclesOut(false);
            StartIdle(0.5f);
        }

        private void OnGrappleTrigger(string id)
        {
            switch (id)
            {
                case LurkerRig.GrappleAmputateTrigger:
                    // Isaac tears its tentacles off (removeLimb 1, 3, 2); it dies when the clip ends.
                    if (MissingAllTentacles) return;
                    _sounds?.Play(LurkerRig.Sounds.GrappleCut, transform.position);
                    foreach (var tentacle in LurkerRig.Tentacles) _body.RemoveLimb(tentacle);
                    break;
                case LurkerRig.GrappleFailTrigger:
                    _sounds?.PlayAttached(LurkerRig.Sounds.Attack, transform);
                    break;
                // "drop_pickup" (GameObject::dropPickupArc of a random pickup): enemy drops aren't built yet.
            }
        }

        private bool MissingAnyTentacle
        {
            get
            {
                foreach (var tentacle in LurkerRig.Tentacles)
                    if (_body.IsSevered(tentacle)) return true;
                return false;
            }
        }

        private float Length(string clip)
        {
            var index = _animator.Set.IndexOf(clip);
            return index >= 0 ? _animator.Set.LengthOf(index) : 0f;
        }

        /// <summary>ActionAttackLurker::onFireProjectilesTrigger: one barb from each tentacle left, if the player is ahead.</summary>
        private void FireVolley()
        {
            if (_projectiles == null || !HasTarget) return;
            var aim = AimPoint;
            if (Vector3.Dot(transform.forward, (aim - transform.position).normalized) < LurkerRig.Tuning.FireFacing) return;
            for (var i = 0; i < LurkerRig.Tentacles.Length; i++)
            {
                if (_body.IsSevered(LurkerRig.Tentacles[i]) || _tips[i] == null) continue;
                var from = _tips[i].position;
                _projectiles.Fire(from, aim - from);
            }
        }

        // ---- damage ----

        private void OnDamaged(BodyZone zone, float damage)
        {
            // Leaping, coming out of a vent, grappling and dying ignore hits.
            if (_state is State.Spawn or State.Jump or State.Grapple or State.Dead || _body.IsDead) return;
            // GameObjectNecromorph::aiSuppressHitReaction.
            if (_suppressed > 0f) return;
            if (!IsUber && _reacting >= LurkerRig.Tuning.ReactionThreshold)
            {
                _suppressed = LurkerRig.Tuning.ReactionSuppression;
                return;
            }
            // With its tentacles out any hit breaks its attack off, with the clip of the tentacle hit or else the middle
            // one's (ActionDamageReactionLurker::start), and it draws them in (ActionAttackSequenceLurker::resume).
            if (_state is State.Unfold or State.Ready or State.Attack or State.Fold || _state == State.React && _foldAfterReaction)
            {
                React(TentacleClip(zone), fold: true);
                return;
            }
            React(Random.Range(0, 3) switch { 0 => LurkerRig.Clips.Hit1, 1 => LurkerRig.Clips.Hit2, _ => LurkerRig.Clips.Hit3 }, fold: false);
        }

        private void OnSevered(BodyZone zone)
        {
            // Clinging to Isaac it keeps going: his killing move takes all three and plays out first.
            if (_state == State.Grapple) return;
            // GameObjectLurker::isAlive: it needs its body and a tentacle.
            if (MissingAllTentacles)
            {
                _body.Kill();
                return;
            }
            if (_state is State.Dead or State.Spawn or State.Jump) return;
            // A tentacle is only out during an attack: the sequence ends (ActionAttackSequenceLurker::resume after
            // DAMAGE_REACTION) and the others are drawn in.
            React(TentacleClip(zone), fold: _state is State.Unfold or State.Ready or State.Attack or State.Fold || _state == State.React && _foldAfterReaction);
        }

        private static string TentacleClip(BodyZone zone) => zone switch
        {
            BodyZone.TentacleLeft => LurkerRig.Clips.SeverLeft,
            BodyZone.TentacleRight => LurkerRig.Clips.SeverRight,
            _ => LurkerRig.Clips.SeverMiddle,
        };

        private int _hurtSoundFrame = -1;

        private void React(string clip, bool fold)
        {
            _foldAfterReaction = fold;
            // ai::ActionDamageReaction::start: its damage sound plays as a reaction starts, not on every hit (sound flag 0x20).
            // Once for a hit that also takes a tentacle off.
            if (_hurtSoundFrame != Time.frameCount) _sounds?.PlayAttached(LurkerRig.Sounds.Hit, transform);
            _hurtSoundFrame = Time.frameCount;
            if (_state == State.Move || _state == State.Chase) _node = -1;
            Enter(State.React);
            _animator.Play(clip, 0.1f, restart: true);
        }

        private bool MissingAllTentacles
        {
            get
            {
                foreach (var tentacle in LurkerRig.Tentacles)
                    if (!_body.IsSevered(tentacle)) return false;
                return true;
            }
        }

        // ---- death (GameObjectLurker::startDeathSequence) ----

        private void OnDied()
        {
            var grappled = _state == State.Grapple;
            var killedInGrapple = grappled && _grapplePhase == GrapplePhase.Killed;
            AttackSlots.Free(this);
            Enter(State.Dead);
            if (_stasis != null) _stasis.End();
            _animator.Speed = _body.ClipRate;
            if (_collider != null) _collider.enabled = false;
            if (grappled) _playerGrapple?.Release(this);
            if (killedInGrapple)
            {
                // Isaac's killing move was its death: it keeps the clip's last pose.
                _deathPhase = HeldCorpse;
                Died?.Invoke(this);
                return;
            }
            _sounds?.PlayAttached(LurkerRig.Sounds.Death, transform);
            var upness = Vector3.Dot(transform.up, Vector3.up);
            _deathPhase = upness > CrawlNetwork.SamePlane ? 0 : upness < -CrawlNetwork.SamePlane ? 10 : 20;
            _fallSpeed = 0f;
            _grounded = false;
            _corpseTimer = 0f;
            _animator.Play(_deathPhase switch
            {
                0 => LurkerRig.Clips.DeathFloor,
                10 => LurkerRig.Clips.DeathRoof,
                _ => LurkerRig.Clips.DeathWall,
            }, 0.1f, restart: true);
            Died?.Invoke(this);
        }

        /// <summary>
        /// On the floor it just dies. On a ceiling (ActionDeathSequenceRoof) or a wall (ActionDeathSequenceWall) it
        /// lets go and falls, landing with its clips, and is removed 10 s after landing.
        /// </summary>
        private void UpdateDeath(float dt)
        {
            switch (_deathPhase)
            {
                case HeldCorpse:
                    // Isaac's killing move tore its tentacles off and that killed it mid-clip: when the clip ends it is
                    // gone (ActionGrappleLurker::onAnimEnd destroys the owner), not left hanging where it clung to him.
                    if (ClipDone) Destroy(gameObject);
                    return;
                case 0:
                    if (ClipDone) _animator.Play(LurkerRig.Clips.Dead, 0f);
                    // Killed off the floor the right way up (mid-leap, or on Isaac when something else killed it):
                    // it drops to the floor rather than dying in the air. Already on the floor, it lands at once.
                    if (!_grounded) _grounded = Fall(dt);
                    return;
                case 10: // roof: DEATH_ROOF then DEATH_ROOF_FALL until it hits the floor
                case 20: // wall: DEATH_LEFT_WALL, _TRANSITION, _FALL
                case 21:
                    if (ClipDone)
                    {
                        if (_deathPhase == 20)
                        {
                            _deathPhase = 21;
                            _animator.Play(LurkerRig.Clips.DeathWallTransition, 0.05f, restart: true);
                        }
                        else _animator.Play(_deathPhase == 10 ? LurkerRig.Clips.DeathRoofFall : LurkerRig.Clips.DeathWallFall, 0.05f);
                    }
                    if (Fall(dt))
                    {
                        _deathPhase = _deathPhase == 10 ? 11 : 22;
                        _animator.Play(_deathPhase == 11 ? LurkerRig.Clips.DeathRoofLand : LurkerRig.Clips.DeathWallLand, 0.05f, restart: true);
                    }
                    return;
                case 11:
                case 22:
                    if (ClipDone)
                    {
                        _animator.Play(_deathPhase == 11 ? LurkerRig.Clips.DeathRoofDead : LurkerRig.Clips.DeathWallDead, 0f);
                        _deathPhase++;
                    }
                    return;
                default:
                    _corpseTimer += dt;
                    if (_corpseTimer >= LurkerRig.Tuning.FallenCorpseTime) Destroy(gameObject);
                    return;
            }
        }

        /// <summary>Falls under gravity (Tweaks 0x414); true once it has reached the floor.</summary>
        private bool Fall(float dt)
        {
            _fallSpeed += LurkerRig.Tuning.FallGravity * dt;
            var step = _fallSpeed * dt;
            if (Physics.Raycast(transform.position + Vector3.up * 0.05f, Vector3.down, out var floor, step + 0.05f, _obstacleMask,
                    QueryTriggerInteraction.Ignore))
            {
                transform.position = floor.point;
                return true;
            }
            transform.position += Vector3.down * step;
            // Nothing below (fell out of the level): stop somewhere rather than fall forever.
            return _fallSpeed > 40f;
        }

        // ---- helpers ----

        private void Enter(State state)
        {
            if (_state == State.Dead && state != State.Dead) return;
            _state = state;
            _timer = 0f;
        }

        private bool TargetAlive => _target != null && !_target.IsDead;

        /// <summary>
        /// Someone to go for, dead or alive: nothing it decides asks whether Isaac still lives
        /// (ActionDecideLurker::resume), except that it can't grab him.
        /// </summary>
        private bool HasTarget => _target != null;

        private Vector3 AimPoint => _target.transform.position + Vector3.up * PlayerAimHeight;

        private bool CanSeePlayer() => EnemySight.Clear(transform.position + transform.up * CrawlNetwork.BodyOffset, AimPoint, _obstacleMask);

        private void SetTentaclesOut(bool shown)
        {
            foreach (var tentacle in LurkerRig.Tentacles) _body.SetZoneVisible(tentacle, shown);
            _body.DamageScale = shown ? 1f : LurkerRig.Tuning.HiddenDamageScale;
        }

        /// <summary>Turns in its surface's plane towards <paramref name="point"/>; returns the angle left.</summary>
        private float TurnTowards(Vector3 point, float dt)
        {
            var up = transform.up;
            var direction = Vector3.ProjectOnPlane(point - transform.position, up);
            if (direction.sqrMagnitude < 1e-6f) return 0f;
            var goal = Quaternion.LookRotation(direction, up);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, goal, LurkerRig.Tuning.TurnSpeed * dt);
            return Quaternion.Angle(transform.rotation, goal);
        }

        /// <summary>Stands on a surface with normal <paramref name="up"/>, facing as near <paramref name="forward"/> as it can.</summary>
        private void SetOrientation(Vector3 up, Vector3 forward)
        {
            var facing = Vector3.ProjectOnPlane(forward, up);
            if (facing.sqrMagnitude < 1e-6f) facing = Vector3.ProjectOnPlane(transform.up, up);
            if (facing.sqrMagnitude < 1e-6f) facing = Vector3.ProjectOnPlane(Vector3.forward, up);
            transform.rotation = Quaternion.LookRotation(facing, up);
        }

        /// <summary>Keeps it on its surface as it crawls (GameObject::forceSnapToFloor).</summary>
        private void SnapToSurface()
        {
            var up = transform.up;
            if (Physics.Raycast(transform.position + up * SnapReach, -up, out var hit, SnapReach * 2f, _obstacleMask, QueryTriggerInteraction.Ignore) &&
                Vector3.Dot(hit.normal, up) > 0.7f)
                transform.position = hit.point;
        }

        private void UpdateGrowl(float dt)
        {
            _growlTimer -= dt;
            if (_growlTimer > 0f) return;
            _growlTimer = Random.Range(GrowlInterval.x, GrowlInterval.y);
            _sounds?.PlayAttached(LurkerRig.Sounds.Growl, transform);
        }

        /// <summary>
        /// The current clip has played through once. Several of the lurker's one-off clips (the jump's) are flagged
        /// as loops in the data, so this goes by time rather than <see cref="CharacterAnimator.IsFinished"/>.
        /// </summary>
        private bool ClipDone
        {
            get
            {
                var clip = _animator.Set.IndexOf(_animator.CurrentClip);
                return clip < 0 || _animator.ClipTime >= _animator.Set.LengthOf(clip);
            }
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
