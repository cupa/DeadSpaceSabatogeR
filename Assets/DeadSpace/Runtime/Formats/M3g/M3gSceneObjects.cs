using System;
using System.Collections.Generic;
using System.Numerics;

namespace DeadSpace.Formats.M3g
{
    /// <summary>Base of every M3G object.</summary>
    public abstract class M3gObject
    {
        public abstract M3gObjectType Type { get; }

        /// <summary>Position in the file's object list (1-based; 0 is the null reference).</summary>
        public int Index { get; internal set; }

        public uint UserId { get; internal set; }

        /// <summary>Object name (user parameter 0), or null.</summary>
        public string Name { get; internal set; }

        public IReadOnlyList<M3gAnimationTrack> AnimationTracks { get; internal set; } = Array.Empty<M3gAnimationTrack>();

        /// <summary>Other user parameters (id → raw bytes). Rarely used.</summary>
        public IReadOnlyDictionary<uint, byte[]> UserParameters { get; internal set; } = EmptyParameters;

        private static readonly IReadOnlyDictionary<uint, byte[]> EmptyParameters = new Dictionary<uint, byte[]>();

        public override string ToString() => $"{Type}#{Index}{(Name != null ? " '" + Name + "'" : "")}";
    }

    public abstract class M3gTransformable : M3gObject
    {
        public bool HasComponentTransform { get; internal set; }
        public Vector3 Translation { get; internal set; }
        public Vector3 Scale { get; internal set; } = Vector3.One;

        /// <summary>Orientation as angle (degrees) around <see cref="OrientationAxis"/>.</summary>
        public float OrientationAngle { get; internal set; }
        public Vector3 OrientationAxis { get; internal set; }

        /// <summary>Additional general transform (row-major, column vectors as in JSR-184), or null.</summary>
        public Matrix4x4? GeneralTransform { get; internal set; }
    }

    public abstract class M3gNode : M3gTransformable
    {
        public bool RenderingEnabled { get; internal set; }
        public bool PickingEnabled { get; internal set; }

        /// <summary>0..1, stored as a byte.</summary>
        public float AlphaFactor { get; internal set; }
        public uint Scope { get; internal set; }

        /// <summary>Named animations attached to this node (engine extension), or null.</summary>
        public M3gAnimationGroup AnimationGroup { get; internal set; }

        public M3gGroup Parent { get; internal set; }
    }

    public class M3gGroup : M3gNode
    {
        public override M3gObjectType Type => M3gObjectType.Group;
        public IReadOnlyList<M3gNode> Children { get; internal set; } = Array.Empty<M3gNode>();
    }

    public sealed class M3gWorld : M3gGroup
    {
        public override M3gObjectType Type => M3gObjectType.World;
        public M3gCamera ActiveCamera { get; internal set; }
    }

    public sealed class M3gCamera : M3gNode
    {
        public override M3gObjectType Type => M3gObjectType.Camera;
        public M3gProjection Projection { get; internal set; }
        public Matrix4x4 ProjectionMatrix { get; internal set; }
        public float FieldOfView { get; internal set; }
        public float AspectRatio { get; internal set; }
        public float Near { get; internal set; }
        public float Far { get; internal set; }
    }

    /// <summary>
    /// Engine extension on nodes: animation targets plus named animations (e.g. "idle", "walk"),
    /// each a set of keyframe sequences, one per target.
    /// </summary>
    public sealed class M3gAnimationGroup
    {
        public IReadOnlyList<Target> Targets { get; internal set; }
        public IReadOnlyList<Animation> Animations { get; internal set; }

        public readonly struct Target
        {
            public readonly M3gAnimationProperty Property;
            public readonly M3gObject Object;

            public Target(M3gAnimationProperty property, M3gObject obj)
            {
                Property = property;
                Object = obj;
            }
        }

        public sealed class Animation
        {
            public string Name { get; internal set; }

            /// <summary>Clip length in milliseconds (sequence time units).</summary>
            public float Duration { get; internal set; }

            /// <summary>Loop (e.g. idle, run) or play once (e.g. fire, reload).</summary>
            public M3gRepeatMode RepeatMode { get; internal set; }

            /// <summary>One sequence per target (same order as <see cref="Targets"/>); entries may be null.</summary>
            public IReadOnlyList<M3gKeyframeSequence> Sequences { get; internal set; }

            /// <summary>
            /// Where the clip starts in its sequences, in milliseconds: 0 for a group's own clips; a clip cut from a
            /// model's one long timeline (its node tracks, by the frame ranges in its .bin) starts part way in.
            /// </summary>
            public float StartTime { get; internal set; }

            /// <summary>A clip cut from a model's timeline: <paramref name="durationMs"/> from <paramref name="startMs"/>.</summary>
            public static Animation FromTimeline(string name, float startMs, float durationMs, M3gRepeatMode repeat,
                IReadOnlyList<M3gKeyframeSequence> sequences) =>
                new() { Name = name, StartTime = startMs, Duration = durationMs, RepeatMode = repeat, Sequences = sequences };
        }
    }
}
