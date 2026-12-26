using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.Gameplay.Weapons
{
    /// <summary>
    /// The holographic ammo count on the weapon (Weapon::setAmmoDisplayCount). Each MESH_ammo_0N quad shows one
    /// digit of the rounds in the clip by sliding its texture over texture_hud_ammo_counter, a 4-wide sheet of the
    /// glyphs 1-9 then 0 (each quad's own UVs cover the "1"). The last quad is the units, the one before it the
    /// tens, then the hundreds. The count is cyan, orange when the clip is low and red when it is empty.
    /// While aiming with room in the clip and rounds to spare, the reload icon (texture_reload, tapped to reload on
    /// the phone) frames the count in the same colour, as GameObjectPlayable draws it on locator_ammo_&lt;weapon&gt;.
    /// </summary>
    [RequireComponent(typeof(Weapon))]
    public sealed class AmmoCounter : MonoBehaviour
    {
        private const string DigitPrefix = "MESH_ammo_0";
        private const float Cell = 0.25f;
        private static readonly Color Normal = new Color32(0, 255, 255, 255);
        private static readonly Color Low = new Color32(250, 160, 50, 255);
        private static readonly Color Empty = new Color32(255, 0, 0, 255);
        // At or below this share of the clip the count turns orange (tweak 0x9f4).
        private const float LowFraction = 0.3f;
        private static readonly int BaseMapST = Shader.PropertyToID("_BaseMap_ST");
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        private readonly List<Renderer[]> _digits = new();
        private MaterialPropertyBlock _block;
        private Weapon _weapon;
        private int _shown = -1;
        private bool _shownMirrored;
        private float _digitFlip = Cell;
        // The icon's size in metres: Tweaks 0x8c high, 109/84 of that wide (its picture's shape).
        private const float IconHeight = 0.2f, IconWidth = IconHeight * 109f / 84f;
        private Renderer _icon;
        private Color _color = Normal;

        /// <summary>Whether Isaac is aiming (the icon only shows then).</summary>
        public System.Func<bool> Aiming { get; set; }

        /// <summary>Where the count is shown on the gun (the ammo locator): what touch taps to reload.</summary>
        public Transform Anchor { get; private set; }

        /// <param name="iconMaterial">Additive material with texture_reload.</param>
        public void Initialize(Material iconMaterial)
        {
            if (_digits.Count == 0 || iconMaterial == null) return;
            var centre = FindDeep(transform, _weapon.Definition.AmmoLocator);
            Anchor = centre;
            if (centre == null) return;

            // GameObjectPlayable::init: the game's unit quad (its texture running against its x) turned a quarter back
            // about Y and Z, so it stands in the locator's own YZ plane, then scaled.
            var vertices = new Vector3[4];
            var uvs = new Vector2[4];
            for (var i = 0; i < 4; i++)
            {
                var x = i is 0 or 3 ? -0.5f : 0.5f;
                var y = i < 2 ? 0.5f : -0.5f;
                vertices[i] = DeadSpace.Import.CoordinateSystem.Position(0f, -x * IconWidth, y * IconHeight);
                uvs[i] = new Vector2(0.5f - x, y + 0.5f);
            }
            var mesh = new Mesh { name = "ReloadIcon", vertices = vertices, uv = uvs, triangles = new[] { 0, 1, 2, 0, 2, 3 } };
            mesh.RecalculateBounds();

            var icon = new GameObject("ReloadIcon");
            icon.transform.SetParent(centre, worldPositionStays: false);
            icon.layer = centre.gameObject.layer;
            icon.AddComponent<MeshFilter>().sharedMesh = mesh;
            _icon = icon.AddComponent<MeshRenderer>();
            _icon.sharedMaterial = iconMaterial;
            _icon.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _icon.enabled = false;
        }

        private void Awake()
        {
            _weapon = GetComponent<Weapon>();
            _block = new MaterialPropertyBlock();
            for (var n = 1; n <= 9; n++)
            {
                var node = FindDeep(transform, DigitPrefix + n);
                if (node == null) break;
                _digits.Add(node.GetComponentsInChildren<Renderer>(includeInactive: true));
            }
            // A digit quad's span across the sheet (each shows its numeral by an offset from there).
            var first = _digits.Count > 0 && _digits[0].Length > 0 ? _digits[0][0].GetComponent<MeshFilter>()?.sharedMesh : null;
            if (first != null && first.uv.Length > 0)
            {
                float min = float.MaxValue, max = float.MinValue;
                foreach (var uv in first.uv)
                {
                    min = Mathf.Min(min, uv.x);
                    max = Mathf.Max(max, uv.x);
                }
                // Flipped about the middle of its own span: u -> (min + max) - u.
                _digitFlip = min + max;
            }
        }

        private void LateUpdate()
        {
            if (_digits.Count == 0 || _weapon.Stats.ClipSize <= 0) return;
            UpdateIcon();
            var count = Mathf.Max(0, _weapon.AmmoInClip);
            // Isaac mirrored (the shoulder swap): the digits swap places and each is drawn flipped back, so the
            // count still reads the right way round.
            var mirrored = transform.localToWorldMatrix.determinant < 0f;
            if (count == _shown && mirrored == _shownMirrored) return;
            _shown = count;
            _shownMirrored = mirrored;

            var color = count == 0 ? Empty : count <= _weapon.Stats.ClipSize * LowFraction ? Low : Normal;
            _color = color;
            var place = 1;
            for (var i = _digits.Count - 1; i >= 0; i--, place *= 10)
            {
                var digit = count / place % 10;
                // The sheet runs 1..9 then 0, four to a row; rows go down the texture.
                var index = digit == 0 ? 9 : digit - 1;
                var offsetX = index % 4 * Cell;
                _block.SetVector(BaseMapST, mirrored
                    ? new Vector4(-1f, 1f, _digitFlip + offsetX, -(index / 4) * Cell)
                    : new Vector4(1f, 1f, offsetX, -(index / 4) * Cell));
                _block.SetColor(BaseColor, color);
                foreach (var r in _digits[mirrored ? _digits.Count - 1 - i : i])
                    if (r != null) r.SetPropertyBlock(_block);
            }
        }

        private void UpdateIcon()
        {
            if (_icon == null) return;
            var show = Aiming != null && Aiming() && _weapon.NeedsReload;
            if (_icon.enabled != show) _icon.enabled = show;
            if (!show) return;
            _block.Clear();
            _block.SetColor(BaseColor, _color);
            _icon.SetPropertyBlock(_block);
        }

        private static Transform FindDeep(Transform root, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (root.name == name) return root;
            foreach (Transform child in root)
            {
                var found = FindDeep(child, name);
                if (found != null) return found;
            }
            return null;
        }
    }
}
