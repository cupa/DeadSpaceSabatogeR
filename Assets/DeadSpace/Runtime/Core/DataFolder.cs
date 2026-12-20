using System;
using System.IO;
using UnityEngine;

namespace DeadSpace.Core
{
    /// <summary>
    /// Where the player's saves and settings live. Normally Unity's own per-user folder (AppData\LocalLow on Windows),
    /// as always. Started with <c>--data &lt;folder&gt;</c> (RecompLauncher passes its <c>{data}</c> folder), they live in
    /// that folder instead, so the launcher can back them up and move them between PCs: saves in <c>saves/</c>,
    /// settings in <c>settings.ini</c> (<see cref="Prefs"/>).
    /// The first time a data folder is used, the saves already in the usual folder are copied into it (copied, not
    /// moved: the originals stay where they were), so nobody starts over.
    /// </summary>
    public static class DataFolder
    {
        private const string SavesFolder = "saves";
        private const string ImportedMarker = ".imported";

        private static bool _resolved;
        private static string _launcherFolder;

        /// <summary>The folder given with --data, or null when the game was started without one.</summary>
        public static string LauncherFolder
        {
            get
            {
                if (!_resolved) Resolve();
                return _launcherFolder;
            }
        }

        /// <summary>Started with a data folder (by RecompLauncher).</summary>
        public static bool IsLauncher => LauncherFolder != null;

        /// <summary>Where save files go: the data folder's saves/ or Unity's usual folder.</summary>
        public static string Saves
        {
            get
            {
                if (!IsLauncher) return Application.persistentDataPath;
                var saves = Path.Combine(LauncherFolder, SavesFolder);
                Directory.CreateDirectory(saves);
                ImportOnce(saves);
                return saves;
            }
        }

        /// <summary>
        /// Uses <paramref name="folder"/> as if it had been given with --data (null: back to the usual folder). For tests
        /// and the editor, where there is no command line; call it before anything is loaded.
        /// </summary>
        public static void UseForTesting(string folder)
        {
            _resolved = true;
            _launcherFolder = string.IsNullOrEmpty(folder) ? null : Path.GetFullPath(folder);
            if (_launcherFolder != null) Directory.CreateDirectory(_launcherFolder);
            Prefs.Reset();
        }

        /// <summary>The folder given with <c>--data &lt;folder&gt;</c> or <c>--data=&lt;folder&gt;</c> in <paramref name="args"/>.</summary>
        public static string FromArgs(string[] args)
        {
            if (args == null) return null;
            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                if ((arg == "--data" || arg == "-data") && i + 1 < args.Length) return args[i + 1];
                if (arg.StartsWith("--data=", StringComparison.Ordinal)) return arg.Substring("--data=".Length);
            }
            return null;
        }

        private static void Resolve()
        {
            _resolved = true;
            var folder = FromArgs(Environment.GetCommandLineArgs());
            if (string.IsNullOrWhiteSpace(folder)) return;
            try
            {
                folder = Path.GetFullPath(folder.Trim().Trim('"'));
                Directory.CreateDirectory(folder);
                _launcherFolder = folder;
                Debug.Log($"[DataFolder] Saves and settings in {folder}");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[DataFolder] Can't use '{folder}' ({e.Message}); keeping the usual folder.");
            }
        }

        // The save files the game writes: profiles, achievements, unlocks.
        private static readonly string[] SavePatterns = { "profile?.json", "achievements.json", "unlocks.json" };

        /// <summary>
        /// Copies the saves from the usual folder into the data folder's saves/, once: a file already there is never
        /// overwritten, and after the first time nothing is copied again (a profile deleted later stays deleted).
        /// </summary>
        private static void ImportOnce(string saves)
        {
            var marker = Path.Combine(saves, ImportedMarker);
            if (File.Exists(marker)) return;
            var copied = 0;
            try
            {
                var old = Application.persistentDataPath;
                if (Directory.Exists(old) && !SamePath(old, saves))
                    foreach (var pattern in SavePatterns)
                    foreach (var file in Directory.GetFiles(old, pattern))
                    {
                        var target = Path.Combine(saves, Path.GetFileName(file));
                        if (File.Exists(target)) continue;
                        File.Copy(file, target);
                        copied++;
                    }
                File.WriteAllText(marker, $"Saves copied from {old} on {DateTime.Now:yyyy-MM-dd HH:mm} ({copied} files). The originals were left in place.\n");
                if (copied > 0) Debug.Log($"[DataFolder] Copied {copied} saves from {old}");
            }
            catch (Exception e)
            {
                // Try again next start rather than mark it done.
                Debug.LogWarning($"[DataFolder] Couldn't copy the old saves yet: {e.Message}");
            }
        }

        private static bool SamePath(string a, string b) =>
            string.Equals(Path.GetFullPath(a).TrimEnd('/', '\\'), Path.GetFullPath(b).TrimEnd('/', '\\'), StringComparison.OrdinalIgnoreCase);
    }
}
