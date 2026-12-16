using System;
using System.IO;
using System.Linq;
using DeadSpace.DataSource;
using DeadSpace.Import;
using DeadSpace.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeadSpace.Editor
{
    /// <summary>
    /// Development tool: builds a level in an empty editor scene and renders preview images to Logs/LevelPreview.
    /// Batch mode: -executeMethod DeadSpace.Editor.LevelPreview.RenderFromCommandLine -level 01_gov_01
    /// (APK from DEADSPACE_APK or the saved game-data path).
    /// </summary>
    public static class LevelPreview
    {
        private const string ShaderName = "DeadSpace/Unlit";

        [MenuItem("Dead Space/Debug/Load Level 01_gov_01")]
        public static void LoadFirstLevel() => Load("01_gov_01", keepScene: true);

        public static void RenderFromCommandLine()
        {
            var args = Environment.GetCommandLineArgs();
            var index = Array.IndexOf(args, "-level");
            var level = index >= 0 && index + 1 < args.Length ? args[index + 1] : "01_gov_01";
            Load(level, keepScene: false);
        }

        private static void Load(string levelId, bool keepScene)
        {
            var apk = Environment.GetEnvironmentVariable("DEADSPACE_APK");
            if (string.IsNullOrEmpty(apk)) apk = new GameDataLocator().SavedApkPath;
            if (!ApkValidator.Validate(apk).IsValid) throw new InvalidOperationException("No valid APK configured.");

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            using var files = new ApkFileSystem(apk);
            var models = new M3gAssetCache(files);
            var textures = new TextureLibrary(models);
            var meshes = new MeshBuilder();
            var materials = new MaterialLibrary(Shader.Find(ShaderName), textures);
            var loader = new LevelLoader(files, models, meshes, materials);

            var started = DateTime.Now;
            var level = loader.Load($"maps/{levelId}.scene.sb");
            var renderers = level.Root.GetComponentsInChildren<MeshRenderer>();
            Debug.Log($"[LevelPreview] {levelId}: {level.Root.GetComponentsInChildren<Transform>().Length} objects, " +
                      $"{renderers.Length} renderers, {(DateTime.Now - started).TotalSeconds:F1}s");

            if (!keepScene) RenderViews(levelId, renderers);
        }

        private static void RenderViews(string levelId, MeshRenderer[] renderers)
        {
            var visible = renderers.Where(r => r.enabled).ToArray();
            if (visible.Length == 0) return;

            var bounds = visible[0].bounds;
            foreach (var r in visible) bounds.Encapsulate(r.bounds);

            var outDir = Path.Combine(Application.dataPath, "..", "Logs", "LevelPreview");
            Directory.CreateDirectory(outDir);

            var cameraGo = new GameObject("PreviewCamera", typeof(Camera));
            var camera = cameraGo.GetComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.05f, 0.05f, 0.08f);
            camera.farClipPlane = bounds.size.magnitude * 2f;
            camera.nearClipPlane = 0.05f;

            // Overview from above.
            camera.orthographic = true;
            camera.orthographicSize = Mathf.Max(bounds.extents.x, bounds.extents.z) * 1.05f;
            cameraGo.transform.SetPositionAndRotation(bounds.center + Vector3.up * (bounds.extents.y + 10f), Quaternion.Euler(90, 0, 0));
            Capture(camera, Path.Combine(outDir, $"{levelId}_overview.png"));

            // Eye-level views inside a few of the larger rooms.
            camera.orthographic = false;
            camera.fieldOfView = 70;
            var rooms = visible
                .Where(r => r.transform.parent != null && r.transform.parent.name.StartsWith("env_room"))
                .OrderByDescending(r => r.bounds.size.sqrMagnitude)
                .Take(4)
                .ToArray();
            for (var i = 0; i < rooms.Length; i++)
            {
                var b = rooms[i].bounds;
                var eye = new Vector3(b.center.x, b.min.y + b.size.y * 0.35f, b.center.z);
                var forward = b.size.x > b.size.z ? Vector3.right : Vector3.forward;
                cameraGo.transform.SetPositionAndRotation(eye - forward * b.extents.magnitude * 0.4f, Quaternion.LookRotation(forward));
                Capture(camera, Path.Combine(outDir, $"{levelId}_room{i}.png"));
            }

            UnityEngine.Object.DestroyImmediate(cameraGo);
        }

        private static void Capture(Camera camera, string path)
        {
            var rt = RenderTexture.GetTemporary(1280, 720, 24, RenderTextureFormat.ARGB32);
            camera.targetTexture = rt;
            camera.Render();

            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var image = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            image.Apply();
            File.WriteAllBytes(path, image.EncodeToPNG());

            RenderTexture.active = previous;
            camera.targetTexture = null;
            RenderTexture.ReleaseTemporary(rt);
            UnityEngine.Object.DestroyImmediate(image);
            Debug.Log($"[LevelPreview] wrote {path}");
        }
    }
}
