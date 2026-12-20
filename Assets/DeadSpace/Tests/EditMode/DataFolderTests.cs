using System.IO;
using DeadSpace.Core;
using NUnit.Framework;
using UnityEngine;

namespace DeadSpace.Tests
{
    /// <summary>
    /// Started by RecompLauncher (a data folder), saves and settings move there without anything being lost: old saves
    /// are copied in once, settings already stored carry over into settings.ini, and the launcher's edits to that file
    /// win. Uses its own keys and a temporary folder; the player's real saves are only read.
    /// </summary>
    public sealed class DataFolderTests
    {
        private const string IntKey = "DeadSpace.TestOnly.Carried";
        private const string FloatKey = "DeadSpace.TestOnly.Level";
        private const string StringKey = "DeadSpace.TestOnly.Language";
        private string _folder;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "DeadSpaceDataFolderTest-" + System.Guid.NewGuid().ToString("N"));
            DataFolder.UseForTesting(null);
            PlayerPrefs.DeleteKey(IntKey);
            PlayerPrefs.DeleteKey(FloatKey);
            PlayerPrefs.DeleteKey(StringKey);
        }

        [TearDown]
        public void TearDown()
        {
            DataFolder.UseForTesting(null);
            PlayerPrefs.DeleteKey(IntKey);
            PlayerPrefs.DeleteKey(FloatKey);
            PlayerPrefs.DeleteKey(StringKey);
            PlayerPrefs.Save();
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        }

        [Test]
        public void WithoutDataFolder_UsesPlayerPrefsAsBefore()
        {
            Prefs.SetInt(IntKey, 7);
            Assert.AreEqual(7, PlayerPrefs.GetInt(IntKey, 0));
            Assert.AreEqual(7, Prefs.GetInt(IntKey));
            Assert.IsFalse(DataFolder.IsLauncher);
        }

        [Test]
        public void ExistingSettings_CarryOverIntoSettingsIni()
        {
            PlayerPrefs.SetInt(IntKey, 3);
            PlayerPrefs.SetFloat(FloatKey, 0.35f);
            PlayerPrefs.SetString(StringKey, "de-de");

            DataFolder.UseForTesting(_folder);
            Assert.AreEqual(3, Prefs.GetInt(IntKey, 1), "an int set before the launcher carries over");
            Assert.AreEqual(0.35f, Prefs.GetFloat(FloatKey, 1f), 1e-6f);
            Assert.AreEqual("de-de", Prefs.GetString(StringKey, "en-us"));
            Prefs.Save();

            var ini = File.ReadAllText(Path.Combine(_folder, Prefs.FileName));
            StringAssert.Contains("[Settings]", ini);
            StringAssert.Contains("TestOnly_Carried=3", ini);
            StringAssert.Contains("TestOnly_Language=de-de", ini);
        }

        [Test]
        public void LauncherEdits_WinOverStoredSettings()
        {
            PlayerPrefs.SetInt(IntKey, 3);
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(_folder).FullName, Prefs.FileName),
                "; edited by the launcher\n[Settings]\nTestOnly_Carried=9\n");

            DataFolder.UseForTesting(_folder);
            Assert.AreEqual(9, Prefs.GetInt(IntKey, 1));

            // A change in the game keeps the launcher's comment and lands in both places.
            Prefs.SetInt(IntKey, 5);
            Prefs.Save();
            var ini = File.ReadAllText(Path.Combine(_folder, Prefs.FileName));
            StringAssert.Contains("; edited by the launcher", ini);
            StringAssert.Contains("TestOnly_Carried=5", ini);
            StringAssert.DoesNotContain("TestOnly_Carried=9", ini);
            Assert.AreEqual(5, PlayerPrefs.GetInt(IntKey, 0));
        }

        [Test]
        public void OldSaves_AreCopiedOnce_AndLeftInPlace()
        {
            var old = Application.persistentDataPath;
            var originals = Directory.Exists(old) ? Directory.GetFiles(old, "profile?.json") : new string[0];

            DataFolder.UseForTesting(_folder);
            var saves = DataFolder.Saves;
            Assert.IsTrue(File.Exists(Path.Combine(saves, ".imported")));
            foreach (var original in originals)
            {
                var copy = Path.Combine(saves, Path.GetFileName(original));
                Assert.IsTrue(File.Exists(copy), $"{Path.GetFileName(original)} was copied");
                Assert.IsTrue(File.Exists(original), "the original stays where it was");
                Assert.AreEqual(File.ReadAllText(original), File.ReadAllText(copy));
            }

            // A save deleted afterwards stays deleted: nothing is copied a second time.
            foreach (var copy in Directory.GetFiles(saves, "profile?.json")) File.Delete(copy);
            DataFolder.UseForTesting(_folder);
            Assert.AreEqual(0, Directory.GetFiles(DataFolder.Saves, "profile?.json").Length);
        }
    }
}
