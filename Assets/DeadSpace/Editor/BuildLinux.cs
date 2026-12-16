using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace DeadSpace.Editor
{
    /// <summary>
    /// Builds the Linux player (x86-64, for the Steam Deck natively) into Builds/Linux. No game data goes into the
    /// build: the player asks for the APK on first launch. Batch mode:
    /// -batchmode -quit -executeMethod DeadSpace.Editor.BuildLinux.Run [-development]
    /// Exits with code 1 if the build fails.
    /// </summary>
    public static class BuildLinux
    {
        private const string OutputDir = "Builds/Linux";
        private const string ExeName = "DeadSpaceSabatogeR.x86_64";

        [MenuItem("Dead Space/Build/Linux (Release)")]
        public static void Release() => Build(development: false);

        [MenuItem("Dead Space/Build/Linux (Development)")]
        public static void Development() => Build(development: true);

        /// <summary>Command-line entry point.</summary>
        public static void Run()
        {
            var development = Array.IndexOf(Environment.GetCommandLineArgs(), "-development") >= 0;
            var ok = Build(development);
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }

        private static bool Build(bool development)
        {
            var scenes = Array.ConvertAll(EditorBuildSettings.scenes, s => s.path);
            if (scenes.Length == 0)
            {
                Debug.LogError("[BuildLinux] No scenes in the build settings. Run Dead Space/Setup/Run Project Setup first.");
                return false;
            }
            Directory.CreateDirectory(OutputDir);
            ReleasePackaging.ApplyVersion();
            // Compile against this platform's own modules (DLSS, FSR 2): a build made while another platform is the
            // editor's, such as straight after a macOS or Linux build, fails without them.
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneLinux64)
                EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Standalone, BuildTarget.StandaloneLinux64);
            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = Path.Combine(OutputDir, ExeName),
                target = BuildTarget.StandaloneLinux64,
                targetGroup = BuildTargetGroup.Standalone,
                options = development ? BuildOptions.Development : BuildOptions.None,
            };
            var report = BuildPipeline.BuildPlayer(options);
            var summary = report.summary;
            if (summary.result != BuildResult.Succeeded)
            {
                Debug.LogError($"[BuildLinux] Build {summary.result}: {summary.totalErrors} errors.");
                return false;
            }
            ReleasePackaging.CopyManifest(OutputDir);
            Debug.Log($"[BuildLinux] Built {options.locationPathName} ({summary.totalSize / (1024 * 1024)} MB) in {summary.totalTime.TotalSeconds:F0} s.");
            return true;
        }
    }
}
