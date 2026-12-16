using UnityEngine;

namespace DeadSpace.Gameplay.Player
{
    /// <summary>
    /// Isaac's air count, a hologram on his back (GameObjectPlayable::applyRigLevel builds it, onSetWorldTransform
    /// keeps it on the Midback joint, setDisplayedO2 fills it in). A texture_o2 panel 0.395 by 0.185 with three digits
    /// over it, each a 0.085 quad of texture_hud_ammo_counter 0.0825 apart, all drawn additively. The digits are the
    /// air in tenths of a second (60.0 s shows "600"), tinted cyan, orange or red with the air left.
    /// It shows while Isaac is in a vacuum and for a moment after (stateTransitionO2 hides it in state 0).
    /// </summary>
    public sealed class OxygenDisplay : MonoBehaviour
    {
        // Where the hologram sits in the Midback joint's space: up the spine and out behind his back (the original's
        // (0, 0.2, -0.2) with the import's Z mirror; the joint's +Z points out of his back).
        private static readonly Vector3 JointOffset = new(0f, 0.2f, 0.2f);
        private static readonly Vector2 PanelSize = new(0.395f, 0.185f);
        // The panel sits this much nearer the viewer than the digits (out from his back; mirrored like the offset).
        private const float PanelDepth = -0.015f;
        // Port change: the panel is drawn at this share of its strength. The original adds it at full, but its scanline
        // fill (about 40% alpha) then takes a lit back or floor to full cyan already, leaving the digits (added on
        // top) no headroom, so they can't be told from the panel. Dimmed, the digits read over it.
        private const float PanelStrength = 0.45f;
        private const float DigitSize = 0.085f;
        private const float DigitSpacing = 0.0825f;
        // texture_hud_ammo_counter: the glyphs 1-9 then 0, four to a row, the first row at the top.
        private const float Cell = 0.25f;
        private static readonly int BaseMapST = Shader.PropertyToID("_BaseMap_ST");
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        private PlayerOxygen _oxygen;
        private PlayerHealth _health;
        private Transform _joint;
        private Transform _root;
        private Renderer _panel;
        private readonly Renderer[] _digits = new Renderer[3];
        private MaterialPropertyBlock _block;
        private int _shownValue = -1;
        private Color _shownColor;
        private float _shownAlpha = -1f;

        public void Initialize(PlayerOxygen oxygen, PlayerHealth health, Transform midback, Material panelMaterial, Material digitMaterial)
        {
            _oxygen = oxygen;
            _health = health;
            _joint = midback;
            if (midback == null || panelMaterial == null || digitMaterial == null) return;
            _block = new MaterialPropertyBlock();

            _root = new GameObject("OxygenDisplay").transform;
            _root.SetParent(midback, worldPositionStays: false);
            var quad = QuadMesh();
            _panel = Part("Panel", quad, panelMaterial, new Vector3(0f, 0f, PanelDepth), new Vector3(PanelSize.x, PanelSize.y, 1f));
            // Read from behind him: hundreds on the left, units on the right.
            for (var i = 0; i < _digits.Length; i++)
                _digits[i] = Part("Digit" + i, quad, digitMaterial, new Vector3((i - 1) * DigitSpacing, 0f, 0f), Vector3.one * DigitSize);
            _root.gameObject.SetActive(false);
        }

        private Renderer Part(string name, Mesh mesh, Material material, Vector3 position, Vector3 scale)
        {
            var part = new GameObject(name);
            part.layer = _joint.gameObject.layer;
            part.transform.SetParent(_root, worldPositionStays: false);
            part.transform.localPosition = position;
            part.transform.localScale = scale;
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = part.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return renderer;
        }

        private void LateUpdate()
        {
            if (_root == null) return;
            var show = _oxygen != null && _oxygen.Shown && (_health == null || !_health.IsDead);
            if (_root.gameObject.activeSelf != show) _root.gameObject.SetActive(show);
            if (!show) return;
            // Isaac mirrored (the shoulder swap): the hologram is flipped back so its count reads the right way round.
            var parentMirrored = _root.parent != null && _root.parent.localToWorldMatrix.determinant < 0f;
            var sideways = parentMirrored ? -1f : 1f;
            if (!Mathf.Approximately(_root.localScale.x, sideways)) _root.localScale = new Vector3(sideways, 1f, 1f);

            // Upright along his spine and turned the way he faces, so it reads the right way round from behind him.
            _root.position = _joint.TransformPoint(JointOffset);
            _root.rotation = Quaternion.LookRotation(-_joint.forward, _joint.up);

            var value = Mathf.Clamp(Mathf.FloorToInt(_oxygen.DisplayedSeconds * 10f), 0, 999);
            var color = _oxygen.DisplayColor;
            var alpha = _oxygen.DigitAlpha;
            if (value == _shownValue && color == _shownColor && Mathf.Approximately(alpha, _shownAlpha)) return;
            _shownValue = value;
            _shownColor = color;
            _shownAlpha = alpha;

            _block.Clear();
            var panel = color;
            panel.a *= PanelStrength;
            _block.SetColor(BaseColor, panel);
            _panel.SetPropertyBlock(_block);
            // setDisplayedO2's second argument is the digits' alpha factor (1, or the flashes).
            color.a *= alpha;
            _block.SetColor(BaseColor, color);
            var place = 100;
            foreach (var digit in _digits)
            {
                var glyph = value / place % 10;
                var index = glyph == 0 ? 9 : glyph - 1;
                _block.SetVector(BaseMapST, new Vector4(Cell, Cell, index % 4 * Cell, 1f - Cell - index / 4 * Cell));
                digit.SetPropertyBlock(_block);
                place /= 10;
            }
        }

        /// <summary>Model::createQuadMesh: a unit square, the whole texture on it, seen from both sides.</summary>
        private static Mesh QuadMesh()
        {
            var mesh = new Mesh { name = "OxygenDisplay" };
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
