using System.Linq;
using DeadSpace.Formats.Text;
using DeadSpace.Formats.Ui;
using DeadSpace.Gameplay;
using NUnit.Framework;

namespace DeadSpace.Tests
{
    public class DifficultyTests
    {
        [TearDown]
        public void TearDown() => GameDifficulty.Current = Difficulty.Normal;

        [Test]
        public void HardAndNightmare_ShareValues_NightmareStopsTheRefill()
        {
            GameDifficulty.Current = Difficulty.Hard;
            var hard = (GameDifficulty.DamageTakenScale, GameDifficulty.LootDropChance, GameDifficulty.StasisSeconds,
                GameDifficulty.AmmoPack("AMMO_PLASMA_CUTTER"), GameDifficulty.AutoHealthRefill);
            GameDifficulty.Current = Difficulty.Nightmare;
            Assert.That(GameDifficulty.DamageTakenScale, Is.EqualTo(hard.DamageTakenScale));
            Assert.That(GameDifficulty.LootDropChance, Is.EqualTo(hard.LootDropChance));
            Assert.That(GameDifficulty.StasisSeconds, Is.EqualTo(hard.StasisSeconds));
            Assert.That(GameDifficulty.AmmoPack("AMMO_PLASMA_CUTTER"), Is.EqualTo(hard.Item4));
            Assert.That(hard.AutoHealthRefill, Is.True);
            Assert.That(GameDifficulty.AutoHealthRefill, Is.False);
        }

        [Test]
        public void AmmoPacks_FollowTheDifficulty()
        {
            int[] Packs() => new[] { "AMMO_PLASMA_CUTTER", "AMMO_RIPPER", "AMMO_LINE_GUN", "AMMO_CORER" }
                .Select(GameDifficulty.AmmoPack).ToArray();
            GameDifficulty.Current = Difficulty.Normal;
            Assert.That(Packs(), Is.EqualTo(new[] { 6, 4, 2, 1 }));
            GameDifficulty.Current = Difficulty.Easy;
            Assert.That(Packs(), Is.EqualTo(new[] { 8, 6, 4, 2 }));
            GameDifficulty.Current = Difficulty.Hard;
            Assert.That(Packs(), Is.EqualTo(new[] { 4, 2, 1, 1 }));
            Assert.That(GameDifficulty.AmmoPack("NODE"), Is.Zero);
        }

        [Test]
        public void Screens_AndStrings_AreInTheGameData()
        {
            var doc = new LayoutDocument(TestGameData.Files.ReadAllBytes(LayoutDocument.Path));
            string[] Buttons(string id) => doc.TryGetLayout(id, out var layout)
                ? layout.Entities.Select(e => e.Name).Where(n => n.StartsWith("BTN_")).ToArray()
                : null;
            Assert.That(Buttons("UI_DIFFICULTY2"), Is.EquivalentTo(new[] { "BTN_EASY", "BTN_NORMAL", "BTN_BACK", "BTN_OK" }));
            Assert.That(Buttons("UI_DIFFICULTY"), Is.EquivalentTo(new[] { "BTN_EASY", "BTN_NORMAL", "BTN_HARD", "BTN_NIGHTMARE", "BTN_BACK", "BTN_OK" }));

            var en = new StringTable(TestGameData.Files.ReadAllBytes(StringTable.PathFor("en-us")));
            foreach (Difficulty difficulty in System.Enum.GetValues(typeof(Difficulty)))
                Assert.That(en.TryGet(GameDifficulty.TextKey(difficulty), out _), Is.True, difficulty.ToString());
            foreach (var key in new[] { "UI_DIFFICULTY", "UNLOCK_HARD_TEXT", "UNLOCK_NEWGAME+_EASY", "UNLOCK_NEWGAME+_NORMAL",
                         "UNLOCK_NEWGAME+_HARD", "UNLOCK_NEWGAME+_NIGHTMARE" })
                Assert.That(en.TryGet(key, out _), Is.True, key);
        }
    }
}
