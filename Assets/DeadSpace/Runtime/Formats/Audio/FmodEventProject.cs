using System;
using System.Collections.Generic;
using System.Text;
using DeadSpace.Formats.Common;

namespace DeadSpace.Formats.Audio
{
    /// <summary>One wave a sound definition can play: its bank (sounds/&lt;bank&gt;.fsb) and its index in it.</summary>
    public readonly struct FmodWave
    {
        public readonly string Bank;
        public readonly int Index;
        public readonly string File;

        public FmodWave(string bank, int index, string file)
        {
            Bank = bank;
            Index = index;
            File = file;
        }
    }

    /// <summary>
    /// The iOS release's FMOD Designer 4 project (sounds/deadspace.fev with its listing deadspace.txt), read into the
    /// same shape as the Android release's sound table: events named "deadspace/&lt;group&gt;/&lt;event&gt;", each a set of
    /// waves to pick from, a conversation being a chain of parts.
    /// <para>Layout as far as it is needed. Events, in the order the listing names them, are stored as their leaf name
    /// (u32 length incl. NUL, text), preceded by a u32 kind: 0x10 a simple event, 0x08 a multi-track one. 0x94 bytes
    /// after the name a simple event has u32 count then u16 sound definition; a multi-track one has u32 layer count,
    /// then per layer u16 flags, i16 parameter, u16, u16 sound count, u16 envelope count and 58-byte sound instances
    /// (u16 sound definition, f32 start, f32 length, ...). Instances along one layer are a sequence (lines of a
    /// conversation); further layers sound together with the first, and only the first is taken. The sound
    /// definitions follow the events: u32 count, then each: name, u32 play mode, u32 wave count, waves (u32 type 0,
    /// u32 weight, file name, bank name, u32 index in the bank, u32 length in ms).</para>
    /// </summary>
    public sealed class FmodEventProject
    {
        public const string EventFilePath = "sounds/deadspace.fev";
        public const string ListingPath = "sounds/deadspace.txt";
        public const string EventPrefix = "deadspace";

        private const int SimpleEvent = 0x10;
        private const int MultiTrackEvent = 0x08;
        private const int EventBodyOffset = 0x94;
        private const int InstanceSize = 58;

        private readonly byte[] _data;
        private readonly List<(string Name, List<FmodWave> Waves)> _definitions = new();

        /// <summary>Events by game name ("deadspace/plasma_cutter/fire"): the sound definitions they play, in order.</summary>
        public IReadOnlyDictionary<string, IReadOnlyList<int>> Events => _events;

        private readonly Dictionary<string, IReadOnlyList<int>> _events = new(StringComparer.Ordinal);

        /// <summary>Music cues the listing names ("amb_fan").</summary>
        public IReadOnlyList<string> MusicCues => _cues;

        private readonly List<string> _cues = new();

        public FmodEventProject(byte[] fev, string listing)
        {
            _data = fev ?? throw new ArgumentNullException(nameof(fev));
            if (fev.Length < 4 || Encoding.ASCII.GetString(fev, 0, 4) != "FEV1") throw new FormatException("Not an FMOD event file.");
            var definitionsAt = FindDefinitions();
            ReadDefinitions(definitionsAt);
            ReadEvents(EventNames(listing), definitionsAt);
            var inCues = false;
            foreach (var raw in listing.Split('\n'))
            {
                var line = raw.Trim();
                if (line.StartsWith("# Music Cues", StringComparison.Ordinal)) inCues = true;
                else if (line.StartsWith("# Music Parameters", StringComparison.Ordinal)) inCues = false;
                else if (inCues && line.StartsWith("Name", StringComparison.Ordinal))
                {
                    var colon = line.IndexOf(':');
                    if (colon > 0) _cues.Add(line.Substring(colon + 1).Trim());
                }
            }
        }

        public int DefinitionCount => _definitions.Count;

        public string DefinitionName(int index) => _definitions[index].Name;

        public IReadOnlyList<FmodWave> WavesOf(int definition) =>
            definition >= 0 && definition < _definitions.Count ? _definitions[definition].Waves : Array.Empty<FmodWave>();

        /// <summary>The event names the listing gives, in file order ("/plasma_cutter/fire"), groups left out.</summary>
        private static List<string> EventNames(string listing)
        {
            var names = new List<string>();
            var inEvents = false;
            foreach (var raw in listing.Split('\n'))
            {
                var line = raw.Trim();
                if (line.StartsWith("# Events", StringComparison.Ordinal)) inEvents = true;
                else if (line.StartsWith("# ", StringComparison.Ordinal) && line.Length > 2 && inEvents && !line.StartsWith("# Events", StringComparison.Ordinal)) inEvents = false;
                if (!inEvents || !line.StartsWith("Name", StringComparison.Ordinal)) continue;
                var colon = line.IndexOf(':');
                if (colon < 0) continue;
                var name = line.Substring(colon + 1).Trim();
                if (name.StartsWith("/", StringComparison.Ordinal) && name.IndexOf('/', 1) > 0) names.Add(name);
            }
            return names;
        }

