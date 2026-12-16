using System;
using DeadSpace.Gameplay.Combat;
using DeadSpace.Gameplay.Player;
using UnityEngine;

namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>
    /// The barbs lurkers shoot from their tentacles (GameObjectProjectileLurker): pooled, flying straight at 4 m/s
    /// with no gravity, spinning, for up to 10 s. Each step is a ray from where it was to where it is (the original's
    /// updateActionProjectile): the player takes 20 damage, anything else solid just stops it.
    /// </summary>
    public sealed class LurkerProjectiles : MonoBehaviour
    {
        private const int PoolSize = 16;
        private const float SpinDegreesPerSecond = 720f;

        private Shot[] _shots = Array.Empty<Shot>();
        private PlayerHealth _player;
        private Collider _playerBody;
        private int _mask;

        /// <summary>Shots in flight.</summary>
        public int ActiveCount
        {
            get
            {
                var count = 0;
                foreach (var shot in _shots) if (shot.Active) count++;
                return count;
            }
        }

        /// <param name="buildVisual">Builds one projectile model under the given parent and returns its spinning part.</param>
        public void Initialize(PlayerHealth player, Func<Transform, Transform> buildVisual)
        {
            _player = player;
            _playerBody = player != null ? player.GetComponent<CharacterController>() : null;
            _mask = GameLayers.EnemyObstacleMask;
            if (GameLayers.Player >= 0) _mask |= 1 << GameLayers.Player;

            _shots = new Shot[PoolSize];
            for (var i = 0; i < PoolSize; i++)
            {
                var root = new GameObject("Lurker Projectile").transform;
                root.SetParent(transform, worldPositionStays: false);
                var spin = buildVisual?.Invoke(root);
                root.gameObject.SetActive(false);
                _shots[i] = new Shot { Root = root, Spin = spin != null ? spin : root };
            }
        }

        /// <summary>Launches a projectile from <paramref name="origin"/> along <paramref name="direction"/>. False if the pool is spent.</summary>
        public bool Fire(Vector3 origin, Vector3 direction)
        {
            if (direction.sqrMagnitude < 1e-6f) return false;
            foreach (var shot in _shots)
            {
                if (shot.Active) continue;
                shot.Active = true;
                shot.Age = 0f;
                shot.Direction = direction.normalized;
                shot.Root.SetPositionAndRotation(origin, Quaternion.LookRotation(shot.Direction));
                shot.Spin.localRotation = Quaternion.AngleAxis(UnityEngine.Random.Range(0f, 360f), Vector3.forward);
                shot.Root.gameObject.SetActive(true);
                return true;
            }
            return false;
        }

        private void Update()
        {
            var dt = Time.deltaTime;
            foreach (var shot in _shots)
            {
                if (!shot.Active) continue;
                shot.Age += dt;
                if (shot.Age > LurkerRig.Tuning.ProjectileLifetime)
                {
                    Retire(shot);
                    continue;
                }
                var from = shot.Root.position;
                var step = LurkerRig.Tuning.ProjectileSpeed * dt;
                if (EnemySight.Raycast(from, shot.Direction, out var hit, step, _mask))
                {
                    if (_playerBody != null && hit.collider == _playerBody && !_player.IsDead)
                        _player.TakeHit(new HitInfo(LurkerRig.Tuning.ProjectileDamage, hit.point, hit.normal, shot.Direction, null, Vector3.zero));
                    Retire(shot);
                    continue;
                }
                shot.Root.position = from + shot.Direction * step;
                shot.Spin.Rotate(Vector3.forward, SpinDegreesPerSecond * dt, Space.Self);
            }
        }

        /// <summary>Removes every shot in flight.</summary>
        public void Clear()
        {
            foreach (var shot in _shots) Retire(shot);
        }

        private static void Retire(Shot shot)
        {
            shot.Active = false;
            shot.Root.gameObject.SetActive(false);
        }

        private sealed class Shot
        {
            public Transform Root;
            public Transform Spin;
            public Vector3 Direction;
            public float Age;
            public bool Active;
        }
    }
}
