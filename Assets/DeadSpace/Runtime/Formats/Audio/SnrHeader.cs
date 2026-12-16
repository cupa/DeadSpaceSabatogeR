using System;
using System.Buffers.Binary;

namespace DeadSpace.Formats.Audio
{
    /// <summary>How an EA audio stream is delivered.</summary>
    public enum SnrStreamKind { Ram = 0, Stream = 1, Gigasample = 2 }

    /// <summary>
    /// EA "SNR" sound header (the .sph file, also repeated at the start of the .sps stream). Big-endian:
    /// word 0 = version (4 bits), codec (4), channel config (6, channels - 1), sample rate (18);
    /// word 1 = stream kind (2), loop flag (1), sample count (29);
    /// when looping: word 2 = loop start sample, word 3 = byte offset of the loop start in the stream.
    /// </summary>
    public readonly struct SnrHeader
    {
        /// <summary>Codec id for EA-XAS v1 ADPCM, the only codec this game uses.</summary>
        public const int CodecXas1 = 4;

        public readonly int Version;
        public readonly int Codec;
        public readonly int Channels;
        public readonly int SampleRate;
        public readonly SnrStreamKind Kind;
        public readonly bool Loops;
        public readonly int SampleCount;
        public readonly int LoopStartSample;
        public readonly int LoopStartOffset;

        /// <summary>Size of this header in bytes.</summary>
        public int Size => Loops ? 16 : 8;

        private SnrHeader(uint w0, uint w1, uint loopSample, uint loopOffset)
        {
            Version = (int)(w0 >> 28);
            Codec = (int)((w0 >> 24) & 0xF);
            Channels = (int)((w0 >> 18) & 0x3F) + 1;
            SampleRate = (int)(w0 & 0x3FFFF);
            Kind = (SnrStreamKind)(w1 >> 30);
            Loops = ((w1 >> 29) & 1) != 0;
            SampleCount = (int)(w1 & 0x1FFFFFFF);
            LoopStartSample = (int)loopSample;
            LoopStartOffset = (int)loopOffset;
        }

        public static SnrHeader Parse(ReadOnlySpan<byte> data)
        {
            if (data.Length < 8) throw new FormatException("SNR header needs 8 bytes.");
            var w0 = BinaryPrimitives.ReadUInt32BigEndian(data);
            var w1 = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(4));
            var loops = ((w1 >> 29) & 1) != 0;
            if (!loops) return new SnrHeader(w0, w1, 0, 0);
            if (data.Length < 16) throw new FormatException("Looping SNR header needs 16 bytes.");
            return new SnrHeader(w0, w1, BinaryPrimitives.ReadUInt32BigEndian(data.Slice(8)),
                BinaryPrimitives.ReadUInt32BigEndian(data.Slice(12)));
        }

        public override string ToString() =>
            $"SNR v{Version} codec {Codec}, {Channels} ch, {SampleRate} Hz, {SampleCount} samples, {Kind}" +
            (Loops ? $", loops from {LoopStartSample}" : "");
    }
}
