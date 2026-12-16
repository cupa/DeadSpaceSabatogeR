using System;
using System.Collections.Generic;
using System.Text;
using DeadSpace.Formats.Common;

namespace DeadSpace.Formats.Audio
{
    /// <summary>One wave in an FMOD sample bank.</summary>
    public readonly struct FsbSample
    {
        public readonly string Name;
        public readonly int SampleCount;
        public readonly int Channels;
        public readonly int SampleRate;
        /// <summary>Byte offset of the sample data in the bank file.</summary>
        public readonly int DataOffset;

        public FsbSample(string name, int sampleCount, int channels, int sampleRate, int dataOffset)
        {
            Name = name;
            SampleCount = sampleCount;
            Channels = channels;
            SampleRate = sampleRate;
            DataOffset = dataOffset;
        }

        public float Seconds => SampleRate > 0 ? SampleCount / (float)SampleRate : 0f;
    }

    /// <summary>
    /// An FMOD 4 sample bank (FSB4, the iOS release's sounds/*.fsb). Header: "FSB4", sample count, sample header
    /// bytes, data bytes, version, mode, 8 reserved, 16 hash (48 bytes). Each sample header starts with its own size:
    /// name (30 chars), sample count, data bytes, loop start/end, mode, default frequency, volume, pan, priority,
    /// channels... The data follows the headers, each sample's padded to 32 bytes. Dead Space's banks hold plain
    /// 16-bit little-endian PCM (mode 0x10), interleaved when stereo.
    /// </summary>
    public sealed class FsbBank
    {
        private const int HeaderSize = 48;
        private const int Pcm16Mode = 0x10;
        private const int DataAlignment = 32;

        private readonly byte[] _data;
        private readonly List<FsbSample> _samples = new();

        public IReadOnlyList<FsbSample> Samples => _samples;

        public FsbBank(byte[] data)
        {
            _data = data ?? throw new ArgumentNullException(nameof(data));
            if (data.Length < HeaderSize || Encoding.ASCII.GetString(data, 0, 4) != "FSB4")
                throw new FormatException("Not an FSB4 sample bank.");
            var r = new ByteReader(data);
            r.Position = 4;
            var count = r.I32();
            var headerBytes = r.I32();
            r.I32(); // data bytes
            r.I32(); // version
            r.I32(); // bank mode
            var offset = HeaderSize;
            var dataOffset = HeaderSize + headerBytes;
            for (var i = 0; i < count; i++)
            {
                r.Position = offset;
                int size = r.U16();
                var name = ReadName(data, offset + 2, 30);
                r.Position = offset + 32;
                var samples = r.I32();
                var bytes = r.I32();
                r.I32(); // loop start
                r.I32(); // loop end
                var mode = r.I32();
                var rate = r.I32();
                r.Position = offset + 62;
                int channels = r.U16();
                if ((mode & Pcm16Mode) == 0) throw new FormatException($"FSB sample '{name}' is not 16-bit PCM (mode 0x{mode:x}).");
                _samples.Add(new FsbSample(name, samples, Math.Max(1, channels), rate, dataOffset));
                dataOffset += (bytes + DataAlignment - 1) / DataAlignment * DataAlignment;
                offset += size;
            }
        }

        /// <summary>Index of the sample with this name (case-insensitive), or -1.</summary>
        public int IndexOf(string name)
        {
            for (var i = 0; i < _samples.Count; i++)
                if (string.Equals(_samples[i].Name, name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        /// <summary>
        /// Reads frames from <paramref name="startFrame"/> into <paramref name="output"/> (interleaved floats, -1..1);
        /// returns the frames read. Allocation-free.
        /// </summary>
        public int Read(int index, int startFrame, float[] output, int outputOffset = 0)
        {
            var s = _samples[index];
            var frames = Math.Min((output.Length - outputOffset) / s.Channels, s.SampleCount - startFrame);
            if (frames <= 0) return 0;
            var p = s.DataOffset + startFrame * s.Channels * 2;
            var n = frames * s.Channels;
            for (var i = 0; i < n; i++, p += 2)
                output[outputOffset + i] = (short)(_data[p] | (_data[p + 1] << 8)) / 32768f;
            return frames;
        }

        private static string ReadName(byte[] data, int at, int max)
        {
            var end = at;
            while (end < at + max && data[end] != 0) end++;
            return Encoding.ASCII.GetString(data, at, end - at);
        }
    }
}
