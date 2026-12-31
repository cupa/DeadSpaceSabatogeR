using System;
using System.Collections.Generic;
using DeadSpace.Animation;
using DeadSpace.Gameplay.Camera;
using DeadSpace.Gameplay.Combat;
using DeadSpace.Gameplay.Enemies;
using DeadSpace.Gameplay.Weapons;
using DeadSpace.Input;
using UnityEngine;

namespace DeadSpace.Gameplay.Player
{
    /// <summary>
    /// Player locomotion and combat. Modern controls:
    /// - not aiming: move relative to the camera, turning towards the direction of travel; Run to sprint;
    /// - holding Aim: face the camera direction, strafe at aiming speed with the weapon raised and sights on;
    /// - Fire while aiming shoots (an empty clip reloads automatically); Reload, Alt Fire and Stomp act directly;
    /// - the weapon keys and wheel change weapon (GameObjectPlayable::changeWeapon);
    /// - Kinesis grabs the prop under the crosshair (or drops the one held); Fire throws it;
    /// - with the original camera (<see cref="OriginalCamera"/>) looking turns Isaac and he always faces the way the
    ///   camera looks, walking and strafing relative to it.
    /// Taking damage plays a flinch on the upper body; dying ends control.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class PlayerController : MonoBehaviour
    {
        // The original's speeds (GameObjectPlayable::updateAction: Tweaks 0x2c walking, 0x30 backing away, 0x34
        // running), m/s at full stick. The clips' own foot travel is slower (1.14 and 2.8), so the feet slide a little,
        // as they do in the original.
        [SerializeField] private float walkSpeed = 2f;
        [SerializeField] private float runSpeed = 3.5f;
        [SerializeField] private float aimSpeed = 1.14f;
        [SerializeField] private float turnSpeed = 720f;
        [SerializeField] private float acceleration = 12f;
        [SerializeField] private float gravity = 20f;

        private GameInput _input;
        private ThirdPersonCamera _camera;
        private CharacterAnimator _animator;
        private CharacterController _body;
        private PlayerArsenal _arsenal;
        private AimPitchOffset _aimPitch;
        private PlayerHealth _health;
        private PlayerKinesis _kinesis;
        private PlayerStasis _stasis;
        private PlayerGrapple _grapple;
        private PlayerZeroG _zeroG;
        private bool _stasisPending;
        private int _aimMask;
        private int _floorMask;

        private Vector3 _velocity;
        private float _verticalSpeed;
        // Floor under him at the last step, counting floor across a gap the body itself never touches.
        private bool _supported;
        private UpperBodyAction _action;

        // The body aims at least this far down the camera ray (see AimPitchOffset.LookTarget).
        private const float MinBodyAimDistance = 4f;

        private enum UpperBodyAction { None, Fire, Reload, Flinch, Kinesis, Stasis }

        public bool IsAiming { get; private set; }
        public Weapon Weapon => _weapon;
        public PlayerArsenal Arsenal => _arsenal;

        private Weapon _weapon => _arsenal.Current;
        private LaserSight _sight => _weapon.Sight;

        /// <summary>The player changed weapon (for its sound).</summary>
        public event Action WeaponChanged;
        public PlayerHealth Health => _health;
        public PlayerInventory Inventory => GetComponent<PlayerInventory>();
        public PlayerOutfit Outfit => GetComponent<PlayerOutfit>();

        /// <summary>
        /// Whether Isaac has his gun. At the very start of the game he hasn't found the plasma cutter yet: the
        /// weapon is hidden and can't be raised, fired or reloaded until <see cref="SetArmed"/>.
        /// </summary>
        public bool IsArmed { get; private set; } = true;

        public void SetArmed(bool armed)
        {
            IsArmed = armed;
            if (_arsenal != null && _weapon != null) _weapon.gameObject.SetActive(armed);
        }

        /// <summary>
        /// The gun goes out of sight while Isaac's clip says so (GameObjectPlayable::setHideWeapon, from the clip's
        /// "hide_weapon" window each update): walking into the store for a suit, a swarm on him, suffocating...
        /// </summary>
        private void UpdateWeaponHidden()
        {
            if (_weapon == null || !IsArmed) return;
            var hidden = _animator.IsInWindow(HideWeaponWindow) || _animator.IsUpperInWindow(HideWeaponWindow);
            if (_weapon.gameObject.activeSelf == hidden) _weapon.gameObject.SetActive(!hidden);
        }

        private const string HideWeaponWindow = "hide_weapon";

        private void LateUpdate()
        {
            UpdateWeaponHidden();
            UpdateGunCamera(Time.deltaTime);
        }

        // The aim camera rides the gun (CameraSourceWeapon / Weapon::getCameraVectors): it is placed from the gun
        // model's "<weapon>_offsetgroup" node, a group the gun hangs from, and the aim direction, so when a shot's
        // clip kicks Isaac's hand the view kicks with it. The port's aim framing stays as it is; the camera is moved
        // by how far that node has gone since the shot began. Outside a shot the kick only eases back to nothing, so
        // a change of pose (raising the gun, aiming up or down, a reload) never moves the view.
        private const string GunCameraSuffix = "_offsetgroup";
        private const float GunCameraSettleRate = 12f;
        private Weapon _gunCameraWeapon;
        private Transform _gunCameraNode;
        private Vector3 _gunCameraRest;
        private Vector3 _gunCameraKick;
        private bool _gunCameraFiring;

        private void UpdateGunCamera(float dt)
        {
            if (_camera == null) return;
            if (_weapon != _gunCameraWeapon)
            {
                _gunCameraWeapon = _weapon;
                _gunCameraNode = null;
                _gunCameraKick = Vector3.zero;
                _gunCameraFiring = false;
                if (_weapon != null)
                    foreach (var t in _weapon.GetComponentsInChildren<Transform>(true))
                        if (t.name.EndsWith(GunCameraSuffix, System.StringComparison.Ordinal)) { _gunCameraNode = t; break; }
            }
            // The ripper's view rides the gun outright: the camera reads the node itself, once the aim has bent his arms.
            // The corer's does while its beam runs.
            var kind = _weapon != null && !IsHolding ? _weapon.Definition.Kind : WeaponKind.PlasmaCutter;
            var ripper = kind == WeaponKind.Ripper && ThirdPersonCamera.RipperView;
            var corer = kind == WeaponKind.Corer && ThirdPersonCamera.CorerView;
            _camera.GunNode = ripper || corer ? _gunCameraNode : null;
            _camera.RidesRipper = ripper;
            _camera.GunHolds = _gunCameraNode != null && IsAiming && (ripper && _weapon.HoldsBlade || corer && _weapon.HoldsBeam);
            if (ripper || _gunCameraNode == null || !IsAiming || !_gunCameraNode.gameObject.activeInHierarchy)
            {
                _gunCameraKick = Vector3.zero;
                _gunCameraFiring = false;
                _camera.GunOffset = Vector3.zero;
                return;
            }
            var local = transform.InverseTransformPoint(_gunCameraNode.position);
            var firing = _action == UpperBodyAction.Fire;
            // Each shot measures from where the gun was as it began (a shot fired into another's kick carries on
            // from the kick still showing).
            if (firing && !_gunCameraFiring) _gunCameraRest = local - _gunCameraKick;
            _gunCameraFiring = firing;
            _gunCameraKick = firing
                ? local - _gunCameraRest
                : Vector3.Lerp(_gunCameraKick, Vector3.zero, 1f - Mathf.Exp(-GunCameraSettleRate * dt));
            _camera.GunOffset = ThirdPersonCamera.GunKick ? transform.TransformVector(_gunCameraKick) : Vector3.zero;
        }

        /// <summary>The stomp landed (the animation's "stomp" trigger): what is underfoot gets crushed.</summary>
        public event System.Action Stomped;

        public void Initialize(GameInput input, ThirdPersonCamera camera, CharacterAnimator animator, PlayerArsenal arsenal,
            AimPitchOffset aimPitch, PlayerHealth health, int aimMask)
        {
            _input = input;
            _camera = camera;
            _animator = animator;
            _arsenal = arsenal;
            _arsenal.Switched += OnWeaponSwitched;
            _aimPitch = aimPitch;
            _health = health;
            _aimMask = aimMask;
            _floorMask = GameLayers.PlayerFloorMask;
            _body = GetComponent<CharacterController>();
            _kinesis = GetComponent<PlayerKinesis>();
            _stasis = GetComponent<PlayerStasis>();
            _grapple = GetComponent<PlayerGrapple>();
            _zeroG = GetComponent<PlayerZeroG>();
            _animator.Play(Clip(IsaacRig.Actions.IdleRelaxed), 0f);

            _health.Damaged += OnDamaged;
            _health.Died += OnDied;
            _animator.Triggered += OnAnimationTrigger;
            foreach (var weapon in _arsenal.Weapons)
            {
                var rifle = weapon != null ? weapon.PulseRifle : null;
                if (rifle == null) continue;
                // GameObjectPlayable::doReload / doCoolDown: Isaac vents the overheated rifle and settles it again.
                rifle.Vented += () => PlayRifleClip(RifleVentClip);
                rifle.CooledDown += () => PlayRifleClip(RifleCoolDownClip);
            }
        }

        private const string RifleVentClip = "AC_FLAME_VENT_BURST_RIFLE";
        private const string RifleCoolDownClip = "AC_FLAME_COOL_DOWN_BURST_RIFLE";

        private void PlayRifleClip(string clip)
        {
            if (_health.IsDead || InFullBodyAction || _weapon == null || _weapon.PulseRifle == null) return;
            _action = UpperBodyAction.Reload;
            _animator.PlayUpperBody(clip, 0.1f, restart: true);
        }

        /// <summary>
        /// The Heavy Pulse Rifle fires for as long as Fire is held while aiming (WeaponBurstRifle states 0-2): its
        /// looping AC_FIRE_BURST_RIFLE plays meanwhile and stops with it.
        /// </summary>
        private void UpdatePulseRifle(BurstRifleAction rifle)
        {
            _weapon.TriggerHeld = IsAiming && _input.FireHeld && !rifle.Busy;
            // The shot can start a sequence itself (a killing shot on the boss begins the ending), which has
            // already taken the upper body back: no fire clip on top of it then.
            if (_weapon.TriggerHeld && !rifle.IsFiring && _weapon.TryFire() && !InFullBodyAction && !_health.IsDead)
            {
                _action = UpperBodyAction.Fire;
                _animator.PlayUpperBody(FireClip(), 0.05f, restart: true);
            }
            else if (!rifle.IsFiring && _action == UpperBodyAction.Fire)
            {
                _action = UpperBodyAction.None;
                _animator.StopUpperBody(0.1f);
            }
        }

        private void OnDestroy()
        {
            if (_health == null) return;
            _health.Damaged -= OnDamaged;
            _health.Died -= OnDied;
            if (_animator != null) _animator.Triggered -= OnAnimationTrigger;
        }

        // GameObjectPlayable::doStomp: the spot under the right ankle (dropped onto each enemy's ground plane) hits
        // every stompable enemy whose origin is within 1 m of it (Tweaks 0xce4) as a range hit
        // (HitEvent::initStomp, radius 0xce8 = 1 m, no falloff): each body part whose middle is within 1 m of the
        // spot takes 5 (0xcec), 10 from the second suit on (+0xcf0 at RIG level 0xcf4 = 1), so a stomp lands on
        // most of a body lying on the floor (GameObject::onHit hands it to every segment in range).
        private const float StompDamage = 5f;
        private const float StompSuitBonus = 5f;
        private const float StompRadius = 1f;
        private const string StompFoot = "Rankle";
        private readonly Collider[] _stompHits = new Collider[64];
        private readonly HashSet<DeadSpace.Gameplay.Enemies.IStompable> _stomped = new();
        private Transform _stompFoot;

        /// <summary>A stomp began (Isaac grunts).</summary>
        public event Action StompStarted;

        /// <summary>A stomp landed on an enemy at this point (for the blood).</summary>
        public event Action<Vector3> StompHit;

        private void OnAnimationTrigger(string id)
        {
            if (id == "stomp")
            {
                StompEnemies();
                Stomped?.Invoke();
            }
            else if (id == "fire_stasis") LaunchStasis();
            else if (id == "slash" && _sequenceClip == IsaacRig.Clips.Slash)
            {
                var cut = _onSequenceHit;
                _onSequenceHit = null;
                cut?.Invoke();
            }
        }

        /// <summary>
        /// Something a stomp would hurt right now, within reach of the foot (GameObjectNecromorph::
        /// updateStompEnvironmentFlag, which makes the HUD point its arrow down): the nearest point of it.
        /// </summary>
        public bool TryGetStompTarget(out Vector3 point)
        {
            point = default;
            if (_health.IsDead || InFullBodyAction) return false;
            if (_stompFoot == null) _stompFoot = FindDeep(transform, StompFoot) ?? transform;
            var foot = _stompFoot.position;
            var count = Physics.OverlapSphereNonAlloc(foot, StompRadius, _stompHits, 1 << GameLayers.EnemyHitbox,
                QueryTriggerInteraction.Collide);
            var best = float.MaxValue;
            for (var i = 0; i < count; i++)
            {
                var enemy = _stompHits[i].GetComponentInParent<DeadSpace.Gameplay.Enemies.IStompable>();
                if (enemy == null || !enemy.IsStompable) continue;
                var p = _stompHits[i].ClosestPoint(foot);
                var d = (p - foot).sqrMagnitude;
                if (d >= best) continue;
                best = d;
                point = p;
            }
            return best < float.MaxValue;
        }

        /// <summary>The stomp lands: every body part near the spot under the foot takes the blow.</summary>
        private void StompEnemies()
        {
            if (_stompFoot == null) _stompFoot = FindDeep(transform, StompFoot) ?? transform;
            var foot = _stompFoot.position;
            var damage = StompDamage + (Outfit != null && Outfit.Suit >= 2 ? StompSuitBonus : 0f);
            // Anything with a body part within reach of an enemy origin 1 m from the spot.
            var count = Physics.OverlapSphereNonAlloc(foot, StompRadius * 2f, _stompHits, 1 << GameLayers.EnemyHitbox,
                QueryTriggerInteraction.Collide);
            _stomped.Clear();
            for (var i = 0; i < count; i++)
            {
                var enemy = _stompHits[i].GetComponentInParent<DeadSpace.Gameplay.Enemies.IStompable>();
                if (enemy == null || !enemy.IsStompable || !_stomped.Add(enemy) || !(enemy is Component owner)) continue;
                var target = owner.GetComponentInParent<IDamageable>();
                if (target == null) continue;
                var origin = owner.transform.position;
                var up = owner.transform.up;
                var spot = foot - up * Vector3.Dot(foot - origin, up);
                if ((origin - spot).sqrMagnitude > StompRadius * StompRadius) continue;
                foreach (var part in owner.GetComponentsInChildren<Collider>())
                {
                    if (part.gameObject.layer != GameLayers.EnemyHitbox || !part.enabled) continue;
                    var middle = part.bounds.center;
                    if ((middle - spot).sqrMagnitude > StompRadius * StompRadius) continue;
                    target.TakeHit(new HitInfo(damage, middle, Vector3.up, Vector3.down, part, Vector3.zero, DamageSource.Stomp));
                    StompHit?.Invoke(middle);
                }
            }
        }

        // ---- the plasma saw on enemies (GameObjectPlayable::doSlash) ----
        // An enemy is in the saw's reach when it is alive, offers itself to the saw (a slasher on its feet and not
        // playing dead), its origin is within 2 m of Isaac's and it is in front of him (GameObjectNecromorph::
        // updateSlashEnvironmentFlag; Tweaks 0xd08 range, 0xd0c facing). The blade connects at the clip's "slash"
        // event at his left wrist: every enemy whose origin is within 2 m of it in front of him (0xd10, 0xd14:
        // within 90°) takes 33.5 (0xd18) on its part nearest the blade.
        private const float SawReach = 2f;
        private const float SawFacing = 0.25f;
        private const float SawConeDegrees = 90f;
        private const float SawDamage = 33.5f;
        private const string SawHand = "Lwrist";
        private readonly Collider[] _sawHits = new Collider[64];
        private readonly List<NecromorphBody> _sawTargets = new();
        private Transform _sawHand;
        // The enemy the prompt offered when the swing began: it is cut if it is still near, whatever the blade's
        // pose (the wrist is raised well above the enemy's origin, and the enemy may have stepped back meanwhile).
        private NecromorphBody _sawPrompted;
        private const float SawPromptedGrace = 1f;

        /// <summary>The saw cut into an enemy here (blood, the blade's sound).</summary>
        public event Action<Vector3> SawHit;

        /// <summary>
        /// The nearest living enemy the saw could cut now (Interact swings it; the HUD points its arrow up at it).
        /// </summary>
        public bool TryGetSlashTarget(out Vector3 point) => TryGetSlashTarget(out point, out _);

        private bool TryGetSlashTarget(out Vector3 point, out NecromorphBody target)
        {
            point = default;
            target = null;
            if (!CanSlash) return false;
            var from = transform.position + Vector3.up;
            // Hitboxes reach out from their body; any body with a part this near may have its origin in range.
            var count = Physics.OverlapSphereNonAlloc(from, SawReach + 1f, _sawHits, 1 << GameLayers.EnemyHitbox, QueryTriggerInteraction.Collide);
            var best = float.MaxValue;
            for (var i = 0; i < count; i++)
            {
                var body = _sawHits[i].GetComponentInParent<NecromorphBody>();
                if (body == null || body.IsDead || !body.Slashable) continue;
                var toward = body.transform.position - transform.position;
                var d = toward.sqrMagnitude;
                if (d >= SawReach * SawReach || d >= best) continue;
                toward.y = 0f;
                if (toward.sqrMagnitude > 1e-4f && Vector3.Dot(toward.normalized, transform.forward) < SawFacing) continue;
                best = d;
                point = _sawHits[i].ClosestPoint(from);
                target = body;
            }
            return best < float.MaxValue;
        }

        /// <summary>Swings the saw at the enemy in reach, if there is one.</summary>
        public bool TrySlashEnemy()
        {
            if (!TryGetSlashTarget(out _, out var target) || !TrySlash(CutEnemies)) return false;
            _sawPrompted = target;
            return true;
        }

        private void CutEnemies()
        {
            if (_sawHand == null) _sawHand = FindDeep(transform, SawHand) ?? transform;
            var blade = _sawHand.position;
            var prompted = _sawPrompted;
            _sawPrompted = null;
            var count = Physics.OverlapSphereNonAlloc(blade, SawReach + SawPromptedGrace + 1f, _sawHits, 1 << GameLayers.EnemyHitbox, QueryTriggerInteraction.Collide);
            _sawTargets.Clear();
            for (var i = 0; i < count; i++)
            {
                var body = _sawHits[i].GetComponentInParent<NecromorphBody>();
                if (body == null || body.IsDead || _sawTargets.Contains(body)) continue;
                var toward = body.transform.position - transform.position;
                toward.y = 0f;
                if (body == prompted)
                {
                    // The one the prompt showed: still within reach of Isaac, give or take the step it took.
                    var reach = SawReach + SawPromptedGrace;
                    if (toward.sqrMagnitude >= reach * reach) continue;
                }
                else
                {
                    // Others: their origin within reach of the blade along the floor (the wrist is high above the
                    // enemies' feet), in front of Isaac.
                    var fromBlade = body.transform.position - blade;
                    fromBlade.y = 0f;
                    if (fromBlade.sqrMagnitude >= SawReach * SawReach) continue;
                    if (toward.sqrMagnitude > 1e-4f && Vector3.Angle(transform.forward, toward) >= SawConeDegrees) continue;
                }
                _sawTargets.Add(body);
                // Its part nearest the blade takes the cut.
                Collider part = null;
                var nearest = float.MaxValue;
                for (var j = 0; j < count; j++)
                {
                    if (_sawHits[j].GetComponentInParent<NecromorphBody>() != body) continue;
                    var d = (_sawHits[j].ClosestPoint(blade) - blade).sqrMagnitude;
                    if (d >= nearest) continue;
                    nearest = d;
                    part = _sawHits[j];
                }
                var point = part != null ? part.ClosestPoint(blade) : body.transform.position + Vector3.up;
                body.TakeHit(new HitInfo(SawDamage, point, -transform.forward, transform.forward, part, Vector3.up, DamageSource.Saw));
                SawHit?.Invoke(point);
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

        // ---- full-body sequences: the saw slash, the saw pickup scene ----

        private string _sequenceClip;
        private Action _onSequenceHit;

        /// <summary>Whether Isaac owns the plasma saw (needed to cut things open).</summary>
        public bool HasSaw { get; private set; }

        public void SetHasSaw(bool hasSaw) => HasSaw = hasSaw;

        /// <summary>A full-body clip started or ended (the saw shows itself during the slash).</summary>
        public event Action<string> SequenceStarted;
        public event Action<string> SequenceEnded;

        /// <summary>GameObjectPlayable::canSlash: he has it, isn't frozen (flag 2) and is in no other move.</summary>
        public bool CanSlash => HasSaw && !Frozen && !InFullBodyAction && !_health.IsDead;

        /// <summary>
        /// Swings the plasma saw up (AC_MELEE_UPWARDS_SLASH); <paramref name="onCut"/> runs at the clip's "slash"
        /// event, when the blade connects. He swings the way he stands (GameObjectPlayable::startSlash turns him to
        /// nothing): the camera is behind him, so turning him to the target threw the whole view round.
        /// </summary>
        public bool TrySlash(Action onCut)
        {
            if (!CanSlash) return false;
            PlaySequence(IsaacRig.Clips.Slash, onCut);
            return true;
        }

        /// <summary>
        /// Isaac takes up a weapon for the first time (AC_WEAPONCOLLECT_&lt;weapon&gt;). As GameObjectPlayable state 0x1e
        /// does, he is first put on the level's marker for the scene (<paramref name="spot"/>, a locator_marker
        /// standing in front of the rack and facing it), if there is one; the scene's camera is authored around it.
        /// </summary>
        public bool PlayWeaponCollect(string weapon, Transform spot)
        {
            var clip = IsaacRig.Clips.WeaponCollect(weapon);
            if (_animator.Set.IndexOf(clip) < 0 || _health.IsDead) return false;
            if (_kinesis != null) _kinesis.Drop();
            if (spot != null)
            {
                var stand = spot.position;
                stand.y = transform.position.y;
                _body.enabled = false;
                transform.SetPositionAndRotation(stand, DeadSpace.World.SceneFacing.Of(spot));
                _body.enabled = true;
            }
            PlaySequence(clip, null);
            return true;
        }

        /// <summary>
        /// The control room scene (GameObjectCinematic2::stateTransition(1)): Isaac is put on the room's transform
        /// and plays SECOND_CINEMATIC, dropping whatever kinesis holds.
        /// </summary>
        public bool PlayControlRoomScene(Vector3 position, Quaternion rotation)
        {
            if (_animator.Set.IndexOf(IsaacRig.Clips.SecondCinematic) < 0 || _health.IsDead) return false;
            if (_kinesis != null) _kinesis.Drop();
            _body.enabled = false;
            _zeroG?.StandUp();
            transform.SetPositionAndRotation(position, rotation);
            _body.enabled = _zeroG == null || !_zeroG.Active;
            PlaySequence(IsaacRig.Clips.SecondCinematic, null);
            return true;
        }

        /// <summary>
        /// Moves Isaac to <paramref name="position"/> at once (GameObjectPlayable::teleport), facing
        /// <paramref name="rotation"/> if given. Momentum is kept; the camera follows on its next update.
        /// </summary>
        public void Teleport(Vector3 position, Quaternion? rotation = null)
        {
            _body.enabled = false;
            _zeroG?.StandUp();
            transform.SetPositionAndRotation(position, rotation ?? transform.rotation);
            // In zero gravity the boots' own body stands in for the (upright) controller.
            _body.enabled = _zeroG == null || !_zeroG.Active;
            if (rotation.HasValue) _camera.SnapBehindTarget();
        }

        /// <summary>
        /// Whether Isaac is free to raise the locator (GameObjectPlayable::doLocatorMeshAnim: standing, or holding a
        /// prop with kinesis, which he lets go of first; canUseLocator: not while frozen, flag 0x20).
        /// </summary>
        public bool CanUseLocator => !Frozen && !InFullBodyAction && !_health.IsDead;

        /// <summary>The full-body clip playing (locator, pickup scene, slash), or null.</summary>
        public string SequenceClip => _sequenceClip;

        /// <summary>Plays a full-body clip that holds Isaac still (the locator's raise / hold / lower).</summary>
        public void PlayFullBody(string clip) => PlaySequence(clip, null);

        /// <summary>
        /// A scripted full-body clip, if the model has it and Isaac is alive (GameObjectPlayable::doDementiaShakeOff:
        /// Isaac shaking off a hallucination). He drops whatever kinesis holds first.
        /// </summary>
        /// <param name="holdAtEnd">He stays in the clip's last pose until something else is played (the store's suit
        /// scene keeps him inside while the store lights up).</param>
        public bool TryPlayFullBody(string clip, bool holdAtEnd = false)
        {
            if (_animator.Set.IndexOf(clip) < 0 || _health.IsDead) return false;
            if (_kinesis != null) _kinesis.Drop();
            PlaySequence(clip, null);
            _holdSequence = holdAtEnd;
            return true;
        }

        private bool _holdSequence;

        /// <summary>A held full-body clip has reached its last pose.</summary>
        public bool SequenceAtEnd => _sequenceClip != null && _animator.CurrentClip == _sequenceClip && _animator.IsFinished;

        /// <summary>
        /// Straight to standing idle with no blend from the pose before: a scene that has just put him on its exit
        /// mark would otherwise slide him across from where its last pose stood relative to the old spot.
        /// </summary>
        public void CutToIdle()
        {
            if (!_health.IsDead) _animator.Play(Clip(IsaacRig.Actions.IdleRelaxed), 0f, restart: true);
        }

        /// <summary>Ends a looping full-body clip.</summary>
        public void EndFullBody()
        {
            if (_sequenceClip == null) return;
            var ended = _sequenceClip;
            _sequenceClip = null;
            // Dead, he stays as he fell.
            if (!_health.IsDead) _animator.Play(Clip(IsaacRig.Actions.IdleRelaxed), 0.15f);
            SequenceEnded?.Invoke(ended);
        }

        private void PlaySequence(string clip, Action onHit)
        {
            // Nothing gets him up again.
            if (_health.IsDead) return;
            _animator.StopUpperBody(0.05f);
            _action = UpperBodyAction.None;
            if (_weapon != null) _weapon.TriggerHeld = false;
            _velocity = Vector3.zero;
            _sequenceClip = clip;
            _holdSequence = false;
            _onSequenceHit = onHit;
            _animator.Play(clip, 0.1f, restart: true);
            SequenceStarted?.Invoke(clip);
        }

        private void UpdateSequence()
        {
            if (_sequenceClip == null || (_animator.CurrentClip == _sequenceClip && (!_animator.IsFinished || _holdSequence))) return;
            var ended = _sequenceClip;
            // A swing played to its end whose "slash" event was skipped (a long frame) still cuts.
            var missed = _animator.CurrentClip == ended && _animator.IsFinished ? _onSequenceHit : null;
            _onSequenceHit = null;
            missed?.Invoke();
            _sequenceClip = null;
            // The quick turn's clip swings him round; at its end he faces the other way himself.
            if (ended == _quickTurnClip)
            {
                _quickTurnClip = null;
                transform.rotation = Quaternion.AngleAxis(QuickTurnDegrees, _turnUp) * _turnFrom;
                _camera?.EndTurn();
            }
            SequenceEnded?.Invoke(ended);
        }

        private Transform _model;

        /// <summary>
        /// Over his left shoulder Isaac is drawn mirrored, his gun in his left hand, so the camera looks past his empty
        /// side as it does on the right. Only the drawing changes: his body, aim and controls stay as they are.
        /// </summary>
        private void MirrorModel(bool mirrored)
        {
            if (_model == null) _model = transform.Find("Model");
            if (_model == null) return;
            var sideways = mirrored ? -1f : 1f;
            var scale = _model.localScale;
            if (Mathf.Approximately(scale.x, sideways * Mathf.Abs(scale.x))) return;
            _model.localScale = new Vector3(sideways * Mathf.Abs(scale.x), scale.y, scale.z);
        }

        private string _quickTurnClip;
        private Quaternion _turnFrom;
        private Vector3 _turnUp;

        // AC_TURN_180's clip leads with the head (right round) while the legs step in place: he himself turns
        // through it at a steady rate (as ai::ActionQuickTurn turns its owner by the angle over the clip's length),
        // so nothing snaps round at its end.
        private const float QuickTurnDegrees = 180f;

        private void UpdateQuickTurn()
        {
            if (_quickTurnClip == null || _animator.CurrentClip != _quickTurnClip) return;
            var t = Mathf.Clamp01(_animator.NormalizedTime);
            transform.rotation = Quaternion.AngleAxis(QuickTurnDegrees * t, _turnUp) * _turnFrom;
        }

        /// <summary>He turned round (the quick turn tutorial's flag 0x1000).</summary>
        public event Action QuickTurned;

        /// <summary>
        /// The quick turn (touch's double tap on the character, event 8; GameObjectPlayable state 2, AC_TURN_180):
        /// anything in hand stops and he turns round on the spot. Not mid-stasis or in another full-body action
        /// (canQuickTurn, canChangeFacing).
        /// </summary>
        private bool TryQuickTurn()
        {
            if (!_input.QuickTurnPressed || InFullBodyAction || IsHolding || _action == UpperBodyAction.Stasis) return false;
            var clip = IsaacRig.Clips.Turn180;
            if (_animator.Set.IndexOf(clip) < 0) return false;
            _animator.StopUpperBody(0.05f);
            _action = UpperBodyAction.None;
            _quickTurnClip = clip;
            PlayFullBody(clip);
            _turnFrom = transform.rotation;
            _turnUp = transform.up;
            // The camera swings round after him, free or held behind.
            _camera?.FollowTurn();
            QuickTurned?.Invoke();
            return true;
        }

        private void Update()
        {
            if (_input == null) return;
            var dt = Time.deltaTime;
            // The camera over his other shoulder, to see round the other side (Accessibility > Camera shoulder).
            if (_input.ShoulderSwapPressed && !_health.IsDead) ThirdPersonCamera.SwapShoulder();
            MirrorModel(ThirdPersonCamera.OnLeftShoulder);
            // Touch plays with the original's camera whatever the option says, as the phone did.
            var original = OriginalCamera || _input.CurrentDevice == DeadSpace.Input.ControlDevice.Touch;
            UpdateQuickTurn();
            // In zero gravity too: the original's Isaac always faces where its camera looks, on any surface. Not
            // through a jump, though: the view rides the flight and then eases behind where he will stand, while his
            // own facing tumbles as he swings round onto the surface (following it, the view lurched and snapped).
            if (_camera != null) _camera.LockedBehind = original && (_zeroG == null || !_zeroG.InFlight);
            // Paused, he stays as he is: with no time passing a change of clip has no blend and shows at once, so the
            // run button (also a menu's previous tab) flicked him between his walk and his run behind the options.
            if (dt <= 0f) return;

            if (_health.IsDead)
            {
                Move(dt);
                return;
            }

            UpdateSequence();
            if (_health.IsDead) return;
            if (_zeroG != null)
            {
                _zeroG.UpdateEnvironment(_supported);
                if (_zeroG.UpdateFlight(dt))
                {
                    // Drifting across: no aiming or acting until he lands.
                    IsAiming = false;
                    _camera.IsAiming = false;
                    _aimPitch.Active = false;
                    _sight.Visible = false;
                    _velocity = Vector3.zero;
                    return;
                }
            }
            var wasAiming = IsAiming;
            IsAiming = IsArmed && !Frozen && !ActionsLocked && _input.IsAiming && !InFullBodyAction && !IsHolding;
            // Letting go of aim puts the gun back to idle (GameObjectPlayable::setAiming): the corer's beam and the
            // ripper's blade end with it, rather than staying out on the last aim line.
            if (wasAiming && !IsAiming && _arsenal != null) _arsenal.Current?.StopAction();
            _camera.IsAiming = IsAiming || IsHolding;
            // GameObjectPlayable::setRunning: the camera knows when he runs (the FOV hallucination works on it).
            _camera.IsRunning = !_camera.IsAiming && !InFullBodyAction && _input.IsRunning && _input.Move.sqrMagnitude > 0.04f;
            _aimPitch.Active = IsAiming || (IsHolding && _input.IsAiming && !InFullBodyAction);
            UpdateAimPoint();

            UpdateActions();
            // His own shot can kill him (it bursts an exploder's sac or a canister beside him). The death clip is
            // playing by now, and the rest of the frame would put him back on his feet, there to stay.
            if (_health.IsDead) return;
            // Kinesis still controls the arms during its release clip, even after the prop is gone.
            _aimPitch.Follow = _action == UpperBodyAction.Stasis ? AimPitchOffset.Mode.Hold
                : IsHolding || _action == UpperBodyAction.Kinesis ? AimPitchOffset.Mode.View
                : AimPitchOffset.Mode.Barrel;
            var planar = Move(dt);
            UpdateFacing(planar, dt);
            UpdateAnimation(planar);
            _sight.Visible = IsAiming && !_weapon.IsReloading && _action != UpperBodyAction.Reload;
        }

        private bool IsHolding => _kinesis != null && _kinesis.IsHolding;

        private bool IsStomping => _animator.CurrentClip == Clip(IsaacRig.Actions.Stomp) && !_animator.IsFinished;

        /// <summary>Stomping or playing a sequence: no moving, aiming or other actions meanwhile.</summary>
        private bool InFullBodyAction => IsStomping || _sequenceClip != null || IsGrappled || (_zeroG != null && _zeroG.InFlight);

        /// <summary>
        /// The original's crosshair (GameObjectPlayable::showCrosshair): alive, with a usable weapon, NOT aiming
        /// (+0x1ed, set by setAiming, must be clear), and in none of the states that take him over (grapples,
        /// sequences, zero-G flight, cinematics).
        /// </summary>
        public bool ShowsOriginalCrosshair =>
            IsArmed && !_health.IsDead && !IsAiming && !InFullBodyAction && !Frozen && !ActionsLocked;

        /// <summary>An enemy has hold of Isaac (PlayerGrapple drives him meanwhile).</summary>
        public bool IsGrappled => _grapple != null && _grapple.IsActive;

        /// <summary>
        /// Set before a kill whose own clip has already shown the death (the boss eating him): no death clip, death
        /// camera or cry follows; the death screen comes up over the scene as it stands.
        /// </summary>
        public bool DeathAlreadyShown { get; set; }

        /// <summary>The weapon could be raised now (touch's tap to aim, GameObjectPlayable::canRaiseWeapon).</summary>
        public bool CanRaiseWeapon => IsArmed && !Frozen && !ActionsLocked && !InFullBodyAction && !IsHolding;

        /// <summary>Kinesis is holding a prop.</summary>
        public bool HoldingKinesis => IsHolding;

        /// <summary>The weapon in hand fires for as long as fire is held (the Heavy Pulse Rifle).</summary>
        public bool HoldsFire => _weapon != null && _weapon.PulseRifle != null;

        /// <summary>
        /// Free to be grabbed (GameObjectPlayable::canGrapple): alive, not grabbed already, not in a full-body move
        /// (a stomp, a weapon pickup scene) and not holding a prop with kinesis.
        /// </summary>
        public bool CanBeGrappled => !_health.IsDead && !InFullBodyAction && !IsHolding;

        /// <summary>The weapon aims at whatever is under the screen centre.</summary>
        private void UpdateAimPoint()
        {
            var view = _camera.transform;
            var range = _weapon.Definition.Range;
            var distance = Physics.Raycast(view.position, view.forward, out var hit, range, _aimMask, QueryTriggerInteraction.Ignore)
                ? hit.distance
                : range;
            _weapon.AimPoint = view.position + view.forward * distance;
            _weapon.AimDirection = view.forward;
            // His body bends towards the crosshair past any door on the move: a slamming door's panels crossing
            // the line every slam jumped the target near and far, and his head and arms bobbed with it.
            // Nor does it snap as the crosshair crosses an edge: the nearest hit jumping from rock a few metres off to
            // open space far beyond moved the bend several degrees in a frame, and over the mines' broken rock his
            // whole rig shook as the view swept. The distance glides there instead (on a log scale, so near and far
            // changes take as long).
            var bodyDistance = Mathf.Max(BodyAimDistance(view, range), MinBodyAimDistance);
            if (!_aimPitch.Active || _bodyAimDistance <= 0f) _bodyAimDistance = bodyDistance;
            else
                _bodyAimDistance = Mathf.Exp(Mathf.Lerp(Mathf.Log(_bodyAimDistance), Mathf.Log(bodyDistance),
                    1f - Mathf.Exp(-BodyAimSettleRate * Time.deltaTime)));
            _aimPitch.LookTarget = view.position + view.forward * _bodyAimDistance;
        }

        private const float BodyAimSettleRate = 10f;
        private float _bodyAimDistance;

        private readonly RaycastHit[] _aimHits = new RaycastHit[16];

        private float BodyAimDistance(Transform view, float range)
        {
            var count = Physics.RaycastNonAlloc(view.position, view.forward, _aimHits, range, _aimMask, QueryTriggerInteraction.Ignore);
            var nearest = range;
            for (var i = 0; i < count; i++)
            {
                var hit = _aimHits[i];
                if (hit.distance >= nearest) continue;
                var door = hit.collider.GetComponentInParent<Level.Door>();
                if (door != null && (door.IsHazard || !door.IsShut)) continue;
                nearest = hit.distance;
            }
            return nearest;
        }

        /// <summary>
        /// Held still, no actions (GameObjectPlayable::setFreezeFlag, e.g. during a hallucination or a cutscene).
        /// Anything the gun was holding out (the corer's beam) ends with it.
        /// </summary>
        public bool Frozen
        {
            get => _frozen;
            set
            {
                if (value && !_frozen && _arsenal != null) _arsenal.Current?.StopAction();
                _frozen = value;
            }
        }

        private bool _frozen;

        /// <summary>GameObjectPlayable::canEnterRig: the RIG menu stays shut while he is frozen (flag 0x80).</summary>
        public bool CanEnterRig => !Frozen && !_health.IsDead;

        /// <summary>
        /// He can walk but do nothing else: no aiming, shooting or other actions (setFreezeFlag with only the
        /// movement bit cleared, e.g. while a hallucination has him in a slasher's body).
        /// </summary>
        public bool ActionsLocked { get; set; }

        /// <summary>Walking about (for a puppet that copies his steps).</summary>
        public bool IsMoving => _velocity.sqrMagnitude > 0.05f;

        /// <summary>His velocity over the ground.</summary>
        public Vector3 Velocity => _velocity;

        /// <summary>The camera following Isaac (scripted views take it over with BlendTo).</summary>
        public ThirdPersonCamera ViewCamera => _camera;

        /// <summary>The options' auto reload: firing an empty weapon reloads it.</summary>
        public bool AutoReload { get; set; } = true;

        /// <summary>
        /// The options' original camera: the look controls turn Isaac, the camera stays behind him and he walks and
        /// strafes the way he faces (see <see cref="ThirdPersonCamera.LockedBehind"/>), in zero gravity too, turning
        /// about the surface he stands on.
        /// </summary>
        public bool OriginalCamera { get; set; }

        private void UpdateActions()
        {
            if (Frozen || ActionsLocked || _sequenceClip != null || IsGrappled)
            {
                // Nothing reads Fire meanwhile: let the trigger go, or a pulse rifle stream held into a grab would
                // keep firing (and its loop sounding) for as long as the grab lasts.
                if (_weapon != null) _weapon.TriggerHeld = false;
                return;
            }
            if (_action != UpperBodyAction.None && _animator.IsUpperFinished)
            {
                if (_action == UpperBodyAction.Stasis) LaunchStasis(); // in case the clip had no trigger
                _action = UpperBodyAction.None;
            }
            if (UpdateKinesis()) return;
            // In zero gravity Jump leaps at the surface under the crosshair (the phone's shake): tested every frame
            // he stands (the crosshair shows green while he could), aiming or not (tryJump2).
            if (_zeroG != null && _zeroG.Active && !InFullBodyAction) _zeroG.PreviewJump(_camera.transform.position, _camera.transform.forward);
            // On one key with Stomp, it jumps only while aiming; with the weapon down it stomps.
            if (_input.JumpPressed && _zeroG != null && _zeroG.Active && !InFullBodyAction && (IsAiming || !_input.JumpSharesStomp))
            {
                var view = _camera.transform;
                if (_zeroG.TryJump(view.position, view.forward))
                {
                    _animator.StopUpperBody(0.05f);
                    _action = UpperBodyAction.None;
                }
                return;
            }
            if (TryQuickTurn()) return;
            if (_input.StompPressed && !InFullBodyAction)
            {
                _animator.StopUpperBody(0.05f);
                _action = UpperBodyAction.None;
                _animator.Play(Clip(IsaacRig.Actions.Stomp), 0.1f, restart: true);
                StompStarted?.Invoke();
                return;
            }

            if (!IsArmed) return;
            if (UpdateWeaponChange()) return;
            if (_input.AltFirePressed) _weapon.ToggleAltMode();
            if (UpdateStasis()) return;

            var pulseRifle = _weapon.PulseRifle;
            if (pulseRifle != null)
            {
                UpdatePulseRifle(pulseRifle);
                return;
            }
            var wantsReload = _input.ReloadPressed || (AutoReload && IsAiming && _input.FirePressed && _weapon.AmmoInClip == 0 && !_weapon.IsBusy);
            if (wantsReload && _action != UpperBodyAction.Reload) TryReload();
            else if (IsAiming && _input.FirePressed && _action != UpperBodyAction.Reload && _weapon.TryFire() && !InFullBodyAction &&
                     !_health.IsDead)
            {
                _action = UpperBodyAction.Fire;
                _animator.PlayUpperBody(FireClip(), 0.05f, restart: true);
            }
        }

        /// <summary>
        /// A weapon key or the wheel (GameObjectPlayable::changeWeapon): puts the weapon away, dropping a reload in
        /// progress, and takes out the chosen one. Not in the middle of a stomp, a scene, kinesis or stasis.
        /// </summary>
        private bool UpdateWeaponChange()
        {
            var slot = _input.WeaponSlotPressed;
            var cycle = _input.WeaponCycle;
            if (slot < 0 && cycle != 0) slot = _arsenal.NextOwned(cycle);
            if (slot < 0 || slot == _arsenal.CurrentSlot || !_arsenal.CanEquip(slot)) return false;
            if (InFullBodyAction || IsHolding || _action is UpperBodyAction.Stasis or UpperBodyAction.Kinesis) return false;
            if (_action != UpperBodyAction.None)
            {
                _action = UpperBodyAction.None;
                _animator.StopUpperBody(0.1f);
            }
            return _arsenal.Equip(slot);
        }

        private void OnWeaponSwitched(Weapon old, Weapon now, bool quiet)
        {
            if (old != null && old.Sight != null) old.Sight.Visible = false;
            now.gameObject.SetActive(IsArmed);
            _aimPitch.SetBarrel(now.BarrelStart, now.AimEnd);
            if (!quiet) WeaponChanged?.Invoke();
        }

        /// <summary>Isaac's firing clip for the weapon and mode (e.g. AC_FIRE_LINEGUN_SECONDARY).</summary>
        private string FireClip()
        {
            var definition = _weapon.Definition;
            var action = _weapon.AltMode ? definition.AltFireAction : definition.FireAction;
            if (action.StartsWith("AC_", System.StringComparison.Ordinal)) return action;
            return action.EndsWith(definition.AnimationSuffix) || action.Contains("_" + definition.AnimationSuffix + "_")
                ? "AC_" + action
                : Clip(action);
        }

        /// <summary>
        /// Stasis while aiming (WeaponStasis::onTryFire): the firing clip plays and the blast leaves at its
        /// "fire_stasis" trigger. True when it started.
        /// </summary>
        private bool UpdateStasis()
        {
            if (_stasis == null || !_input.StasisPressed || !IsAiming || !_stasis.CanFire) return false;
            if (_action is UpperBodyAction.Reload or UpperBodyAction.Stasis) return false;
            _action = UpperBodyAction.Stasis;
            _stasisPending = true;
            var clip = Clip(IsaacRig.Actions.FireStasis);
            _actionBlend = BlendTime(clip);
            _animator.PlayUpperBody(clip, _actionBlend, restart: true);
            return true;
        }

        // The fade into the action playing (whole body when standing).
        private float _actionBlend = 0.15f;

        /// <summary>
        /// A clip's own fade in from the model's clip definitions ("blendTime": 200 ms for firing stasis, 150 for
        /// the kinesis clips). Cutting in faster made Isaac snap into the pose, a jerk the original doesn't have.
        /// </summary>
        private float BlendTime(string clip, float fallback = 0.15f)
        {
            var definition = _animator.Set.DefinitionOf(_animator.Set.IndexOf(clip));
            return definition != null && definition.BlendTime > 0f ? definition.BlendTime : fallback;
        }

        private void LaunchStasis()
        {
            if (!_stasisPending) return;
            _stasisPending = false;
            _stasis.Launch(_weapon.AimPoint);
        }

        /// <summary>Kinesis input; true while it owns the upper body (holding a prop), so nothing else acts.</summary>
        private bool UpdateKinesis()
        {
            if (_kinesis == null || InFullBodyAction) return false;
            if (_kinesis.IsHolding)
            {
                if (_input.FirePressed) _kinesis.Throw();
                else if (_input.KinesisPressed) _kinesis.Drop();
                // Throwing and letting go both end on the deactivate clip (GameObjectPlayable::getAnim, state 0x12).
                if (!_kinesis.IsHolding) PlayKinesis(IsaacRig.Clips.KinesisDeactivate);
                _wasHolding = _kinesis.IsHolding;
                return true;
            }
            if (_wasHolding)
            {
                // Let go of from outside (a power cell socket took it, a stomp box broke in his grip).
                _wasHolding = false;
                PlayKinesis(IsaacRig.Clips.KinesisDeactivate);
                return true;
            }
            if (!_input.KinesisPressed || !_kinesis.IsAvailable || _action == UpperBodyAction.Reload) return false;
            if (!_kinesis.TryGrab()) return false;
            _wasHolding = true;
            PlayKinesis(IsaacRig.Clips.KinesisActivate);
            return true;
        }

        private bool _wasHolding;

        private void PlayKinesis(string clip)
        {
            _action = UpperBodyAction.Kinesis;
            _actionBlend = BlendTime(clip);
            _animator.PlayUpperBody(clip, _actionBlend, restart: true);
        }

        private void TryReload()
        {
            var clip = Clip(IsaacRig.Actions.Reload);
            var index = _animator.Set.IndexOf(clip);
            var length = index >= 0 ? _animator.Set.LengthOf(index) : 1.5f;
            if (!_weapon.BeginReload(length)) return;

            _action = UpperBodyAction.Reload;
            _animator.PlayUpperBody(clip, 0.1f, restart: true);
        }

        private void OnDamaged(float amount)
        {
            if (_health.IsDead || InFullBodyAction || _action == UpperBodyAction.Reload) return;
            if (IsHolding)
            {
                // Hit while holding something: the kinesis flinch (getAnim's damage state with kinesis active).
                PlayKinesis(IsaacRig.Clips.KinesisHit);
                return;
            }
            // GameObjectPlayable::getAnim: the aiming flinch, or the lowered-gun one.
            if (_animator.PlayUpperBody(Clip(IsAiming ? IsaacRig.Actions.Damage : IsaacRig.Actions.DamagePassive), 0.05f, restart: true))
                _action = UpperBodyAction.Flinch;
        }

        private void OnDied()
        {
            IsAiming = false;
            _camera.IsAiming = false;
            _aimPitch.Active = false;
            _sight.Visible = false;
            if (_kinesis != null) _kinesis.Drop();
            _action = UpperBodyAction.None;
            _animator.StopUpperBody(0.1f);
            // A grapple kill keeps its own clip and view through the enemy's finishing move; so does a death a
            // sequence has already shown (the boss's failure ending).
            if (IsGrappled || DeathAlreadyShown) return;
            // Killed with swarm on him (GameObjectPlayable state 10): he falls under them.
            var swarm = GetComponent<PlayerSwarm>();
            var death = swarm != null && swarm.InGrip && _animator.Set.IndexOf(IsaacRig.Clips.SwarmAttachedDeath) >= 0
                ? IsaacRig.Clips.SwarmAttachedDeath
                : Clip(IsaacRig.Actions.Death);
            _animator.Play(death, 0.1f, restart: true);
            DeathCamera();
        }

        // GameObjectPlayable::stateTransition (death): use camera mode 3 for a normal death.
        private const string DeathCameraLocator = "locator_camera_position_death";

        private void DeathCamera()
        {
            var oxygen = GetComponent<PlayerOxygen>();
            if (_camera == null || (oxygen != null && oxygen.InVacuum && oxygen.Seconds <= 0f)) return;
            var anchor = FindDeep(transform, DeathCameraLocator);
            if (anchor != null) _camera.BlendTo(anchor, 0f);
        }

        /// <summary>
        /// GameObjectPlayable::getAnim: an action's clip (firing, stasis, reloading, holding a prop) plays on the
        /// whole body, and only walking gives the legs their own clip (WALK_LEGSONLY). Grabbing or letting go of a
        /// prop and flinching keep the whole body even then. True when the legs follow the upper body's clip.
        /// </summary>
        private bool WholeBody(bool moving) =>
            (!moving || _action is UpperBodyAction.Kinesis or UpperBodyAction.Flinch) &&
            _animator.FollowUpperBody(_action is UpperBodyAction.Kinesis or UpperBodyAction.Stasis ? _actionBlend : 0.15f);

        private Vector3 Move(float dt)
        {
            var stick = _health.IsDead || Frozen ? Vector2.zero : Vector2.ClampMagnitude(_input.Move, 1f);
            var wish = _camera.YawRotation * new Vector3(stick.x, 0, stick.y);

            var speed = InFullBodyAction ? 0f : IsAiming || IsHolding ? aimSpeed : _input.IsRunning ? runSpeed : walkSpeed;
            // Held in place (a scene, a hallucination, a grab, a whole-body clip): he stops at once rather than
            // easing out of his last step, which slid him and turned him towards it while the scene played.
            if (Frozen || InFullBodyAction) _velocity = Vector3.zero;
            else _velocity = Vector3.MoveTowards(_velocity, wish * speed, acceleration * dt);

            if (_zeroG != null && _zeroG.Active)
            {
                // Magnetic boots: no falling, the surface he stands on is his floor.
                _zeroG.Walk(_velocity, dt);
                return _velocity;
            }
            _verticalSpeed = _body.isGrounded ? -1f : _verticalSpeed - gravity * dt;
            // Over a gap in the floor's collision narrower than the probe (the notches by 02_mines_02's tunnel
            // doors), he walks on as the original does instead of dropping through.
            var grounded = _body.isGrounded;
            if (!grounded && _verticalSpeed <= 0f && FloorAcrossGap(out var floorY))
            {
                grounded = true;
                _verticalSpeed = 0f;
                // Onto it, up or down: held at a lip just above it (stepping off a zero-G chamber's edge barrier),
                // he hovered there, never touching ground.
                var lift = floorY - transform.position.y;
                if (Mathf.Abs(lift) > 1e-3f) _body.Move(Vector3.up * lift);
            }
            else if (!grounded && _verticalSpeed <= 0f && NothingBelow(transform.position))
            {
                // GameObject::snapToFloor finds nothing and leaves him where he is: he walks on at his height.
                grounded = true;
                _verticalSpeed = 0f;
            }
            _supported = grounded;
            if (grounded) _velocity = KeepOnFloor(_velocity);
            _body.Move((_velocity + Vector3.up * _verticalSpeed) * dt);
            return _velocity;
        }

        /// <summary>
        /// A clip's own travel (thrown by a brute's charge or a blast), over the floor and against walls only: Move
        /// goes on holding him up meanwhile. The throw fell by itself once, and dropped him out of the level through
        /// the holes in the floor's collision at the mines' tunnel doors, which he walks over.
        /// </summary>
        public void Carry(Vector3 step)
        {
            if (!_body.enabled || step.sqrMagnitude < 1e-10f) return;
            _body.Move(_supported ? KeepOnFloor(step.normalized) * step.magnitude : step);
        }

        // How far ahead of his feet the floor must go on, and how far it may drop at a step.
        // The probe is wider than the floor collision's gaps and notches (up to about 0.9 m) so they count as floor;
        // a real edge or pit still stops him.
        private const float LedgeLookAhead = 0.25f, LedgeStepDown = 0.8f, LedgeProbeRadius = 0.45f;
        // The probe ahead starts this high: up a ramp the floor ahead is already above his feet, and a probe starting
        // inside it never sees it (02_mines_01's walkway slopes stopped him half a metre up).
        private const float LedgeProbeHeight = 1.3f;
        // How far below his feet floor across a gap may be and still hold him up.
        private const float GapSupportDrop = 0.3f;

        /// <summary>Floor within the probe's reach under him (a gap he is standing over), and its height.</summary>
        private readonly RaycastHit[] _gapHits = new RaycastHit[8];

        private bool FloorAcrossGap(out float floorY)
        {
            floorY = 0f;
            var origin = transform.position + Vector3.up * 0.5f;
            var backfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            var count = Physics.SphereCastNonAlloc(origin, LedgeProbeRadius, Vector3.down, _gapHits, 0.5f + GapSupportDrop - LedgeProbeRadius,
                GameLayers.PlayerFloorMask & ~(1 << gameObject.layer), QueryTriggerInteraction.Ignore);
            Physics.queriesHitBackfaces = backfaces;
            // Collision the probe starts inside (a zero-G chamber's edge barrier around his legs) comes back at
            // distance 0 with no real point: it is not floor under him. Counting it held him hovering at the
            // chamber's edge, never grounded, so the chamber never took him.
            var hit = false;
            var floor = default(RaycastHit);
            for (var i = 0; i < count; i++)
            {
                var candidate = _gapHits[i];
                if (candidate.distance <= 0f) continue;
                if (hit && candidate.distance >= floor.distance) continue;
                floor = candidate;
                hit = true;
            }
            if (hit && floor.normal.y >= FloorNormal && floor.point.y >= transform.position.y - GapSupportDrop)
            {
                floorY = floor.point.y;
                return true;
            }
            // Against a wall the ball meets the wall's side and never the floor by it (one mesh gives one hit).
            return FloorAround(transform.position, 0.5f, GapSupportDrop, out floorY);
        }

        // Flatter than this is floor; the rest is wall.
        private const float FloorNormal = 0.7f;

        /// <summary>
        /// The highest floor straight under the spot or the probe's rim around it, from <paramref name="above"/> over
        /// it to <paramref name="below"/> under it. Rays, which pass a wall's side by.
        /// </summary>
        private bool FloorAround(Vector3 position, float above, float below, out float floorY)
        {
            floorY = float.NegativeInfinity;
            var backfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            for (var i = -1; i < 8; i++)
            {
                var from = position + Vector3.up * above;
                if (i >= 0) from += Quaternion.Euler(0f, i * 45f, 0f) * Vector3.forward * LedgeProbeRadius;
                if (Physics.Raycast(from, Vector3.down, out var hit, above + below, _floorMask, QueryTriggerInteraction.Ignore) &&
                    hit.normal.y >= FloorNormal) floorY = Mathf.Max(floorY, hit.point.y);
            }
            Physics.queriesHitBackfaces = backfaces;
            return !float.IsNegativeInfinity(floorY);
        }

        /// <summary>
        /// Isaac never walks off the floor in the original: its collision has gaps (the corridor in front of the
        /// mines' workers' quarters door has a hole a metre across) he would drop through here. A step that would
        /// leave no floor under him is taken only along the axis that keeps some, or not at all.
        /// </summary>
        private Vector3 KeepOnFloor(Vector3 velocity)
        {
            if (velocity.sqrMagnitude < 1e-4f || HasFloor(velocity)) return velocity;
            var alongX = new Vector3(velocity.x, 0f, 0f);
            var alongZ = new Vector3(0f, 0f, velocity.z);
            if (alongX.sqrMagnitude >= alongZ.sqrMagnitude)
                return HasFloor(alongX) ? alongX : HasFloor(alongZ) ? alongZ : Vector3.zero;
            return HasFloor(alongZ) ? alongZ : HasFloor(alongX) ? alongX : Vector3.zero;
        }

        // Further down than this is no floor at all.
        private const float VoidDepth = 100f;

        /// <summary>
        /// No floor anywhere under the spot. The original's floor snap (GameObject::snapToFloor) then just leaves Isaac
        /// at his height, so he walks across: 06_titan_01's blood-room hallway has 44 m with no floor, only fog,
        /// corpses and the collision walls down its sides, and the edge guard stopped him at its start. A drop onto
        /// floor further down is still a ledge. Only floor counts: a wall beside him over a hole (the connectors at
        /// 02_mines_02's tunnel doors) was taken for one, and he dropped out of the level.
        /// </summary>
        private bool NothingBelow(Vector3 position) => !FloorAround(position, LedgeProbeHeight, VoidDepth, out _);

        private bool HasFloor(Vector3 velocity)
        {
            if (velocity.sqrMagnitude < 1e-6f) return true;
            var ahead = transform.position + velocity.normalized * (_body.radius + LedgeLookAhead) + Vector3.up * LedgeProbeHeight;
            var backfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            // A ball, not a ray: the floor pieces meet with hairline cracks (one runs across the doorway of
            // 01_gov_01's env_door_s_29), and a ray down one of them took the seam for a ledge, so walking through
            // a door he was turned along X or Z, back and forth, or stopped.
            var floor = Physics.SphereCast(ahead, LedgeProbeRadius, Vector3.down, out _, LedgeProbeHeight + LedgeStepDown - LedgeProbeRadius,
                _floorMask, QueryTriggerInteraction.Ignore);
            Physics.queriesHitBackfaces = backfaces;
            return floor || NothingBelow(ahead - Vector3.up * LedgeProbeHeight);
        }

        private void UpdateFacing(Vector3 planarVelocity, float dt)
        {
            if (_camera.LockedBehind)
            {
                // The look controls turn him (updateFacing → adjustYaw); moving never does.
                if (!Frozen && !InFullBodyAction) transform.rotation = Quaternion.AngleAxis(_camera.TurnInput, transform.up) * transform.rotation;
                return;
            }
            Quaternion target;
            var up = _zeroG != null ? _zeroG.Up : Vector3.up;
            if (IsAiming || IsHolding) target = _zeroG != null && _zeroG.Active ? _zeroG.Facing(_camera.YawRotation * Vector3.forward) : _camera.YawRotation;
            else if (planarVelocity.sqrMagnitude > 0.01f) target = Quaternion.LookRotation(Vector3.ProjectOnPlane(planarVelocity, up), up);
            else if (_zeroG != null && _zeroG.Active) target = _zeroG.Facing(transform.forward);
            else return;
            transform.rotation = Quaternion.RotateTowards(transform.rotation, target, turnSpeed * dt);
        }

        private void UpdateAnimation(Vector3 planarVelocity)
        {
            if (InFullBodyAction) return;

            var moving = planarVelocity.sqrMagnitude > 0.05f;
            if (IsHolding)
            {
                // The free hand holds the beam on the prop while the legs walk.
                if (_action == UpperBodyAction.None) _animator.PlayUpperBody(IsaacRig.Clips.KinesisHold, 0.1f);
                if (!WholeBody(moving)) _animator.Play(moving ? IsaacRig.Clips.WalkLegsOnly : Clip(IsaacRig.Actions.IdleRelaxed), 0.15f);
                return;
            }
            if (IsAiming)
            {
                // Legs walk (or stand) while the upper body holds the aim pose.
                if (_action == UpperBodyAction.None) _animator.PlayUpperBody(Clip(IsaacRig.Actions.IdleAiming), 0.12f);
                if (!WholeBody(moving)) _animator.Play(moving ? IsaacRig.Clips.WalkLegsOnly : Clip(IsaacRig.Actions.IdleAiming), 0.15f);
                return;
            }

            if (_action == UpperBodyAction.None) _animator.StopUpperBody(0.2f);
            else if (WholeBody(moving)) return;
            var running = moving && _input.IsRunning;
            // Without a gun Isaac runs with empty hands (AC_RUN); idle and walk keep the default weapon's clips
            // with the gun hidden, as GameObjectPlayable::getAnim does.
            if (running && !IsArmed)
            {
                _animator.Play(IsaacRig.Clips.RunUnarmed, 0.2f);
                return;
            }
            var clip = running ? IsaacRig.Actions.Run : moving ? IsaacRig.Actions.Walk : IsaacRig.Actions.IdleRelaxed;
            _animator.Play(Clip(clip), 0.2f);
        }

        private string Clip(string action) => IsaacRig.Clip(action, _weapon.Definition.AnimationSuffix);
    }
}
