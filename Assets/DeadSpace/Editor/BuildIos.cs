using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace DeadSpace.Editor
{
    /// <summary>
    /// Writes the iPhone and iPad Xcode project into Builds/iOS. A Mac with Xcode has to turn it into an app: GitHub's
    /// does (.github/workflows/build-ios.yml), giving an unsigned .ipa that players sign with their own Apple ID as they
    /// install it. No game data goes into the build. The editor's platform is put back afterwards.
    /// Batch mode: -batchmode -quit -executeMethod DeadSpace.Editor.BuildIos.Run
    /// </summary>
    public static class BuildIos
    {
        public const string OutputDir = "Builds/iOS/Xcode";

        [MenuItem("Dead Space/Build/iOS (Xcode project)")]
        public static void Release() => Build();

        /// <summary>Command-line entry point.</summary>
        public static void Run()
        {
            var ok = Build();
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }

        private static void ApplySettings()
        {
            ReleasePackaging.ApplyVersion();
            PlayerSettings.iOS.buildNumber = BuildAndroid.VersionCode(ReleasePackaging.Version).ToString();
            PlayerSettings.iOS.sdkVersion = iOSSdkVersion.DeviceSDK;
            PlayerSettings.iOS.targetDevice = iOSTargetDevice.iPhoneAndiPad;
            PlayerSettings.iOS.appleEnableAutomaticSigning = false;
            PlayerSettings.iOS.requiresFullScreen = true;
            // The whole width is the game's: the bar at the bottom dims, and takes a second swipe to leave the game.
            PlayerSettings.iOS.hideHomeButton = false;
            PlayerSettings.iOS.deferSystemGesturesMode = UnityEngine.iOS.SystemGestureDeferMode.All;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.iOS, ScriptingImplementation.IL2CPP);
            // Landscape either way up, as the original.
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
        }

        private static bool Build()
        {
            var scenes = Array.ConvertAll(EditorBuildSettings.scenes, s => s.path);
            if (scenes.Length == 0)
            {
                Debug.LogError("[BuildIos] No scenes in the build settings. Run Dead Space/Setup/Run Project Setup first.");
                return false;
            }
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.iOS, BuildTarget.iOS))
            {
                Debug.LogError("[BuildIos] iOS Build Support isn't installed for this Unity version (Unity Hub > Installs > Add modules).");
                return false;
            }
            Directory.CreateDirectory(OutputDir);
            var activeGroup = EditorUserBuildSettings.selectedBuildTargetGroup;
            var activeTarget = EditorUserBuildSettings.activeBuildTarget;
            try
            {
                ApplySettings();
                var summary = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = scenes,
                    locationPathName = OutputDir,
                    target = BuildTarget.iOS,
                    targetGroup = BuildTargetGroup.iOS,
                    options = BuildOptions.None,
                }).summary;
                if (summary.result != BuildResult.Succeeded)
                {
                    Debug.LogError($"[BuildIos] Build {summary.result}: {summary.totalErrors} errors.");
                    return false;
                }
                var plist = Path.Combine(OutputDir, "Info.plist");
                File.WriteAllText(plist, FinishPlist(File.ReadAllText(plist)));
                Debug.Log($"[BuildIos] Wrote {OutputDir} in {summary.totalTime.TotalSeconds:F0} s.");
                return true;
            }
            finally
            {
                if (EditorUserBuildSettings.activeBuildTarget != activeTarget)
                    EditorUserBuildSettings.SwitchActiveBuildTarget(activeGroup, activeTarget);
            }
        }

        /// <summary>Unity's Info.plist with what the game adds: why it asks for Photos, and its folder shown in the Files app.</summary>
        public static string FinishPlist(string plist)
        {
            const string added =
                "    <key>NSPhotoLibraryAddUsageDescription</key>\n    <string>Saves the game's wallpapers to your photos.</string>\n" +
                "    <key>UIFileSharingEnabled</key>\n    <true/>\n" +
                "    <key>LSSupportsOpeningDocumentsInPlace</key>\n    <true/>\n";
            if (plist.Contains("NSPhotoLibraryAddUsageDescription")) return plist;
            var end = plist.LastIndexOf("</dict>", StringComparison.Ordinal);
            if (end < 0) throw new BuildFailedException("[BuildIos] Info.plist isn't as expected.");
            return plist.Insert(end, added);
        }
    }
}
