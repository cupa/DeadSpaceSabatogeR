using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>What an attack asks the enemy manager for (EnemyManager::SlotType).</summary>
    public enum AttackKind
    {
        /// <summary>A swing or slam: slasher, pregnant, brute, exploder, a headless slasher's rage (slot 0, two at once).</summary>
        Melee = 0,
        /// <summary>Holding Isaac (slot 1, one at a time).</summary>
        Grapple = 1,
        /// <summary>A shot from range: lurker tentacle volleys, the brute's spit (slot 2, one at a time).</summary>
        Ranged = 2,
    }

    /// <summary>
    /// EnemyManager's attack slots. Each attack takes one as it starts and gives it back as it ends
    /// (ActionAttack::start / stop, EnemyManager::requestSlot). Melee allows two at once, grapples and ranged shots one
    /// each, and every kind together at most two (EnemyManager::clear's limits, the constructor's total of 2). While
    /// a necromorph holds Isaac no other attack may start at all (requestSlot refuses while the grapple slot is
    /// taken). Necromorphs that can't get a slot wait their turn. A brute apparition never asks (GameObjectBrute's
    /// initPostSpawn sets the flag that makes ActionAttack skip the request).
    /// </summary>
    public static class AttackSlots
    {
        private static readonly int[] Limits = { 2, 1, 1 };
        public const int Total = 2;

        private struct Holder
        {
            public MonoBehaviour Owner;
            public AttackKind Kind;
        }

        private static readonly List<Holder> Holders = new(Total);

        /// <summary>Whether <paramref name="owner"/> could start a <paramref name="kind"/> attack now.</summary>
        public static bool Available(MonoBehaviour owner, AttackKind kind = AttackKind.Melee)
        {
            Prune();
            return Holds(owner, kind) || CanAdd(owner, kind);
        }

        /// <summary>
        /// Takes a <paramref name="kind"/> slot for <paramref name="owner"/> (keeps the one it has; one of another kind
        /// is given back first). False if it can't have one now.
        /// </summary>
        public static bool TryTake(MonoBehaviour owner, AttackKind kind = AttackKind.Melee)
        {
            Prune();
            if (Holds(owner, kind)) return true;
            Free(owner);
            if (!CanAdd(owner, kind)) return false;
            Holders.Add(new Holder { Owner = owner, Kind = kind });
            return true;
        }

        public static void Free(MonoBehaviour owner)
        {
            for (var i = Holders.Count - 1; i >= 0; i--)
                if (Holders[i].Owner == owner) Holders.RemoveAt(i);
        }

        /// <summary>Gives back <paramref name="owner"/>'s slot unless it is a <paramref name="kind"/> one.</summary>
        public static void FreeUnless(MonoBehaviour owner, AttackKind kind)
        {
            for (var i = Holders.Count - 1; i >= 0; i--)
                if (Holders[i].Owner == owner && Holders[i].Kind != kind) Holders.RemoveAt(i);
        }

        private static bool Holds(MonoBehaviour owner, AttackKind kind)
        {
            foreach (var holder in Holders)
                if (holder.Owner == owner && holder.Kind == kind) return true;
            return false;
        }

        private static bool CanAdd(MonoBehaviour owner, AttackKind kind)
        {
            var others = 0;
            var ofKind = 0;
            foreach (var holder in Holders)
            {
                if (holder.Owner == owner) continue;
                // Nobody else starts anything while Isaac is held.
                if (holder.Kind == AttackKind.Grapple) return false;
                others++;
                if (holder.Kind == kind) ofKind++;
            }
            return others < Total && ofKind < Limits[(int)kind];
        }

        // A holder destroyed with the level, or killed without letting go, frees its slot.
        private static void Prune()
        {
            for (var i = Holders.Count - 1; i >= 0; i--)
                if (Holders[i].Owner == null || !Holders[i].Owner.isActiveAndEnabled) Holders.RemoveAt(i);
        }
    }
}
