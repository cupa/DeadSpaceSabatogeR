using System.Linq;
using DeadSpace.World;
using NUnit.Framework;

namespace DeadSpace.Tests
{
    public class LevelIndexTests
    {
        [Test]
        public void StoryOrder_RunsFromGovernmentSectorToTheReactor()
        {
            var index = new LevelIndex(TestGameData.Files.ReadAllBytes(LevelIndex.Path));
            var ids = index.Levels.Select(l => l.Id).ToList();

            Assert.That(ids.Count, Is.EqualTo(17)); // 4 gov, 3 mines, 3 water, 3 food, 2 tube, 2 titan
            Assert.That(ids.First(), Is.EqualTo("01_gov_01"));
            Assert.That(ids.Last(), Is.EqualTo("06_titan_reactor_01"));
            Assert.That(ids, Does.Not.Contain("05_tube_02"));
            Assert.That(index.Levels.Select(l => l.Chapter), Is.Ordered);
            Assert.That(index.Levels.All(l => TestGameData.Files.Exists(l.SceneFile)), Is.True);
            Assert.That(index.IndexOf("maps/03_water_01.scene.sb"), Is.EqualTo(ids.IndexOf("03_water_01")));
        }

        [Test]
        public void TestMaps_AreTheLevelsInNoChapter()
        {
            var index = new LevelIndex(TestGameData.Files.ReadAllBytes(LevelIndex.Path));
            var ids = index.TestMaps.Select(l => l.Id).ToList();

            Assert.That(ids, Is.EquivalentTo(new[] { "test_map", "test_ag", "test_freakout", "ui_test", "telekinesis_test" }));
            Assert.That(index.TestMaps.All(l => TestGameData.Files.Exists(l.SceneFile)), Is.True);
            Assert.That(ids.Intersect(index.Levels.Select(l => l.Id)), Is.Empty);
        }
    }
}
