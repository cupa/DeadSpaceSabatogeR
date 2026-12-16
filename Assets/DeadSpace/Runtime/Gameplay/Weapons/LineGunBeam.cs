using DeadSpace.Animation;
using System.Linq;
using DeadSpace.Formats.M3g;
using UnityEngine;

namespace DeadSpace.Gameplay.Weapons
{
    /// <summary>
    /// How a line gun shot looks as it flies (GameObjectProjectileLineGun::onUpdateProjectile): the beam model is
    /// animated at the shot's age, which runs its texture along the line (fx_linegun_beam's looping texture-offset
    /// track, 626 ms a pass), and over its last half second it fades out (setAlphaFactor of the life left over
    /// Tweaks 0xb10, 500 ms). Each shot keeps its own scroll and fade in a property block, the material staying shared.
    /// </summary>
    internal sealed class LineGunBeam : MonoBehaviour
    {
        private const float FadeSeconds = 0.5f;
        private static readonly int BaseMapSt = Shader.PropertyToID("_BaseMap_ST");
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        private Renderer[] _renderers;
        private Vector4[] _tiling;
        private Color[] _colors;
        private M3gKeyframeSequence _scroll;
        private MaterialPropertyBlock _block;
        private readonly float[] _value = new float[4];
        private float _age, _life;

        public void Initialize(GameObject model, M3gFile file, float life)
        {
            _life = life;
            foreach (var appearance in file.OfType<M3gAppearance>())
                foreach (var track in appearance.AnimationTracks)
                    if (track?.Sequence != null && track.Property == M3gAnimationProperty.TextureOffset)
                        _scroll = track.Sequence;
            _renderers = model.GetComponentsInChildren<Renderer>(true);
            _tiling = new Vector4[_renderers.Length];
            _colors = new Color[_renderers.Length];
            for (var i = 0; i < _renderers.Length; i++)
            {
                var material = _renderers[i].sharedMaterial;
                var scale = material != null && material.HasProperty(BaseMapSt) ? material.GetTextureScale("_BaseMap") : Vector2.one;
                _tiling[i] = new Vector4(scale.x, scale.y, 0f, 0f);
                _colors[i] = material != null && material.HasProperty(BaseColor) ? material.GetColor(BaseColor) : Color.white;
            }
            _block = new MaterialPropertyBlock();
            Apply();
        }

        private void LateUpdate()
        {
            _age += Time.deltaTime;
            Apply();
        }

        private void Apply()
        {
            if (_renderers == null) return;
            var offset = Vector2.zero;
            if (_scroll != null && _scroll.Duration > 0)
            {
                KeyframeSampler.Sample(_scroll, _age * 1000f % _scroll.Duration, _value);
                // Texture space is upside down relative to Unity's, so V is mirrored.
                offset = new Vector2(_value[0], -_value[1]);
            }
            var alpha = Mathf.Clamp01((_life - _age) / FadeSeconds);
            for (var i = 0; i < _renderers.Length; i++)
            {
                var r = _renderers[i];
                if (r == null) continue;
                r.GetPropertyBlock(_block);
                _block.SetVector(BaseMapSt, new Vector4(_tiling[i].x, _tiling[i].y, offset.x, offset.y));
                var c = _colors[i];
                c.a *= alpha;
                _block.SetColor(BaseColor, c);
                r.SetPropertyBlock(_block);
            }
        }
    }
}
