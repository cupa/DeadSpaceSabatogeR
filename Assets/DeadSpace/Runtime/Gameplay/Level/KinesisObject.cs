using DeadSpace.Audio;
using DeadSpace.Gameplay.Combat;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// A loose prop kinesis can lift (GameObjectTelekinesable, the "static_telekinesis" crates): a physics body
    /// shaped by its mesh bounds that rests under gravity, floats while held and hurts what it is thrown into.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public sealed class KinesisObject : MonoBehaviour
    {
        // A throw hurts on contact while it is still moving this fast (m/s).
        private const float HurtSpeed = 6f;
        private const float ThrowDamage = 40f;
        private const float Density = 60f;
        private const string ImpactSound = "deadspace/props/kinesis_prop_impact";
        // Bumps softer than this (m/s) are silent, and one knock doesn't rattle off a string of sounds.
        private const float ImpactSoundSpeed = 2f;
        private const float ImpactSoundGap = 0.25f;

        private float _lastImpact = -1f;

        /// <summary>Where its knocks are heard (set by the level).</summary>
        public SoundPlayer Sounds { get; set; }

        private Rigidbody _body;
        private DeadSpace.Gameplay.Combat.Stasis _stasis;
        private Collider _collider;
        private Collider _holder;
        private Transform _interactionLocator;
        private bool _thrown;
        // In a zero-G room: no gravity, no damping to speak of and never asleep, so it keeps drifting.
        private bool _zeroG;
        private const float ZeroGLinearDamping = 0f, ZeroGAngularDamping = 0f;
        // GameObjectStatic / GameObjectStompBox::initPostLevel in zero gravity: mass 10, a unit impulse in a random
        // direction at a random point a metre out, its spin answered at half strength (angular factor 0.5).
        private const float DriftMass = 10f, DriftAngularFactor = 0.5f;

        public Rigidbody Body => _body;

        /// <summary>The authored interaction point, or the prop's pivot when no locator was supplied.</summary>
        public Vector3 MarkerAnchor => _interactionLocator != null ? _interactionLocator.position : transform.position;

        /// <summary>Every loose prop with kinesis or stasis physics in the level.</summary>
        public static readonly System.Collections.Generic.List<KinesisObject> All = new();
        public bool IsHeld { get; private set; }
        public bool CanUseKinesis { get; private set; } = true;

        /// <summary>A throw slammed it into something hard (a stomp box breaks on it).</summary>
        public event System.Action HardImpact;

        /// <summary>
        /// A throw's first touch of anything but the thrower, however soft, on any of its parts
        /// (GameObjectLimb::contactProcessed: a thrown explosive sack goes off on contact).
        /// </summary>
        public event System.Action ThrownContact;
        private bool _thrownContactPending;

        /// <summary>No longer a prop (a stomp box smashed): it stops moving, stops colliding and can't be lifted.</summary>
        public void Retire()
        {
            IsHeld = false;
            IgnoreHolder(false);
            if (_body != null)
            {
                _body.linearVelocity = Vector3.zero;
                _body.angularVelocity = Vector3.zero;
                _body.isKinematic = true;
            }
            if (_collider != null) _collider.enabled = false;
            enabled = false;
        }

        /// <summary>Makes an object that already has its own bodies and colliders (a jointed limb) a prop.</summary>
        public static KinesisObject Attach(GameObject prop, bool canUseKinesis)
        {
            var kinesis = prop.AddComponent<KinesisObject>();
            kinesis.CanUseKinesis = canUseKinesis;
            // Its other bodies (a limb's further segments) report their knocks to it.
            foreach (var body in prop.GetComponentsInChildren<Rigidbody>())
                if (body.gameObject != prop) body.gameObject.AddComponent<KinesisPart>().Owner = kinesis;
            return kinesis;
        }

        /// <summary>Gives a static prop its collider and body; the collider is the box around its meshes.</summary>
        public static KinesisObject Make(GameObject prop, bool canUseKinesis = true)
        {
            var bounds = new Bounds();
            var any = false;
            foreach (var filter in prop.GetComponentsInChildren<MeshFilter>())
            {
                if (filter.sharedMesh == null) continue;
                var local = filter.sharedMesh.bounds;
                // Corners into the prop's space, so a rotated child still fits.
                for (var i = 0; i < 8; i++)
                {
                    var corner = local.center + Vector3.Scale(local.extents, new Vector3(i & 1, (i >> 1) & 1, (i >> 2) & 1) * 2f - Vector3.one);
                    var p = prop.transform.InverseTransformPoint(filter.transform.TransformPoint(corner));
                    if (any) bounds.Encapsulate(p);
                    else bounds = new Bounds(p, Vector3.zero);
                    any = true;
                }
            }
            if (!any) return null;

            var box = prop.AddComponent<BoxCollider>();
            box.center = bounds.center;
            box.size = Vector3.Max(bounds.size, Vector3.one * 0.05f);

            var body = prop.AddComponent<Rigidbody>();
            body.mass = Mathf.Clamp(bounds.size.x * bounds.size.y * bounds.size.z * Density, 5f, 200f);
            body.linearDamping = 0.1f;
            body.angularDamping = 0.5f;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            var stasis = prop.AddComponent<DeadSpace.Gameplay.Combat.Stasis>();
            stasis.EffectOffset = bounds.center;
            stasis.EffectScale = Mathf.Clamp(bounds.size.magnitude * 0.5f, 0.5f, 1.5f);
            var kinesis = prop.AddComponent<KinesisObject>();
            kinesis.CanUseKinesis = canUseKinesis;
            return kinesis;
        }

        private void OnEnable() => All.Add(this);
        private void OnDisable() => All.Remove(this);

        private void Awake()
        {
            _body = GetComponent<Rigidbody>();
            _collider = GetComponent<Collider>();
            _stasis = GetComponent<DeadSpace.Gameplay.Combat.Stasis>();
            if (_body != null) _sleepThreshold = _body.sleepThreshold;
            _phase = Random.Range(0, 10);
            // Necromorphs shove loose props rather than walk up them (EnemyPropShove).
            EnemyPropCollision.AddProps(gameObject);
            if (_stasis != null) _stasis.StateChanged += OnStasis;
            foreach (var node in GetComponentsInChildren<Transform>(includeInactive: true))
            {
                if (!node.name.StartsWith("locator_interactive_", System.StringComparison.OrdinalIgnoreCase)) continue;
                _interactionLocator = node;
                break;
            }
        }

        /// <summary>
        /// GameObject::startStasis / endStasis: in stasis it keeps a tenth of its speed and falls at a tenth of
        /// gravity (Tweaks 0x104 / 0x10c); coming out, it picks its speed back up.
        /// </summary>
        private void OnStasis(bool on)
        {
            if (_body == null) return;
            _body.useGravity = !on && !_zeroG;
            if (_body.isKinematic) return;
            var scale = on ? _stasis.Factor : 1f / _stasis.Factor;
            _body.linearVelocity *= scale;
            _body.angularVelocity *= scale;
        }

        /// <summary>Lifted by <paramref name="holder"/>'s kinesis; it passes through the holder until clear of it.</summary>
        public void Grab(Collider holder)
        {
            IgnoreHolder(false);
            _holder = holder;
            IgnoreHolder(true);
            IsHeld = true;
            _thrown = false;
            _thrownContactPending = false;
            _body.useGravity = false;
            _body.linearDamping = 4f;
            _body.angularDamping = 4f;
        }

        /// <summary>
        /// Sitting in a power cell socket without powering it (a dead cell): it stays fixed there, held or not,
        /// until kinesis draws it back out (GameObjectPowerCell::setInPowerCellDock).
        /// </summary>
        public bool Seated { get; set; }

        public void Release()
        {
            IsHeld = false;
            _body.useGravity = !_zeroG && (_stasis == null || !_stasis.IsActive);
            _body.linearDamping = _zeroG ? ZeroGLinearDamping : 0.1f;
            _body.angularDamping = _zeroG ? ZeroGAngularDamping : 0.5f;
        }

        /// <summary>
        /// Props in zero gravity at the start: a static_unbreakable or a stomp box (GameObjectStatic /
        /// GameObjectStompBox::initPostLevel) is set never to sleep and pushed once in a random direction at a random
        /// point, so the room's crates and boxes drift and tumble by themselves; other liftable props just float.
        /// </summary>
        public static void StartDrifting(LevelEnvironment environment)
        {
            if (environment == null) return;
            foreach (var prop in All)
            {
                if (prop._body == null) continue;
                var weightless = environment.IsZeroG(prop._body.worldCenterOfMass);
                if (prop.OnlyLooseInZeroG) prop.SetLoose(weightless);
                if (prop._body.isKinematic || !weightless) continue;
                prop.SetZeroG(true);
                // Other liftable props (crates, canisters) only lose their gravity and float where they are.
                if (!prop.OnlyLooseInZeroG && !prop.DriftsInZeroG) continue;
                var direction = Random.onUnitSphere;
                var offset = Random.onUnitSphere;
                // Scaled from the original's mass of 10 to this body's, so it moves as fast.
                var scale = prop._body.mass / DriftMass;
                prop._body.AddForce(direction * scale, ForceMode.Impulse);
                prop._body.AddTorque(Vector3.Cross(offset, direction) * (DriftAngularFactor * scale), ForceMode.Impulse);
            }
        }

        // Kinematic bodies only take speculative collision detection.
        private void SetLoose(bool loose)
        {
            if (loose)
            {
                _body.isKinematic = false;
                _body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            }
            else
            {
                _body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
                _body.isKinematic = true;
            }
        }

        private void SetZeroG(bool on)
        {
            if (_zeroG == on || _body == null) return;
            _zeroG = on;
            _body.sleepThreshold = on ? 0f : _sleepThreshold;
            if (IsHeld) return;
            _body.useGravity = !on && (_stasis == null || !_stasis.IsActive);
            _body.linearDamping = on ? ZeroGLinearDamping : 0.1f;
            _body.angularDamping = on ? ZeroGAngularDamping : 0.5f;
            if (on) _body.WakeUp();
        }

        private float _sleepThreshold;
        // Which tenth of the physics steps it checks for zero gravity on.
        private int _phase;

        /// <summary>
        /// A static_unbreakable (an "_ag_col" model): held still where it stands, and only a loose body while it is
        /// in zero gravity.
        /// </summary>
        public bool OnlyLooseInZeroG { get; set; }

        /// <summary>A stomp box: in zero gravity at the start it is pushed off to drift like the static ones.</summary>
        public bool DriftsInZeroG { get; set; }

        public void Throw(Vector3 velocity)
        {
            Release();
            // Let go of while seated in a socket, it stays there (onFireObject passes over a docked cell).
            if (Seated) return;
            _thrown = true;
            _thrownContactPending = true;
            _body.linearVelocity = velocity;
        }

        /// <summary>Moves towards <paramref name="point"/> like it's on a spring (called every physics step while held).</summary>
        public void Pull(Vector3 point, float strength, float maxSpeed)
        {
            // In a socket the beam leaves it be (GameObjectTelekinesisBeam::onUpdate skips a docked cell).
            if (Seated) return;
            var wanted = Vector3.ClampMagnitude((point - _body.position) * strength, maxSpeed);
            _body.linearVelocity = Vector3.Lerp(_body.linearVelocity, wanted, 0.5f);
        }

        // A prop this far below the level's lowest geometry has fallen out of it.
        private const float FallenMargin = 50f;
        private static LevelEnvironment _bottomOf;
        private static float _bottom;

        /// <summary>The lowest point of the level's fixed collision (worked out once per level).</summary>
        private static float LevelBottom()
        {
            var level = LevelEnvironment.Current;
            if (level != null && level == _bottomOf) return _bottom;
            _bottomOf = level;
            _bottom = float.MaxValue;
            foreach (var collider in FindObjectsByType<Collider>())
                if (!collider.isTrigger && collider.attachedRigidbody == null) _bottom = Mathf.Min(_bottom, collider.bounds.min.y);
            if (_bottom == float.MaxValue) _bottom = -1000f;
            return _bottom;
        }

        private void FixedUpdate()
        {
            // Carried or thrown into or out of a zero-G room.
            if (_body != null && (Time.frameCount + _phase) % 10 == 0 && (!_body.isKinematic || OnlyLooseInZeroG))
            {
                // Out of the level with nothing under it (06_titan_01's scnobj_crate_b_col_3 is placed outside the
                // walls): it would fall for ever. Stop it where it is, out of sight.
                if (!_body.isKinematic && !IsHeld && _body.position.y < LevelBottom() - FallenMargin)
                {
                    Debug.Log($"[Kinesis] {name} fell out of the level; frozen at {_body.position}");
                    Retire();
                    return;
                }
                var weightless = LevelEnvironment.Current != null && LevelEnvironment.Current.IsZeroG(_body.worldCenterOfMass);
                // An airlock filling with air drops what was floating; venting it lets it go.
                if (OnlyLooseInZeroG && weightless && _body.isKinematic) SetLoose(true);
                if (!_body.isKinematic) SetZeroG(weightless);
            }
            if (_stasis != null && _stasis.IsActive && !_zeroG && _body != null && !_body.isKinematic)
                _body.AddForce(Physics.gravity * _stasis.Factor, ForceMode.Acceleration);
            SweepForEnemies();
            // Solid to the holder again once dropped or thrown clear of them.
            if (IsHeld || _holder == null || _collider.bounds.Intersects(_holder.bounds)) return;
            IgnoreHolder(false);
            _holder = null;
        }

        // ---- hitting necromorphs (GameObjectTelekinesable::contactProcessed / onUpdate) ----
        // A necromorph's body passes through loose props (EnemyPropCollision) and its hitboxes collide with nothing,
        // so a throw never touches one physically. While it flies the prop looks ahead for hitboxes instead. The
        // original hurts a necromorph it meets faster than 2 m/s (Tweaks 0xddc) for 25 (0xdd4), at most once every
        // 500 ms per prop (0xdcc).
        private const float EnemyHitSpeed = 2f;
        private const float EnemyThrowDamage = 25f;
        private const float EnemyHitInterval = 0.5f;
        // What it keeps of its speed after slamming into one.
        private const float EnemyHitBounce = 0.3f;
        private static readonly RaycastHit[] EnemyHits = new RaycastHit[32];
        private float _nextEnemyHit;

        /// <summary>Thrown and still flying fast enough to hurt a necromorph it meets.</summary>
        public bool InFlight => _thrown && !IsHeld && _body != null && !_body.isKinematic &&
                                _body.linearVelocity.sqrMagnitude >= EnemyHitSpeed * EnemyHitSpeed;

        private void SweepForEnemies()
        {
            if (!_thrown || IsHeld || _body == null || _body.isKinematic || _collider == null || Time.time < _nextEnemyHit) return;
            var velocity = _body.linearVelocity;
            var speed = velocity.magnitude;
            if (speed < EnemyHitSpeed) return;
            var layer = GameLayers.EnemyHitbox;
            if (layer < 0) return;

            var bounds = _collider.bounds;
            var extents = bounds.extents;
            var radius = Mathf.Max(0.1f, Mathf.Min(extents.x, Mathf.Min(extents.y, extents.z)));
            var direction = velocity / speed;
            // Start a little behind the centre so a hitbox already overlapping the prop counts too.
            var from = bounds.center - direction * radius;
            var count = Physics.SphereCastNonAlloc(from, radius, direction, EnemyHits, speed * Time.fixedDeltaTime + radius,
                1 << layer, QueryTriggerInteraction.Collide);
            var best = -1;
            var bestVolatile = false;
            for (var i = 0; i < count; i++)
            {
                if (EnemyHits[i].collider.GetComponentInParent<Enemies.NecromorphBody>() is not { IsDead: false }) continue;
                // An exploder's sack anywhere in its way goes first: the arm and body beside it are as near or nearer.
                var isVolatile = EnemyHits[i].collider.TryGetComponent<Enemies.Hitbox>(out var part) && part.Volatile;
                if (best >= 0 && bestVolatile && !isVolatile) continue;
                if (best >= 0 && bestVolatile == isVolatile && EnemyHits[i].distance >= EnemyHits[best].distance) continue;
                best = i;
                bestVolatile = isVolatile;
            }
            if (best < 0) return;

            var hit = EnemyHits[best];
            var target = hit.collider.GetComponentInParent<Enemies.NecromorphBody>();
            var point = hit.point == Vector3.zero ? hit.collider.ClosestPoint(bounds.center) : hit.point;
            _nextEnemyHit = Time.time + EnemyHitInterval;
            HardImpact?.Invoke();
            if (_thrownContactPending)
            {
                _thrownContactPending = false;
                ThrownContact?.Invoke();
            }
            if (Sounds != null)
            {
                _lastImpact = Time.time;
                Sounds.Play(ImpactSound, point);
            }
            target.TakeHit(new HitInfo(EnemyThrowDamage, point, -direction, direction, hit.collider, Vector3.zero, DamageSource.Kinesis));
            GameStats.ReportKinesisHit();
            // It slams into the body and drops away rather than flying on through it.
            if (_body != null && !_body.isKinematic) _body.linearVelocity = velocity * EnemyHitBounce;
        }

        private void IgnoreHolder(bool ignore)
        {
            if (_holder == null) return;
            foreach (var part in GetComponentsInChildren<Collider>()) Physics.IgnoreCollision(part, _holder, ignore);
        }

        private void OnCollisionEnter(Collision collision) => Collided(collision);

        /// <summary>A knock on this prop or on one of its parts.</summary>
        internal void Collided(Collision collision)
        {
            if (_thrownContactPending && !IsHeld && collision.collider != _holder && collision.collider.GetComponentInParent<Player.PlayerHealth>() == null)
            {
                _thrownContactPending = false;
                ThrownContact?.Invoke();
            }
            var speed = collision.relativeVelocity.magnitude;
            if (Sounds != null && speed >= ImpactSoundSpeed && Time.time - _lastImpact >= ImpactSoundGap)
            {
                _lastImpact = Time.time;
                Sounds.Play(ImpactSound, collision.GetContact(0).point);
            }
            if (!_thrown) return;
            if (collision.relativeVelocity.magnitude < HurtSpeed)
            {
                _thrown = false;
                return;
            }
            var contact = collision.GetContact(0);
            HardImpact?.Invoke();
            var target = collision.collider.GetComponentInParent<IDamageable>();
            // Thrown from right in front of him, it can clip Isaac on the way out: his own throw never hurts him
            // (nor makes him flinch).
            if (target is Player.PlayerHealth) return;
            target?.TakeHit(new HitInfo(ThrowDamage, contact.point, contact.normal, -collision.relativeVelocity.normalized,
                collision.collider, Vector3.zero, DamageSource.Kinesis));
            if (target is Enemies.NecromorphBody) GameStats.ReportKinesisHit();
        }
    }

    /// <summary>A further body of a jointed prop (a limb's segment): passes its knocks to the prop.</summary>
    public sealed class KinesisPart : MonoBehaviour
    {
        public KinesisObject Owner { get; set; }

        private void OnCollisionEnter(Collision collision)
        {
            if (Owner != null) Owner.Collided(collision);
        }
    }
}
