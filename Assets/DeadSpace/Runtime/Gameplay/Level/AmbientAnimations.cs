using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// Looping prop animations (M3GAnimatorComponent parts with node tracks): fan blades, scrolling doors,
    /// door hologram rings, quarantine light beams... Each runs its tracks round and round from its BaseTime.
    /// One component drives them all, without allocating per frame.
    /// </summary>
    public sealed class AmbientAnimations : MonoBehaviour
    {
        private readonly List<Entry> _entries = new();
        private float _timeMs;

        public int Count => _entries.Count;

        public void Add(NodeTrackPlayer player, float baseTimeMs, GameObject owner)
        {
            if (player == null || player.Duration <= 0f) return;
            _entries.Add(new Entry(player, baseTimeMs, owner));
        }

        /// <summary>
        /// A level material's looping tracks: texture scroll (M3G property 277, the moving glow on cables, warning
        /// lights and holograms) and alpha (256).
        /// </summary>
        public void AddMaterial(DeadSpace.Formats.M3g.M3gAppearance appearance, Material material)
        {
            if (material == null) return;
            foreach (var track in appearance.AnimationTracks)
            {
                var sequence = track?.Sequence;
                if (sequence == null || sequence.Duration <= 0) continue;
                if (track.Property is DeadSpace.Formats.M3g.M3gAnimationProperty.TextureOffset or DeadSpace.Formats.M3g.M3gAnimationProperty.Alpha)
                    _materials.Add(new MaterialEntry(material, track.Property, sequence));
            }
        }

        public int MaterialCount => _materials.Count + _scrolls.Count;

        /// <summary>
        /// GameWorld::registerTextureScroll: a material whose texture the game scrolls by itself (not by a track),
        /// <paramref name="perMs"/> texture widths a millisecond, wrapping: the drifting smoke (mat_fade_fog) and
        /// the streaming particle cards (mat_uv_particle).
        /// </summary>
        public void AddScroll(Material material, Vector2 perMs)
        {
            if (material == null || perMs == Vector2.zero) return;
            foreach (var scroll in _scrolls) if (scroll.Material == material) return;
            _scrolls.Add((material, perMs));
        }

        private readonly List<(Material Material, Vector2 PerMs)> _scrolls = new();

        private readonly List<MaterialEntry> _materials = new();
        private readonly float[] _value = new float[4];
        private static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        private void UpdateMaterials()
        {
            for (var i = 0; i < _materials.Count; i++)
            {
                var entry = _materials[i];
                DeadSpace.Animation.KeyframeSampler.Sample(entry.Sequence, Mathf.Repeat(_timeMs, entry.Sequence.Duration), _value);
                if (entry.Property == DeadSpace.Formats.M3g.M3gAnimationProperty.TextureOffset)
                {
                    // Texture space is upside down relative to Unity's, so V is mirrored.
                    entry.Material.SetTextureOffset(BaseMap, new Vector2(_value[0], -_value[1]));
                }
                else
                {
                    var color = entry.Material.GetColor(BaseColor);
                    color.a = Mathf.Clamp01(_value[0]);
                    entry.Material.SetColor(BaseColor, color);
                }
            }
        }

        private static float Frac(float value) => value - Mathf.Floor(value);

        private readonly struct MaterialEntry
        {
            public readonly Material Material;
            public readonly DeadSpace.Formats.M3g.M3gAnimationProperty Property;
            public readonly DeadSpace.Formats.M3g.M3gKeyframeSequence Sequence;

            public MaterialEntry(Material material, DeadSpace.Formats.M3g.M3gAnimationProperty property, DeadSpace.Formats.M3g.M3gKeyframeSequence sequence)
            {
                Material = material;
                Property = property;
                Sequence = sequence;
            }
        }

        private void Update()
        {
            _timeMs += Time.deltaTime * 1000f;
            UpdateMaterials();
            // GameWorld::update: the offset is (time mod period) / period, period = 1 / speed.
            foreach (var (material, perMs) in _scrolls)
                material.SetTextureOffset(BaseMap, new Vector2(Frac(_timeMs * perMs.x), -Frac(_timeMs * perMs.y)));
            for (var i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                // Hidden props (e.g. quarantine lights before an alarm) don't need posing.
                if (entry.Owner == null || !entry.Owner.activeInHierarchy) continue;
                entry.Player.Apply(Mathf.Repeat(_timeMs + entry.BaseTimeMs, entry.Player.Duration));
            }
        }

        private readonly struct Entry
        {
            public readonly NodeTrackPlayer Player;
            public readonly float BaseTimeMs;
            public readonly GameObject Owner;

            public Entry(NodeTrackPlayer player, float baseTimeMs, GameObject owner)
            {
                Player = player;
                BaseTimeMs = baseTimeMs;
                Owner = owner;
            }
        }
    }
}
