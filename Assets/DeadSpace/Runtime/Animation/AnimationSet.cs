using System;
using System.Collections.Generic;
using DeadSpace.Formats.Binx;
using DeadSpace.Formats.M3g;
using DeadSpace.Import;
using UnityEngine;

namespace DeadSpace.Animation
{
    /// <summary>
    /// A model's named clips bound to the transforms they drive. Built once per model instance from the
    /// engine's AnimationGroup: a list of (property, node) targets and, per clip, one keyframe sequence per target.
    /// Optionally carries the model's animation definitions (.bin): per-clip triggers and windows.
    /// </summary>
    public sealed class AnimationSet
    {
        private readonly Dictionary<string, int> _clipIndex = new(StringComparer.Ordinal);
        private AnimationDefinition[] _definitions;

        internal readonly Target[] Targets;
        internal M3gAnimationGroup.Animation[] Clips;

        public AnimationSet(M3gAnimationGroup group, ModelInstance model, AnimationDefinitions definitions = null)
        {
            // A model whose group names no clips (the swarm) keeps its motion in its bones' own tracks on one long
            // timeline; its .bin's frame ranges cut that into clips. The iPad's HD swarm (published_ipad2) doesn't even
            // list those bones in its group: the tracks hang off the bones alone, and the engine animates them there.
            if (group.Animations.Count == 0 && group.Targets.Count == 0 && definitions != null)
            {
                var tracks = new List<(M3gAnimationProperty property, M3gNode node, M3gKeyframeSequence sequence)>();
                foreach (var node in model.Nodes)
                {
                    // The offset locator's track is the clips' travel (RootMotion), not a pose.
                    if (node.Name == "locator_offset") continue;
                    foreach (var track in node.AnimationTracks)
                        if (track?.Sequence != null) tracks.Add((track.Property, node, track.Sequence));
                }
                Targets = new Target[tracks.Count];
                var sequences = new M3gKeyframeSequence[tracks.Count];
                for (var i = 0; i < tracks.Count; i++)
                {
                    Targets[i] = new Target(tracks[i].property, model[tracks[i].node]);
                    sequences[i] = tracks[i].sequence;
                }
                BuildClips(definitions, sequences);
                return;
            }

            Targets = new Target[group.Targets.Count];
            for (var i = 0; i < Targets.Length; i++)
            {
                var source = group.Targets[i];
                Targets[i] = new Target(source.Property, source.Object is M3gNode node ? model[node] : null);
            }

            if (group.Animations.Count == 0 && definitions != null)
            {
                BuildFromTimeline(group, definitions);
                return;
            }

            Clips = new M3gAnimationGroup.Animation[group.Animations.Count];
            _definitions = new AnimationDefinition[Clips.Length];
            for (var i = 0; i < Clips.Length; i++)
            {
                Clips[i] = group.Animations[i];
                _clipIndex.TryAdd(Clips[i].Name, i);
                if (definitions != null && definitions.TryGet(Clips[i].Name, out var definition)) _definitions[i] = definition;
            }
        }

        private void BuildFromTimeline(M3gAnimationGroup group, AnimationDefinitions definitions)
        {
            var sequences = new M3gKeyframeSequence[group.Targets.Count];
            for (var i = 0; i < sequences.Length; i++)
            {
                var target = group.Targets[i];
                if (target.Object == null) continue;
                foreach (var track in target.Object.AnimationTracks)
                    if (track?.Sequence != null && track.Property == target.Property) sequences[i] = track.Sequence;
            }
            BuildClips(definitions, sequences);
        }

        private void BuildClips(AnimationDefinitions definitions, M3gKeyframeSequence[] sequences)
        {
            var clips = new List<M3gAnimationGroup.Animation>();
            var defs = new List<AnimationDefinition>();
            foreach (var definition in definitions.Clips)
            {
                var repeat = definition.Loops ? M3gRepeatMode.Loop : M3gRepeatMode.Constant;
                clips.Add(M3gAnimationGroup.Animation.FromTimeline(definition.Name, definition.StartTime * 1000f,
                    definition.Duration * 1000f, repeat, sequences));
                defs.Add(definition);
            }
            Clips = clips.ToArray();
            _definitions = defs.ToArray();
            for (var i = 0; i < Clips.Length; i++) _clipIndex.TryAdd(Clips[i].Name, i);
        }

        /// <summary>The clip's triggers and windows, or null if the model has no definition for it.</summary>
        public AnimationDefinition DefinitionOf(int clip) => clip >= 0 && clip < _definitions.Length ? _definitions[clip] : null;

        public int ClipCount => Clips.Length;

        /// <summary>Clip index by name (e.g. "AC_IDLE_PLASMACUTTER"), or -1.</summary>
        public int IndexOf(string clip) => clip != null && _clipIndex.TryGetValue(clip, out var i) ? i : -1;

        public string NameOf(int clip) => Clips[clip].Name;

        /// <summary>Clip length in seconds.</summary>
        public float LengthOf(int clip) => Clips[clip].Duration / 1000f;

        public bool Loops(int clip) => Clips[clip].RepeatMode == M3gRepeatMode.Loop;

        internal readonly struct Target
        {
            public readonly M3gAnimationProperty Property;
            public readonly Transform Transform;

            public Target(M3gAnimationProperty property, Transform transform)
            {
                Property = property;
                Transform = transform;
            }
        }
    }
}
