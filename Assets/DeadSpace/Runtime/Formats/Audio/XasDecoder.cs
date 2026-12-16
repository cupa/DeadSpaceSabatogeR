using System;
using System.Buffers.Binary;

namespace DeadSpace.Formats.Audio
{
    /// <summary>
    /// EA-XAS v1 ADPCM. A frame is 76 bytes for one channel and decodes to 128 samples in four groups of 32.
    /// Bytes 0-15 hold four little-endian group headers: the low half carries the predictor index (bits 0-3) and the
    /// group's first sample (bits 4-15), the high half carries the shift (bits 0-3) and the second sample.
    /// Bytes 16-75 are 15 rows of one byte per group; each byte is two 4-bit residuals, high nibble first.
    /// Frames are self-contained (each group starts from stored samples), so any frame can be decoded on its own.
    /// </summary>
    public static class XasDecoder
    {
        public const int FrameSize = 0x4C;
        public const int SamplesPerFrame = 128;

        private const int Groups = 4;
        private const int SamplesPerGroup = 32;
        private const int Rows = 15;

        // Predictor coefficients (8.8 fixed point) for the previous and the one-before-previous sample.
        private static readonly int[] Coef1 = { 0, 240, 460, 392 };
        private static readonly int[] Coef2 = { 0, 0, -208, -220 };

        /// <summary>Decodes one frame into 128 samples.</summary>
        public static void DecodeFrame(ReadOnlySpan<byte> frame, Span<short> samples)
        {
            if (frame.Length < FrameSize) throw new ArgumentException("XAS frame is 76 bytes.", nameof(frame));
            if (samples.Length < SamplesPerFrame) throw new ArgumentException("Need room for 128 samples.", nameof(samples));

            for (var group = 0; group < Groups; group++)
            {
                var low = BinaryPrimitives.ReadInt16LittleEndian(frame.Slice(group * 4));
                var high = BinaryPrimitives.ReadInt16LittleEndian(frame.Slice(group * 4 + 2));
                var predictor = low & 0x0F;
                var c1 = predictor < Coef1.Length ? Coef1[predictor] : 0;
                var c2 = predictor < Coef2.Length ? Coef2[predictor] : 0;
                var shift = 20 - (high & 0x0F);

                var output = samples.Slice(group * SamplesPerGroup, SamplesPerGroup);
                int previous2 = output[0] = (short)(low & ~0x0F);
                int previous1 = output[1] = (short)(high & ~0x0F);

                for (var row = 0; row < Rows; row++)
                {
                    int packed = frame[16 + row * Groups + group];
                    var first = Predict(packed >> 4, shift, previous1, previous2, c1, c2);
                    var second = Predict(packed, shift, first, previous1, c1, c2);
                    output[2 + row * 2] = (short)first;
                    output[3 + row * 2] = (short)second;
                    previous2 = first;
                    previous1 = second;
                }
            }
        }

        private static int Predict(int nibble, int shift, int previous1, int previous2, int c1, int c2)
        {
            var residual = ((nibble & 0x0F) ^ 0x08) - 0x08; // sign-extend 4 bits
            var value = ((residual << shift) + previous1 * c1 + previous2 * c2 + 0x80) >> 8;
            return value < short.MinValue ? short.MinValue : value > short.MaxValue ? short.MaxValue : value;
        }
    }
}
