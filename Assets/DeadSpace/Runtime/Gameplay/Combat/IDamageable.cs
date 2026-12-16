using UnityEngine;

namespace DeadSpace.Gameplay.Combat
{
    /// <summary>Anything weapons can hurt (enemies, breakable props). Implemented on or above the hit collider.</summary>
    public interface IDamageable
    {
        void TakeHit(in HitInfo hit);
    }

    /// <summary>A single weapon hit.</summary>
    public readonly struct HitInfo
    {
        public readonly float Damage;
        public readonly Vector3 Point;
        public readonly Vector3 Normal;
        public readonly Vector3 Direction;
        public readonly Collider Collider;

        /// <summary>Axis of the cutting line (plasma cutter orientation); zero for non-cutting weapons.</summary>
        public readonly Vector3 CutAxis;

        /// <summary>What dealt it (for the achievements' tallies).</summary>
        public readonly DamageSource Source;

        public HitInfo(float damage, Vector3 point, Vector3 normal, Vector3 direction, Collider collider, Vector3 cutAxis,
            DamageSource source = DamageSource.None)
        {
            Source = source;
            Damage = damage;
            Point = point;
            Normal = normal;
            Direction = direction;
            Collider = collider;
            CutAxis = cutAxis;
        }
    }

    /// <summary>What a hit came from: Isaac's weapons, his stomp and saw, a thrown object, or anything else.</summary>
    public enum DamageSource { None, PlasmaCutter, Ripper, LineGun, Corer, Stomp, Saw, Kinesis, Explosion, ExplosiveCan, PulseRifle }
}