        /// <summary>The sound definitions start with "/weapons/corer/beam_loop"-like names after the event tree: the first
        /// length-prefixed "/..." string whose record parses as a definition, preceded by the count.</summary>
        private int FindDefinitions()
        {
            for (var p = 8; p + 12 < _data.Length; p++)
            {
                var length = BitConverter.ToInt32(_data, p);
                if (length < 3 || length > 200 || p + 4 + length > _data.Length || _data[p + 4] != (byte)'/') continue;
                if (_data[p + 3 + length] != 0) continue;
                var count = BitConverter.ToInt32(_data, p - 4);
                if (count <= 0 || count > 10000) continue;
                if (TryReadDefinitions(p - 4, out _)) return p - 4;
            }
            throw new FormatException("FMOD event file: sound definitions not found.");
        }

        private bool TryReadDefinitions(int at, out List<(string, List<FmodWave>)> list)
        {
            list = new List<(string, List<FmodWave>)>();
            try
            {
                var r = new ByteReader(_data) { Position = at };
                var count = r.I32();
                for (var i = 0; i < count; i++)
                {
                    var name = Str(r);
                    if (!name.StartsWith("/", StringComparison.Ordinal)) return false;
                    r.I32(); // play mode
                    var waves = r.I32();
                    if (waves < 0 || waves > 256) return false;
                    var list2 = new List<FmodWave>(waves);
                    for (var w = 0; w < waves; w++)
                    {
                        if (r.I32() != 0) return false; // only wave tables
                        r.I32(); // weight
                        var file = Str(r);
                        var bank = Str(r);
                        var index = r.I32();
                        r.I32(); // length ms
                        list2.Add(new FmodWave(bank, index, file));
                    }
                    list.Add((name, list2));
                }
                return true;
            }
            catch (FormatException) { return false; }
            catch (ArgumentException) { return false; }
        }

        private void ReadDefinitions(int at)
        {
            TryReadDefinitions(at, out var list);
            foreach (var d in list) _definitions.Add(d);
        }

        private void ReadEvents(List<string> names, int end)
        {
            var cursor = 0;
            var sequence = new List<(float Start, int Definition)>();
            foreach (var name in names)
            {
                var leaf = Encoding.ASCII.GetBytes(name.Substring(name.LastIndexOf('/') + 1));
                var at = Find(leaf, cursor, end);
                while (at >= 0)
                {
                    var kind = BitConverter.ToInt32(_data, at - 4);
                    if (kind == SimpleEvent || kind == MultiTrackEvent) break;
                    at = Find(leaf, at + 1, end);
                }
                if (at < 0) continue;
                var bodyAt = at + 4 + leaf.Length + 1;
                cursor = bodyAt;
                var r = new ByteReader(_data) { Position = bodyAt + EventBodyOffset };
                var played = new List<int>();
                if (BitConverter.ToInt32(_data, at - 4) == SimpleEvent)
                {
                    if (r.I32() > 0) played.Add(r.U16());
                }
                else
                {
                    var layers = r.I32();
                    if (layers > 0)
                    {
                        r.U16(); // flags
                        r.I16(); // parameter
                        r.U16();
                        int sounds = r.U16();
                        r.U16(); // envelopes
                        sequence.Clear();
                        for (var i = 0; i < sounds && i < 64; i++)
                        {
                            var start = r.Position;
                            int definition = r.U16();
                            var t = r.F32();
                            sequence.Add((t, definition));
                            r.Position = start + InstanceSize;
                        }
                        sequence.Sort((a, b) => a.Start.CompareTo(b.Start));
                        foreach (var s in sequence) played.Add(s.Definition);
                    }
                }
                played.RemoveAll(d => d < 0 || d >= _definitions.Count);
                if (played.Count > 0) _events[EventPrefix + name] = played;
            }
        }

        /// <summary>Position of the length prefix of a NUL-terminated name, searching from <paramref name="from"/> up to <paramref name="end"/>.</summary>
        private int Find(byte[] leaf, int from, int end)
        {
            var length = leaf.Length + 1;
            for (var p = Math.Max(4, from); p + 4 + length <= end; p++)
            {
                if (_data[p] != (byte)length || _data[p + 1] != 0 || _data[p + 2] != 0 || _data[p + 3] != 0) continue;
                var match = _data[p + 4 + leaf.Length] == 0;
                for (var i = 0; match && i < leaf.Length; i++) match = _data[p + 4 + i] == leaf[i];
                if (match) return p;
            }
            return -1;
        }

        private static string Str(ByteReader r)
        {
            var length = r.I32();
            if (length < 0 || length > r.Remaining) throw new FormatException("Bad string.");
            var s = Encoding.ASCII.GetString(r.Buffer, r.Position, Math.Max(0, length - 1));
            r.Skip(length);
            return s;
        }
    }
}
