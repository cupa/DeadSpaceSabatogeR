using System.Linq;
using DeadSpace.Audio;
using DeadSpace.Formats.M3g;
using DeadSpace.Gameplay.Combat;
using DeadSpace.Gameplay.Effects;
using DeadSpace.Gameplay.Enemies;
using DeadSpace.Import;
using UnityEngine;

namespace DeadSpace.Gameplay.Weapons
{
    /// <summary>What a weapon's shots need from the game: models, sounds, effects and what they can hit.</summary>
    public sealed class WeaponContext
    {
        public GameAssets Assets { get; }
        public SoundPlayer Sounds { get; }
        public ParticleEffects Effects { get; }

        /// <summary>The world and enemy hitboxes (what shots hit).</summary>
        public int HitMask { get; }

        /// <summary>The world only (what stops a flying shot).</summary>
        public int WorldMask { get; }

        public WeaponContext(GameAssets assets, SoundPlayer sounds, ParticleEffects effects, int hitMask, int worldMask)
        {
            Assets = assets;
            Sounds = sounds;
            Effects = effects;
            HitMask = hitMask;
            WorldMask = worldMask;
        }

        /// <summary>Builds a model file under <paramref name="parent"/>; null if the file is missing.</summary>
        public ModelInstance Build(string file, Transform parent)
        {
            var m3g = Assets?.Models.Get(file);
            var root = m3g?.Roots.OfType<M3gNode>().FirstOrDefault(n => n.Parent == null);
            return root != null ? Assets.ModelBuilder.Build(root, file, parent) : null;
        }

        /// <summary>Blood on flesh, sparks on anything else.</summary>
        public void Impact(Collider collider, Vector3 point, Vector3 normal)
        {
            if (Effects == null || collider == null) return;
            Effects.Play(IsFlesh(collider) ? ParticleEffects.BloodSpatter : ParticleEffects.ImpactSparks, point, normal);
        }

        /// <summary>
        /// Whether a hit there draws blood: a necromorph's hitbox, the boss's among them (GameObjectBoss is a
        /// GameObjectNecromorph, hit like any other).
        /// </summary>
        public static bool IsFlesh(Collider collider) =>
            collider != null && (collider.GetComponent<Hitbox>() != null || collider.GetComponent<BossHitbox>() != null);

        /// <summary>
        /// Bounds of everything a model draws, in the space of <paramref name="root"/> (for sizing a shot from
        /// its effect model).
        /// </summary>
        public static Bounds LocalBounds(Transform root)
        {
            var bounds = new Bounds();
            var first = true;
            foreach (var filter in root.GetComponentsInChildren<MeshFilter>(includeInactive: true))
            {
                if (filter.sharedMesh == null) continue;
                var mesh = filter.sharedMesh.bounds;
                var toRoot = root.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                for (var i = 0; i < 8; i++)
                {
                    var corner = mesh.center + Vector3.Scale(mesh.extents,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = toRoot.MultiplyPoint3x4(corner);
                    if (first)
                    {
                        bounds = new Bounds(p, Vector3.zero);
                        first = false;
                    }
                    else bounds.Encapsulate(p);
                }
            }
            return bounds;
        }

        /// <summary>Nearest point of a collider (by its bounds for a mesh that isn't convex, which can't be asked).</summary>
        public static Vector3 ClosestPoint(Collider collider, Vector3 point) =>
            collider is MeshCollider { convex: false } ? collider.ClosestPointOnBounds(point) : collider.ClosestPoint(point);

        /// <summary>The thing a hit collider belongs to that takes damage, if any.</summary>
        public static IDamageable Target(Collider collider) => collider != null ? collider.GetComponentInParent<IDamageable>() : null;
    }
}
