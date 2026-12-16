using System;
using DeadSpace.DataSource;
using NUnit.Framework;

namespace DeadSpace.Tests
{
    /// <summary>
    /// Gives tests access to the developer's own APK. Set DEADSPACE_APK, or pick the APK once in the game.
    /// Tests that need game data are ignored when no APK is available (e.g. on CI).
    /// </summary>
    internal static class TestGameData
    {
        private static IGameFileSystem _files;

        public static IGameFileSystem Files
        {
            get
            {
                if (_files != null) return _files;
                var path = Environment.GetEnvironmentVariable("DEADSPACE_APK");
                if (string.IsNullOrEmpty(path)) path = new GameDataLocator().SavedApkPath;
                if (!ApkValidator.Validate(path).IsValid)
                    Assert.Ignore("No valid APK configured (set DEADSPACE_APK).");
                return _files = new ApkFileSystem(path);
            }
        }
    }
}
