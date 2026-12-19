using System;
using DeadSpace.Formats.Binx;
using DeadSpace.Formats.M3g;

namespace DeadSpace.Animation
{
    /// <summary>
    /// The travel of clips authored in place ("useOffset" in the model's clip definitions): a node of the model
    /// ("locator_offset") carries it as one translation track over the model's whole timeline. The game moves the
    /// character by that node's per-frame change (AnimPlayer3D::updateOffset), e.g. the slasher's scurry run.
    /// </summary>
    public sealed class RootMotion
    {
        private readonly M3gKeyframeSequence _track;
        private readonly float[] _sample = new float[4];

        private RootMotion(M3gKeyframeSequence track) => _track = track;

        /// <summary>The model's offset node track, or null if the model has none.</summary>
        public static RootMotion Find(M3gNode root, string nodeName)
        {
            var node = FindNode(root, nodeName);
            if (node == null) return null;
            foreach (var track in node.AnimationTracks)
                if (track.Property == M3gAnimationProperty.Translation && track.Sequence is { ComponentCount: >= 3 })
                    return new RootMotion(track.Sequence);
            return null;
        }

        /// <summary>
        /// Metres the clip carries the character forward (along the model's facing) from its start to
        /// <paramref name="seconds"/> into it. Looping clips keep adding a full lap's travel per lap.
        /// </summary>
        public float Forward(AnimationDefinition clip, float seconds)
        {
            if (clip == null || !clip.UseOffset || clip.Duration <= 0f) return 0f;
            var laps = clip.Loops ? (float)Math.Floor(seconds / clip.Duration) : 0f;
            var within = clip.Loops ? seconds - laps * clip.Duration : Math.Min(seconds, clip.Duration);
            var start = Z(clip.StartTime);
            return laps * (Z(clip.StartTime + clip.Duration) - start) + Z(clip.StartTime + Math.Max(0f, within)) - start;
        }

        /// <summary>
        /// Metres the clip carries the character sideways (along the model's own x axis) from its start to
        /// <paramref name="seconds"/> into it, e.g. a strafe. Looping clips add a full lap's travel per lap.
        /// </summary>
        public float Sideways(AnimationDefinition clip, float seconds)
        {
            if (clip == null || !clip.UseOffset || clip.Duration <= 0f) return 0f;
            var laps = clip.Loops ? (float)Math.Floor(seconds / clip.Duration) : 0f;
            var within = clip.Loops ? seconds - laps * clip.Duration : Math.Min(seconds, clip.Duration);
            var start = Axis(clip.StartTime, 0);
            return laps * (Axis(clip.StartTime + clip.Duration, 0) - start) + Axis(clip.StartTime + Math.Max(0f, within), 0) - start;
        }

        private float Z(float seconds) => Axis(seconds, 2);

        private float Axis(float seconds, int axis)
        {
            KeyframeSampler.Sample(_track, seconds * 1000f, _sample);
            return _sample[axis];
        }

        private static M3gNode FindNode(M3gNode node, string name)
        {
            if (node == null) return null;
            if (node.Name == name) return node;
            if (node is M3gSkinnedMesh skin && FindNode(skin.Skeleton, name) is { } inSkeleton) return inSkeleton;
            if (node is M3gGroup group)
                foreach (var child in group.Children)
                    if (FindNode(child, name) is { } found) return found;
            return null;
        }
    }
}
