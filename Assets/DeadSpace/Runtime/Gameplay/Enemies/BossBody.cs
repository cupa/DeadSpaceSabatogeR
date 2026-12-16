using System;
using System.Collections.Generic;
using DeadSpace.Gameplay.Combat;
using DeadSpace.Import;
using UnityEngine;

namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>
    /// The final boss's weak points (GameObjectBoss's damage zones). Each sits on a joint and shows as a submesh;
    /// only the ones its current move opens (GameObject::enableDamageZone) take damage, the rest just stop shots.
    /// A spent one is gone (its submesh hidden) until the boss restores it (restoreNeckZones and the like).
    /// </summary>
    public sealed class BossBody : MonoBehaviour, IDamageable
    {
        private sealed class Zone
        {
            public BossRig.Zone Definition;
            public int SubmeshIndex = -1;
            public int[] Triangles;
            public BossHitbox Hitbox;
            public float Health;
            public bool Present = true;
            public bool Enabled;
        }

        private readonly Dictionary<BossZone, Zone> _zones = new();
        private SkinnedMeshRenderer _skin;
        private Mesh _ownMesh;

        /// <summary>A zone took a hit while open (amount after scaling).</summary>
        public event Action<BossZone, float> Damaged;

        /// <summary>A zone was spent.</summary>
        public event Action<BossZone> Destroyed;

        /// <summary>
        /// Which zone a hit with no weak point of its own goes to: phase 3 sends Isaac's melee to the spitting arm
        /// he stands at (GameObjectBoss::updateEnvironmentFlags / preDamageReceived). Null for none.
        /// </summary>
        public Func<HitInfo, BossZone?> RedirectMelee { get; set; }

        public void Initialize(ModelInstance model, SkinnedMeshRenderer skin, IReadOnlyList<string> submeshNames, int hitboxLayer)
        {
            _skin = skin;
            foreach (var definition in BossRig.Zones)
            {
                var zone = new Zone { Definition = definition, Health = definition.Health };
                if (definition.Submesh != null)
                    for (var i = 0; i < submeshNames.Count; i++)
                        if (submeshNames[i] == definition.Submesh) zone.SubmeshIndex = i;
                var bone = model.Find(definition.Bone);
                if (bone != null) zone.Hitbox = BossHitbox.Create(bone, definition, hitboxLayer);
                _zones[definition.Id] = zone;
            }
        }

        public void TakeHit(in HitInfo hit)
        {
            var hitbox = hit.Collider != null ? hit.Collider.GetComponent<BossHitbox>() : null;
            BossZone? id = hitbox != null ? hitbox.Zone : null;
            if (id == null && hit.Source is DamageSource.Saw or DamageSource.Stomp) id = RedirectMelee?.Invoke(hit);
            if (id == null || !_zones.TryGetValue(id.Value, out var zone) || !zone.Present || !zone.Enabled) return;

            var amount = hit.Damage * DlcModules.EnemyDamageScale;
            zone.Health -= amount;
            Damaged?.Invoke(zone.Definition.Id, amount);
            if (zone.Health > 0f) return;
            SetPresent(zone, false);
            Destroyed?.Invoke(zone.Definition.Id);
        }

        public bool IsPresent(BossZone id) => _zones.TryGetValue(id, out var zone) && zone.Present;

        /// <summary>Opens or closes zones to damage (GameObject::enableDamageZone); spent ones stay as they are.</summary>
        public void Enable(bool enabled, params BossZone[] ids)
        {
            foreach (var id in ids)
                if (_zones.TryGetValue(id, out var zone)) zone.Enabled = enabled;
        }

        /// <summary>Brings zones back whole (restoreNeckZones / restoreArmZones / showTetherZones).</summary>
        public void Restore(params BossZone[] ids)
        {
            foreach (var id in ids)
            {
                if (!_zones.TryGetValue(id, out var zone)) continue;
                zone.Health = zone.Definition.Health;
                SetPresent(zone, true);
            }
        }

        /// <summary>Removes zones without a hit (a later phase starting with them gone, GameObject::showDamageZone).</summary>
        public void Remove(params BossZone[] ids)
        {
            foreach (var id in ids)
                if (_zones.TryGetValue(id, out var zone)) SetPresent(zone, false);
        }

        /// <summary>Where a zone's joint is now (for aiming the spitting arms' melee).</summary>
        public Vector3? PositionOf(BossZone id) =>
            _zones.TryGetValue(id, out var zone) && zone.Hitbox != null ? zone.Hitbox.transform.position : null;

        /// <summary>Shows or hides a submesh by name (the tethers, Isaac's helmets in the ending).</summary>
        public void SetSubmeshVisible(string name, IReadOnlyList<string> submeshNames, bool visible)
        {
            for (var i = 0; i < submeshNames.Count; i++)
                if (submeshNames[i] == name) SetSubmesh(i, visible, ref _hiddenTriangles);
        }

        private Dictionary<int, int[]> _hiddenTriangles;

        private void SetPresent(Zone zone, bool present)
        {
            zone.Present = present;
            if (zone.Hitbox != null) zone.Hitbox.Collider.enabled = present;
            if (zone.SubmeshIndex < 0) return;
            var mesh = OwnMesh();
            if (mesh == null || zone.SubmeshIndex >= mesh.subMeshCount) return;
            zone.Triangles ??= mesh.GetTriangles(zone.SubmeshIndex);
            mesh.SetTriangles(present ? zone.Triangles : Array.Empty<int>(), zone.SubmeshIndex);
        }

        private void SetSubmesh(int index, bool visible, ref Dictionary<int, int[]> kept)
        {
            var mesh = OwnMesh();
            if (mesh == null || index >= mesh.subMeshCount) return;
            kept ??= new Dictionary<int, int[]>();
            if (!kept.TryGetValue(index, out var triangles)) kept[index] = triangles = mesh.GetTriangles(index);
            mesh.SetTriangles(visible ? triangles : Array.Empty<int>(), index);
        }

        private Mesh OwnMesh()
        {
            if (_skin == null) return null;
            if (_ownMesh == null)
            {
                _ownMesh = Instantiate(_skin.sharedMesh);
                _skin.sharedMesh = _ownMesh;
            }
            return _ownMesh;
        }

        private void OnDestroy()
        {
            if (_ownMesh != null) Destroy(_ownMesh);
        }
    }

    /// <summary>A collider on one of the boss's weak points.</summary>
    public sealed class BossHitbox : MonoBehaviour
    {
        public BossZone Zone { get; private set; }
        public Collider Collider { get; private set; }

        public static BossHitbox Create(Transform bone, in BossRig.Zone zone, int layer)
        {
            var go = new GameObject("Hitbox " + zone.Id) { layer = layer };
            go.transform.SetParent(bone, worldPositionStays: false);
            var sphere = go.AddComponent<SphereCollider>();
            var hitbox = go.AddComponent<BossHitbox>();
            hitbox.Zone = zone.Id;
            hitbox.Collider = sphere;
            hitbox._sphere = sphere;
            hitbox._radius = zone.Radius;
            hitbox.KeepRadius();
            return hitbox;
        }

        private SphereCollider _sphere;
        private float _radius;

        // The original's segment radius is in world units and follows only the joint's position; some joints
        // are scaled by the animation (the neck's middle links), which a collider would multiply in, so it is
        // taken back out each frame.
        private void LateUpdate() => KeepRadius();

        private void KeepRadius()
        {
            var scale = transform.lossyScale;
            var largest = Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));
            _sphere.radius = largest > 1e-4f ? _radius / largest : _radius;
        }
    }
}
