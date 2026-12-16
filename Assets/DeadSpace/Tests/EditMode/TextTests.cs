using System.Linq;
using DeadSpace.Formats.Text;
using NUnit.Framework;

namespace DeadSpace.Tests
{
    public class TextTests
    {
        [Test]
        public void English_HasUiAndStoryText_CaseInsensitive()
        {
            var en = Load("en-us");
            Assert.That(en.Count, Is.GreaterThan(900));
            Assert.That(en.Get("about"), Is.EqualTo("About"));
            Assert.That(en.TryGet("ITM_SUIT_UPGRADE_2", out var suit), Is.True);
            Assert.That(suit, Is.EqualTo("Level 2 Suit"));
            Assert.That(en.Get("no_such_string"), Is.EqualTo("no_such_string"));
        }

        [Test]
        public void EveryLocale_Parses_AndCoversTheEnglishIds()
        {
            var english = Load("en-us").Ids.ToHashSet(System.StringComparer.OrdinalIgnoreCase);
            foreach (var locale in StringTable.Locales)
            {
                var table = Load(locale);
                var covered = english.Count(id => table.TryGet(id, out _));
                Assert.That(covered, Is.GreaterThanOrEqualTo(english.Count * 0.95), $"{locale}: {covered}/{english.Count}");
            }
        }

        private static StringTable Load(string locale) =>
            new(TestGameData.Files.ReadAllBytes(StringTable.PathFor(locale)));
    }
}
