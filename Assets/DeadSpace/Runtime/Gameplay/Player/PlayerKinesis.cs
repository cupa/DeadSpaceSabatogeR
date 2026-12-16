using DeadSpace.Gameplay.Level;
using UnityEngine;

namespace DeadSpace.Gameplay.Player
{
    /// <summary>
    /// The kinesis module (GameObjectTelekinesisBeam): grabs the loose prop under the crosshair, floats it in
    /// front of Isaac while held and throws it where he looks. Distances and speeds are the game's tuning values
    /// (0xe8c-0xe98: hold between 1 and 10 m, 20 m/s throw). <see cref="PlayerController"/> drives it from input.
    /// </summary>
    public sealed class PlayerKinesis : MonoBehaviour
    {
        public const string Item = "WEAPON_TELEKINESIS";

        private const float Range = 10f;
        private const float AimRadius = 0.35f;
        // Props this close to the crosshair ray (degrees) count as aimed at, to forgive a near miss.
        private const float AimCone = 8f;
        private const float HoldDistance = 2.5f;
        // GameObjectTelekinesisBeam: the beam holds its target half its bounding box's diagonal (setTarget, 0x1c0)
        // plus 0.2 m (Tweaks 0xe94) out from his hands. Power cells are held that close, so carrying one to its socket
        // means walking up to it (the socket's 1.5 m test is against this point).
        private const float CloseHoldMargin = 0.2f;
        private float _holdDistance = HoldDistance;
        private const float HoldHeight = 1.3f;
        private const float MinHoldPitch = -15f * Mathf.Deg2Rad;
        private const float MaxHoldPitch = 35f * Mathf.Deg2Rad;
        private const float PullStrength = 6f;
        private const float MaxPullSpeed = 10f;
        private const float ThrowSpeed = 20f;
        // Dropped if it gets stuck this far from where it should be.
        private const float DropDistance = 8f;

        private Transform _view;
        private PlayerInventory _inventory;
        private PlayerZeroG _zeroG;
        private int _mask;
        private bool _unlocked;

        public KinesisObject Held { get; private set; }
        public bool IsHolding => Held != null;

        /// <summary>Where the held prop is kept, in front of Isaac where he looks.</summary>
        public Vector3 HoldPosition => HoldPoint;

        /// <summary>
        /// The held prop has been drawn in to where it is held (the telekinesis beam's holding state, 3); until then
        /// it is still on its way.
        /// </summary>
        public bool Settled { get; private set; }

        // Within this of the hold point the prop counts as drawn in.
        private const float SettleDistance = 0.5f;
        public bool IsAvailable => _unlocked || (_inventory != null && _inventory.Has(Item));

        /// <summary>A prop was lifted.</summary>
        public event System.Action<KinesisObject> Grabbed;
        /// <summary>The held prop was let go: thrown (true) or dropped (false).</summary>
        public event System.Action<KinesisObject, bool> Released;

        public void Initialize(Transform view, PlayerInventory inventory, int mask)
        {
            _view = view;
            _inventory = inventory;
            _mask = mask;
        }

        /// <summary>Owns the module without having picked it up (starting past the first level).</summary>
        public void Unlock() => _unlocked = true;

        /// <summary>The prop kinesis would grab now, or null.</summary>
        public KinesisObject FindTarget()
        {
            if (_view == null) return null;
            var origin = _view.position;
            var forward = _view.forward;
            if (Physics.SphereCast(origin, AimRadius, forward, out var hit, Range, _mask, QueryTriggerInteraction.Ignore))
            {
                // A jointed limb's segments each have a body of their own: any of them is the limb.
                var direct = hit.rigidbody != null ? hit.rigidbody.GetComponentInParent<KinesisObject>() : null;
                if (direct != null && direct.CanUseKinesis) return direct;
            }

            KinesisObject best = null;
            var bestAngle = AimCone;
            foreach (var candidate in KinesisObject.All)
            {
                if (!candidate.CanUseKinesis) continue;
                var to = candidate.Body.worldCenterOfMass - origin;
                if (to.magnitude > Range) continue;
                var angle = Vector3.Angle(forward, to);
                if (angle >= bestAngle || !InSight(origin, candidate)) continue;
                best = candidate;
                bestAngle = angle;
            }
            return best;
        }

        public bool TryGrab()
        {
            if (!IsAvailable || IsHolding) return false;
            var target = FindTarget();
            if (target == null) return false;
            Held = target;
            Settled = false;
            _holdDistance = PowerCellDock.IsCell(target) ? CloseHoldDistance(target) : HoldDistance;
            Held.Grab(GetComponent<Collider>());
            // GameObjectTelekinesisBeam::stateTransition(2): caught, it loses whatever speed it had.
            Stop(Held);
            Grabbed?.Invoke(Held);
            return true;
        }

