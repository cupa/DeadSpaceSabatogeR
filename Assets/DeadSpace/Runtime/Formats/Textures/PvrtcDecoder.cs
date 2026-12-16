using System;

namespace DeadSpace.Formats.Textures
{
    /// <summary>
    /// Decodes PVRTC 4bpp (PowerVR texture compression) into RGBA32.
    ///
    /// Each 4x4 block is 64 bits: 32 bits of 2-bit modulation weights, then a color word holding
    /// color A (low half, bit 0 = modulation mode) and color B (high half). Each color is opaque
    /// RGB 5:5:5 (A: 5:5:4) or translucent ARGB 3:4:4:4 (A: 3:4:4:3). A pixel's A and B colors are
    /// bilinearly interpolated from the four nearest block centers, then blended by the pixel's
    /// modulation weight. Blocks are stored in Morton (Z) order and the image wraps at its edges.
    /// </summary>
    public static class PvrtcDecoder
    {
        public static int LevelSize4bpp(int width, int height) => Math.Max(width, 8) * Math.Max(height, 8) / 2;

        /// <summary>Decodes one 4bpp level. Dimensions must be powers of two. Output rows run top to bottom.</summary>
        public static void Decode4bpp(ReadOnlySpan<byte> data, int width, int height, Span<byte> rgba)
        {
            var blocksX = Math.Max(width / 4, 2);
            var blocksY = Math.Max(height / 4, 2);
            if (data.Length < blocksX * blocksY * 8) throw new ArgumentException("PVRTC data too short.");
            if (rgba.Length < width * height * 4) throw new ArgumentException("Output buffer too small.");

            // Unpack every block's two endpoint colors once (5-bit RGB, 4-bit alpha) plus modulation data.
            var count = blocksX * blocksY;
            var colorsA = new Color[count];
            var colorsB = new Color[count];
            var modulation = new uint[count];
            var punchThrough = new bool[count];
            for (var by = 0; by < blocksY; by++)
            {
                for (var bx = 0; bx < blocksX; bx++)
                {
                    var src = (int)Morton(bx, by, blocksX, blocksY) * 8;
                    var mod = (uint)(data[src] | data[src + 1] << 8 | data[src + 2] << 16 | data[src + 3] << 24);
                    var colors = (uint)(data[src + 4] | data[src + 5] << 8 | data[src + 6] << 16 | data[src + 7] << 24);
                    var i = by * blocksX + bx;
                    modulation[i] = mod;
                    punchThrough[i] = (colors & 1) != 0;
                    colorsA[i] = ColorA(colors & 0xFFFF);
                    colorsB[i] = ColorB(colors >> 16);
                }
            }

            for (var py = 0; py < height; py++)
            {
                for (var px = 0; px < width; px++)
                {
                    // Block whose center is up-left of this pixel; u, v are 0..3 offsets from that center.
                    var gx = px - 2;
                    var gy = py - 2;
                    var bx0 = FloorDiv4(gx);
                    var by0 = FloorDiv4(gy);
                    var u = gx - bx0 * 4;
                    var v = gy - by0 * 4;
                    var x0 = Wrap(bx0, blocksX);
                    var x1 = Wrap(bx0 + 1, blocksX);
                    var y0 = Wrap(by0, blocksY);
                    var y1 = Wrap(by0 + 1, blocksY);

                    var a = Bilinear(colorsA, x0, x1, y0, y1, blocksX, u, v);
                    var b = Bilinear(colorsB, x0, x1, y0, y1, blocksX, u, v);

                    var own = (py >> 2) * blocksX + (px >> 2);
                    var bitIndex = ((py & 3) * 4 + (px & 3)) * 2;
                    var code = (int)(modulation[own] >> bitIndex) & 3;

                    int weight;
                    var transparent = false;
                    if (punchThrough[own])
                    {
                        weight = code switch { 0 => 0, 3 => 8, _ => 4 };
                        transparent = code == 2;
                    }
                    else
                    {
                        weight = code switch { 0 => 0, 1 => 3, 2 => 5, _ => 8 };
                    }

                    var o = (py * width + px) * 4;
                    rgba[o] = Mix(a.R, b.R, weight, 9);
                    rgba[o + 1] = Mix(a.G, b.G, weight, 9);
                    rgba[o + 2] = Mix(a.B, b.B, weight, 9);
                    rgba[o + 3] = transparent ? (byte)0 : Mix(a.A, b.A, weight, 8);
                }
            }
        }

