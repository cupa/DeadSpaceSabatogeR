using System.IO;
using DeadSpace.App;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace DeadSpace.Editor
{
    /// <summary>
    /// Creates the project's generated assets (render pipeline, UI panel settings, Boot scene)
    /// and applies required player settings. Safe to re-run: existing assets are reused.
    /// Batch mode: -executeMethod DeadSpace.Editor.ProjectSetup.Run
    /// </summary>
    public static class ProjectSetup
    {
        private const string SettingsDir = "Assets/DeadSpace/Settings";
        private const string RenderingDir = SettingsDir + "/Rendering";
        private const string UIDir = SettingsDir + "/UI";
        private const string BootScenePath = "Assets/DeadSpace/Scenes/Boot.unity";
        private const string ControlsPath = "Assets/DeadSpace/Settings/Input/DeadSpaceControls.inputactions";

        [MenuItem("Dead Space/Setup/Run Project Setup")]
        public static void Run()
        {
            Directory.CreateDirectory(RenderingDir);
            Directory.CreateDirectory(UIDir);

            SetupRenderPipeline();
            ApplyPlayerSettings();
            EnsureLayer(8, "Player");
            EnsureLayer(9, "EnemyMovement");
            EnsureLayer(10, "EnemyHitbox");
            EnsureLayer(11, "SeveredLimb");
            var panelSettings = SetupPanelSettings();
            SetupBootScene(panelSettings);

            AssetDatabase.SaveAssets();
            Debug.Log("[ProjectSetup] Done.");
        }

        private static void SetupRenderPipeline()
        {
            var pipelinePath = RenderingDir + "/URP_Pipeline.asset";
            var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(pipelinePath);
            if (pipeline == null)
            {
                var renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(renderer, RenderingDir + "/URP_Renderer.asset");
                pipeline = UniversalRenderPipelineAsset.Create(renderer);
                AssetDatabase.CreateAsset(pipeline, pipelinePath);
            }

            GraphicsSettings.defaultRenderPipeline = pipeline;
            for (var i = 0; i < QualitySettings.count; i++)
            {
                QualitySettings.SetQualityLevel(i, applyExpensiveChanges: false);
                QualitySettings.renderPipeline = pipeline;
            }
        }

        private static void ApplyPlayerSettings()
        {
            PlayerSettings.companyName = "DeadspaceMobile";
            PlayerSettings.productName = "Dead Space SabatogeR";
            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.runInBackground = true;
            PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
            PlayerSettings.resizableWindow = true;

            // Input System only (no legacy Input Manager).
            var playerSettings = Unsupported.GetSerializedAssetInterfaceSingleton("PlayerSettings");
            var so = new SerializedObject(playerSettings);
            var handler = so.FindProperty("activeInputHandler");
            if (handler != null)
            {
                handler.intValue = 1;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        /// <summary>Names a user layer (see DeadSpace.Gameplay.GameLayers for what each one is for).</summary>
        private static void EnsureLayer(int index, string name)
        {
            var tagManager = new SerializedObject(AssetDatabase.LoadMainAssetAtPath("ProjectSettings/TagManager.asset"));
            var layer = tagManager.FindProperty("layers").GetArrayElementAtIndex(index);
            if (layer.stringValue == name) return;
            if (!string.IsNullOrEmpty(layer.stringValue))
            {
                Debug.LogWarning($"[ProjectSetup] Layer {index} is already '{layer.stringValue}', not renaming to '{name}'.");
                return;
            }
            layer.stringValue = name;
            tagManager.ApplyModifiedPropertiesWithoutUndo();
        }

        private static PanelSettings SetupPanelSettings()
        {
            var path = UIDir + "/DefaultPanelSettings.asset";
            var settings = AssetDatabase.LoadAssetAtPath<PanelSettings>(path);
            if (settings != null) return settings;

            settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(UIDir + "/DefaultRuntimeTheme.tss");
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = new Vector2Int(1920, 1080);
            settings.match = 0.5f;
            AssetDatabase.CreateAsset(settings, path);
            return settings;
        }

        private static void SetupBootScene(PanelSettings panelSettings)
        {
            var scene = File.Exists(BootScenePath)
                ? EditorSceneManager.OpenScene(BootScenePath, OpenSceneMode.Single)
                : EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            if (Camera.main == null)
            {
                var camera = new GameObject("Main Camera", typeof(Camera), typeof(UniversalAdditionalCameraData));
                camera.tag = "MainCamera";
                var cam = camera.GetComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
            }

            if (Object.FindAnyObjectByType<EventSystem>() == null)
                new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));

            var bootstrap = Object.FindAnyObjectByType<GameBootstrap>();
            if (bootstrap == null)
            {
                var go = new GameObject("GameBootstrap", typeof(UIDocument));
                bootstrap = go.AddComponent<GameBootstrap>();
            }
            // Assign through SerializedObject: a plain property set on UIDocument is not reliably saved with the scene.
            var document = new SerializedObject(bootstrap.GetComponent<UIDocument>());
            document.FindProperty("m_PanelSettings").objectReferenceValue = panelSettings;
            document.ApplyModifiedPropertiesWithoutUndo();

            var serialized = new SerializedObject(bootstrap);
            serialized.FindProperty("controls").objectReferenceValue = AssetDatabase.LoadAssetAtPath<InputActionAsset>(ControlsPath);
            serialized.FindProperty("unlitShader").objectReferenceValue = Shader.Find("DeadSpace/Unlit");
            serialized.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.SaveScene(scene, BootScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(BootScenePath, true) };
        }
    }
}
