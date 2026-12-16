using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using DeadSpace.Formats.M3g;
using DeadSpace.Formats.Textures;
using DeadSpace.Import;
using UnityEditor;
using UnityEngine;

namespace DeadSpace.Editor
{
    /// <summary>
    /// Turns the HD texture pack inside a Dead Space Reanimated APK into texture overrides. The pack's images are
    /// KTX files named by a hash of the original upload (ETC1, or ATC with alpha for the textures that have it),
    /// with no record of which texture each replaces; the APK also carries the game's own data, so each one is
    /// matched by picture: its small mip against every original of the same shape shrunk to that size. The
    /// matches are written as PNGs under their override names, with a report of what matched how well.
    /// </summary>
    public static class ReanimatedTexturePack
    {
        private const string HdPrefix = "assets/texture_hd/";
        public const string ReportName = "reanimated_pack_report.txt";
        private const string DataPrefix = "assets/game/assets/published/";
        private const int GlEtc1 = 0x8D64, GlAtcRgb = 0x8C92, GlAtcExplicit = 0x8C93, GlAtcInterpolated = 0x87EE;
        private static readonly string[] TextureFolders = { "textures/", "textures_uncompressed/", "ParticleBaseTextures/" };

        [MenuItem("Dead Space/Import Reanimated Texture Pack...")]
        private static void ImportMenu()
        {
            var apk = EditorUtility.OpenFilePanel("Dead Space Reanimated APK", "", "apk");
            if (string.IsNullOrEmpty(apk)) return;
            var report = Import(apk, TextureOverrides.DefaultFolder);
            EditorUtility.DisplayDialog("Reanimated texture pack", report, "OK");
        }

        private sealed class Original
        {
            public string Key;
            public int Width, Height;
            public DecodedImage Image;
        }

        private sealed class Hd
        {
            public string Entry;
            public int Format, Width, Height;
            public List<(int Width, int Height, int Offset, int Size)> Levels = new();
            public byte[] Data;
        }

        /// <summary>Writes the pack's images into <paramref name="folder"/>; returns a one-paragraph summary.</summary>
        public static string Import(string apkPath, string folder)
        {
            using var zip = ZipFile.OpenRead(apkPath);
            var originals = ReadOriginals(zip);
            var packs = zip.Entries.Where(e => e.FullName.StartsWith(HdPrefix) && e.FullName.EndsWith(".ktx"))
                .Select(ReadKtx).Where(k => k != null).ToList();

            // Every (pack image, original) pair of the same shape, scored by how far apart they look.
            var pairs = new List<(float Score, Hd Hd, Original Original)>();
            for (var i = 0; i < packs.Count; i++)
            {
                var hd = packs[i];
                EditorUtility.DisplayProgressBar("Reanimated texture pack", "Matching " + Path.GetFileName(hd.Entry), (float)i / packs.Count);
                var (sw, sh, small) = SmallMip(hd);
                if (small == null) continue;
                foreach (var original in originals)
                {
                    if (!SameShape(hd, original)) continue;
                    var shrunk = Shrink(original.Image, sw, sh);
                    pairs.Add((Difference(small, shrunk), hd, original));
                }
            }

            // Best pairs first, each image and each original used once.
            var taken = new HashSet<Hd>();
            var used = new HashSet<Original>();
            var matches = new List<(float Score, Hd Hd, Original Original)>();
            foreach (var pair in pairs.OrderBy(p => p.Score))
            {
                if (pair.Score > MaxDifference) break;
                if (taken.Contains(pair.Hd) || used.Contains(pair.Original)) continue;
                taken.Add(pair.Hd);
                used.Add(pair.Original);
                matches.Add(pair);
            }

            Directory.CreateDirectory(folder);
            // What an earlier import wrote goes first (a pick it no longer makes mustn't stay behind).
            var reportPath = Path.Combine(folder, ReportName);
            if (File.Exists(reportPath))
                foreach (var line in File.ReadAllLines(reportPath))
                {
                    var name = line.Split(' ')[0];
                    if (!name.EndsWith(".png")) continue;
                    var old = Path.Combine(folder, name.Replace('/', Path.DirectorySeparatorChar));
                    if (File.Exists(old)) File.Delete(old);
                }
            var report = new StringBuilder();
            report.AppendLine("Reanimated texture pack -> texture overrides");
            report.AppendLine("score = average difference (0-255) between the pack image's small mip and the original shrunk to it");
            report.AppendLine();
            var written = 0;
            for (var i = 0; i < matches.Count; i++)
            {
                var (score, hd, original) = matches[i];
                EditorUtility.DisplayProgressBar("Reanimated texture pack", "Writing " + original.Key, (float)i / matches.Count);
                var rgba = Decode(hd, 0);
                if (rgba == null) continue;
                var texture = new Texture2D(hd.Width, hd.Height, TextureFormat.RGBA32, false);
                texture.SetPixelData(rgba, 0);
                texture.Apply(false, false);
                var path = Path.Combine(folder, original.Key.Replace('/', Path.DirectorySeparatorChar) + ".png");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, texture.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(texture);
                written++;
                report.AppendLine($"{original.Key + ".png",-64} {original.Width}x{original.Height} -> {hd.Width}x{hd.Height}  score {score:F1}  ({Path.GetFileName(hd.Entry)})");
            }
            EditorUtility.ClearProgressBar();
            foreach (var hd in packs.Where(p => !taken.Contains(p)))
            {
                var best = pairs.Where(p => p.Hd == hd).OrderBy(p => p.Score).FirstOrDefault();
                report.AppendLine($"left out: pack image {Path.GetFileName(hd.Entry)} {hd.Width}x{hd.Height}" +
                                  (best.Original != null ? $" (closest {best.Original.Key}, score {best.Score:F1})" : " (no original of its shape)"));
            }
            File.WriteAllText(reportPath, report.ToString());
            var summary = $"Wrote {written} of {packs.Count} pack images as overrides in {folder} (originals: {originals.Count}). " +
                          $"See reanimated_pack_report.txt there for the matches.";
            Debug.Log("[ReanimatedTexturePack] " + summary);
            return summary;
        }

