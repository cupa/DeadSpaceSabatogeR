using UnityEngine;
using UnityEngine.Rendering;

namespace DeadSpace.Gameplay.Effects
{
    /// <summary>
    /// The brightness setting on the world (GameObjectBrightness, the type 0x6d object GameWorld::setBrightness
    /// makes): two screen quads drawn last over the level with blend DST_COLOR / ONE_MINUS_SRC_ALPHA, so a quad of
    /// colour c and alpha a scales what is drawn by c + 1 - a. setBrightness maps the slider b to f = 1.5b - 0.5:
    /// below 0 one black quad of alpha -f darkens; up to 0.5 one white quad of alpha 1 - 2f brightens up to twice;
    /// above, the first quad stays at twice and the second, white with alpha 2 - 2f, doubles again. The default
    /// 0.5 is half as bright again; the menus and front end are not affected.
    /// </summary>
    public sealed class BrightnessOverlay : MonoBehaviour
    {
        /// <summary>The brightness slider (0-1).</summary>
        public static float Level { get; set; } = 0.5f;

        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private const float Distance = 0.5f;

        private Renderer _first, _second;
        private MaterialPropertyBlock _block;
        private float _shown = -1f;

        public void Initialize(Shader shader)
        {
            var mesh = BuildQuad();
            _first = MakeQuad("Brightness 1", mesh, shader, 0);
            _second = MakeQuad("Brightness 2", mesh, shader, 1);
            RenderPipelineManager.beginCameraRendering += Place;
        }

        private void OnDestroy() => RenderPipelineManager.beginCameraRendering -= Place;

        private Renderer MakeQuad(string name, Mesh mesh, Shader shader, int order)
        {
            var quad = new GameObject(name);
            quad.transform.SetParent(transform, false);
            quad.AddComponent<MeshFilter>().sharedMesh = mesh;
            var material = new Material(shader) { name = name, renderQueue = (int)RenderQueue.Overlay + order };
            material.SetFloat("_SrcBlend", (float)BlendMode.DstColor);
            material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_ZWrite", 0f);
            material.SetFloat("_ZTest", (float)CompareFunction.Always);
            material.SetFloat("_Cull", (float)CullMode.Off);
            var renderer = quad.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.enabled = false;
            return renderer;
        }

        private static Mesh BuildQuad()
        {
            var mesh = new Mesh { name = "Brightness Quad" };
            mesh.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f) };
            mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
            mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1000f);
            return mesh;
        }

        private void Update()
        {
            if (Mathf.Approximately(_shown, Level)) return;
            _shown = Level;
            var f = 1.5f * Level - 0.5f;
            if (f < 0f) Show(new Color(0f, 0f, 0f, -f), null);
            else if (f < 0.5f) Show(new Color(1f, 1f, 1f, 1f - 2f * f), null);
            else Show(new Color(1f, 1f, 1f, 0f), new Color(1f, 1f, 1f, 2f - 2f * f));
        }

        private void Show(Color first, Color? second)
        {
            _block ??= new MaterialPropertyBlock();
            Set(_first, first, Changes(first));
            Set(_second, second ?? Color.white, second.HasValue && Changes(second.Value));
        }

        // A white quad at full alpha (or a black one at none) scales by one.
        private static bool Changes(Color c) => Mathf.Abs(c.r - c.a) > 0.002f;

        private void Set(Renderer renderer, Color color, bool on)
        {
            renderer.enabled = on;
            _block.SetColor(BaseColor, color);
            renderer.SetPropertyBlock(_block);
        }

        /// <summary>Covers the game camera's view just past its near plane, whichever way it is looking now.</summary>
        private void Place(ScriptableRenderContext context, UnityEngine.Camera camera)
        {
            if (camera.cameraType != CameraType.Game || camera != UnityEngine.Camera.main) return;
            var distance = Mathf.Max(camera.nearClipPlane * 2f, Distance);
            var height = 2f * distance * Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.1f;
            var view = camera.transform;
            transform.SetPositionAndRotation(view.position + view.forward * distance, view.rotation);
            transform.localScale = new Vector3(height * camera.aspect * 1.1f, height, 1f);
        }
    }
}
