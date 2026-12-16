namespace DeadSpace.Gameplay
{
    /// <summary>The original's difficulty levels (SaveGame::Difficulty), with its numbering.</summary>
    public enum Difficulty { Normal = 0, Hard = 1, Easy = 2, Nightmare = 3 }

    /// <summary>
    /// What the profile's difficulty changes (SaveGame::getDifficulty readers). Hard and Nightmare share every
    /// value; Nightmare also stops health refilling on its own.
    /// <list type="bullet">
    /// <item>Damage Isaac takes: Easy 0.25x, Hard 1.75x (Tweaks 0xf0, 0xf4; GameObjectPlayable::onDamageReceived).</item>
    /// <item>Enemy drops: an item 60% of the time, ammo 60% of those (0xc6c, 0xc78); Easy 70% / 66% (0xc70,
    /// 0xc7c); Hard 33% / 60% (0xc74, 0xc80) (GameObject::pickRandomPickup).</item>
    /// <item>Rounds per ammo pickup or store pack (Item::getStoreQuantity): plasma cutter, ripper, line gun, corer
    /// 6/4/2/1 (0xc20-0xc2c); Easy 8/6/4/2 (0xc30-0xc3c); Hard 4/2/1/1 (0xc40-0xc4c).</item>
    /// <item>Stasis (WeaponStasis): holds 8 s (0x130), Easy 12 s (0x134), Hard 5 s (0x138), +2 s a duration node
    /// (0x13c-0x144); a charge refills in 10 s (0x160), Easy 5 s (0x164), Hard 15 s (0x168), its clock starting
    /// 1 s (0x16c), 0.5 s (0x170) or 1.5 s (0x174) after a shot.</item>
    /// <item>Auto health refill: off on Nightmare (GameObjectPlayable::updateAutoHealthRefill).</item>
    /// </list>
    /// </summary>
    public static class GameDifficulty
    {
        /// <summary>The difficulty of the game being played (the profile's).</summary>
        public static Difficulty Current { get; set; } = Difficulty.Normal;

        private static bool IsHard => Current is Difficulty.Hard or Difficulty.Nightmare;

        public static float DamageTakenScale => Current == Difficulty.Easy ? 0.25f : IsHard ? 1.75f : 1f;

        public static bool AutoHealthRefill => Current != Difficulty.Nightmare;

        public static float LootDropChance => Current == Difficulty.Easy ? 0.7f : IsHard ? 0.33f : 0.6f;
        public static float LootAmmoChance => Current == Difficulty.Easy ? 0.66f : 0.6f;

        /// <summary>Rounds in one ammo pickup or store pack; 0 for anything that isn't ammo.</summary>
        public static int AmmoPack(string item) => item switch
        {
            "AMMO_PLASMA_CUTTER" => Current == Difficulty.Easy ? 8 : IsHard ? 4 : 6,
            "AMMO_RIPPER" => Current == Difficulty.Easy ? 6 : IsHard ? 2 : 4,
            "AMMO_LINE_GUN" => Current == Difficulty.Easy ? 4 : IsHard ? 1 : 2,
            "AMMO_CORER" => Current == Difficulty.Easy ? 2 : 1,
            _ => 0,
        };

        public static float StasisSeconds => Current == Difficulty.Easy ? 12f : IsHard ? 5f : 8f;
        public const float StasisSecondsPerLevel = 2f;
        public static float StasisRefillSeconds => Current == Difficulty.Easy ? 5f : IsHard ? 15f : 10f;
        public static float StasisRefillDelay => Current == Difficulty.Easy ? 0.5f : IsHard ? 1.5f : 1f;

        /// <summary>The difficulty's name in the string table (SaveGame::getDifficultyString's screens).</summary>
        public static string TextKey(Difficulty difficulty) => difficulty switch
        {
            Difficulty.Easy => "EASY",
            Difficulty.Hard => "HARD",
            Difficulty.Nightmare => "DIFF_NIGHT",
            _ => "NORMAL",
        };
    }
}