        private static List<Original> ReadOriginals(ZipArchive zip)
        {
            var list = new List<Original>();
            foreach (var entry in zip.Entries)
            {
                if (!entry.FullName.StartsWith(DataPrefix) || !entry.FullName.EndsWith(".m3g")) continue;
                var gamePath = entry.FullName.Substring(DataPrefix.Length);
                M3gFile file;
                try
                {
                    file = M3gFile.Parse(Read(entry));
                }
                catch
                {
                    continue;
                }
                var images = file.OfType<M3gImage2D>().Where(i => !i.IsPlaceholder).ToList();
                var ownTexture = TextureFolders.Any(f => gamePath.StartsWith(f, StringComparison.OrdinalIgnoreCase));
                for (var i = 0; i < images.Count; i++)
                {
                    if (images[i].Pixels == null) continue;
                    DecodedImage decoded;
                    try
                    {
                        decoded = DecodedImage.FromM3g(images[i]);
                    }
                    catch
                    {
                        continue;
                    }
                    var key = ownTexture && i == 0 ? TextureOverrides.KeyFor(gamePath) : TextureOverrides.KeyFor(gamePath, i);
                    list.Add(new Original { Key = key, Width = decoded.Width, Height = decoded.Height, Image = decoded });
                }
            }
            return list;
        }

        private static Hd ReadKtx(ZipArchiveEntry entry)
        {
            var data = Read(entry);
            if (data.Length < 64 || data[1] != (byte)'K') return null;
            var hd = new Hd { Entry = entry.FullName, Data = data };
            hd.Format = BitConverter.ToInt32(data, 28);
            hd.Width = BitConverter.ToInt32(data, 36);
            hd.Height = BitConverter.ToInt32(data, 40);
            var mips = Math.Max(1, BitConverter.ToInt32(data, 56));
            var offset = 64 + BitConverter.ToInt32(data, 60);
            int w = hd.Width, h = hd.Height;
            for (var level = 0; level < mips && offset + 4 <= data.Length; level++)
            {
                var size = BitConverter.ToInt32(data, offset);
                hd.Levels.Add((w, h, offset + 4, size));
                offset += 4 + ((size + 3) & ~3);
                w = Math.Max(1, w / 2);
                h = Math.Max(1, h / 2);
            }
            return hd;
        }

