using System;
using System.IO;
using System.IO.Compression;

namespace DeadSpace.DataSource
{
    /// <summary>
    /// Reads Apple's "crushed" PNGs, which iOS app bundles carry (their icons): a CgBI chunk before IHDR, image data
    /// deflated without the zlib header, pixels as premultiplied BGRA. Ordinary PNG readers refuse them.
    /// </summary>
    public static class CrushedPng
    {
        private static readonly byte[] Signature = { 137, 80, 78, 71, 13, 10, 26, 10 };

        /// <summary>Whether <paramref name="png"/> is a crushed PNG (its first chunk is CgBI).</summary>
        public static bool IsCrushed(byte[] png) =>
            png != null && png.Length > 16 && HasSignature(png) && png[12] == 'C' && png[13] == 'g' && png[14] == 'B' && png[15] == 'I';

        /// <summary>
        /// Decodes an 8-bit RGBA crushed PNG to straight (not premultiplied) RGBA, rows from the top. False for
        /// anything else (other colour types, interlaced images, damaged data).
        /// </summary>
        public static bool TryDecode(byte[] png, out int width, out int height, out byte[] rgba)
        {
            width = height = 0;
            rgba = null;
            if (!IsCrushed(png)) return false;
            try
            {
                var idat = new MemoryStream();
                var at = 8;
                int bitDepth = 0, colourType = 0, interlace = 0;
                while (at + 8 <= png.Length)
                {
                    var length = (png[at] << 24) | (png[at + 1] << 16) | (png[at + 2] << 8) | png[at + 3];
                    var type = System.Text.Encoding.ASCII.GetString(png, at + 4, 4);
                    var data = at + 8;
                    if (length < 0 || data + length > png.Length) return false;
                    if (type == "IHDR")
                    {
                        width = ReadInt(png, data);
                        height = ReadInt(png, data + 4);
                        bitDepth = png[data + 8];
                        colourType = png[data + 9];
                        interlace = png[data + 12];
                    }
                    else if (type == "IDAT") idat.Write(png, data, length);
                    else if (type == "IEND") break;
                    at = data + length + 4; // past the CRC
                }
                if (width <= 0 || height <= 0 || bitDepth != 8 || colourType != 6 || interlace != 0) return false;

                const int bpp = 4;
                var stride = width * bpp;
                var raw = new byte[(stride + 1) * height];
                idat.Position = 0;
                using (var inflate = new DeflateStream(idat, CompressionMode.Decompress))
                {
                    var read = 0;
                    while (read < raw.Length)
                    {
                        var n = inflate.Read(raw, read, raw.Length - read);
                        if (n == 0) return false;
                        read += n;
                    }
                }

                rgba = new byte[stride * height];
                for (var y = 0; y < height; y++)
                {
                    var filter = raw[y * (stride + 1)];
                    var src = y * (stride + 1) + 1;
                    var row = y * stride;
                    var prev = row - stride;
                    for (var x = 0; x < stride; x++)
                    {
                        int a = x >= bpp ? rgba[row + x - bpp] : 0;
                        int b = y > 0 ? rgba[prev + x] : 0;
                        int c = x >= bpp && y > 0 ? rgba[prev + x - bpp] : 0;
                        int v = raw[src + x];
                        v += filter switch
                        {
                            1 => a,
                            2 => b,
                            3 => (a + b) / 2,
                            4 => Paeth(a, b, c),
                            _ => 0,
                        };
                        rgba[row + x] = (byte)v;
                    }
                }

                // Premultiplied BGRA to straight RGBA.
                for (var i = 0; i < rgba.Length; i += 4)
                {
                    var blue = rgba[i];
                    var red = rgba[i + 2];
                    var alpha = rgba[i + 3];
                    rgba[i] = Unpremultiply(red, alpha);
                    rgba[i + 1] = Unpremultiply(rgba[i + 1], alpha);
                    rgba[i + 2] = Unpremultiply(blue, alpha);
                }
                return true;
            }
            catch (Exception)
            {
                rgba = null;
                return false;
            }
        }

        private static bool HasSignature(byte[] png)
        {
            for (var i = 0; i < Signature.Length; i++)
                if (png[i] != Signature[i]) return false;
            return true;
        }

        private static int ReadInt(byte[] b, int at) => (b[at] << 24) | (b[at + 1] << 16) | (b[at + 2] << 8) | b[at + 3];

        private static int Paeth(int a, int b, int c)
        {
            var p = a + b - c;
            int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
            return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
        }

        private static byte Unpremultiply(byte value, byte alpha) =>
            alpha == 0 ? (byte)0 : (byte)Math.Min(255, (value * 255 + alpha / 2) / alpha);
    }
}
