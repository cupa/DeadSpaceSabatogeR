using DeadSpace.Gameplay.Combat;
using DeadSpace.Gameplay.Player;
using UnityEngine;

namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>
    /// The boss's needles and acid balls (GameObjectProjectileBoss): fired straight at Isaac at 6 m/s, gone on the
    /// first thing they touch. A needle does 25, an acid ball 75.
    /// </summary>
    public sealed class BossProjectile : MonoBehaviour
    {
        private const float Radius = 0.2f, PlayerRadius = 0.5f, Life = 8f;
        private Vector3 _velocity;
        private PlayerHealth _target;
        private float _damage;
        private float _life;

        public void Launch(Vector3 to, PlayerHealth target, float damage)
        {
            _target = target;
            _damage = damage;
            var direction = to - transform.position;
            _velocity = (direction.sqrMagnitude > 1e-6f ? direction.normalized : transform.forward) * BossRig.Tuning.ProjectileSpeed;
            transform.rotation = Quaternion.LookRotation(_velocity);
        }

        private void Update()
        {
            var dt = Time.deltaTime;
            _life += dt;
            var step = _velocity * dt;
            if (_target != null && !_target.IsDead)
            {
                var chest = _target.transform.position + Vector3.up * 1.1f;
                if ((chest - transform.position).sqrMagnitude < (Radius + PlayerRadius) * (Radius + PlayerRadius))
                {
                    var direction = _velocity.normalized;
                    _target.TakeHit(new HitInfo(_damage, transform.position, -direction, direction, null, Vector3.zero));
                    Destroy(gameObject);
                    return;
                }
            }
            if (Physics.SphereCast(transform.position, Radius, step.normalized, out _, step.magnitude, GameLayers.EnemyObstacleMask,
                    QueryTriggerInteraction.Ignore) || _life > Life)
            {
                Destroy(gameObject);
                return;
            }
            transform.position += step;
        }
    }
}
