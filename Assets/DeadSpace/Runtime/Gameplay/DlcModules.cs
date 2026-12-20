using System;
using UnityEngine;

namespace DeadSpace.Gameplay
{
    /// <summary>The original's add-on modules ("Dead Space/DLC/Modules/Attack", "/Defense", "/Loot").</summary>
    public enum DlcModule { Attack, Defense, Loot, BurstRifle }

    /// <summary>
    /// The store's DLC modules (Settings::isModuleUnlocked), sold for real money in the original and unlocked
    /// for every profile once bought. Here the store's DLC tab gives them away. Their effects:
    /// <list type="bullet">
    /// <item>Attack (damage booster): necromorphs take 1.25x damage (Tweaks 0xc, GameObjectNecromorph::onDamageReceived).</item>
    /// <item>Defense (defense booster): Isaac takes 0.75x damage (0x10, GameObjectPlayable::onDamageReceived).</item>
    /// <item>Loot (credit booster): credit pickups are worth 1.25x (0x14, Item's credit amounts).</item>
    /// </list>
    /// Each also shows its attachment on Isaac's suit (dlc_module_damage / _guard / _loot).
    /// The iOS release adds a fourth, "burst_rifle": the Heavy Pulse Rifle in every game mode (GameObjectPlayable::init
    /// gives weapon slot 4 and takes it out). It is offered only when the player's data has the rifle.
    /// </summary>
    public static class DlcModules
    {
        public const float AttackDamageScale = 1.25f;
        public const float DefenseDamageScale = 0.75f;
        public const float LootCreditScale = 1.25f;

        private const string KeyPrefix = "DeadSpace.Dlc.";

        /// <summary>A module was unlocked or removed.</summary>
        public static event Action<DlcModule> Changed;

        public static bool IsUnlocked(DlcModule module) => DeadSpace.Core.Prefs.GetInt(KeyPrefix + module, 0) != 0;

        public static void SetUnlocked(DlcModule module, bool unlocked)
        {
            if (IsUnlocked(module) == unlocked) return;
            DeadSpace.Core.Prefs.SetInt(KeyPrefix + module, unlocked ? 1 : 0);
            DeadSpace.Core.Prefs.Save();
            Changed?.Invoke(module);
        }

        /// <summary>What a hit on a necromorph is multiplied by.</summary>
        public static float EnemyDamageScale => IsUnlocked(DlcModule.Attack) ? AttackDamageScale : 1f;

        /// <summary>What a hit on Isaac is multiplied by.</summary>
        public static float PlayerDamageScale => IsUnlocked(DlcModule.Defense) ? DefenseDamageScale : 1f;

        /// <summary>A credit pickup's worth with the Loot module.</summary>
        public static int Credits(int amount) => IsUnlocked(DlcModule.Loot) ? (int)(amount * LootCreditScale) : amount;
    }
}
