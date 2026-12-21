using System;
using System.IO;
using DeadSpace.DataSource;
using UnityEngine;

namespace DeadSpace.App
{
    /// <summary>
    /// RecompLauncher's setup step (recomplauncher.json "prepare"): the game started with <c>--prepare</c>, no window.
    /// It checks the player's copy the way the game does and keeps a copy of it in the install's game folder
    /// (<c>--out</c>), which the game then starts from, so the player can move or delete their own file. It speaks the
    /// launcher's protocol on standard output: <c>progress &lt;0-1&gt; &lt;text&gt;</c> lines, and for a copy that isn't a
    /// supported release <c>wrong-input game &lt;reason&gt;</c> and a non-zero exit, which sends the player back to pick
    /// another. The "ready" marker is written last; the launcher counts the game as set up once it is there.
    /// Run again without a copy (the launcher leaves the argument out once the player's file is gone), it checks the
    /// copy it kept.
    /// </summary>
    public static class LauncherPrepare
    {
        public const string Flag = "--prepare";
        public const string ReadyMarker = "ready";
        private const string KeptName = "DeadSpace";
        private const int ChunkSize = 4 << 20;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RunIfAsked()
        {
            var args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, Flag) < 0) return;
            int code;
            try
            {
                code = Run(GameBootstrap.LauncherGameFile(args), OutFolder(args));
            }
            catch (Exception e)
            {
                Say("Setup failed: " + e.Message);
                code = 1;
            }
            Output.Flush();
            // Our lines must be the last the launcher sees (it shows the player the last ten when setup fails), so the
            // process ends here, before Unity prints its shutdown. Environment.Exit this early leaves a Unity player
            // running for ever, so it's the system's own exit; Unity's quit (after the first frame) only if that
            // isn't there, with the game itself kept off meanwhile (GameBootstrap checks Active).
            Active = true;
            ExitNow(code);
            Application.Quit(code);
        }

        [System.Runtime.InteropServices.DllImport("kernel32", EntryPoint = "ExitProcess")]
        private static extern void WindowsExit(uint code);

        [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "_exit")]
        private static extern void UnixExit(int code);

        private static void ExitNow(int code)
        {
            try
            {
                if (Application.platform == RuntimePlatform.WindowsPlayer) WindowsExit((uint)code);
                else if (Application.platform is RuntimePlatform.LinuxPlayer or RuntimePlatform.OSXPlayer) UnixExit(code);
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning("[Prepare] Couldn't exit directly: " + e.Message);
            }
        }

        /// <summary>The program was started only to set the game up: nothing else is to run.</summary>
        public static bool Active { get; private set; }

        /// <summary>The setup itself: 0 when the game is ready to play, else the exit code for the launcher.</summary>
        public static int Run(string copy, string outFolder)
        {
            if (string.IsNullOrEmpty(outFolder))
            {
                Say("No --out folder given.");
                return 2;
            }
            Directory.CreateDirectory(outFolder);

            // The player's file is gone (or wasn't passed): what was kept before must do.
            if (string.IsNullOrEmpty(copy) || Directory.Exists(copy))
            {
                var kept = KeptCopy(outFolder);
                if (kept != null && Check(kept, out _) && File.Exists(Path.Combine(outFolder, ReadyMarker)))
                {
                    Progress(1f, "Already set up");
                    return 0;
                }
                WrongInput("Your copy of Dead Space is needed to set the game up.");
                return 1;
            }

            Progress(0f, "Checking your copy");
            if (!Check(copy, out var reason))
            {
                WrongInput(reason);
                return 1;
            }
            var isIpa = IpaValidator.Validate(copy).IsValid && !ApkValidator.Validate(copy).IsValid;

            // Not ready until the new copy is all there.
            var marker = Path.Combine(outFolder, ReadyMarker);
            if (File.Exists(marker)) File.Delete(marker);

            var target = Path.Combine(outFolder, KeptName + (isIpa ? ".ipa" : ".apk"));
            var temp = target + ".part";
            using (var from = new FileStream(copy, FileMode.Open, FileAccess.Read, FileShare.Read, ChunkSize))
            using (var to = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, ChunkSize))
            {
                var total = Math.Max(1L, from.Length);
                var buffer = new byte[ChunkSize];
                long done = 0;
                var lastReported = -1;
                int read;
                while ((read = from.Read(buffer, 0, buffer.Length)) > 0)
                {
                    to.Write(buffer, 0, read);
                    done += read;
                    var percent = (int)(done * 100 / total);
                    if (percent / 5 == lastReported / 5) continue;
                    lastReported = percent;
                    Progress(0.05f + 0.9f * done / total, $"Keeping a copy of your game ({percent}%)");
                }
            }

            // Only one kept copy: an APK replaced by an IPA (or the other way) leaves no stale file behind.
            foreach (var old in Directory.GetFiles(outFolder, KeptName + ".*"))
                if (!old.EndsWith(".part", StringComparison.OrdinalIgnoreCase)) File.Delete(old);
            File.Move(temp, target);

            Progress(0.97f, "Checking the kept copy");
            if (!Check(target, out reason))
            {
                Say("The kept copy couldn't be read back: " + reason);
                return 1;
            }
            File.WriteAllText(marker, Path.GetFileName(copy) + "\n");
            Progress(1f, "Ready to play");
            return 0;
        }

        /// <summary>The copy kept in <paramref name="folder"/> (an .apk or an .ipa), or null.</summary>
        public static string KeptCopy(string folder)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return null;
            foreach (var extension in new[] { ".apk", ".ipa" })
            {
                var path = Path.Combine(folder, KeptName + extension);
                if (File.Exists(path)) return path;
            }
            foreach (var path in Directory.GetFiles(folder))
                if (path.EndsWith(".apk", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".ipa", StringComparison.OrdinalIgnoreCase))
                    return path;
            return null;
        }

        /// <summary>The game's own check: a supported Android or iOS release.</summary>
        private static bool Check(string path, out string reason)
        {
            var apk = ApkValidator.Validate(path);
            if (apk.IsValid)
            {
                reason = null;
                return true;
            }
            var ipa = IpaValidator.Validate(path);
            if (ipa.IsValid)
            {
                reason = null;
                return true;
            }
            var ipaFile = path.EndsWith(".ipa", StringComparison.OrdinalIgnoreCase);
            reason = (ipaFile ? ipa.Message : apk.Message) ?? "That file isn't a copy of Dead Space this game can use.";
            return false;
        }

        private static string OutFolder(string[] args)
        {
            for (var i = 0; i < args.Length; i++)
            {
                if (args[i] == "--out" && i + 1 < args.Length) return args[i + 1];
                if (args[i].StartsWith("--out=", StringComparison.Ordinal)) return args[i].Substring("--out=".Length);
            }
            return null;
        }

        // The launcher reads our standard output (a pipe it gives us, even for a windowed program).
        private static StreamWriter _output;
        private static StreamWriter Output => _output ??= new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false)) { AutoFlush = true };

        private static void Progress(float fraction, string text) =>
            Say("progress " + Mathf.Clamp01(fraction).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " " + text);

        private static void WrongInput(string reason) => Say("wrong-input game " + (reason ?? "That file can't be used.").Replace('\n', ' '));

        private static void Say(string line)
        {
            try
            {
                Output.WriteLine(line);
            }
            catch (Exception)
            {
                // No standard output: the exit code still tells the launcher.
            }
            UnityEngine.Debug.Log("[Prepare] " + line);
        }
    }
}
