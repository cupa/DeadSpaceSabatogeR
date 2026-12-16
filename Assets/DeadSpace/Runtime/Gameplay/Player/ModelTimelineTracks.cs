using System;
using System.Collections.Generic;
using DeadSpace.Animation;
using DeadSpace.Formats.Binx;
using DeadSpace.Formats.M3g;
using DeadSpace.Gameplay.Level;
using UnityEngine;

namespace DeadSpace.Gameplay.Player
{
    /// <summary>
    /// Everything in a character model that animates besides the skeleton: effect meshes (the plasma saw, its
    /// light streak and sparks, kinesis glow, blood), camera locators, and material tracks (texture scrolling,
    /// fades). These are keyed on the same global timeline as the clips (frame × 40 ms), so they are posed at
    /// the current clip's start frame plus its play time. Visibility tracks switch nodes on and off; the
    /// IronMonkey material track 277 scrolls the texture and 256 sets its alpha. While an upper-body clip plays
    /// (kinesis, firing), a node that its own track shows during that clip follows the upper-body clip instead,
    /// and so do the materials: that is how the kinesis glow on Isaac's hand appears.
    /// </summary>
    public sealed class ModelTimelineTracks : MonoBehaviour
    {
        private const M3gAnimationProperty TextureOffset = M3gAnimationProperty.TextureOffset;
        private static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        private readonly List<NodeEntry> _nodes = new();
        private readonly List<MaterialTrack> _materials = new();
        private CharacterAnimator _animator;
        private float _msPerFrame;

        public void Initialize(CharacterAnimator animator, float framesPerSecond)
        {
            _animator = animator;
            _msPerFrame = 1000f / Mathf.Max(1f, framesPerSecond);
        }

        private Func<float?> _clock;

        /// <summary>
        /// Driven by a clock of its own instead of a character's clip (an effect model with no skeleton, e.g. the
        /// boss's blood or its projectiles): the global timeline time to pose at, or null to leave it as it is.
        /// </summary>
        public void Initialize(Func<float?> timelineMs) => _clock = timelineMs;

        /// <summary>Where <paramref name="seconds"/> into a clip falls on its model's global timeline, or null.</summary>
        public static float? TimelineMs(AnimationDefinitions definitions, string clip, float seconds, bool loop = false)
        {
            if (definitions == null || clip == null || !definitions.TryGet(clip, out var definition)) return null;
            var length = definition.Duration;
            var played = length <= 0f ? 0f : loop || definition.Loops ? Mathf.Repeat(seconds, length) : Mathf.Clamp(seconds, 0f, length);
            return definition.StartFrame * (1000f / Mathf.Max(1f, definitions.Fps)) + played * 1000f;
        }

        /// <summary>A node's position/rotation/scale and visibility tracks.</summary>
        public void AddNode(M3gNode node, Transform target)
        {
            if (target == null || node.AnimationTracks.Count == 0) return;
            VisibilityTrack visibility = null;
            foreach (var track in node.AnimationTracks)
                if (track?.Sequence != null && track.Property == M3gAnimationProperty.Visibility)
                    visibility = new VisibilityTrack(target.gameObject, track.Sequence);
            _nodes.Add(new NodeEntry(new NodeTrackPlayer(target, node.AnimationTracks), visibility));
        }

        /// <summary>A material's texture scroll (277) and alpha (256) tracks.</summary>
        public void AddMaterial(M3gAppearance appearance, Material material)
        {
            if (material == null) return;
            foreach (var track in appearance.AnimationTracks)
            {
                if (track?.Sequence == null) continue;
                if (track.Property == TextureOffset || track.Property == M3gAnimationProperty.Alpha)
                    _materials.Add(new MaterialTrack(material, track.Property, track.Sequence));
            }
        }

