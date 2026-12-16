using DeadSpace.DataSource;
using NUnit.Framework;

namespace DeadSpace.Tests
{
    /// <summary>The releases' own icons, which the game window shows once one is given.</summary>
    public sealed class AppIconTests
    {
        [Test]
        public void Apk_HasAnIcon()
        {
            var path = new GameDataLocator().SavedApkPath;
            if (!ApkValidator.Validate(path).IsValid) Assert.Ignore("No valid APK configured.");
            using var apk = new ApkFileSystem(path);
            var png = apk.ReadAppIcon();
            Assert.IsNotNull(png);
            Assert.IsFalse(CrushedPng.IsCrushed(png), "Android icons are ordinary PNGs.");
            Assert.AreEqual((byte)'I', png[12], "IHDR first.");
        }

        [Test]
        public void Ipa_IconDecodes()
        {
            var path = new GameDataLocator().SavedIpaPath;
            if (!IpaValidator.Validate(path).IsValid) Assert.Ignore("No valid IPA configured.");
            using var ipa = new IpaFileSystem(path);
            var png = ipa.ReadAppIcon();
            Assert.IsNotNull(png);
            Assert.IsTrue(CrushedPng.IsCrushed(png), "iOS icons are crushed PNGs.");
            Assert.IsTrue(CrushedPng.TryDecode(png, out var width, out var height, out var rgba));
            Assert.GreaterOrEqual(width, 57);
            Assert.AreEqual(width, height);
            Assert.AreEqual(width * height * 4, rgba.Length);
            // An app icon is opaque and not blank.
            var opaque = 0;
            var lit = 0;
            for (var i = 0; i < rgba.Length; i += 4)
            {
                if (rgba[i + 3] == 255) opaque++;
                if (rgba[i] + rgba[i + 1] + rgba[i + 2] > 60) lit++;
            }
            Assert.Greater(opaque, width * height * 9 / 10);
            Assert.Greater(lit, width * height / 10);
        }

        [Test]
        public void OrdinaryPng_IsNotCrushed()
        {
            var png = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R', 0, 0 };
            Assert.IsFalse(CrushedPng.IsCrushed(png));
            Assert.IsFalse(CrushedPng.TryDecode(png, out _, out _, out _));
        }
    }
}
