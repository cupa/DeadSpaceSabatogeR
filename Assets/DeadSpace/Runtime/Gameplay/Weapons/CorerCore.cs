using DeadSpace.Formats.M3g;
using DeadSpace.Gameplay.Player;
using DeadSpace.Import;
using UnityEngine;

namespace DeadSpace.Gameplay.Weapons
{
    /// <summary>
    /// The corer's core in flight (GameObjectProjectileCorerBeam): fx_corer_beam's flat square of energy, facing
    /// the way it goes, that widens as it travels. onUpdateProjectile scales it by 1 + 0.75 per metre travelled
    /// across (Tweaks 0xad8) and 4 per metre along (0xad0), scrolls its textures, and fades it over the last
    /// 500 ms of its life (0xacc). updateActionProjectile sweeps four blades along the square's diagonals, out to
    /// (1 + 0.75 d) × 0.085 m × 2.4 (0xad4) from the middle, about the square's own half diagonal, so what the
    /// square covers is what it bites: every body part inside it, each at most every 200 ms.
    /// </summary>
    public sealed class CorerCore : MonoBehaviour
    {
        private const float GrowthPerMetre = 0.75f;
        private const float LengthPerMetre = 4f;
        private const float FadeSeconds = 0.5f;
        private const float BladeDepth = 0.1f;
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        private WeaponShot _shot;
        private Transform _model;
        private Vector3 _start;
        private float _halfSize, _life, _elapsed, _scrollMs;
        private Renderer[] _renderers;
        private Color[] _colors;
        private MaterialPropertyBlock _block;

        public void Initialize(WeaponShot shot, ModelInstance model, M3gFile file, GameAssets assets, string modelFile, float life)
        {
            _shot = shot;
            _life = life;
            _start = transform.position;
            if (model != null)
            {
                _model = model.Root.transform;
                var bounds = WeaponContext.LocalBounds(_model);
                _model.localPosition = -bounds.center;
                _halfSize = Mathf.Max(bounds.extents.x, bounds.extents.y);
                _renderers = model.Root.GetComponentsInChildren<Renderer>(includeInactive: true);
                _colors = new Color[_renderers.Length];
                for (var i = 0; i < _renderers.Length; i++)
                {
                    var m = _renderers[i].sharedMaterial;
                    _colors[i] = m != null && m.HasProperty(BaseColor) ? m.GetColor(BaseColor) : Color.white;
                }
                AddScroll(file, assets, modelFile);
            }
            if (_halfSize <= 0f) _halfSize = 0.178f;
            Grow();
        }

        /// <summary>The square's texture scrolling (its appearances' texture offset tracks), looped.</summary>
        private void AddScroll(M3gFile file, GameAssets assets, string modelFile)
        {
            if (file == null) return;
            var tracks = _model.gameObject.AddComponent<ModelTimelineTracks>();
            var length = 0f;
            foreach (var appearance in file.OfType<M3gAppearance>())
            {
                if (appearance.AnimationTracks.Count == 0) continue;
                tracks.AddMaterial(appearance, assets.Materials.Get(appearance, modelFile));
                foreach (var track in appearance.AnimationTracks)
                    if (track?.Sequence != null) length = Mathf.Max(length, track.Sequence.Duration);
            }
            tracks.Initialize(() => length > 0f ? _scrollMs % length : 0f);
        }

        private void LateUpdate()
        {
            _elapsed += Time.deltaTime;
            _scrollMs += Time.deltaTime * 1000f;
            Grow();
            Fade(Mathf.Clamp01((_life - _elapsed) / FadeSeconds));
        }

        private void Grow()
        {
            var travelled = Vector3.Distance(transform.position, _start);
            var across = 1f + travelled * GrowthPerMetre;
            if (_model != null) _model.localScale = new Vector3(across, across, Mathf.Max(0.01f, travelled * LengthPerMetre));
            if (_shot != null) _shot.HalfExtents = new Vector3(_halfSize * across, _halfSize * across, BladeDepth);
        }

        private void Fade(float alpha)
        {
            if (_renderers == null) return;
            _block ??= new MaterialPropertyBlock();
            for (var i = 0; i < _renderers.Length; i++)
            {
                var r = _renderers[i];
                if (r == null) continue;
                r.GetPropertyBlock(_block);
                var c = _colors[i];
                c.a *= alpha;
                _block.SetColor(BaseColor, c);
                r.SetPropertyBlock(_block);
            }
        }
    }
}
