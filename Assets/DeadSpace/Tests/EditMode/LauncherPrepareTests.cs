using System.IO;
using DeadSpace.App;
using DeadSpace.DataSource;
using NUnit.Framework;

namespace DeadSpace.Tests
{
    /// <summary>RecompLauncher's setup step: a good copy is kept and marked ready, a wrong one is turned away.</summary>
    public sealed class LauncherPrepareTests
    {
        private string _out;

        [SetUp]
        public void SetUp() => _out = Path.Combine(Path.GetTempPath(), "DeadSpacePrepareTest-" + System.Guid.NewGuid().ToString("N"));

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_out)) Directory.Delete(_out, recursive: true);
        }

        [Test]
        public void GoodCopy_IsKept_AndMarkedReady_AndARerunWithoutItStillWorks()
        {
            var apk = System.Environment.GetEnvironmentVariable("DEADSPACE_APK");
            if (!ApkValidator.Validate(apk).IsValid) apk = new GameDataLocator().SavedApkPath;
            if (!ApkValidator.Validate(apk).IsValid) Assert.Ignore("No valid APK configured.");

            Assert.AreEqual(0, LauncherPrepare.Run(apk, _out));
            var kept = LauncherPrepare.KeptCopy(_out);
            Assert.IsNotNull(kept);
            Assert.AreEqual(new FileInfo(apk).Length, new FileInfo(kept).Length);
            Assert.IsTrue(File.Exists(Path.Combine(_out, LauncherPrepare.ReadyMarker)));
            Assert.IsTrue(ApkValidator.Validate(kept).IsValid);

            // The player's file gone: the launcher leaves the argument out and the kept copy is enough.
            Assert.AreEqual(0, LauncherPrepare.Run(null, _out));
        }

        [Test]
        public void WrongFile_IsTurnedAway_AndNothingIsMarkedReady()
        {
            Directory.CreateDirectory(_out);
            var junk = Path.Combine(_out, "not-dead-space.apk");
            File.WriteAllText(junk, "this is not a game");
            var target = Path.Combine(Path.GetTempPath(), "DeadSpacePrepareTarget-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                Assert.AreNotEqual(0, LauncherPrepare.Run(junk, target));
                Assert.IsFalse(File.Exists(Path.Combine(target, LauncherPrepare.ReadyMarker)));
            }
            finally
            {
                if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
            }
        }

        [Test]
        public void NoCopyAndNothingKept_AsksForTheCopy()
        {
            Assert.AreNotEqual(0, LauncherPrepare.Run(null, _out));
        }
    }
}
