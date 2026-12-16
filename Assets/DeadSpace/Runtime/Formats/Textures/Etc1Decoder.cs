using System;

namespace DeadSpace.Formats.Textures
{
    /// <summary>
    /// Decodes ETC1 (OES_compressed_ETC1_RGB8_texture) into RGBA32. Each 4x4 block is 64 bits, big-endian:
    /// base colors (individual 4:4 or differential 5:3), two intensity table indices, diff and flip flags,
    /// then 2-bit per-pixel modifier indices stored column-major (MSBs in the high half, LSBs in the low half).
    /// </summary>
    public static class Etc1Decoder
    {
        private static readonly int[,] Modifiers =
        {
            { 2, 8, -2, -8 },
            { 5, 17, -5, -17 },
            { 9, 29, -9, -29 },
            { 13, 42, -13, -42 },
            { 18, 60, -18, -60 },
            { 24, 80, -24, -80 },
            { 33, 106, -33, -106 },
            { 47, 183, -47, -183 },
        };

        public const int BlockSize = 8;

        public static int LevelSize(int width, int height) =>
            Math.Max(1, (width + 3) / 4) * Math.Max(1, (height + 3) / 4) * BlockSize;

        /// <summary>Decodes one level. <paramref name="rgba"/> must hold width * height * 4 bytes (rows top to bottom).</summary>
        public static void Decode(ReadOnlySpan<byte> data, int width, int height, Span<byte> rgba)
        {
            var blocksX = (width + 3) / 4;
            var blocksY = (height + 3) / 4;
            if (data.Length < blocksX * blocksY * BlockSize) throw new ArgumentException("ETC1 data too short.");
            if (rgba.Length < width * height * 4) throw new ArgumentException("Output buffer too small.");

            Span<byte> block = stackalloc byte[4 * 4 * 3];
            for (var by = 0; by < blocksY; by++)
            {
                for (var bx = 0; bx < blocksX; bx++)
                {
                    DecodeBlock(data.Slice((by * blocksX + bx) * BlockSize, BlockSize), block);
                    for (var y = 0; y < 4; y++)
                    {
                        var py = by * 4 + y;
                        if (py >= height) break;
                        for (var x = 0; x < 4; x++)
                        {
                            var px = bx * 4 + x;
                            if (px >= width) break;
                            var src = (y * 4 + x) * 3;
                            var dst = (py * width + px) * 4;
                            rgba[dst] = block[src];
                            rgba[dst + 1] = block[src + 1];
                            rgba[dst + 2] = block[src + 2];
                            rgba[dst + 3] = 255;
                        }
                    }
                }
            }
        }

        /// <summary>Decodes one 8-byte block into 4x4 RGB pixels (row-major).</summary>
        private static void DecodeBlock(ReadOnlySpan<byte> b, Span<byte> rgb)
        {
            var high = (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
            var low = (uint)(b[4] << 24 | b[5] << 16 | b[6] << 8 | b[7]);

            var differential = (high & 2) != 0;
            var flip = (high & 1) != 0;
            var table1 = (int)(high >> 5) & 7;
            var table2 = (int)(high >> 2) & 7;

            int r1, g1, b1, r2, g2, b2;
            if (differential)
            {
                var r = (int)(high >> 27) & 31;
                var g = (int)(high >> 19) & 31;
                var bl = (int)(high >> 11) & 31;
                r1 = Expand5(r);
                g1 = Expand5(g);
                b1 = Expand5(bl);
                r2 = Expand5(r + Signed3((int)(high >> 24) & 7));
                g2 = Expand5(g + Signed3((int)(high >> 16) & 7));
                b2 = Expand5(bl + Signed3((int)(high >> 8) & 7));
            }
            else
            {
                r1 = (int)(high >> 28 & 15) * 17;
                r2 = (int)(high >> 24 & 15) * 17;
                g1 = (int)(high >> 20 & 15) * 17;
                g2 = (int)(high >> 16 & 15) * 17;
                b1 = (int)(high >> 12 & 15) * 17;
                b2 = (int)(high >> 8 & 15) * 17;
            }

            for (var x = 0; x < 4; x++)
            {
                for (var y = 0; y < 4; y++)
                {
                    var bit = x * 4 + y; // column-major pixel numbering
                    var index = (int)((low >> (bit + 16) & 1) << 1 | (low >> bit & 1));
                    var second = flip ? y >= 2 : x >= 2;
                    var modifier = Modifiers[second ? table2 : table1, index];
                    var o = (y * 4 + x) * 3;
                    rgb[o] = Clamp((second ? r2 : r1) + modifier);
                    rgb[o + 1] = Clamp((second ? g2 : g1) + modifier);
                    rgb[o + 2] = Clamp((second ? b2 : b1) + modifier);
                }
            }
        }

        private static int Expand5(int c) => (c & 31) << 3 | (c & 31) >> 2;
        private static int Signed3(int v) => v >= 4 ? v - 8 : v;
        private static byte Clamp(int v) => (byte)(v < 0 ? 0 : v > 255 ? 255 : v);
    }
}
