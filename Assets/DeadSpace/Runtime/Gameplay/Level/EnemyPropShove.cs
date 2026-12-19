using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// A necromorph pushing loose props out of its way. Its body passes through them (<see cref="EnemyPropCollision"/>);
    /// this gives each one it walks into a push away from it, at least as fast as it is walking, as the original's
    /// physics does when a necromorph meets a free crate or stomp box.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class EnemyPropShove : MonoBehaviour
    {
        // A prop is pushed this fast (m/s) even by a necromorph standing still against it, so none stays inside one.
        private const float MinShove = 1f;
        private const float Reach = 0.05f;

        private CharacterController _body;
        private Vector3 _last;
        // Props this body is set to meet rather than pass through: the pinned ones (kinematic, e.g. the crates
        // strapped down on a tram until zero gravity frees them), which can't be shoved and so stand in its way.
        private readonly System.Collections.Generic.HashSet<Collider> _solid = new();
        private const float SolidReach = 1.5f;

        private void Awake() => _body = GetComponent<CharacterController>();

        private void OnEnable() => _last = transform.position;

        private void FixedUpdate()
        {
            var position = transform.position;
            var moved = position - _last;
            _last = position;
            if (_body == null || !_body.enabled) return;
            moved.y = 0f;
            var speed = Mathf.Max(MinShove, moved.magnitude / Time.fixedDeltaTime);

            var centre = transform.TransformPoint(_body.center);
            var half = _body.height * 0.5f;
            var bottom = centre.y - half;
            var top = centre.y + half;
            var radius = _body.radius + Reach;
            foreach (var prop in KinesisObject.All)
            {
                var rb = prop.Body;
                // Only the static_unbreakable ones (_ag_col: pinned until zero gravity) are level to a necromorph; a
                // crate frozen in stasis or after falling out of the level is still passed through as before.
                if (prop.OnlyLooseInZeroG && rb != null && rb.isKinematic && !prop.IsHeld) KeepSolid(prop, centre, radius + SolidReach);
                else if (_solid.Count > 0) PassThrough(prop);
                // A throw flying at it isn't shoved back: it's meant to hit (KinesisObject sweeps for the hitboxes).
                if (prop.IsHeld || rb == null || rb.isKinematic || prop.InFlight) continue;
                foreach (var collider in prop.GetComponentsInChildren<Collider>())
                {
                    if (!collider.enabled || collider.isTrigger) continue;
                    var bounds = collider.bounds;
                    if (bounds.max.y < bottom || bounds.min.y > top) continue;
                    var axis = new Vector3(centre.x, Mathf.Clamp(bounds.center.y, bottom, top), centre.z);
                    var near = collider.ClosestPoint(axis);
                    var offset = near - axis;
                    offset.y = 0f;
                    if (offset.sqrMagnitude > radius * radius) continue;
                    // Straight out from the necromorph; from inside the prop, out past its middle.
                    var away = bounds.center - centre;
                    away.y = 0f;
                    if (away.sqrMagnitude < 1e-4f) away = transform.forward;
                    away.Normalize();
                    var along = Vector3.Dot(rb.linearVelocity, away);
                    if (along < speed)
                    {
                        rb.WakeUp();
                        rb.AddForce(away * (speed - along), ForceMode.VelocityChange);
                    }
                    break;
                }
            }
            _solid.RemoveWhere(c => c == null);
        }

        /// <summary>A pinned prop near this body blocks it, like the level around it.</summary>
        private void KeepSolid(KinesisObject prop, Vector3 centre, float reach)
        {
            var far = reach + 3f;
            if ((prop.transform.position - centre).sqrMagnitude > far * far) return;
            foreach (var collider in prop.GetComponentsInChildren<Collider>())
            {
                if (collider == null || collider.isTrigger || _solid.Contains(collider)) continue;
                var near = collider.ClosestPointOnBounds(centre);
                if ((near - centre).sqrMagnitude > reach * reach) continue;
                Physics.IgnoreCollision(_body, collider, false);
                _solid.Add(collider);
            }
        }

        /// <summary>A prop that came loose (zero gravity, a kinesis throw) is shoved again, not walked into.</summary>
        private void PassThrough(KinesisObject prop)
        {
            foreach (var collider in prop.GetComponentsInChildren<Collider>())
            {
                if (collider == null || !_solid.Remove(collider)) continue;
                Physics.IgnoreCollision(_body, collider, true);
            }
        }
    }
}
