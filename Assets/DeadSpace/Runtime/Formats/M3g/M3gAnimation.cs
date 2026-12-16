namespace DeadSpace.Formats.M3g
{
    /// <summary>Keyframes for one animated property. Values are decoded to floats at load time.</summary>
    public sealed class M3gKeyframeSequence : M3gObject
    {
        public override M3gObjectType Type => M3gObjectType.KeyframeSequence;
        public M3gInterpolation Interpolation { get; internal set; }
        public M3gRepeatMode RepeatMode { get; internal set; }
        public int Duration { get; internal set; }
        public int ValidRangeFirst { get; internal set; }
        public int ValidRangeLast { get; internal set; }
        public int ComponentCount { get; internal set; }
        public int KeyframeCount { get; internal set; }

        /// <summary>Keyframe times (in sequence time units).</summary>
        public int[] Times { get; internal set; }

        /// <summary>KeyframeCount * ComponentCount values.</summary>
        public float[] Values { get; internal set; }

        public float Value(int keyframe, int component) => Values[keyframe * ComponentCount + component];
    }

    public sealed class M3gAnimationTrack : M3gObject
    {
        public override M3gObjectType Type => M3gObjectType.AnimationTrack;
        public M3gKeyframeSequence Sequence { get; internal set; }
        public M3gAnimationController Controller { get; internal set; }
        public M3gAnimationProperty Property { get; internal set; }
    }

    public sealed class M3gAnimationController : M3gObject
    {
        public override M3gObjectType Type => M3gObjectType.AnimationController;
        public float Speed { get; internal set; }
        public float Weight { get; internal set; }
        public int ActiveIntervalStart { get; internal set; }
        public int ActiveIntervalEnd { get; internal set; }
        public float ReferenceSequenceTime { get; internal set; }
        public int ReferenceWorldTime { get; internal set; }
    }

    public sealed class M3gHeader : M3gObject
    {
        public override M3gObjectType Type => M3gObjectType.Header;
        public int VersionMajor { get; internal set; }
        public int VersionMinor { get; internal set; }
        public bool HasExternalReferences { get; internal set; }
        public string AuthoringInfo { get; internal set; }
    }
}
