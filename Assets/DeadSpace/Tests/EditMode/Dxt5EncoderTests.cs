using DeadSpace.Import;
using NUnit.Framework;
using Unity.Collections;
using UnityEngine;

namespace DeadSpace.Tests
{
    public class Dxt5EncoderTests
    {
        // A reference DXT5 block decoder, as the GPU reads them.
        private static Color32[] DecodeBlock(byte[] data, int offset)
        {
            var result = new Color32[16];
            int a0 = data[offset], a1 = data[offset + 1];
            var alphas = new int[8];
            alphas[0] = a0;
            alphas[1] = a1;
            for (var k = 2; k < 8; k++)
                alphas[k] = a0 > a1 ? ((8 - k) * a0 + (k - 1) * a1) / 7 : k < 6 ? ((6 - k) * a0 + (k - 1) * a1) / 5 : k == 6 ? 0 : 255;
            ulong abits = 0;
            for (var b = 0; b < 6; b++) abits |= (ulong)data[offset + 2 + b] << (8 * b);
            var c0 = data[offset + 8] | (data[offset + 9] << 8);
            var c1 = data[offset + 10] | (data[offset + 11] << 8);
            var cbits = (uint)(data[offset + 12] | (data[offset + 13] << 8) | (data[offset + 14] << 16) | (data[offset + 15] << 24));
            var palette = new Color32[4];
            palette[0] = Expand(c0);
            palette[1] = Expand(c1);
            palette[2] = Mix(palette[0], palette[1], 2, 1, 3);
            palette[3] = c0 > c1 ? Mix(palette[0], palette[1], 1, 2, 3) : new Color32(0, 0, 0, 0);
            if (c0 <= c1) palette[2] = Mix(palette[0], palette[1], 1, 1, 2);
            for (var i = 0; i < 16; i++)
            {
                var c = palette[(cbits >> (2 * i)) & 3];
                c.a = (byte)alphas[(abits >> (3 * i)) & 7];
                result[i] = c;
            }
            return result;
        }

        private static Color32 Expand(int c)
        {
            int r = (c >> 11) & 31, g = (c >> 5) & 63, b = c & 31;
            return new Color32((byte)((r << 3) | (r >> 2)), (byte)((g << 2) | (g >> 4)), (byte)((b << 3) | (b >> 2)), 255);
        }

        private static Color32 Mix(Color32 a, Color32 b, int wa, int wb, int d) =>
            new((byte)((wa * a.r + wb * b.r) / d), (byte)((wa * a.g + wb * b.g) / d), (byte)((wa * a.b + wb * b.b) / d), 255);

        private static byte[] Encode(Color32[] texels, int width, int height)
        {
            var pixels = new NativeArray<Color32>(texels, Allocator.TempJob);
            var output = new NativeArray<byte>(Dxt5Encoder.Size(width, height, 1), Allocator.TempJob);
            Dxt5Encoder.Schedule(pixels, width, height, 1, output).Complete();
            var bytes = output.ToArray();
            pixels.Dispose();
            output.Dispose();
            return bytes;
        }

        [Test]
        public void ASolidBlock_ComesBackAsItsNearest565Colour()
        {
            var texels = new Color32[16];
            for (var i = 0; i < 16; i++) texels[i] = new Color32(200, 100, 50, 128);
            var decoded = DecodeBlock(Encode(texels, 4, 4), 0);
            foreach (var c in decoded)
            {
                Assert.That(Mathf.Abs(c.r - 200), Is.LessThanOrEqualTo(4));
                Assert.That(Mathf.Abs(c.g - 100), Is.LessThanOrEqualTo(2));
                Assert.That(Mathf.Abs(c.b - 50), Is.LessThanOrEqualTo(4));
                Assert.That(c.a, Is.EqualTo(128));
            }
        }

        [Test]
        public void Gradients_AndAlpha_StayClose_AcrossBlocks()
        {
            const int size = 8;
            var texels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
                // Colours along a line (what a block can hold), with a little noise; alpha its own ramp.
                texels[y * size + x] = new Color32((byte)(x * 30 + y % 2 * 3), (byte)(x * 20 + 10), (byte)(240 - x * 25 + y % 3), (byte)(x * 36));
            var bytes = Encode(texels, size, size);
            Assert.That(bytes.Length, Is.EqualTo(4 * Dxt5Encoder.BlockBytes));
            double error = 0;
            for (var block = 0; block < 4; block++)
            {
                var decoded = DecodeBlock(bytes, block * Dxt5Encoder.BlockBytes);
                int bx = block % 2 * 4, by = block / 2 * 4;
                for (var i = 0; i < 16; i++)
                {
                    var want = texels[(by + i / 4) * size + bx + i % 4];
                    var got = decoded[i];
                    error += Sq(want.r - got.r) + Sq(want.g - got.g) + Sq(want.b - got.b) + Sq(want.a - got.a);
                }
            }
            var rmse = System.Math.Sqrt(error / (size * size * 4));
            Assert.That(rmse, Is.LessThan(4.0), $"rmse {rmse:F2}");
        }

        [Test]
        public void TheMipChain_IsSizedAsUnityExpects()
        {
            // 8x8 with 4 mips: 8x8 (4 blocks), 4x4 (1), 2x2 (1), 1x1 (1).
            Assert.That(Dxt5Encoder.Size(8, 8, 4), Is.EqualTo(7 * Dxt5Encoder.BlockBytes));
        }

        private static double Sq(int v) => v * (double)v;
    }
}
