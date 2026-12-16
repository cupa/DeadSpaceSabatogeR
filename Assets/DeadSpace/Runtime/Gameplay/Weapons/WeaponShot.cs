using System;
using System.Collections.Generic;
using DeadSpace.Gameplay.Combat;
using UnityEngine;

namespace DeadSpace.Gameplay.Weapons
{
    /// <summary>
    /// A shot that flies (GameObjectProjectile): a box moving straight on at a set speed until its life runs out or
    /// it meets the world. Everything it passes through takes its damage, each body part at most once per bite
    /// interval (the projectile's +0x1a8 hit interval), so a slow shot keeps chewing what it is inside. A cutting
    /// shot bites every body part it crosses; any other bites each target once, at its part nearest the shot.
    /// The box is the shot's own transform space: <see cref="HalfExtents"/> around its origin.
    /// </summary>
    public sealed class WeaponShot : MonoBehaviour
    {
        private readonly Dictionary<object, float> _bitten = new();
        private readonly Dictionary<IDamageable, (Collider part, float distance)> _nearest = new();
        private readonly Collider[] _overlaps = new Collider[64];
        private WeaponContext _context;
        private Vector3 _velocity;
        private float _life;
        private float _damage;
        private float _biteInterval;
        private bool _cuts;
        private Action<WeaponShot, RaycastHit> _onWorld;

        public Vector3 HalfExtents { get; set; } = Vector3.one * 0.1f;

        /// <summary>
        /// The part that meets the world, if smaller than the whole (a line gun line is stopped by what its middle
        /// runs into, not by a wall its ends brush).
        /// </summary>
        public Vector3? WorldHalfExtents { get; set; }

        /// <summary>The weapon it came from (set by whoever launches it).</summary>
        public DamageSource Source { get; set; }

        /// <summary>Something it bit (for sounds).</summary>
        public event Action<Vector3> Bit;

        /// <param name="cuts">Hits carry a cut line along the shot's width (the line gun severs what it crosses).</param>
        /// <param name="onWorld">Called when it meets the world (it is destroyed afterwards unless the callback keeps it).</param>
        public void Launch(WeaponContext context, Vector3 velocity, float life, float damage, float biteInterval, bool cuts,
            Action<WeaponShot, RaycastHit> onWorld = null)
        {
            _context = context;
            _velocity = velocity;
            _life = life;
            _damage = damage;
            _biteInterval = biteInterval;
            _cuts = cuts;
            _onWorld = onWorld;
        }

        private void OnEnable() => FlyingShots.Add(transform);
        private void OnDisable() => FlyingShots.Remove(transform);

        private void Update()
        {
            var dt = Time.deltaTime;
            _life -= dt;
            if (_life <= 0f)
            {
                Destroy(gameObject);
                return;
            }

            var step = _velocity * dt;
            var distance = step.magnitude;
            if (distance > 1e-5f && Physics.BoxCast(transform.position, WorldHalfExtents ?? HalfExtents, step / distance, out var wall,
                    transform.rotation, distance, _context.WorldMask, QueryTriggerInteraction.Ignore))
            {
                transform.position += step / distance * wall.distance;
                Bite();
                _context.Impact(wall.collider, wall.point, wall.normal);
                if (_onWorld != null) _onWorld(this, wall);
                else Destroy(gameObject);
                enabled = false;
                return;
            }
            transform.position += step;
            Bite();
        }

        /// <summary>Damages each body part (and other damageable thing) inside the box that is due a bite.</summary>
        private void Bite()
        {
            var count = Physics.OverlapBoxNonAlloc(transform.position, HalfExtents, _overlaps, transform.rotation,
                _context.HitMask, QueryTriggerInteraction.Collide);
            var now = Time.time;
            var centre = transform.position;
            _nearest.Clear();
            for (var i = 0; i < count; i++)
            {
                var part = _overlaps[i];
                var target = WeaponContext.Target(part);
                if (target == null) continue;
                if (_cuts)
                {
                    BiteAt(target, part, part, now);
                    continue;
                }
                var d = (WeaponContext.ClosestPoint(part, centre) - centre).sqrMagnitude;
                if (!_nearest.TryGetValue(target, out var best) || d < best.distance) _nearest[target] = (part, d);
            }
            foreach (var pair in _nearest) BiteAt(pair.Key, pair.Key, pair.Value.part, now);
        }

        private void BiteAt(IDamageable target, object key, Collider part, float now)
        {
            if (_bitten.TryGetValue(key, out var last) && now - last < _biteInterval) return;
            _bitten[key] = now;
            var direction = _velocity.sqrMagnitude > 1e-6f ? _velocity.normalized : transform.forward;
            var point = WeaponContext.ClosestPoint(part, transform.position);
            var cut = _cuts ? transform.right : Vector3.zero;
            target.TakeHit(new HitInfo(_damage, point, -direction, direction, part, cut, Source));
            _context.Impact(part, point, -direction);
            Bit?.Invoke(point);
        }
    }
}
