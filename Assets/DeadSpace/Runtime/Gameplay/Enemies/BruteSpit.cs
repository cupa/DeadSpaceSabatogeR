using DeadSpace.Gameplay.Combat;
using DeadSpace.Gameplay.Player;
using UnityEngine;

namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>A brute's spit (GameObjectProjectileBrute): a glob lobbed at Isaac under gravity, 25 if it hits him.</summary>
    public sealed class BruteSpit : MonoBehaviour
    {
        private const float Speed = 12f, Gravity = 10f, Damage = 25f, Radius = 0.25f, Life = 5f;
        private Vector3 _velocity;
        private PlayerHealth _target;
        private float _life;

        public void Launch(Vector3 to, PlayerHealth target)
        {
            _target = target;
            var flat = to - transform.position;
            var time = Mathf.Max(0.1f, flat.magnitude / Speed);
            // Aimed to drop onto him: the speed along the line, plus the lift gravity takes back in that time.
            _velocity = flat / time + Vector3.up * (0.5f * Gravity * time);
        }

        private void Update()
        {
            var dt = Time.deltaTime;
            _life += dt;
            _velocity.y -= Gravity * dt;
            var step = _velocity * dt;
            if (_target != null && !_target.IsDead)
            {
                var chest = _target.transform.position + Vector3.up * 1.1f;
                if ((chest - transform.position).sqrMagnitude < (Radius + 0.45f) * (Radius + 0.45f))
                {
                    var direction = _velocity.normalized;
                    _target.TakeHit(new HitInfo(Damage, transform.position, -direction, direction, null, Vector3.zero));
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
            if (_velocity.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(_velocity);
        }
    }
}