        public void Drop()
        {
            if (Held == null) return;
            var dropped = Held;
            dropped.Release();
            // GameObjectTelekinesisBeam::onDropObject: let go, it stops dead where it is; then it falls, or in
            // zero gravity just hangs there.
            Stop(dropped);
            Held = null;
            Released?.Invoke(dropped, false);
        }

        public void Throw()
        {
            if (Held == null) return;
            var aim = _view.position + _view.forward * Range;
            if (Physics.Raycast(_view.position, _view.forward, out var hit, Range * 3f, _mask, QueryTriggerInteraction.Ignore) &&
                hit.rigidbody != Held.Body)
                aim = hit.point;
            var direction = (aim - Held.Body.worldCenterOfMass).normalized;
            var thrown = Held;
            thrown.Throw(direction * ThrowSpeed);
            Held = null;
            Released?.Invoke(thrown, true);
        }

        /// <summary>
        /// In front of Isaac where he looks, but never down into the floor or far overhead. All in his own frame
        /// (GameObjectTelekinesisBeam::onUpdate holds it out from his hand along his facing): on a wall or ceiling
        /// in zero gravity it is still in front of him, not towards the room's up.
        /// </summary>
        private Vector3 HoldPoint
        {
            get
            {
                if (_zeroG == null) _zeroG = GetComponent<PlayerZeroG>();
                var up = _zeroG != null ? _zeroG.Up : Vector3.up;
                var forward = _view.forward;
                var flat = Vector3.ProjectOnPlane(forward, up);
                if (flat.sqrMagnitude < 1e-4f) flat = Vector3.ProjectOnPlane(transform.forward, up);
                if (flat.sqrMagnitude < 1e-4f) flat = transform.forward;
                var pitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(Vector3.Dot(forward, up), -1f, 1f)), MinHoldPitch, MaxHoldPitch);
                var direction = flat.normalized * Mathf.Cos(pitch) + up * Mathf.Sin(pitch);
                return transform.position + up * HoldHeight + direction * _holdDistance;
            }
        }

        private static void Stop(KinesisObject prop)
        {
            var body = prop.Body;
            if (prop.Seated) return;
            if (body == null || body.isKinematic) return;
            body.linearVelocity = Vector3.zero;
        }

        /// <summary>The original's hold distance for <paramref name="prop"/>, from his body's edge (his hands).</summary>
        private float CloseHoldDistance(KinesisObject prop)
        {
            var bounds = new Bounds(prop.Body.worldCenterOfMass, Vector3.zero);
            foreach (var renderer in prop.GetComponentsInChildren<Renderer>())
                bounds.Encapsulate(renderer.bounds);
            var body = GetComponent<CharacterController>();
            return (body != null ? body.radius : 0.4f) + bounds.extents.magnitude + CloseHoldMargin;
        }

        private void FixedUpdate()
        {
            if (Held == null) return;
            if (!Held.enabled)
            {
                // It stopped being a prop in his grip (a stomp box broke).
                var gone = Held;
                Held = null;
                Released?.Invoke(gone, false);
                return;
            }
            if (Vector3.Distance(Held.Body.worldCenterOfMass, HoldPoint) > DropDistance)
            {
                Drop();
                return;
            }
            Held.Pull(HoldPoint, PullStrength, MaxPullSpeed);
            if (!Settled && Vector3.Distance(Held.Body.worldCenterOfMass, HoldPoint) <= SettleDistance) Settled = true;
        }

        /// <summary>Props kinesis could lift from here: within range and in sight of the camera.</summary>
        public void FindInReach(System.Collections.Generic.List<KinesisObject> result)
        {
            result.Clear();
            if (_view == null || !IsAvailable || IsHolding) return;
            var origin = _view.position;
            foreach (var candidate in KinesisObject.All)
            {
                if (!candidate.CanUseKinesis || candidate.IsHeld) continue;
                if ((candidate.Body.worldCenterOfMass - transform.position).sqrMagnitude > Range * Range) continue;
                if (InSight(origin, candidate)) result.Add(candidate);
            }
        }

        private bool InSight(Vector3 origin, KinesisObject target)
        {
            var to = target.Body.worldCenterOfMass;
            // Its own parts (another segment of a limb lying over the first) don't hide it.
            return !Physics.Linecast(origin, to, out var hit, _mask, QueryTriggerInteraction.Ignore) ||
                   hit.rigidbody == target.Body || hit.collider.GetComponentInParent<KinesisObject>() == target;
        }

        private void OnDisable() => Drop();
    }
}