        // Endpoint colors with 5-bit RGB and 4-bit alpha.
        private readonly struct Color
        {
            public readonly int R, G, B, A;

            public Color(int r, int g, int b, int a)
            {
                R = r;
                G = g;
                B = b;
                A = a;
            }
        }

        private static Color ColorA(uint c)
        {
            if ((c & 0x8000) != 0)
                return new Color((int)(c >> 10) & 31, (int)(c >> 5) & 31, (int)(c & 0x1E) | (int)(c >> 4 & 1), 15);
            return new Color(
                Expand4To5((int)(c >> 8) & 15),
                Expand4To5((int)(c >> 4) & 15),
                Expand3To5((int)(c >> 1) & 7),
                (int)(c >> 11) & 14);
        }

        private static Color ColorB(uint c)
        {
            if ((c & 0x8000) != 0)
                return new Color((int)(c >> 10) & 31, (int)(c >> 5) & 31, (int)c & 31, 15);
            return new Color(
                Expand4To5((int)(c >> 8) & 15),
                Expand4To5((int)(c >> 4) & 15),
                Expand4To5((int)c & 15),
                (int)(c >> 11) & 14);
        }

        /// <summary>Interpolates endpoint colors from 4 block centers; results are scaled by 16.</summary>
        private static Color Bilinear(Color[] c, int x0, int x1, int y0, int y1, int stride, int u, int v)
        {
            var p = c[y0 * stride + x0];
            var q = c[y0 * stride + x1];
            var r = c[y1 * stride + x0];
            var s = c[y1 * stride + x1];
            int W(int pv, int qv, int rv, int sv) =>
                pv * (4 - u) * (4 - v) + qv * u * (4 - v) + rv * (4 - u) * v + sv * u * v;
            return new Color(W(p.R, q.R, r.R, s.R), W(p.G, q.G, r.G, s.G), W(p.B, q.B, r.B, s.B), W(p.A, q.A, r.A, s.A));
        }

        /// <summary>Blends two interpolated (x16) values by weight/8 and converts to 8 bits.</summary>
        private static byte Mix(int a, int b, int weight, int bits)
        {
            var v = (a * (8 - weight) + b * weight) / 8;   // 0 .. max * 16
            var max = ((1 << (bits - 4)) - 1) * 16;          // 31*16 for color, 15*16 for alpha
            return (byte)((v * 255 + max / 2) / max);
        }

        private static int Expand4To5(int v) => v << 1 | v >> 3;
        private static int Expand3To5(int v) => v << 2 | v >> 1;
        private static int FloorDiv4(int v) => v >= 0 ? v >> 2 : -((-v + 3) >> 2);
        private static int Wrap(int v, int size) => (v % size + size) % size;

        /// <summary>Twiddled (Morton) block index; y occupies the lower bit of each pair.</summary>
        private static uint Morton(int x, int y, int width, int height)
        {
            var min = Math.Min(width, height);
            uint result = 0;
            var shift = 0;
            for (var bit = 1; bit < min; bit <<= 1, shift++)
            {
                if ((y & bit) != 0) result |= 1u << (2 * shift);
                if ((x & bit) != 0) result |= 1u << (2 * shift + 1);
            }
            var rest = width > height ? x >> shift : y >> shift;
            return result | (uint)rest << (2 * shift);
        }
    }
}
