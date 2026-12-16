#if UNITY_STANDALONE_LINUX && !UNITY_EDITOR
using System;
using System.Diagnostics;

namespace DeadSpace.DataSource.FilePicking
{
    /// <summary>Uses zenity (GTK) or kdialog (KDE / SteamOS desktop) if installed.</summary>
    internal sealed class LinuxFilePicker : IFilePicker
    {
        private readonly string _tool;

        public LinuxFilePicker()
        {
            _tool = Probe("zenity") ? "zenity" : Probe("kdialog") ? "kdialog" : null;
        }

        public bool IsAvailable => _tool != null;

        public string PickFile(string title, string filterName, string extension)
        {
            if (_tool == null) return null;
            var args = _tool == "zenity"
                ? $"--file-selection --title=\"{title}\" --file-filter=\"{filterName} | *.{extension.Replace(";", " ")}\""
                : $"--getopenfilename ~ \"*.{extension}|{filterName}\" --title \"{title}\"";
            var output = Run(_tool, args);
            return string.IsNullOrWhiteSpace(output) ? null : output.Trim();
        }

        private static bool Probe(string tool) => Run("which", tool) is { Length: > 0 };

        private static string Run(string file, string args)
        {
            try
            {
                using var p = Process.Start(new ProcessStartInfo(file, args)
                {
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });
                var output = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                return p.ExitCode == 0 ? output : null;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
#endif
