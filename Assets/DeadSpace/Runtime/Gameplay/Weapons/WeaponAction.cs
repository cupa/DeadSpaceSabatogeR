using UnityEngine;

namespace DeadSpace.Gameplay.Weapons
{
    /// <summary>
    /// What a weapon does when it fires, other than the plasma cutter's bolts (each weapon's onTryFire / onFire).
    /// The weapon handles ammo, fire rate and reloading; the action makes the shot.
    /// </summary>
    internal abstract class WeaponAction
    {
        protected readonly Weapon Weapon;
        protected readonly WeaponContext Context;

        protected WeaponAction(Weapon weapon, WeaponContext context)
        {
            Weapon = weapon;
            Context = context;
        }

        /// <summary>A held blade or beam is still out: the weapon can't fire or reload until it ends.</summary>
        public virtual bool Busy => false;

        /// <summary>The weapon fires differently in its alternate mode (switching does nothing otherwise).</summary>
        public virtual bool HasAltMode => true;

        /// <summary>Makes a shot from <paramref name="muzzle"/> towards <paramref name="aimPoint"/>.</summary>
        public abstract void Fire(bool alt, Transform muzzle, Vector3 aimPoint);

        /// <summary>Every frame, with where the weapon now points.</summary>
        public virtual void Tick(float dt, Transform muzzle, Vector3 aimPoint) { }

        /// <summary>Ends anything still out (the weapon is put away).</summary>
        public virtual void Stop() { }

        /// <summary>The direction from the muzzle to the aim point.</summary>
        protected static Vector3 AimDirection(Transform muzzle, Vector3 aimPoint)
        {
            var d = aimPoint - muzzle.position;
            return d.sqrMagnitude > 1e-6f ? d.normalized : muzzle.forward;
        }

        /// <summary>
        /// A rotation that turns a model's longest axis (from its bounds) to point along +Z of the result, and its
        /// shortest along +Y: lines and beams then run forward, flat things lie flat.
        /// </summary>
        protected static Quaternion LongAxisForward(Bounds bounds)
        {
            var size = bounds.size;
            var axes = new[] { Vector3.right, Vector3.up, Vector3.forward };
            int longest = 0, shortest = 0;
            for (var i = 1; i < 3; i++)
            {
                if (size[i] > size[longest]) longest = i;
                if (size[i] < size[shortest]) shortest = i;
            }
            if (shortest == longest) shortest = (longest + 1) % 3;
            return Quaternion.Inverse(Quaternion.LookRotation(axes[longest], axes[shortest]));
        }

        /// <summary>A rotation that turns a flat model's thinnest axis to +Y (it lies flat), keeping the rest.</summary>
        protected static Quaternion FlatAxisUp(Bounds bounds)
        {
            var size = bounds.size;
            var thinnest = size.x <= size.y && size.x <= size.z ? Vector3.right : size.y <= size.z ? Vector3.up : Vector3.forward;
            return Quaternion.FromToRotation(thinnest, Vector3.up);
        }
    }

    /// <summary>Spins an object about its own up axis (a ripper blade).</summary>
    public sealed class Spinner : MonoBehaviour
    {
        public float DegreesPerSecond { get; set; } = 1440f;

        private void Update() => transform.localRotation *= Quaternion.AngleAxis(DegreesPerSecond * Time.deltaTime, Vector3.up);
    }
}
