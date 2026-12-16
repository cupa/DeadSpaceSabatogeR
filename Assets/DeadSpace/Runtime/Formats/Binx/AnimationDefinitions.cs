using System;
using System.Collections.Generic;

namespace DeadSpace.Formats.Binx
{
    /// <summary>A named moment in a clip, e.g. "footstep", "reload", "deal_damage:75".</summary>
    public readonly struct AnimationTrigger
    {
        public readonly string Id;

        /// <summary>Seconds from the start of the clip.</summary>
        public readonly float Time;

        public AnimationTrigger(string id, float time)
        {
            Id = id;
            Time = time;
        }
    }

    /// <summary>A named span of a clip, e.g. "deal_damage" (attack can hit), "hide_weapon", "show_beam".</summary>
    public readonly struct AnimationWindow
    {
        public readonly string Id;

        /// <summary>Seconds from the start of the clip.</summary>
        public readonly float Start;
        public readonly float End;

        public AnimationWindow(string id, float start, float end)
        {
            Id = id;
            Start = start;
            End = end;
        }

        public bool Contains(float time) => time >= Start && time <= End;
    }

    /// <summary>One clip's definition from a model's .bin file ("channel" records).</summary>
    public sealed class AnimationDefinition
    {
        /// <summary>Clip name as used by the M3G animation group, e.g. "AC_WALK_PLASMACUTTER".</summary>
        public string Name { get; }
        public int StartFrame { get; }
        public int EndFrame { get; }

        /// <summary>Where the clip starts on the model's shared timeline, in seconds (StartFrame at the frame rate).</summary>
        public float StartTime { get; }

        /// <summary>Clip length in seconds (frame range at the model's frame rate).</summary>
        public float Duration { get; }

        public bool Loops { get; }

        /// <summary>Cross-fade into this clip, in seconds.</summary>
        public float BlendTime { get; }

        /// <summary>Start without blending from the previous pose.</summary>
        public bool BlendSnap { get; }

        /// <summary>The clip moves the character (root motion) rather than playing in place.</summary>
        public bool UseOffset { get; }

        public IReadOnlyList<AnimationTrigger> Triggers { get; }
        public IReadOnlyList<AnimationWindow> Windows { get; }

        internal AnimationDefinition(string name, int startFrame, int endFrame, float fps, bool loops, float blendTime,
            bool blendSnap, bool useOffset, AnimationTrigger[] triggers, AnimationWindow[] windows)
        {
            Name = name;
            StartFrame = startFrame;
            EndFrame = endFrame;
            StartTime = startFrame / fps;
            Duration = (endFrame - startFrame) / fps;
            Loops = loops;
            BlendTime = blendTime;
            BlendSnap = blendSnap;
            UseOffset = useOffset;
            Triggers = triggers;
            Windows = windows;
        }

        public bool TryGetTrigger(string id, out AnimationTrigger trigger)
        {
            foreach (var t in Triggers)
            {
                if (t.Id != id) continue;
                trigger = t;
                return true;
            }
            trigger = default;
            return false;
        }

        public bool TryGetWindow(string id, out AnimationWindow window)
        {
            foreach (var w in Windows)
            {
                if (w.Id != id) continue;
                window = w;
                return true;
            }
            window = default;
            return false;
        }
    }

    /// <summary>
    /// A model's animation definitions (models/x.bin, alongside x.m3g): frame rate, per-clip frame ranges, blend
    /// settings, triggers and windows. Record tree: root → model (fps, blended) → channel* / exclude*;
    /// channel → trigger (id, atframe) / window (id, startframe, endframe). Frames are on the model's timeline.
    /// </summary>
    public sealed class AnimationDefinitions
    {
        private const string ClipPrefix = "AC_";

        private readonly Dictionary<string, AnimationDefinition> _byName = new(StringComparer.Ordinal);

        public float Fps { get; }
        public bool Blended { get; }

        /// <summary>Bones excluded from animation ("exclude" records).</summary>
        public IReadOnlyList<string> Excludes { get; }

        public IEnumerable<AnimationDefinition> Clips => _byName.Values;

        public AnimationDefinitions(BinxDocument document)
        {
            var root = document.Root();
            if (!root.IsValid) throw new FormatException("Animation data has no 'data' root.");
            var model = root.Child(0);
            if (model.TypeName != "model") throw new FormatException($"Expected a 'model' record, found '{model.TypeName}'.");

            Fps = model.GetFloat("fps", 25f);
            if (Fps <= 0) Fps = 25f;
            Blended = model.GetBool("blended");

            var excludes = new List<string>();
            for (var i = 0; i < model.ChildCount; i++)
            {
                var child = model.Child(i);
                switch (child.TypeName)
                {
                    case "exclude":
                        excludes.Add(child.GetString("id"));
                        break;
                    case "channel":
                        var clip = ReadChannel(child);
                        _byName[clip.Name] = clip;
                        break;
                }
            }
            Excludes = excludes;
        }

        public bool TryGet(string clipName, out AnimationDefinition definition) => _byName.TryGetValue(clipName, out definition);

        private AnimationDefinition ReadChannel(BinxRecord channel)
        {
            var id = channel.GetString("id");
            var name = id.StartsWith(ClipPrefix, StringComparison.Ordinal) ? id : ClipPrefix + id;
            var start = channel.GetInt("startframe");

            var triggers = new List<AnimationTrigger>();
            var windows = new List<AnimationWindow>();
            for (var i = 0; i < channel.ChildCount; i++)
            {
                var child = channel.Child(i);
                if (child.TypeName == "trigger")
                    triggers.Add(new AnimationTrigger(child.GetString("id"), (child.GetInt("atframe") - start) / Fps));
                else if (child.TypeName == "window")
                    windows.Add(new AnimationWindow(child.GetString("id"),
                        (child.GetInt("startframe") - start) / Fps, (child.GetInt("endframe") - start) / Fps));
            }
            triggers.Sort((a, b) => a.Time.CompareTo(b.Time));

            return new AnimationDefinition(name, start, channel.GetInt("endframe"), Fps, channel.GetBool("loop"),
                channel.GetInt("blendTime") / 1000f, channel.GetBool("blendSnap"), channel.GetBool("useOffset"),
                triggers.ToArray(), windows.ToArray());
        }
    }
}
