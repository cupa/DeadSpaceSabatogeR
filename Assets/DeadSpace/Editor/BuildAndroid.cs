using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace DeadSpace.Editor
{
    /// <summary>
    /// Builds the Android player (arm64 .apk) into Builds/Android. No game data goes into the build: the player gives
    /// their own .apk or .ipa on first launch. The editor's platform is put back afterwards (as the Mac build does).
    /// Batch mode: -batchmode -quit -executeMethod DeadSpace.Editor.BuildAndroid.Run [-development]
    /// </summary>
    public static class BuildAndroid
    {
        public const string OutputDir = "Builds/Android";
        public const string ApkName = "DeadSpaceSabatogeR.apk";

        [MenuItem("Dead Space/Build/Android (Release)")]
        public static void Release() => Build(development: false);

        [MenuItem("Dead Space/Build/Android (Development)")]
        public static void Development() => Build(development: true);

        /// <summary>Command-line entry point.</summary>
        public static void Run()
        {
            var ok = Build(Array.IndexOf(Environment.GetCommandLineArgs(), "-development") >= 0);
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }

        /// <summary>A number that only grows with the version (1.2.3 is 10203): Android won't install a lower one over it.</summary>
        public static int VersionCode(string version)
        {
            var code = 0;
            var parts = version.Split('.');
            for (var i = 0; i < 3; i++)
                code = code * 100 + (i < parts.Length && int.TryParse(parts[i], out var n) ? Mathf.Clamp(n, 0, 99) : 0);
            return Mathf.Max(1, code);
        }

        private static void ApplySettings()
        {
            ReleasePackaging.ApplyVersion();
            PlayerSettings.Android.bundleVersionCode = VersionCode(ReleasePackaging.Version);
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            // Landscape either way up, as the original.
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
            EditorUserBuildSettings.buildAppBundle = false;
        }

        private static bool Build(bool development)
        {
            var scenes = Array.ConvertAll(EditorBuildSettings.scenes, s => s.path);
            if (scenes.Length == 0)
            {
                Debug.LogError("[BuildAndroid] No scenes in the build settings. Run Dead Space/Setup/Run Project Setup first.");
                return false;
            }
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
            {
                Debug.LogError("[BuildAndroid] Android Build Support isn't installed for this Unity version (Unity Hub > Installs > Add modules).");
                return false;
            }
            Directory.CreateDirectory(OutputDir);
            var activeGroup = EditorUserBuildSettings.selectedBuildTargetGroup;
            var activeTarget = EditorUserBuildSettings.activeBuildTarget;
            try
            {
                ApplySettings();
                var options = new BuildPlayerOptions
                {
                    scenes = scenes,
                    locationPathName = Path.Combine(OutputDir, ApkName),
                    target = BuildTarget.Android,
                    targetGroup = BuildTargetGroup.Android,
                    options = development ? BuildOptions.Development : BuildOptions.None,
                };
                var summary = BuildPipeline.BuildPlayer(options).summary;
                if (summary.result != BuildResult.Succeeded)
                {
                    Debug.LogError($"[BuildAndroid] Build {summary.result}: {summary.totalErrors} errors.");
                    return false;
                }
                Debug.Log($"[BuildAndroid] Built {options.locationPathName} ({new FileInfo(options.locationPathName).Length / (1024 * 1024)} MB) in {summary.totalTime.TotalSeconds:F0} s.");
                return true;
            }
            finally
            {
                if (EditorUserBuildSettings.activeBuildTarget != activeTarget)
                    EditorUserBuildSettings.SwitchActiveBuildTarget(activeGroup, activeTarget);
            }
        }
    }
}
