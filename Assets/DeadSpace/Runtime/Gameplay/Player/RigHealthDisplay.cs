using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.Gameplay.Player
{
    /// <summary>
    /// The health bar on Isaac's spine, as GameObjectPlayable::setDisplayedHealth drives it. The RIG level
    /// picks the bar texture set (texture_isaac_rig_health_{5,6,8,10}bars, plus _orange and _red); the colour
    /// turns orange at half health and red at a quarter. Each texture has a dark side and a bar side split on a
    /// diagonal, and the spine samples one column of it, so sliding the texture sideways with the health
    /// shortens the visible bar.
    /// </summary>
    public sealed class RigHealthDisplay : MonoBehaviour
    {
        // Thresholds from the original (fraction of max health).
        private const float RedAt = 0.25f;
        private const float OrangeAt = 0.5f;
        // The spine samples the texture at U = 0.94; the bar/dark edge runs along U ≈ V.
        private const float SampleU = 0.94f;
        private static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
        /// <summary>The RIG's displays are lights: with bloom on they glow, though they are drawn solid.</summary>
        public static readonly int Glow = Shader.PropertyToID("_Glow");

        private readonly List<Material> _materials = new();
        private PlayerHealth _health;
        private Texture _normal, _orange, _red;
        private float _shown = -1f;

        /// <summary>Bars per RIG level (1..4), from GameObjectPlayable::loadHealthTextures.</summary>
        public static int BarsFor(int rigLevel) => rigLevel switch { <= 1 => 5, 2 => 6, 3 => 8, _ => 10 };

        /// <param name="submeshes">The skin's health bar submeshes (appearance isaac_health_4_bars). The stasis gauge
        /// uses the same texture file, so it can't be told apart by texture.</param>
        public void Initialize(SkinnedMeshRenderer skin, IReadOnlyList<int> submeshes, PlayerHealth health, Texture normal,
            Texture orange, Texture red)
        {
            _health = health;
            _normal = normal;
            _orange = orange != null ? orange : normal;
            _red = red != null ? red : normal;

            // The bar materials are shared with every other user of the texture; give the player its own.
            var shared = skin.sharedMaterials;
            Material own = null;
            foreach (var i in submeshes)
            {
                if (i < 0 || i >= shared.Length || shared[i] == null) continue;
                if (own == null)
                {
                    own = new Material(shared[i]) { name = "isaac_health_4_bars (rig)" };
                    own.SetFloat(Glow, 1f);
                    _materials.Add(own);
                }
                shared[i] = own;
            }
            skin.sharedMaterials = shared;
            Show(1f);
        }

        private void Update()
        {
            if (_health == null) return;
            var fraction = _health.MaxHealth > 0f ? Mathf.Clamp01(_health.Health / _health.MaxHealth) : 0f;
            if (!Mathf.Approximately(fraction, _shown)) Show(fraction);
        }

        private void Show(float fraction)
        {
            _shown = fraction;
            var texture = fraction <= RedAt ? _red : fraction > OrangeAt ? _normal : _orange;
            var offset = new Vector2((fraction - 1f) * SampleU, 0f);
            foreach (var m in _materials)
            {
                if (texture != null) m.SetTexture(BaseMap, texture);
                m.SetTextureOffset(BaseMap, offset);
            }
        }

        private void OnDestroy()
        {
            foreach (var m in _materials)
                if (m != null) Destroy(m);
        }
    }
}
