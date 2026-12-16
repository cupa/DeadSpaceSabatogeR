using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace DeadSpace.Formats.Audio
{
    /// <summary>
    /// An EA "SNS" sound stream (.sps): big-endian blocks of [id (8 bits), size including header (24 bits)].
    /// 0x48 holds the SNR header, 0x44 holds audio (sample count, then XAS frames with the channels interleaved
    /// frame by frame), 0x45 ends the stream. The blocks are indexed once; after that any sample range can be
    /// decoded directly, so reads are random-access, thread-safe and allocation-free.
    /// </summary>
    public sealed class SnsStream
    {
        private const byte HeaderBlock = 0x48;
        private const byte DataBlock = 0x44;
        private const byte EndBlock = 0x45;

        private readonly byte[] _data;
        private readonly Block[] _blocks;

        public SnrHeader Header { get; }

        /// <summary>Samples per channel available in the stream.</summary>
        public int SampleCount { get; }

        public int Channels => Header.Channels;
        public int SampleRate => Header.SampleRate;

        public SnsStream(byte[] data)
        {
            _data = data ?? throw new ArgumentNullException(nameof(data));
            var blocks = new List<Block>();
            SnrHeader? header = null;
            var position = 0;
            var firstSample = 0;

            while (position + 4 <= data.Length)
            {
                var word = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(position));
                var id = (byte)(word >> 24);
                var size = (int)(word & 0xFFFFFF);
                if (size < 4 || position + size > data.Length)
                    throw new FormatException($"SNS block at {position} has bad size {size}.");

                if (id == HeaderBlock)
                {
                    header = SnrHeader.Parse(data.AsSpan(position + 4, size - 4));
                }
                else if (id == DataBlock)
                {
                    if (header == null) throw new FormatException("SNS data block before the header block.");
                    var samples = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(position + 4));
                    var frames = (size - 8) / (XasDecoder.FrameSize * header.Value.Channels);
                    if (frames * XasDecoder.SamplesPerFrame < samples)
                        throw new FormatException($"SNS block at {position} declares more samples than it holds.");
                    blocks.Add(new Block(position + 8, firstSample, samples));
                    firstSample += samples;
                }
                else if (id == EndBlock)
                {
                    break;
                }
                position += size;
            }

            if (header == null) throw new FormatException("SNS stream has no header block.");
            if (header.Value.Codec != SnrHeader.CodecXas1)
                throw new NotSupportedException($"Unsupported EA audio codec {header.Value.Codec}.");

            Header = header.Value;
            _blocks = blocks.ToArray();
            SampleCount = Math.Min(firstSample, Header.SampleCount);
        }

        /// <summary>
        /// Decodes interleaved float samples (-1..1) starting at sample <paramref name="startSample"/>, filling
        /// <paramref name="destination"/> (length a multiple of the channel count). Past the end it writes silence.
        /// Returns the number of samples per channel decoded from the stream.
        /// </summary>
        public int Read(int startSample, Span<float> destination)
        {
            var channels = Channels;
            var wanted = destination.Length / channels;
            Span<short> frame = stackalloc short[XasDecoder.SamplesPerFrame];

            var written = 0;
            var sample = startSample;
            var blockIndex = FindBlock(sample);
            while (written < wanted && blockIndex >= 0 && blockIndex < _blocks.Length)
            {
                var block = _blocks[blockIndex];
                var inBlock = sample - block.FirstSample;
                if (inBlock >= block.SampleCount)
                {
                    blockIndex++;
                    continue;
                }

                var frameIndex = inBlock / XasDecoder.SamplesPerFrame;
                var offsetInFrame = inBlock % XasDecoder.SamplesPerFrame;
                var count = Math.Min(XasDecoder.SamplesPerFrame - offsetInFrame,
                    Math.Min(block.SampleCount - inBlock, wanted - written));
                count = Math.Min(count, SampleCount - sample);
                if (count <= 0) break;

                for (var channel = 0; channel < channels; channel++)
                {
                    var at = block.DataOffset + (frameIndex * channels + channel) * XasDecoder.FrameSize;
                    XasDecoder.DecodeFrame(_data.AsSpan(at, XasDecoder.FrameSize), frame);
                    for (var i = 0; i < count; i++)
                        destination[(written + i) * channels + channel] = frame[offsetInFrame + i] * (1f / 32768f);
                }

                written += count;
                sample += count;
            }

            destination.Slice(written * channels).Clear();
            return written;
        }

        /// <summary>Decodes the whole stream as 16-bit samples per channel (for tests and tools).</summary>
        public short[][] DecodeAll()
        {
            var result = new short[Channels][];
            for (var c = 0; c < Channels; c++) result[c] = new short[SampleCount];
            Span<short> frame = stackalloc short[XasDecoder.SamplesPerFrame];
            foreach (var block in _blocks)
            {
                for (var start = 0; start < block.SampleCount; start += XasDecoder.SamplesPerFrame)
                {
                    var count = Math.Min(XasDecoder.SamplesPerFrame,
                        Math.Min(block.SampleCount - start, SampleCount - block.FirstSample - start));
                    if (count <= 0) break;
                    var frameIndex = start / XasDecoder.SamplesPerFrame;
                    for (var c = 0; c < Channels; c++)
                    {
                        var at = block.DataOffset + (frameIndex * Channels + c) * XasDecoder.FrameSize;
                        XasDecoder.DecodeFrame(_data.AsSpan(at, XasDecoder.FrameSize), frame);
                        frame.Slice(0, count).CopyTo(result[c].AsSpan(block.FirstSample + start, count));
                    }
                }
            }
            return result;
        }

        private int FindBlock(int sample)
        {
            if (sample < 0 || sample >= SampleCount) return -1;
            int low = 0, high = _blocks.Length - 1;
            while (low < high)
            {
                var mid = (low + high + 1) / 2;
                if (_blocks[mid].FirstSample <= sample) low = mid;
                else high = mid - 1;
            }
            return low;
        }

        private readonly struct Block
        {
            public readonly int DataOffset;
            public readonly int FirstSample;
            public readonly int SampleCount;

            public Block(int dataOffset, int firstSample, int sampleCount)
            {
                DataOffset = dataOffset;
                FirstSample = firstSample;
                SampleCount = sampleCount;
            }
        }
    }
}
