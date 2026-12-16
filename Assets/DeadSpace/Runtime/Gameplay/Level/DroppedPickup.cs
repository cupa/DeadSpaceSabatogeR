using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// An item let go by a dying enemy or a smashed box, moved as the original's pickup body. It starts still:
    /// GameObject::dropPickup calls GameObjectPickup::setItem, whose impulse of (0, 25, 0) is undone at once by its
    /// own stateTransition to the state the constructor left (1: mass 0 and GameObject::zeroVel); doSpawnArc's
    /// stateTransition 0 then wakes the body with no speed. init damps it with setDamping(0.9, 0.9), so it keeps a
    /// tenth of its speed each second, and stateTransition 0 gives it Tweaks 0x414's gravity of -10 only outside
    /// zero G. With gravity it falls straight down from where it was dropped, landing dead (the level's static
    /// bodies keep Bullet's default restitution of 0, so the contact's, the product of the two, is 0). Weightless
    /// it stays where it was dropped until picked up.
    /// </summary>
    public sealed class DroppedPickup : MonoBehaviour
    {
        // Tweaks 0x414.
        private const float Gravity = 10f;
        // GameObjectPickup::init: setDamping(0.9, 0.9).
        private const float Damping = 0.9f;
        // btRigidBody's default sleeping: under 0.8 m/s for 2 s the body stops where it is.
        private const float SleepSpeed = 0.8f, SleepSeconds = 2f;
        // The glow is drawn this far above the item's resting point (the pickup sphere's radius).
        private const float Radius = 0.1f;
        // Only a safety net (nothing under it at all): the original has none.
        private const float MaxFallSeconds = 5f;

        private Vector3 _velocity;
        private float _time, _slowSeconds;

        private void Update()
        {
            var dt = Time.deltaTime;
            _time += dt;
            var weightless = LevelEnvironment.Current != null && LevelEnvironment.Current.IsZeroG(transform.position);
            if (!weightless) _velocity.y -= Gravity * dt;
            _velocity *= Mathf.Pow(1f - Damping, dt);
            var from = transform.position;
            var step = _velocity * dt;
            if (step.sqrMagnitude > 0f && Physics.Raycast(from, step.normalized, out var hit, step.magnitude + Radius,
                    GameLayers.EnemyObstacleMask, QueryTriggerInteraction.Ignore))
            {
                if (!weightless && hit.normal.y > 0.5f)
                {
                    Settle(hit.point);
                    return;
                }
                // No bounce: it loses the speed into the surface and slides along it.
                _velocity -= Vector3.Project(_velocity, hit.normal);
                transform.position = hit.point + hit.normal * Radius;
            }
            else transform.position = from + step;

            if (weightless)
            {
                _slowSeconds = _velocity.sqrMagnitude < SleepSpeed * SleepSpeed ? _slowSeconds + dt : 0f;
                if (_slowSeconds >= SleepSeconds) Destroy(this);
                return;
            }
            if (_time > MaxFallSeconds) Settle(Physics.Raycast(transform.position, Vector3.down, out hit, 10f,
                GameLayers.EnemyObstacleMask, QueryTriggerInteraction.Ignore) ? hit.point : transform.position);
        }

        private void Settle(Vector3 point)
        {
            transform.position = point;
            Destroy(this);
        }
    }
}
