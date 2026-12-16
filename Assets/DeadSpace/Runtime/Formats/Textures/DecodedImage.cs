using System;
using DeadSpace.Formats.M3g;

namespace DeadSpace.Formats.Textures
{
    /// <summary>
    /// An uncompressed RGBA32 image. Rows are in OpenGL order as stored by the game (first row = bottom, v = 0),
    /// which is also Unity's texture layout, so data and UVs can be used without flipping.
    /// </summary>
    public sealed class DecodedImage
    {
        public int Width { get; }
        public int Height { get; }
        public byte[] Rgba { get; }
        public bool HasAlpha { get; }

        public DecodedImage(int width, int height, byte[] rgba, bool hasAlpha)
        {
            Width = width;
            Height = height;
            Rgba = rgba;
            HasAlpha = hasAlpha;
        }

        /// <summary>Decodes the base level of any supported M3G image format.</summary>
        public static DecodedImage FromM3g(M3gImage2D image)
        {
            if (image.Pixels == null) throw new ArgumentException("Mutable images have no pixel data.");
            int w = image.Width, h = image.Height;
            var src = image.Pixels;

            // Compressed formats hold a mip chain; decode its first non-empty level.
            if (image.Format == M3gImageFormat.Etc1)
            {
                var level = FirstNonEmptyLevel(src, ref w, ref h, Etc1Decoder.LevelSize);
                var pixels = new byte[w * h * 4];
                Etc1Decoder.Decode(level, w, h, pixels);
                return new DecodedImage(w, h, pixels, false);
            }
            if (image.Format is M3gImageFormat.Pvrtc4Rgb or M3gImageFormat.Pvrtc4Rgba)
            {
                var level = FirstNonEmptyLevel(src, ref w, ref h, PvrtcDecoder.LevelSize4bpp);
                var pixels = new byte[w * h * 4];
                PvrtcDecoder.Decode4bpp(level, w, h, pixels);
                return new DecodedImage(w, h, pixels, image.Format == M3gImageFormat.Pvrtc4Rgba);
            }

            // Raw formats: a single level.
            var rgba = new byte[w * h * 4];
            switch (image.Format)
            {
                case M3gImageFormat.Rgba:
                    Buffer.BlockCopy(src, 0, rgba, 0, rgba.Length);
                    return new DecodedImage(w, h, rgba, true);

                case M3gImageFormat.Rgb:
                    ExpandChannels(src, rgba, 3, (s, i, d, o) => { d[o] = s[i]; d[o + 1] = s[i + 1]; d[o + 2] = s[i + 2]; d[o + 3] = 255; });
                    return new DecodedImage(w, h, rgba, false);

                case M3gImageFormat.Luminance:
                    ExpandChannels(src, rgba, 1, (s, i, d, o) => { d[o] = d[o + 1] = d[o + 2] = s[i]; d[o + 3] = 255; });
                    return new DecodedImage(w, h, rgba, false);

                case M3gImageFormat.LuminanceAlpha:
                    ExpandChannels(src, rgba, 2, (s, i, d, o) => { d[o] = d[o + 1] = d[o + 2] = s[i]; d[o + 3] = s[i + 1]; });
                    return new DecodedImage(w, h, rgba, true);

                case M3gImageFormat.Alpha:
                    ExpandChannels(src, rgba, 1, (s, i, d, o) => { d[o] = d[o + 1] = d[o + 2] = 255; d[o + 3] = s[i]; });
                    return new DecodedImage(w, h, rgba, true);

                default:
                    throw new NotSupportedException($"Image format {image.Format} is not supported.");
            }
        }

        /// <summary>
        /// Some shipped mip chains have an all-zero base level (the game skipped it to save memory);
        /// returns the first level that holds data, updating the dimensions to match.
        /// </summary>
        private static ReadOnlySpan<byte> FirstNonEmptyLevel(byte[] chain, ref int width, ref int height, Func<int, int, int> levelSize)
        {
            var offset = 0;
            while (true)
            {
                var size = levelSize(width, height);
                var level = new ReadOnlySpan<byte>(chain, offset, size);
                var isLast = offset + size >= chain.Length || (width == 1 && height == 1);
                if (isLast || !IsAllZero(level)) return level;
                offset += size;
                width = Math.Max(1, width / 2);
                height = Math.Max(1, height / 2);
            }
        }

        private static bool IsAllZero(ReadOnlySpan<byte> data)
        {
            foreach (var b in data)
                if (b != 0) return false;
            return true;
        }

        private delegate void PixelCopy(byte[] src, int srcIndex, byte[] dst, int dstIndex);

        private static void ExpandChannels(byte[] src, byte[] dst, int srcChannels, PixelCopy copy)
        {
            var pixels = dst.Length / 4;
            for (var p = 0; p < pixels; p++) copy(src, p * srcChannels, dst, p * 4);
        }
    }
}
