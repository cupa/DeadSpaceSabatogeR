using DeadSpace.Audio;
using DeadSpace.Gameplay.Combat;
using UnityEngine;

namespace DeadSpace.Gameplay.Weapons
{
    /// <summary>
    /// The stasis blast (GameObjectProjectileStasis): fx_stasis flies at 16 m/s (Tweaks 0x114) for up to 25 m
    /// (0x11c), sweeping a 0.5 m sphere (0x118). Where it stops it bursts (stasis_impact) and everything that can
    /// be stasised within 2 m (0x124) and in plain sight of the burst goes into stasis (GameObject::onHitRange).
    /// </summary>
    public sealed class StasisProjectile : MonoBehaviour
    {
        public const float Speed = 16f;
        public const float Radius = 0.5f;
        public const float Range = 25f;
        public const float BurstRadius = 2f;
        private const string ImpactSound = "deadspace/stasis/stasis_impact";
        // The blast spins and pulses as it flies (AnimTimer 500 ms on the "stasis" node).
        private const float SpinDegreesPerSecond = 720f;
        private const float PulsePeriod = 0.5f;

        private Vector3 _direction;
        private float _travelled;
        private float _duration;
        private int _mask;
        private SoundPlayer _sounds;
        private Transform _spin;
        private float _age;
        private readonly RaycastHit[] _hits = new RaycastHit[8];

        public void Launch(Vector3 direction, float stasisSeconds, int mask, SoundPlayer sounds, Transform spin)
        {
            _direction = direction.normalized;
            _duration = stasisSeconds;
            _mask = mask;
            _sounds = sounds;
            _spin = spin;
            transform.rotation = Quaternion.LookRotation(_direction);
        }

        private void OnEnable() => FlyingShots.Add(transform);
        private void OnDisable() => FlyingShots.Remove(transform);

        private void Update()
        {
            var dt = Time.deltaTime;
            _age += dt;
            if (_spin != null)
            {
                _spin.localRotation = Quaternion.AngleAxis(_age * SpinDegreesPerSecond, Vector3.forward);
                _spin.localScale = Vector3.one * (0.85f + 0.15f * Mathf.Sin(_age / PulsePeriod * Mathf.PI * 2f));
            }

            var step = Mathf.Min(Speed * dt, Range - _travelled);
            var origin = transform.position;
            if (Nearest(origin, step, out var hit))
            {
                Burst(hit.point + hit.normal * 0.05f);
                return;
            }
            transform.position = origin + _direction * step;
            _travelled += step;
            if (_travelled >= Range - 1e-3f) Burst(transform.position);
        }

        private bool Nearest(Vector3 origin, float distance, out RaycastHit nearest)
        {
            nearest = default;
            var count = Physics.SphereCastNonAlloc(origin, Radius, _direction, _hits, distance, _mask, QueryTriggerInteraction.Ignore);
            var best = float.MaxValue;
            for (var i = 0; i < count; i++)
            {
                if (_hits[i].distance <= 0f && _hits[i].point == Vector3.zero) continue; // started inside it
                if (_hits[i].distance >= best) continue;
                best = _hits[i].distance;
                nearest = _hits[i];
            }
            return best < float.MaxValue;
        }

        private void Burst(Vector3 point)
        {
            _sounds?.Play(ImpactSound, point, priority: true);
            foreach (var target in Stasis.All.ToArray())
            {
                if (target == null) continue;
                var centre = target.transform.position + target.EffectOffset;
                if ((centre - point).sqrMagnitude > BurstRadius * BurstRadius && !Touches(target, point)) continue;
                if (!InSight(point, target)) continue;
                target.Apply(_duration);
            }
            Destroy(gameObject);
        }

        /// <summary>Big objects (a door) count when the burst is within reach of any of their colliders.</summary>
        private static bool Touches(Stasis target, Vector3 point)
        {
            foreach (var c in target.GetComponentsInChildren<Collider>())
            {
                if (!c.enabled) continue;
                // ClosestPoint only works on convex shapes; a mesh panel is measured by its bounds.
                var closest = c is MeshCollider { convex: false } ? c.ClosestPointOnBounds(point) : c.ClosestPoint(point);
                if ((closest - point).sqrMagnitude <= BurstRadius * BurstRadius) return true;
            }
            return false;
        }

        /// <summary>Nothing of the level between the burst and the target (GameWorld::isPointVisible).</summary>
        private bool InSight(Vector3 point, Stasis target)
        {
            var centre = target.transform.position + target.EffectOffset;
            var to = centre - point;
            var count = Physics.RaycastNonAlloc(point, to.normalized, _hits, to.magnitude, GameLayers.EnemyObstacleMask,
                QueryTriggerInteraction.Ignore);
            for (var i = 0; i < count; i++)
                if (!_hits[i].collider.transform.IsChildOf(target.transform)) return false;
            return true;
        }
    }
}
