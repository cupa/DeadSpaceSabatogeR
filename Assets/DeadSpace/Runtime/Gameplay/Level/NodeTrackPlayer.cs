using System;
using System.Collections.Generic;
using DeadSpace.Animation;
using DeadSpace.Formats.M3g;
using DeadSpace.Import;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// Plays the keyframe tracks an M3G node carries directly (doors, lifts, holograms: the scene's
    /// M3GAnimatorComponent) on the Transform built for that node. Time is in the tracks' milliseconds.
    /// </summary>
    public sealed class NodeTrackPlayer
    {
        private readonly Transform _target;
        private readonly M3gAnimationTrack[] _tracks;

        public Transform Target => _target;

        /// <summary>
        /// Visibility tracks switch the node (and what hangs under it) on and off as well; off by default, since most
        /// callers pose only the transform.
        /// </summary>
        public bool ApplyVisibility { get; set; }

        /// <summary>Longest track, in milliseconds.</summary>
        public float Duration { get; }

        public NodeTrackPlayer(Transform target, IReadOnlyList<M3gAnimationTrack> tracks)
        {
            _target = target;
            _tracks = new M3gAnimationTrack[tracks.Count];
            for (var i = 0; i < _tracks.Length; i++)
            {
                _tracks[i] = tracks[i];
                if (tracks[i]?.Sequence != null) Duration = Mathf.Max(Duration, tracks[i].Sequence.Duration);
            }
        }

        private static float StepValue(M3gKeyframeSequence sequence, float timeMs)
        {
            var times = sequence.Times;
            if (times == null || times.Length == 0) return 1f;
            var index = Array.BinarySearch(times, (int)timeMs);
            if (index < 0) index = Mathf.Max(0, ~index - 1);
            return sequence.Value(Mathf.Min(index, sequence.KeyframeCount - 1), 0);
        }

        /// <summary>A player for the node a scene GroupComponent names, or null if it has no tracks.</summary>
        public static NodeTrackPlayer ForGroup(M3gAssetCache models, string fileName, string groupName, Transform target)
        {
            if (string.IsNullOrEmpty(fileName) || string.IsNullOrEmpty(groupName)) return null;
            var node = models.FindNode(fileName, groupName);
            return node != null && node.AnimationTracks.Count > 0 ? new NodeTrackPlayer(target, node.AnimationTracks) : null;
        }

        /// <summary>Poses the target at <paramref name="timeMs"/> (clamped to the tracks).</summary>
        public void Apply(float timeMs)
        {
            Span<float> value = stackalloc float[4];
            foreach (var track in _tracks)
            {
                var sequence = track?.Sequence;
                if (sequence == null) continue;
                KeyframeSampler.Sample(sequence, Mathf.Clamp(timeMs, 0f, sequence.Duration), value);
                switch (track.Property)
                {
                    case M3gAnimationProperty.Translation:
                        _target.localPosition = CoordinateSystem.Position(value[0], value[1], value[2]);
                        break;
                    case M3gAnimationProperty.Orientation:
                        _target.localRotation = CoordinateSystem.Rotation(value[0], value[1], value[2], value[3]);
                        break;
                    case M3gAnimationProperty.Scale:
                        _target.localScale = sequence.ComponentCount >= 3 ? new Vector3(value[0], value[1], value[2]) : Vector3.one * value[0];
                        break;
                    case M3gAnimationProperty.Visibility when ApplyVisibility:
                        // A step track: the last key at or before the time.
                        var shown = StepValue(sequence, Mathf.Clamp(timeMs, 0f, sequence.Duration)) >= 0.5f;
                        if (_target.gameObject.activeSelf != shown) _target.gameObject.SetActive(shown);
                        break;
                }
            }
        }
    }
}
