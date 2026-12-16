using System;

namespace DeadSpace.Formats.Textures
{
    /// <summary>
    /// Decodes AMD's ATC (GL_ATC_RGB_AMD, GL_ATC_RGBA_EXPLICIT_ALPHA_AMD, GL_ATC_RGBA_INTERPOLATED_ALPHA_AMD) into
    /// RGBA32, rows in the order they are stored. A colour block is 64 bits: colour 0 as RGB555 with its top bit
    /// choosing the mode, colour 1 as RGB565, then 2-bit indices. Mode 0 blends the two (c0, 5/8, 3/8, c1); mode 1
    /// is black, c0 - c1 / 4, c0, c1. The RGBA forms put an alpha block before it: 4-bit explicit alphas, or
    /// interpolated alpha laid out as in BC3.
    /// </summary>
    public static class AtcDecoder
    {
        public enum Variant { Rgb, ExplicitAlpha, InterpolatedAlpha }

        public static int BlockSize(Variant variant) => variant == Variant.Rgb ? 8 : 16;

        public static int LevelSize(int width, int height, Variant variant) =>
            Math.Max(1, (width + 3) / 4) * Math.Max(1, (height + 3) / 4) * BlockSize(variant);

        /// <summary>Decodes one level into <paramref name="rgba"/> (width * height * 4 bytes).</summary>
        public static void Decode(ReadOnlySpan<byte> data, int width, int height, Variant variant, Span<byte> rgba)
        {
            var blocksX = (width + 3) / 4;
            var blocksY = (height + 3) / 4;
            var size = BlockSize(variant);
            if (data.Length < blocksX * blocksY * size) throw new ArgumentException("ATC data too short.");
            if (rgba.Length < width * height * 4) throw new ArgumentException("Output buffer too small.");
            Span<byte> colors = stackalloc byte[16];
            Span<byte> alphas = stackalloc byte[16];
            for (var by = 0; by < blocksY; by++)
            for (var bx = 0; bx < blocksX; bx++)
            {
                var block = data.Slice((by * blocksX + bx) * size, size);
                if (variant == Variant.InterpolatedAlpha) DecodeInterpolatedAlpha(block.Slice(0, 8), alphas);
                else if (variant == Variant.ExplicitAlpha) DecodeExplicitAlpha(block.Slice(0, 8), alphas);
                else alphas.Fill(255);
                var color = variant == Variant.Rgb ? block : block.Slice(8, 8);
                DecodeColors(color, colors);
                var indices = (uint)(color[4] | (color[5] << 8) | (color[6] << 16) | (color[7] << 24));
                for (var py = 0; py < 4; py++)
                {
                    var y = by * 4 + py;
                    if (y >= height) break;
                    for (var px = 0; px < 4; px++)
                    {
                        var x = bx * 4 + px;
                        if (x >= width) continue;
                        var i = py * 4 + px;
                        var c = (int)((indices >> (i * 2)) & 3);
                        var o = (y * width + x) * 4;
                        rgba[o] = colors[c * 4];
                        rgba[o + 1] = colors[c * 4 + 1];
                        rgba[o + 2] = colors[c * 4 + 2];
                        rgba[o + 3] = alphas[i];
                    }
                }
            }
        }

        private static void DecodeColors(ReadOnlySpan<byte> block, Span<byte> palette)
        {
            var c0 = block[0] | (block[1] << 8);
            var c1 = block[2] | (block[3] << 8);
            int r0 = Expand5((c0 >> 10) & 31), g0 = Expand5((c0 >> 5) & 31), b0 = Expand5(c0 & 31);
            int r1 = Expand5((c1 >> 11) & 31), g1 = Expand6((c1 >> 5) & 63), b1 = Expand5(c1 & 31);
            if ((c0 & 0x8000) == 0)
            {
                Set(palette, 0, r0, g0, b0);
                Set(palette, 1, (5 * r0 + 3 * r1) / 8, (5 * g0 + 3 * g1) / 8, (5 * b0 + 3 * b1) / 8);
                Set(palette, 2, (3 * r0 + 5 * r1) / 8, (3 * g0 + 5 * g1) / 8, (3 * b0 + 5 * b1) / 8);
                Set(palette, 3, r1, g1, b1);
            }
            else
            {
                Set(palette, 0, 0, 0, 0);
                Set(palette, 1, Math.Max(0, r0 - r1 / 4), Math.Max(0, g0 - g1 / 4), Math.Max(0, b0 - b1 / 4));
                Set(palette, 2, r0, g0, b0);
                Set(palette, 3, r1, g1, b1);
            }
        }

        private static void DecodeExplicitAlpha(ReadOnlySpan<byte> block, Span<byte> alphas)
        {
            for (var i = 0; i < 16; i++)
            {
                var nibble = (block[i / 2] >> ((i & 1) * 4)) & 15;
                alphas[i] = (byte)(nibble * 17);
            }
        }

        private static void DecodeInterpolatedAlpha(ReadOnlySpan<byte> block, Span<byte> alphas)
        {
            int a0 = block[0], a1 = block[1];
            Span<int> table = stackalloc int[8];
            table[0] = a0;
            table[1] = a1;
            if (a0 > a1)
                for (var i = 1; i < 7; i++) table[i + 1] = ((7 - i) * a0 + i * a1) / 7;
            else
            {
                for (var i = 1; i < 5; i++) table[i + 1] = ((5 - i) * a0 + i * a1) / 5;
                table[6] = 0;
                table[7] = 255;
            }
            ulong bits = 0;
            for (var i = 0; i < 6; i++) bits |= (ulong)block[2 + i] << (8 * i);
            for (var i = 0; i < 16; i++) alphas[i] = (byte)table[(int)((bits >> (3 * i)) & 7)];
        }

        private static void Set(Span<byte> palette, int index, int r, int g, int b)
        {
            palette[index * 4] = (byte)r;
            palette[index * 4 + 1] = (byte)g;
            palette[index * 4 + 2] = (byte)b;
            palette[index * 4 + 3] = 255;
        }

        private static int Expand5(int v) => (v << 3) | (v >> 2);
        private static int Expand6(int v) => (v << 2) | (v >> 4);
    }
}