        /// <summary>The pack image is the original 1x, 2x or 4x (or the same at a power of two), same proportions.</summary>
        private static bool SameShape(Hd hd, Original original)
        {
            if (hd.Width * original.Height != hd.Height * original.Width) return false;
            if (hd.Width % original.Width != 0) return false;
            var ratio = hd.Width / original.Width;
            return ratio is 1 or 2 or 4 or 8;
        }

        /// <summary>The pack image's mip about 16 across (decoded), for matching.</summary>
        private static (int Width, int Height, byte[] Rgba) SmallMip(Hd hd)
        {
            for (var level = 0; level < hd.Levels.Count; level++)
            {
                var (w, h, _, _) = hd.Levels[level];
                if (Math.Max(w, h) <= 16 || level == hd.Levels.Count - 1) return (w, h, Decode(hd, level));
            }
            return (0, 0, null);
        }

        private static byte[] Decode(Hd hd, int level)
        {
            var (w, h, offset, size) = hd.Levels[level];
            var data = new ReadOnlySpan<byte>(hd.Data, offset, Math.Min(size, hd.Data.Length - offset));
            var rgba = new byte[w * h * 4];
            try
            {
                switch (hd.Format)
                {
                    case GlEtc1: Etc1Decoder.Decode(data, w, h, rgba); break;
                    case GlAtcRgb: AtcDecoder.Decode(data, w, h, AtcDecoder.Variant.Rgb, rgba); break;
                    case GlAtcExplicit: AtcDecoder.Decode(data, w, h, AtcDecoder.Variant.ExplicitAlpha, rgba); break;
                    case GlAtcInterpolated: AtcDecoder.Decode(data, w, h, AtcDecoder.Variant.InterpolatedAlpha, rgba); break;
                    default: return null;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[ReanimatedTexturePack] {hd.Entry} level {level}: {e.Message}");
                return null;
            }
            return rgba;
        }

        /// <summary>A box-filtered copy at <paramref name="width"/> x <paramref name="height"/>.</summary>
        private static byte[] Shrink(DecodedImage image, int width, int height)
        {
            var result = new byte[width * height * 4];
            int sx = Math.Max(1, image.Width / width), sy = Math.Max(1, image.Height / height);
            for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                int r = 0, g = 0, b = 0, a = 0, n = 0;
                for (var j = 0; j < sy; j++)
                {
                    var row = Math.Min(image.Height - 1, y * sy + j) * image.Width;
                    for (var i = 0; i < sx; i++)
                    {
                        var o = (row + Math.Min(image.Width - 1, x * sx + i)) * 4;
                        r += image.Rgba[o];
                        g += image.Rgba[o + 1];
                        b += image.Rgba[o + 2];
                        a += image.Rgba[o + 3];
                        n++;
                    }
                }
                var p = (y * width + x) * 4;
                result[p] = (byte)(r / n);
                result[p + 1] = (byte)(g / n);
                result[p + 2] = (byte)(b / n);
                result[p + 3] = (byte)(a / n);
            }
            return result;
        }

        /// <summary>
        /// How far apart two images look (0-255): colours weighted by their alpha, and the alphas themselves, so the
        /// colour under fully transparent pixels (anything at all in effect textures) doesn't count.
        /// </summary>
        private static float Difference(byte[] a, byte[] b)
        {
            long sum = 0;
            for (var i = 0; i < a.Length; i += 4)
            {
                int aa = a[i + 3], ba = b[i + 3];
                for (var c = 0; c < 3; c++) sum += Math.Abs(a[i + c] * aa - b[i + c] * ba) / 255;
                sum += Math.Abs(aa - ba);
            }
            return sum / (a.Length / 4f * 4f);
        }

        // Matches further apart than this are left out (pack images that don't show their original, or none).
        private const float MaxDifference = 24f;

        private static byte[] Read(ZipArchiveEntry entry)
        {
            using var stream = entry.Open();
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return memory.ToArray();
        }
    }
}