        private void LateUpdate()
        {
            if (_clock != null)
            {
                var at = _clock();
                if (at == null) return;
                for (var i = 0; i < _nodes.Count; i++)
                {
                    _nodes[i].Transform.Apply(at.Value);
                    _nodes[i].Visibility?.Apply(at.Value);
                }
                for (var i = 0; i < _materials.Count; i++) _materials[i].Apply(at.Value);
                return;
            }
            if (_animator == null || _animator.Set == null) return;
            if (!TimelineMs(_animator.CurrentClip, _animator.NormalizedTime, out var timeMs)) return;
            var hasUpper = TimelineMs(_animator.CurrentUpperClip, _animator.UpperNormalizedTime, out var upperMs);

            var materialMs = timeMs;
            for (var i = 0; i < _nodes.Count; i++)
            {
                var node = _nodes[i];
                var nodeMs = timeMs;
                if (hasUpper && node.Visibility != null && node.Visibility.IsVisible(upperMs))
                {
                    nodeMs = upperMs;
                    materialMs = upperMs;
                }
                node.Transform.Apply(nodeMs);
                node.Visibility?.Apply(nodeMs);
            }
            for (var i = 0; i < _materials.Count; i++) _materials[i].Apply(materialMs);
        }

        /// <summary>Where a clip is on the model's global timeline (its start frame plus the time played).</summary>
        private bool TimelineMs(string clipName, float normalized, out float timeMs)
        {
            timeMs = 0f;
            if (clipName == null) return false;
            var clip = _animator.Set.IndexOf(clipName);
            var definition = _animator.Set.DefinitionOf(clip);
            if (definition == null) return false;
            timeMs = definition.StartFrame * _msPerFrame + Mathf.Clamp01(normalized) * _animator.Set.LengthOf(clip) * 1000f;
            return true;
        }

        private readonly struct NodeEntry
        {
            public readonly NodeTrackPlayer Transform;
            public readonly VisibilityTrack Visibility;

            public NodeEntry(NodeTrackPlayer transform, VisibilityTrack visibility)
            {
                Transform = transform;
                Visibility = visibility;
            }
        }

        private sealed class VisibilityTrack
        {
            private readonly GameObject _target;
            private readonly M3gKeyframeSequence _sequence;

            public VisibilityTrack(GameObject target, M3gKeyframeSequence sequence)
            {
                _target = target;
                _sequence = sequence;
            }

            public bool IsVisible(float timeMs) => StepValue(_sequence, timeMs, 0) >= 0.5f;

            public void Apply(float timeMs)
            {
                var visible = IsVisible(timeMs);
                if (_target.activeSelf != visible) _target.SetActive(visible);
            }
        }

        private sealed class MaterialTrack
        {
            private readonly Material _material;
            private readonly M3gAnimationProperty _property;
            private readonly M3gKeyframeSequence _sequence;
            private readonly float[] _value = new float[4];

            public MaterialTrack(Material material, M3gAnimationProperty property, M3gKeyframeSequence sequence)
            {
                _material = material;
                _property = property;
                _sequence = sequence;
            }

            public void Apply(float timeMs)
            {
                KeyframeSampler.Sample(_sequence, Mathf.Clamp(timeMs, 0f, _sequence.Duration), _value);
                if (_property == TextureOffset)
                {
                    // Texture space is upside down relative to Unity's, so V is mirrored.
                    _material.SetTextureOffset(BaseMap, new Vector2(_value[0], -_value[1]));
                }
                else
                {
                    var color = _material.GetColor(BaseColor);
                    color.a = Mathf.Clamp01(_value[0]);
                    _material.SetColor(BaseColor, color);
                }
            }
        }

        /// <summary>The value of the last keyframe at or before <paramref name="timeMs"/> (step interpolation).</summary>
        private static float StepValue(M3gKeyframeSequence sequence, float timeMs, int component)
        {
            var times = sequence.Times;
            if (times == null || times.Length == 0) return 1f;
            var index = Array.BinarySearch(times, (int)timeMs);
            if (index < 0) index = Mathf.Max(0, ~index - 1);
            return sequence.Value(Mathf.Min(index, sequence.KeyframeCount - 1), component);
        }
    }
}
