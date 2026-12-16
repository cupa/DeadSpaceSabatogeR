using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace DeadSpace.Editor
{
    /// <summary>
    /// Builds the macOS player for Apple Silicon (arm64, Mono) into Builds/macOS/Dead Space SabatogeR.app. No game
    /// data goes into the build: the player asks for the APK or IPA on first launch. Built on Windows, the app is
    /// unsigned, and macOS won't run unsigned arm64 code: the release workflow (.github/workflows/sign-macos.yml)
    /// signs it on a Mac when a release is published, or a player can sign it themselves (README in the zip).
    /// Batch mode: -batchmode -quit -executeMethod DeadSpace.Editor.BuildMac.Run [-development]
    /// Exits with code 1 if the build fails.
    /// </summary>
    public static class BuildMac
    {
        public const string OutputDir = "Builds/macOS";
        public const string AppName = "Dead Space SabatogeR.app";
        private const string ArchitectureKey = "Architecture";

        [MenuItem("Dead Space/Build/macOS (Release)")]
        public static void Release() => Build(development: false);

        [MenuItem("Dead Space/Build/macOS (Development)")]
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
                Debug.LogError("[BuildMac] No scenes in the build settings. Run Dead Space/Setup/Run Project Setup first.");
                return false;
            }
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneOSX))
            {
                Debug.LogError("[BuildMac] Mac Build Support isn't installed for this Unity version (Unity Hub > Installs > Add modules).");
                return false;
            }
            Directory.CreateDirectory(OutputDir);
            ReleasePackaging.ApplyVersion();
            // The Mac module's own UserBuildSettings only loads after an editor restart; this is the setting it keeps.
            var platform = BuildPipeline.GetBuildTargetName(BuildTarget.StandaloneOSX);
            var architecture = EditorUserBuildSettings.GetPlatformSettings(platform, ArchitectureKey);
            EditorUserBuildSettings.SetPlatformSettings(platform, ArchitectureKey, nameof(OSArchitecture.ARM64));
            // Building leaves macOS as the editor's platform, which has no DLSS / FSR 2 modules: switch back after, or
            // the next Windows or Linux build compiles without them and fails.
            var activeGroup = EditorUserBuildSettings.selectedBuildTargetGroup;
            var activeTarget = EditorUserBuildSettings.activeBuildTarget;
            try
            {
                var options = new BuildPlayerOptions
                {
                    scenes = scenes,
                    locationPathName = Path.Combine(OutputDir, AppName),
                    target = BuildTarget.StandaloneOSX,
                    targetGroup = BuildTargetGroup.Standalone,
                    options = development ? BuildOptions.Development : BuildOptions.None,
                };
                var report = BuildPipeline.BuildPlayer(options);
                var summary = report.summary;
                if (summary.result != BuildResult.Succeeded)
                {
                    Debug.LogError($"[BuildMac] Build {summary.result}: {summary.totalErrors} errors.");
                    return false;
                }
                // A module added while the editor was open reports success and writes nothing until a restart.
                if (!Directory.Exists(options.locationPathName))
                {
                    Debug.LogError($"[BuildMac] No {AppName} was written. If Mac Build Support was just installed, restart Unity and build again.");
                    return false;
                }
                // The launcher manifest and the signing note sit next to the app, at the top of the zip.
                ReleasePackaging.CopyManifest(OutputDir);
                ReleasePackaging.WriteMacReadme(OutputDir);
                Debug.Log($"[BuildMac] Built {options.locationPathName} ({summary.totalSize / (1024 * 1024)} MB) in {summary.totalTime.TotalSeconds:F0} s.");
                return true;
            }
            finally
            {
                EditorUserBuildSettings.SetPlatformSettings(platform, ArchitectureKey, architecture);
                if (EditorUserBuildSettings.activeBuildTarget != activeTarget)
                    EditorUserBuildSettings.SwitchActiveBuildTarget(activeGroup, activeTarget);
            }
        }
    }
}
