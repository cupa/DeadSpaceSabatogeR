using System.Collections.Generic;
using DeadSpace.Gameplay.Enemies;
using UnityEngine;

namespace DeadSpace.Gameplay.Combat
{
    /// <summary>
    /// A blast (HitEvent::initExplosion through GameObject::onHitRange): everything within the radius that the blast
    /// can see is hit. A necromorph takes it on each body part whose middle is in range, scaled down to nothing at
    /// the edge (GameObject::onHit hands a range hit to every segment, flag 0x20 scaling its damage by 1 - d / r);
    /// anything without a body to cut (Isaac, a prop, a tank) takes the whole of it.
    /// </summary>
    public static class RangeHit
    {
        private static readonly Collider[] Near = new Collider[128];
        private static readonly HashSet<IDamageable> Done = new();
        private static readonly List<Collider> Parts = new();

        /// <summary>A blast went off: where, and how far it does harm.</summary>
        public static event System.Action<Vector3, float> Exploded;

        /// <param name="exclude">What set it off, if it shouldn't be hit by its own blast.</param>
        /// <param name="partHit">Each body part hit, at its middle (for blood).</param>
        public static void Explode(Vector3 centre, float radius, float damage, DamageSource source, int worldMask,
            Object exclude = null, System.Action<Vector3> partHit = null)
        {
            Exploded?.Invoke(centre, radius);
            var count = Physics.OverlapSphereNonAlloc(centre, radius, Near, GameLayers.WeaponMask | (1 << GameLayers.Player),
                QueryTriggerInteraction.Collide);
            Done.Clear();
            for (var i = 0; i < count; i++)
            {
                var collider = Near[i];
                var target = collider.GetComponentInParent<IDamageable>();
                if (target == null || !(target is Component owner) || owner == exclude || !Done.Add(target)) continue;
                var origin = owner.transform.position + Vector3.up * 0.5f;
                // GameWorld::isPointVisible: walls shield what is behind them.
                if (Physics.Linecast(centre, origin, out var wall, worldMask, QueryTriggerInteraction.Ignore) &&
                    wall.collider.GetComponentInParent<IDamageable>() != target) continue;

                if (owner is NecromorphBody body)
                {
                    Parts.Clear();
                    body.GetComponentsInChildren(Parts);
                    foreach (var part in Parts)
                    {
                        if (!part.enabled || part.gameObject.layer != GameLayers.EnemyHitbox) continue;
                        var middle = part.bounds.center;
                        var away = middle - centre;
                        var falloff = 1f - away.magnitude / radius;
                        if (falloff <= 0f) continue;
                        var direction = away.sqrMagnitude > 1e-6f ? away.normalized : Vector3.up;
                        body.TakeHit(new HitInfo(damage * falloff, middle, -direction, direction, part, Vector3.zero, source));
                        partHit?.Invoke(middle);
                        if (body.IsDead) break;
                    }
                    continue;
                }
                var point = owner.transform.position + Vector3.up;
                var toward = point - centre;
                var along = toward.sqrMagnitude > 1e-6f ? toward.normalized : Vector3.up;
                target.TakeHit(new HitInfo(damage, point, -along, along, null, Vector3.zero, source));
            }
        }
    }
}
