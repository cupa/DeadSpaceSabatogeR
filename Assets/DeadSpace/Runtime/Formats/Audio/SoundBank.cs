using System;
using System.Collections.Generic;
using DeadSpace.Formats.Common;

namespace DeadSpace.Formats.Audio
{
    /// <summary>One named sound event, e.g. "deadspace/corer/reload_1".</summary>
    public sealed class SoundDefinition
    {
        /// <summary>Event name the game plays sounds by.</summary>
        public string Name { get; }

        /// <summary>Event to play when this one finishes (chains such as reload_1 → reload_2), or empty.</summary>
        public string NextSound { get; }

        /// <summary>Raw type value from the table (meaning not yet mapped).</summary>
        public int Type { get; }

        /// <summary>Raw mode value from the table (meaning not yet mapped).</summary>
        public int Mode { get; }

        /// <summary>Distance at which attenuation starts, in world units.</summary>
        public float MinRange { get; }

        /// <summary>Distance at which the sound becomes inaudible, in world units.</summary>
        public float MaxRange { get; }

        /// <summary>Stream files (.sps) relative to the sounds folder; several means a random pick per play.</summary>
        public IReadOnlyList<string> Files { get; }

        internal SoundDefinition(string name, string nextSound, int type, int mode, float minRange, float maxRange,
            IReadOnlyList<string> files)
        {
            Name = name;
            NextSound = nextSound;
            Type = type;
            Mode = mode;
            MinRange = minRange;
            MaxRange = maxRange;
            Files = files;
        }

        public override string ToString() => $"{Name} ({Files.Count} file(s), range {MinRange}-{MaxRange})";
    }

    /// <summary>
    /// The sound event table (sounds/soundBase.sb). Little-endian records until end of file:
    /// name, next sound (both length-prefixed, NUL-terminated), type, mode, min range, max range (u32 each),
    /// then a count of length-prefixed file paths ("../sfx/…/x.sps", relative to a folder inside sounds/).
    /// </summary>
    public sealed class SoundBank
    {
        public const string Path = "sounds/soundBase.sb";

        private readonly Dictionary<string, SoundDefinition> _byName = new(StringComparer.Ordinal);

        public IReadOnlyList<SoundDefinition> Sounds { get; }

        /// <summary>A file path for one wave of an FMOD bank: "fsb:&lt;bank&gt;/&lt;index&gt;" (sounds/&lt;bank&gt;.fsb).</summary>
        public const string FsbScheme = "fsb:";

        /// <summary>A file path for an FMOD bank wave by its name: "fsbname:&lt;bank&gt;/&lt;wave name&gt;".</summary>
        public const string FsbNameScheme = "fsbname:";

        private SoundBank(List<SoundDefinition> sounds)
        {
            Sounds = sounds;
            foreach (var s in sounds) _byName[s.Name] = s;
        }

        /// <summary>
        /// The Android table (or none) with the iOS release's FMOD events it lacks added: the Heavy Pulse Rifle's and
        /// Survival's sounds, or every sound when only the iOS release was given. A conversation (one event playing
        /// several lines in turn) becomes a chain "name", "name#2"... like the Android table's own chains. Type and
        /// mode are not in the FMOD project (the Android table had its own); they follow the Android table's rules by
        /// group (<see cref="FmodSoundRules"/>).
        /// </summary>
        public static SoundBank WithFmodEvents(SoundBank android, FmodEventProject fmod)
        {
            var sounds = new List<SoundDefinition>(android?.Sounds ?? Array.Empty<SoundDefinition>());
            var have = new HashSet<string>(StringComparer.Ordinal);
            foreach (var s in sounds) have.Add(s.Name);
            if (fmod != null)
            {
                foreach (var pair in fmod.Events)
                {
                    if (have.Contains(pair.Key)) continue;
                    var (type, mode) = FmodSoundRules.TypeAndMode(pair.Key);
                    for (var part = 0; part < pair.Value.Count; part++)
                    {
                        var name = part == 0 ? pair.Key : pair.Key + "#" + (part + 1);
                        var next = part + 1 < pair.Value.Count ? pair.Key + "#" + (part + 2) : string.Empty;
                        var files = new List<string>();
                        foreach (var wave in fmod.WavesOf(pair.Value[part])) files.Add(FsbScheme + wave.Bank + "/" + wave.Index);
                        sounds.Add(new SoundDefinition(name, next, type, mode, 5, 30, files));
                        have.Add(name);
                    }
                }
                foreach (var cue in fmod.MusicCues)
                {
                    if (have.Contains(cue)) continue;
                    var tracks = FmodSoundRules.MusicTracks(cue);
                    if (tracks.Length == 0) continue;
                    var files = new List<string>();
                    foreach (var t in tracks) files.Add(FsbNameScheme + "music/" + t);
                    sounds.Add(new SoundDefinition(cue, string.Empty, 0, 1, 5, 30, files));
                    have.Add(cue);
                }
            }
            return new SoundBank(sounds);
        }

        public SoundBank(byte[] data)
        {
            var reader = new ByteReader(data);
            var sounds = new List<SoundDefinition>();
            while (reader.Remaining > 0)
            {
                var name = LengthPrefixedString(reader);
                var next = LengthPrefixedString(reader);
                var type = reader.I32();
                var mode = reader.I32();
                var minRange = reader.U32();
                var maxRange = reader.U32();
                var fileCount = reader.I32();
                if (fileCount < 0 || fileCount > 1024) throw new FormatException($"Sound '{name}' has {fileCount} files.");

                var files = new string[fileCount];
                for (var i = 0; i < fileCount; i++) files[i] = ResolveFile(LengthPrefixedString(reader));

                var sound = new SoundDefinition(name, next, type, mode, minRange, maxRange, files);
                sounds.Add(sound);
                _byName[name] = sound;
            }
            Sounds = sounds;
        }

        public bool TryGet(string name, out SoundDefinition sound) => _byName.TryGetValue(name, out sound);

        /// <summary>"../sfx/weapons/x.sps" → "sounds/sfx/weapons/x.sps" (game-data path).</summary>
        public static string ResolveFile(string path)
        {
            var normalized = path.Replace('\\', '/');
            while (normalized.StartsWith("../", StringComparison.Ordinal)) normalized = normalized.Substring(3);
            return "sounds/" + normalized.TrimStart('/');
        }

        private static string LengthPrefixedString(ByteReader reader)
        {
            var length = reader.I32();
            if (length < 0 || length > reader.Remaining) throw new FormatException($"Bad string length {length} at {reader.Position - 4}.");
            if (length == 0) return string.Empty;
            var text = System.Text.Encoding.UTF8.GetString(reader.Buffer, reader.Position, length);
            reader.Skip(length);
            return text.TrimEnd('\0');
        }
    }
}
