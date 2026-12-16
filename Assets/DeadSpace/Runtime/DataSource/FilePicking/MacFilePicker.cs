#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
using System;
using System.Diagnostics;

namespace DeadSpace.DataSource.FilePicking
{
    /// <summary>The system's own Open dialog, through AppleScript's choose file (osascript ships with every Mac).</summary>
    internal sealed class MacFilePicker : IFilePicker
    {
        private const string Osascript = "/usr/bin/osascript";

        public bool IsAvailable => System.IO.File.Exists(Osascript);

        public string PickFile(string title, string filterName, string extension)
        {
            // "apk;*.ipa" -> {"apk", "ipa"}: choose file takes file name extensions as types.
            var types = string.Join(", ", Array.ConvertAll(extension.Split(';'), e => $"\"{e.Trim().TrimStart('*', '.')}\""));
            var script = $"POSIX path of (choose file with prompt \"{title.Replace("\"", "'")}\" of type {{{types}}})";
            try
            {
                // One argument for -e: quoted, its own quotes and backslashes escaped.
                var quoted = "\"" + script.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
                var info = new ProcessStartInfo(Osascript, "-e " + quoted)
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                using var p = Process.Start(info);
                var output = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                // Cancel ends osascript with an error (-128) and no output.
                return p.ExitCode == 0 && !string.IsNullOrWhiteSpace(output) ? output.Trim() : null;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
#endif
