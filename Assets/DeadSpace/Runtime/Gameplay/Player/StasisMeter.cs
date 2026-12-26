using UnityEngine;

namespace DeadSpace.Gameplay.Player
{
    /// <summary>
    /// The stasis module's charge hologram (WeaponStasis::init): a quad of texture_stasis, 0.125 across (Tweaks
    /// 0xfc), floating over the stasis ring on Isaac's back, drawn additively. GameObjectPlayable's update holds it off
    /// his Midback bone by an offset and a tilt of its own, and shows it while he aims. It is cyan (0x9f8) with a
    /// charge left, red (0x100) when empty.
    /// </summary>
    public sealed class StasisMeter : MonoBehaviour
    {
        /// <summary>The bone it floats off (applyRigLevel).</summary>
        public const string Bone = "Midback";
        private const float Size = 0.125f;
        // The module's place from the bone (metres) and its turn (Euler ZYX, radians), then the quad's own step
        // off the module: all in the game's space, mirrored here.
        private static readonly Vector3 ModuleOffset = DeadSpace.Import.CoordinateSystem.Position(-0.133f, 0.234f, -0.124f);
        private const float ModuleYaw = 0.47124f, ModuleRoll = -0.20944f;
        private static readonly Vector3 QuadOffset = DeadSpace.Import.CoordinateSystem.Position(0f, 0f, -0.025f);

        private static Quaternion ModuleRotation =>
            DeadSpace.Import.CoordinateSystem.AngleAxis(ModuleRoll * Mathf.Rad2Deg, System.Numerics.Vector3.UnitZ) *
            DeadSpace.Import.CoordinateSystem.AngleAxis(ModuleYaw * Mathf.Rad2Deg, System.Numerics.Vector3.UnitY);
        private const float FadeSeconds = 0.2f;
        private static readonly Color Charged = new Color32(0, 255, 255, 255);
        private static readonly Color Empty = new Color32(237, 27, 36, 255);
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        private PlayerStasis _stasis;
        private System.Func<bool> _aiming;
        private Renderer _quad;
        private MaterialPropertyBlock _block;
        private float _alpha;

        public Renderer Quad => _quad;

        public void Initialize(PlayerStasis stasis, Transform bone, Material material, System.Func<bool> aiming)
        {
            _stasis = stasis;
            _aiming = aiming;
            if (bone == null || material == null) return;

            var quad = new GameObject("StasisMeter");
            quad.transform.SetParent(bone, worldPositionStays: false);
            quad.transform.localPosition = ModuleOffset + ModuleRotation * QuadOffset;
            quad.transform.localRotation = ModuleRotation;
            quad.transform.localScale = Vector3.one * Size;
            quad.layer = bone.gameObject.layer;
            quad.AddComponent<MeshFilter>().sharedMesh = QuadMesh();
            _quad = quad.AddComponent<MeshRenderer>();
            _quad.sharedMaterial = material;
            _quad.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _quad.enabled = false;
            _block = new MaterialPropertyBlock();
        }

        private void LateUpdate()
        {
            if (_quad == null) return;
            var show = _stasis.IsAvailable && _aiming != null && _aiming();
            _alpha = Mathf.MoveTowards(_alpha, show ? 1f : 0f, Time.deltaTime / FadeSeconds);
            var visible = _alpha > 0.01f;
            if (_quad.enabled != visible) _quad.enabled = visible;
            if (!visible) return;
            var color = _stasis.Charges > 0 ? Charged : Empty;
            color.a = _alpha;
            _block.SetColor(BaseColor, color);
            _quad.SetPropertyBlock(_block);
        }

        /// <summary>Model::createQuadMesh: a unit square facing +Z, the whole texture on it, seen from both sides.</summary>
        private static Mesh QuadMesh()
        {
            var mesh = new Mesh { name = "StasisMeter" };
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f),
            };
            mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2, 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
