using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.Gameplay.Weapons
{
    /// <summary>
    /// Every shot in flight (corer cores, ripper blades, line gun lines, stasis blasts): a moving gondola carries
    /// the ones inside its car, so a shot fired aboard flies straight on from Isaac's point of view instead of
    /// sliding off sideways as the car travels under it.
    /// </summary>
    public static class FlyingShots
    {
        public static readonly List<Transform> All = new();

        internal static void Add(Transform shot)
        {
            if (shot != null && !All.Contains(shot)) All.Add(shot);
        }

        internal static void Remove(Transform shot) => All.Remove(shot);
    }
}
