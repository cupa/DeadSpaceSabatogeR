using DeadSpace.Formats.Sbin;
using NUnit.Framework;

namespace DeadSpace.Tests
{
    public class SbinTests
    {
        [Test]
        public void LevelIndex_ListsChaptersAndLevels()
        {
            var doc = new SbinDocument(TestGameData.Files.ReadAllBytes("data/level_index.sb"));

            var chapters = doc.Root["Chapters"].AsArray();
            Assert.That(chapters.Count, Is.EqualTo(6));

            var firstLevelRef = chapters.GetObject(0)["Levels"].AsArray().GetObject(0);
            Assert.That(firstLevelRef.TypeName, Is.EqualTo("LevelRef"));
            Assert.That(firstLevelRef["LevelId"].AsString(), Is.EqualTo("01_gov_01"));

            var levels = doc.Root["Levels"].AsArray();
            Assert.That(levels.Count, Is.GreaterThan(0));
            var level = levels.GetObject(0);
            Assert.That(level.TypeName, Is.EqualTo("Level"));
            Assert.That(TestGameData.Files.Exists("maps/" + level["Map"].AsString()), Is.True);
        }

        [Test]
        public void AllSbinFiles_ParseAndWalkWithoutErrors()
        {
            var files = TestGameData.Files;
            var count = 0;
            foreach (var path in files.Enumerate(""))
            {
                if (!path.EndsWith(".sb")) continue;
                var bytes = files.ReadAllBytes(path);
                if (!SbinDocument.IsSbin(bytes)) continue;
                var doc = new SbinDocument(bytes);
                Assert.That(doc.Root.IsValid, Is.True, path);
                Walk(doc.Root, 0, path);
                count++;
            }
            Assert.That(count, Is.GreaterThan(30));
        }

        private static void Walk(SbinObject obj, int depth, string file)
        {
            Assert.That(depth, Is.LessThan(64), file);
            foreach (var field in obj.Fields)
            {
                Assert.That(field.Name, Is.Not.Empty, file);
                WalkValue(field.Value, depth, file);
            }
        }

        private static void WalkValue(SbinValue value, int depth, string file)
        {
            switch (value.Type)
            {
                case SbinFieldType.Struct:
                    Walk(value.AsObject(), depth + 1, file);
                    break;
                case SbinFieldType.ObjectRef:
                case SbinFieldType.ArrayRef:
                    var array = value.AsArray();
                    if (array.IsValid)
                    {
                        foreach (var element in array) WalkValue(element, depth + 1, file);
                    }
                    else
                    {
                        var child = value.AsObject();
                        if (child.IsValid) Walk(child, depth + 1, file);
                    }
                    break;
                default:
                    _ = value.ToString();
                    break;
            }
        }
    }
}
