using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>What drops it: a container with no item of its own, or a kind of enemy.</summary>
    public enum LootSource { Locker, Slasher, SlasherUber, Lurker, LurkerUber, Brute, Exploder, ExploderUber, Pregnant, PregnantUber, BruteUber }

    /// <summary>
    /// The item a container or a dead enemy leaves when the level names none (GameObject::pickRandomPickup).
    /// Lockers always give something: ammo for one of the weapons Isaac carries (60%) or credits. An enemy drops
    /// something 60% of the time, again ammo (60%) or credits; a brute leaves a power node. Those chances are
    /// Normal's; <see cref="GameDifficulty"/> has the others.
    /// </summary>
    public static class LootTable
    {
        private static float DropChance => GameDifficulty.LootDropChance;
        private static float AmmoChance => GameDifficulty.LootAmmoChance;
        // An ammo type is picked in proportion to how empty it is, never less than this (Tweaks 0xc84).
        private const float MinAmmoWeight = 0.01f;

        private const string SmallCredits = "CREDITS_SMALL";
        private const string MediumCredits = "CREDITS_MEDIUM";
        private const string LargeCredits = "CREDITS_LARGE";
        private const string Node = "NODE";

        /// <summary>
        /// The item to drop, or null for nothing. <paramref name="ammo"/> lists the ammo item of each weapon Isaac
        /// carries with how full he is of it (0 empty .. 1 full).
        /// </summary>
        public static string Pick(LootSource source, IReadOnlyList<(string Item, float Fill)> ammo)
        {
            var item = Credits(source);
            if (item == null || Random.value < AmmoChance)
            {
                switch (source)
                {
                    case LootSource.Brute:
                    case LootSource.BruteUber:
                        return Node;
                    case LootSource.Locker:
                        return Ammo(ammo) ?? item;
                }
                item = Ammo(ammo) ?? item;
            }
            if (source != LootSource.Locker && Random.value >= DropChance) return null;
            return item;
        }

        /// <summary>GameObject::pickRandomCreditsPickup: which size of credits each source leaves.</summary>
        private static string Credits(LootSource source) => source switch
        {
            LootSource.Locker => Random.value < 0.33f ? SmallCredits : Random.value < 0.5f ? MediumCredits : LargeCredits,
            LootSource.Slasher or LootSource.Lurker or LootSource.Exploder => Random.value < 0.5f ? SmallCredits : MediumCredits,
            LootSource.SlasherUber or LootSource.LurkerUber or LootSource.ExploderUber or LootSource.PregnantUber =>
                Random.value < 0.25f ? MediumCredits : LargeCredits,
            LootSource.Pregnant => Random.value < 0.5f ? MediumCredits : LargeCredits,
            _ => null,
        };

        /// <summary>GameObject::pickRandomAmmoPickup: the emptier a carried weapon's ammo, the likelier it drops.</summary>
        private static string Ammo(IReadOnlyList<(string Item, float Fill)> ammo)
        {
            if (ammo == null || ammo.Count == 0) return null;
            var total = 0f;
            foreach (var (_, fill) in ammo) total += Weight(fill);
            var pick = Random.value * total;
            foreach (var (item, fill) in ammo)
            {
                pick -= Weight(fill);
                if (pick <= 0f) return item;
            }
            return ammo[ammo.Count - 1].Item;
        }

        private static float Weight(float fill) => Mathf.Max(MinAmmoWeight, 1f - fill);
    }
}
