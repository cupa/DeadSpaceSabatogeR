using System.IO;
using DeadSpace.App;
using DeadSpace.DataSource.FilePicking;
using NUnit.Framework;

namespace DeadSpace.Tests
{
    /// <summary>What only the phone builds use.</summary>
    public sealed class PhoneTests
    {
        [TestCase(0, 60.0, 60)]
        [TestCase(0, 119.88, 120)]
        [TestCase(30, 120.0, 30)]
        [TestCase(240, 60.0, 60)]
        [TestCase(0, 0.0, 60)] // a screen that doesn't say
        public void FrameRate_IsTheScreensOrTheCap(int cap, double refresh, int expected) =>
            Assert.AreEqual(expected, DisplayOptions.PhoneFrameRate(cap, refresh));

        /// <summary>iOS moves the app's folder at every update: the copy of the game file is found where it is now.</summary>
        [Test]
        public void GameFile_IsFoundAfterTheAppMoved()
        {
            var folder = Path.Combine(Path.GetTempPath(), "DeadSpacePhoneTest", "GameFile");
            var file = Path.Combine(folder, "game.ipa");
            Directory.CreateDirectory(folder);
            File.WriteAllText(file, "x");
            try
            {
                Assert.AreEqual(file, PhoneGameFiles.Find("/var/old/Documents/GameFile/game.ipa", folder));
                Assert.AreEqual(file, PhoneGameFiles.Find(file, folder));
                Assert.AreEqual("/var/old/Documents/GameFile/other.ipa", PhoneGameFiles.Find("/var/old/Documents/GameFile/other.ipa", folder));
                Assert.AreEqual("C:/Games/game.ipa", PhoneGameFiles.Find("C:/Games/game.ipa", folder)); // the player's own path
                Assert.AreEqual("", PhoneGameFiles.Find("", folder));
            }
            finally
            {
                Directory.Delete(Path.GetDirectoryName(folder), recursive: true);
            }
        }

        /// <summary>Both kinds of upscaling are the player's choice: they are slow on phones.</summary>
        [Test]
        public void Upscaling_IsOffUntilChosen()
        {
            var settings = new GameSettings();
            Assert.AreEqual(Upscalers.Off, settings.Upscaler);
            Assert.AreEqual(0, settings.TextureQuality);
        }
    }
}
