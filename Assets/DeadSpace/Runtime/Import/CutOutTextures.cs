using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.Import
{
    /// <summary>
    /// A cut-out material's texture with the colour of its cut-away texels filled in from the kept ones around them.
    /// What a cut-out hides can be any colour (the Brute's teeth card is blue behind its teeth): drawn at a
    /// distance, through the texture's smaller mip levels, that colour bleeds into the teeth left showing, and the
    /// mouth turns blue. Filled in, the smaller levels average only colours that are really drawn.
    /// </summary>
    public static class CutOutTextures
    {
        // Texels this solid give their colour; any less solid take it from them (alpha unchanged). Not just the cut
        // ones (under half): the card's soft edge is the teeth's colour already mixed with the blue behind them,
        // and the part of it the cut-out keeps showed as a purple fringe round the uber brute's teeth.
        private const byte Kept = 242;
        private static readonly Dictionary<Texture, Texture2D> Filled = new();

        /// <summary>The filled-in copy of <paramref name="source"/> (made once per texture), or it unchanged if it can't be read.</summary>
        public static Texture For(Texture source)
        {
            if (source == null) return null;
            if (Filled.TryGetValue(source, out var made) && made != null) return made;
            made = Fill(source);
            if (made == null) return source;
            Filled[source] = made;
            return made;
        }

        private static Texture2D Fill(Texture source)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return null;
            int w = source.width, h = source.height;
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default);
            Graphics.Blit(source, rt);
            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var texture = new Texture2D(w, h, TextureFormat.RGBA32, mipChain: true, linear: false)
            {
                name = source.name, wrapMode = source.wrapMode, filterMode = source.filterMode, anisoLevel = source.anisoLevel,
            };
            texture.ReadPixels(new Rect(0, 0, w, h), 0, 0, recalculateMipMaps: false);
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);

            var pixels = texture.GetPixelData<Color32>(0);
            var copy = pixels.ToArray();
            KeyOutBackdrop(copy);
            if (!PushPull(copy, w, h)) return null;
            pixels.CopyFrom(copy);
            texture.Apply(updateMipmaps: true, makeNoLongerReadable: true);
            return texture;
        }

        /// <summary>
        /// The card's backdrop is blue to purple, and on the uber brute's skin its alpha doesn't cut all of it away
        /// (much of it is half to fully solid): every texel of that colour is cut away whatever its alpha, so the
        /// mouth shows none of it. Teeth and gums are warm (red over blue) and grey, and stay.
        /// </summary>
        public static int KeyOutBackdrop(Color32[] pixels)
        {
            var keyed = 0;
            for (var i = 0; i < pixels.Length; i++)
            {
                var p = pixels[i];
                if (p.a == 0 || !IsBackdrop(p)) continue;
                pixels[i] = new Color32(p.r, p.g, p.b, 0);
                keyed++;
            }
            return keyed;
        }

        /// <summary>Blue, or purple (blue with red, both well over the green).</summary>
        public static bool IsBackdrop(Color32 p) => p.b > p.g * 1.2f + 4 && p.b * 1.25f >= p.r;

        /// <summary>
        /// Fills the colour of every texel that isn't fully solid from the solid texels nearest it: each coarser level
        /// averages the kept colours under it, and a cut-away texel takes the average of the first level up that has
        /// any. Alpha is left as it is. False when nothing is cut away (or nothing kept).
        /// </summary>
        public static bool PushPull(Color32[] pixels, int width, int height)
        {
            var any = false;
            var all = true;
            foreach (var p in pixels)
            {
                if (p.a < Kept) any = true;
                else all = false;
            }
            if (!any || all) return false;

            // Levels of (r, g, b, weight) sums, halving until 1 x 1.
            var levels = new List<(Vector4[] Sum, int W, int H)>();
            var level = new Vector4[width * height];
            for (var i = 0; i < pixels.Length; i++)
                level[i] = pixels[i].a >= Kept ? new Vector4(pixels[i].r, pixels[i].g, pixels[i].b, 1f) : Vector4.zero;
            levels.Add((level, width, height));
            int lw = width, lh = height;
            while (lw > 1 || lh > 1)
            {
                int nw = Mathf.Max(1, (lw + 1) / 2), nh = Mathf.Max(1, (lh + 1) / 2);
                var next = new Vector4[nw * nh];
                for (var y = 0; y < lh; y++)
                for (var x = 0; x < lw; x++)
                    next[(y / 2) * nw + x / 2] += level[y * lw + x];
                levels.Add((next, nw, nh));
                level = next;
                lw = nw;
                lh = nh;
            }

            // Down again: a level's texels with no kept colour under them take their parent's (already filled) colour.
            for (var l = levels.Count - 2; l >= 0; l--)
            {
                var (sum, w, h) = levels[l];
                var (parent, pw, _) = levels[l + 1];
                for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                {
                    var i = y * w + x;
                    if (sum[i].w > 0f) continue;
                    var p = parent[(y / 2) * pw + x / 2];
                    sum[i] = p.w > 0f ? p / p.w : p;
                }
            }

            var top = levels[0].Sum;
            for (var i = 0; i < pixels.Length; i++)
            {
                if (pixels[i].a >= Kept) continue;
                var s = top[i];
                var c = s.w > 0f ? s / s.w : s;
                pixels[i] = new Color32((byte)Mathf.Clamp(Mathf.RoundToInt(c.x), 0, 255), (byte)Mathf.Clamp(Mathf.RoundToInt(c.y), 0, 255),
                    (byte)Mathf.Clamp(Mathf.RoundToInt(c.z), 0, 255), pixels[i].a);
            }
            return true;
        }
    }
}
