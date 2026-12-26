using System;
using System.Collections.Generic;
using DeadSpace.Gameplay.Combat;
using DeadSpace.Import;
using UnityEngine;

namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>Body parts that can be damaged and severed. The torso is the core (a lurker's body).</summary>
    public enum BodyZone { Head, ArmLeft, ArmRight, LegLeft, LegRight, Torso, TentacleLeft, TentacleRight, TentacleMiddle }

    /// <summary>
    /// How one zone is built: its bone chain, the submesh drawn for it, health and hitbox radius, and how it
    /// wears down the core (the zone that kills when depleted): damage to the zone also hits the core times
    /// <see cref="CoreDamageScale"/>, and severing it takes <see cref="CoreDamageOnSever"/> more
    /// (GameObjectNecromorph::onDamageReceived).
    /// </summary>
    public readonly struct ZoneDefinition
    {
        public readonly BodyZone Zone;
        public readonly string[] Bones;
        public readonly string Submesh;
        public readonly float Health;
        public readonly float Radius;
        public readonly bool CanSever;
        public readonly bool SeveredLimbSupportsKinesis;
        /// <summary>The cut-off limb is a live explosive (the exploder's sack: GameObjectLimb's flag 0x244).</summary>
        public readonly bool SeveredLimbExplodes;
        /// <summary>
        /// A part of the zone that any hit sets off (the exploder's sack): a ball of <see cref="VolatileRadius"/> about
        /// this bone, or null.
        /// </summary>
        public readonly string VolatileBone;
        public readonly float VolatileRadius;
        public readonly float CoreDamageScale;
        public readonly float CoreDamageOnSever;

        public ZoneDefinition(BodyZone zone, string[] bones, string submesh, float health, float radius, bool canSever = true,
            float coreDamageScale = 0f, float coreDamageOnSever = 0f, bool severedLimbSupportsKinesis = false,
            bool severedLimbExplodes = false, string volatileBone = null, float volatileRadius = 0f)
        {
            VolatileBone = volatileBone;
            VolatileRadius = volatileRadius;
            CoreDamageScale = coreDamageScale;
            CoreDamageOnSever = coreDamageOnSever;
            Zone = zone;
            Bones = bones;
            Submesh = submesh;
            Health = health;
            Radius = radius;
            CanSever = canSever;
            SeveredLimbSupportsKinesis = severedLimbSupportsKinesis;
            SeveredLimbExplodes = severedLimbExplodes;
        }
    }

    /// <summary>
    /// A necromorph's damageable body. Each zone has its own health and capsule hitboxes along its bones.
    /// Depleting a limb severs it (its submesh is hidden on this enemy's own mesh copy and its hitboxes go);
    /// limb damage and severing also wear down the core (torso), and depleting the core kills. Hits that name
    /// no body part (a stomp) land on the core. Behaviour reacts through the events.
    /// </summary>
    public sealed class NecromorphBody : MonoBehaviour, IDamageable
    {
        private readonly Dictionary<BodyZone, Zone> _zones = new();
        private SkinnedMeshRenderer _skin;
        private Mesh _ownMesh;

        public bool IsDead { get; private set; }

        /// <summary>Every necromorph in the level, dead or alive (GameWorld::getAllEnemyObjects).</summary>
        public static readonly List<NecromorphBody> All = new();

        /// <summary>How fast it moved over the last frame, m/s.</summary>
        public Vector3 Velocity { get; private set; }

        private Vector3 _lastPosition;

        private void OnEnable()
        {
            All.Add(this);
            _lastPosition = transform.position;
            Velocity = Vector3.zero;
        }

        private void OnDisable() => All.Remove(this);

        private void LateUpdate()
        {
            // The original takes a body out of the world CorpseSeconds after its death clip (ActionDeathSequence's
            // update destroys the owner); left lying for good, a fight's dead were still about in the ending.
            if (IsDead && Time.time >= _diedAt + _deathSequenceSeconds + CorpseSeconds)
            {
                Destroy(gameObject);
                return;
            }
            var position = transform.position;
            if (Time.deltaTime > 0f) Velocity = (position - _lastPosition) / Time.deltaTime;
            _lastPosition = position;
        }

        /// <summary>Which necromorph this is (for the achievements' tallies).</summary>
        public EnemyKind Kind { get; set; }

        /// <summary>What dealt the latest hit.</summary>
        public DamageSource LastSource { get; private set; }

        /// <summary>
        /// Whether a weapon other than the plasma saw, or a blast, has hit it (GameObjectBrute::preDamageReceived clears
        /// its flag for those, the plasma cutter included). Hits with no weapon behind them (a stomp, a thrown prop)
        /// and stasis don't count.
        /// </summary>
        public bool HurtByOtherWeapons { get; private set; }

        /// <summary>Where the latest hit landed (for brains that care which part of a zone was struck).</summary>
        public Vector3 LastHitPoint { get; private set; }

        /// <summary>The latest hit landed on the zone's volatile part (<see cref="ZoneDefinition.VolatileBone"/>).</summary>
        public bool LastHitVolatile { get; private set; }

        /// <summary>
        /// Whether the player's saw prompt offers it as a target (GameObjectNecromorph::updateSlashEnvironmentFlag):
        /// its brain withdraws it while it can't be cut that way (a slasher crawling or playing dead).
        /// </summary>
        public bool Slashable { get; set; } = true;

        /// <summary>
        /// Scales weapon hits (hits that name a body part) before they land: a lurker with its tentacles drawn in
        /// takes half (GameObjectLurker::preDamageReceived). Stomps are not scaled.
        /// </summary>
        public float DamageScale { get; set; } = 1f;

        /// <summary>Scales every hit by where it came from (the brute's armoured front, GameObjectBrute::preDamageReceived).</summary>
        public System.Func<HitInfo, float> DamageModifier { get; set; }

        /// <summary>Damage taken (zone, amount).</summary>
        public event Action<BodyZone, float> Damaged;

        /// <summary>A severed limb fell away as a piece of its own (null when it had nothing to show).</summary>
        public event Action<BodyZone, SeveredLimb> LimbDropped;

        /// <summary>A limb was severed.</summary>
        public event Action<BodyZone> Severed;

        public event Action Died;

        /// <summary>The zone kept hittable after death (<see cref="KeepHittableAfterDeath"/>) was hit.</summary>
        public event Action<BodyZone, HitInfo> HitAfterDeath;

        private BodyZone? _liveAfterDeath;

        /// <summary>
        /// Leaves one zone's hitboxes on once dead (the exploder's sack, which a shot still sets off:
        /// DismembermentComponent::onHit), reporting its hits through <see cref="HitAfterDeath"/>.
        /// </summary>
        public void KeepHittableAfterDeath(BodyZone zone)
        {
            if (!_zones.TryGetValue(zone, out var z) || z.Severed || z.Hidden) return;
            _liveAfterDeath = zone;
            SetHitboxes(z, true);
        }

        public bool IsSevered(BodyZone zone) => _zones.TryGetValue(zone, out var z) && z.Severed;

        public int SeveredCount
        {
            get
            {
                var count = 0;
                foreach (var z in _zones.Values) if (z.Severed) count++;
                return count;
            }
        }

        public void Initialize(ModelInstance model, SkinnedMeshRenderer skin, IReadOnlyList<string> submeshNames,
            IEnumerable<ZoneDefinition> zones, int hitboxLayer)
        {
            _skin = skin;
            foreach (var definition in zones)
            {
                var zone = new Zone(definition, IndexOf(submeshNames, definition.Submesh));
                BuildHitboxes(model, zone, hitboxLayer);
                _zones[definition.Zone] = zone;
            }
        }

        /// <summary>
        /// How fast this one plays its clips (GameObjectNecromorph's constructor, +0x17c): 0.85 to 1.15, drawn once as it
        /// is made, so no two move in step. A brute's (types 0x19, 0x1a) and the boss's stay at 1. ai::Action::setAnim
        /// gives it to every clip but a grapple's.
        /// </summary>
        public float ClipRate => _clipRate ??= Kind == EnemyKind.Brute ? 1f : UnityEngine.Random.Range(0.85f, 1.15f);
        private float? _clipRate;

        /// <summary>Hits do nothing to it while this is set.</summary>
        public bool Invincible { get; set; }

        /// <summary>Ambush apparitions cannot be hurt or grapple (GameObjectNecromorph's hallucination flag).</summary>
        public bool IsHallucination { get; set; }

        public void TakeHit(in HitInfo hit)
        {
            var hitbox = hit.Collider != null ? hit.Collider.GetComponent<Hitbox>() : null;
            if (IsDead)
            {
                if (hitbox != null && _liveAfterDeath == hitbox.Zone) HitAfterDeath?.Invoke(hitbox.Zone, hit);
                return;
            }
            if (Invincible || IsHallucination) return;
            var zoneId = hitbox != null ? hitbox.Zone : CoreZone;
            if (!_zones.TryGetValue(zoneId, out var zone) || zone.Severed || zone.Hidden) return;

            // A zone takes no more than it has left; the core takes its share of that.
            var amount = hitbox != null ? hit.Damage * DamageScale : hit.Damage;
            if (DamageModifier != null) amount *= DamageModifier(hit);
            amount *= DlcModules.EnemyDamageScale;
            var damage = Mathf.Min(Mathf.Max(0f, zone.Health), amount);
            zone.Health -= damage;
            _zones.TryGetValue(CoreZone, out var core);
            if (core != null && core != zone) core.Health -= damage * zone.Definition.CoreDamageScale;
            LastHitPoint = hit.Point;
            LastSource = hit.Source;
            LastHitVolatile = hitbox != null && hitbox.Volatile;
            HurtByOtherWeapons |= hit.Source is DamageSource.PlasmaCutter or DamageSource.Ripper or DamageSource.LineGun
                or DamageSource.Corer or DamageSource.PulseRifle or DamageSource.Explosion or DamageSource.ExplosiveCan;
            Damaged?.Invoke(zoneId, amount);

            // A hit can end the zone another way first (the exploder's sack going up where it hangs).
            if (zone.Health <= 0 && zone.Definition.CanSever && !zone.Hidden && !zone.Severed && !IsDead)
            {
                if (core != null && core != zone) core.Health -= zone.Definition.CoreDamageOnSever;
                Sever(zone);
            }
            if (!IsDead && core != null && core.Health <= 0) Kill();
        }

        /// <summary>The zone that kills when depleted (GameObjectSlasher::getDamageZoneBody: the torso).</summary>
        private const BodyZone CoreZone = BodyZone.Torso;

        /// <summary>Health left in a zone (0 once severed or depleted).</summary>
        public float HealthOf(BodyZone zone) => _zones.TryGetValue(zone, out var z) ? Mathf.Max(0f, z.Health) : 0f;

        /// <summary>Kills outright (e.g. stomp on a downed enemy, or behaviour rules like losing too many limbs).</summary>
        public void Kill()
        {
            if (IsDead) return;
            IsDead = true;
            // Read before Died: every brain ends its stasis as it dies.
            var stasis = GetComponent<Stasis>();
            var inStasis = stasis != null && stasis.IsActive;
            foreach (var zone in _zones.Values) SetHitboxes(zone, false);
            Died?.Invoke();
            // The brain has just started its death clip: the body is taken out of the world that long plus
            // CorpseSeconds later (ai::ActionDeathSequence: onAnimEnd starts its timer, update destroys the owner).
            _diedAt = Time.time;
            var animator = GetComponentInChildren<DeadSpace.Animation.CharacterAnimator>();
            var clip = animator != null && animator.Set != null && animator.CurrentClip != null ? animator.Set.IndexOf(animator.CurrentClip) : -1;
            _deathSequenceSeconds = clip >= 0 ? animator.Set.LengthOf(clip) / Mathf.Max(0.01f, animator.Speed) : 0f;
            GameStats.ReportKill(this, inStasis);
        }

        /// <summary>How long a dead necromorph lies once its death clip is over before the original removes it (Tweaks 0x428, ms).</summary>
        public const float CorpseSeconds = 10f;

        private float _diedAt, _deathSequenceSeconds;

        /// <summary>
        /// Still an object in the original's world: alive, or dead but not yet removed. A spawn zone's KeepCount counts
        /// these (GameWorld::getSpawnKeepCount counts every enemy object, the dead too), so a fight's next enemies
        /// hold back while the last ones' bodies are still lying there; then the body is removed.
        /// </summary>
        public bool InWorld => !IsDead || Time.time < _diedAt + _deathSequenceSeconds + CorpseSeconds;

        /// <summary>
        /// Draws in or brings out an intact zone without severing it: its submesh and hitboxes go or come back
        /// (GameObjectLurker::hideTentacles / showTentacles). Severed zones stay gone.
        /// </summary>
        public void SetZoneVisible(BodyZone zoneId, bool visible)
        {
            if (!_zones.TryGetValue(zoneId, out var zone) || zone.Severed || zone.Hidden == !visible) return;
            zone.Hidden = !visible;
            SetHitboxes(zone, visible && !IsDead);
            if (visible) ShowSubmesh(zone);
            else HideSubmesh(zone);
        }

        public bool IsVisible(BodyZone zone) => _zones.TryGetValue(zone, out var z) && !z.Severed && !z.Hidden;

        /// <summary>
        /// Cuts a limb off outright (GameObject::removeLimb, from a grapple's finishing move): no damage, just the
        /// loss, so the behaviour's own rules decide whether that kills it.
        /// </summary>
        public void RemoveLimb(BodyZone zoneId)
        {
            if (IsDead || !_zones.TryGetValue(zoneId, out var zone) || zone.Severed || !zone.Definition.CanSever) return;
            zone.Health = 0f;
            zone.Hidden = false;
            Sever(zone);
        }

        private void Sever(Zone zone)
        {
            zone.Severed = true;
            // The limb falls away as a separate physics body (GameObjectLimb).
            if (_skin != null && zone.SubmeshIndex >= 0)
            {
                var at = zone.Hitboxes.Count > 0 && zone.Hitboxes[0] != null ? zone.Hitboxes[0].transform.position : transform.position;
                var limb = SeveredLimb.Spawn(_skin, zone.SubmeshIndex, at - transform.position, zone.Definition.SeveredLimbSupportsKinesis,
                    zone.Bones, GetComponent<CharacterController>());
                if (limb != null) LimbDropped?.Invoke(zone.Definition.Zone, limb);
            }
            SetHitboxes(zone, false);
            HideSubmesh(zone);
            // Reported before Severed: a brain that dies of the loss ends its grapple there.
            GameStats.ReportSever(this, zone.Definition.Zone);
            Severed?.Invoke(zone.Definition.Zone);
        }

        private void HideSubmesh(Zone zone)
        {
            var index = zone.SubmeshIndex;
            if (_skin == null || index < 0) return;
            if (_ownMesh == null)
            {
                // Copy on first change so other enemies sharing the mesh are unaffected.
                _ownMesh = Instantiate(_skin.sharedMesh);
                _skin.sharedMesh = _ownMesh;
            }
            if (index >= _ownMesh.subMeshCount) return;
            zone.Triangles ??= _ownMesh.GetTriangles(index);
            _ownMesh.SetTriangles(Array.Empty<int>(), index);
        }

        private void ShowSubmesh(Zone zone)
        {
            if (_ownMesh == null || zone.Triangles == null || zone.SubmeshIndex >= _ownMesh.subMeshCount) return;
            _ownMesh.SetTriangles(zone.Triangles, zone.SubmeshIndex);
        }

        private static void BuildHitboxes(ModelInstance model, Zone zone, int layer)
        {
            var bones = new List<Transform>();
            foreach (var name in zone.Definition.Bones)
            {
                var bone = model.Find(name);
                if (bone != null) bones.Add(bone);
            }
            if (bones.Count == 0) return;
            zone.Bones.AddRange(bones);

            if (bones.Count == 1)
            {
                zone.Hitboxes.Add(Hitbox.CreateSphere(bones[0], zone.Definition, layer));
                return;
            }
            for (var i = 0; i + 1 < bones.Count; i++)
                zone.Hitboxes.Add(Hitbox.CreateCapsule(bones[i], bones[i + 1], zone.Definition, layer));
            var volatileBone = zone.Definition.VolatileBone != null ? model.Find(zone.Definition.VolatileBone) : null;
            if (volatileBone != null) zone.Hitboxes.Add(Hitbox.CreateVolatile(volatileBone, zone.Definition, layer));
        }

        private static void SetHitboxes(Zone zone, bool enabled)
        {
            foreach (var hitbox in zone.Hitboxes)
                if (hitbox != null) hitbox.Collider.enabled = enabled;
        }

        private static int IndexOf(IReadOnlyList<string> names, string name)
        {
            for (var i = 0; i < names.Count; i++)
                if (names[i] == name) return i;
            return -1;
        }

        private void OnDestroy()
        {
            if (_ownMesh != null) Destroy(_ownMesh);
        }

        private sealed class Zone
        {
            public readonly ZoneDefinition Definition;
            public readonly int SubmeshIndex;
            public readonly List<Hitbox> Hitboxes = new();
            /// <summary>The zone's bones in the model, root of the limb first.</summary>
            public readonly List<Transform> Bones = new();
            public float Health;
            public bool Severed;
            public bool Hidden;
            /// <summary>The submesh's triangles, kept while it is hidden.</summary>
            public int[] Triangles;

            public Zone(ZoneDefinition definition, int submeshIndex)
            {
                Definition = definition;
                SubmeshIndex = submeshIndex;
                Health = definition.Health;
            }
        }
    }

    /// <summary>A collider on a bone that maps weapon hits to a body zone.</summary>
    public sealed class Hitbox : MonoBehaviour
    {
        public BodyZone Zone { get; private set; }
        public Collider Collider { get; private set; }
        /// <summary>The part of its zone any hit sets off (<see cref="ZoneDefinition.VolatileBone"/>).</summary>
        public bool Volatile { get; private set; }

        public static Hitbox CreateVolatile(Transform bone, in ZoneDefinition zone, int layer)
        {
            var hitbox = CreateSphere(bone, zone, layer);
            ((SphereCollider)hitbox.Collider).radius = zone.VolatileRadius;
            hitbox.Volatile = true;
            return hitbox;
        }

        /// <summary>Capsule from <paramref name="from"/> to <paramref name="to"/>, parented to the first bone.</summary>
        public static Hitbox CreateCapsule(Transform from, Transform to, in ZoneDefinition zone, int layer)
        {
            var go = new GameObject("Hitbox " + zone.Zone) { layer = layer };
            go.transform.SetParent(from, worldPositionStays: false);

            // Orient the hitbox along the bone segment so the capsule follows the limb exactly.
            var local = from.InverseTransformPoint(to.position);
            var length = local.magnitude;
            if (length > 1e-4f) go.transform.localRotation = Quaternion.FromToRotation(Vector3.forward, local / length);

            var capsule = go.AddComponent<CapsuleCollider>();
            capsule.direction = 2; // Z
            capsule.center = new Vector3(0, 0, length * 0.5f);
            capsule.radius = zone.Radius;
            capsule.height = length + zone.Radius * 2f;
            return Attach(go, capsule, zone.Zone);
        }

        public static Hitbox CreateSphere(Transform bone, in ZoneDefinition zone, int layer)
        {
            var go = new GameObject("Hitbox " + zone.Zone) { layer = layer };
            go.transform.SetParent(bone, worldPositionStays: false);
            var sphere = go.AddComponent<SphereCollider>();
            sphere.radius = zone.Radius;
            return Attach(go, sphere, zone.Zone);
        }

        private static Hitbox Attach(GameObject go, Collider collider, BodyZone zone)
        {
            collider.isTrigger = false;
            var hitbox = go.AddComponent<Hitbox>();
            hitbox.Zone = zone;
            hitbox.Collider = collider;
            return hitbox;
        }
    }
}
