using System.IO;
using System.Linq;
using DeadSpace.Formats.M3g;
using DeadSpace.Formats.Textures;
using NUnit.Framework;
using UnityEngine;

namespace DeadSpace.Tests
{
    public class TextureDecodeTests
    {
        // One example per format: ETC1, PVRTC4 RGB, PVRTC4 RGBA, raw RGBA, raw RGB.
        private static readonly string[] Samples =
        {
            "textures/texture_boss_01.m3g",
            "models/texture_env_main_menu_objects_02.m3g",
            "models/texture_env_main_menu_01.m3g",
            "ParticleBaseTextures/texture_GlowDot.m3g",
            "textures_uncompressed/texture_dementia_battery_02.m3g",
        };

        [Test]
        public void SampleTextures_DecodeToNonUniformImages()
        {
            var previewDir = Path.Combine(Application.dataPath, "..", "Logs", "TexturePreview");
            Directory.CreateDirectory(previewDir);

            foreach (var path in Samples)
            {
                var file = M3gFile.Parse(TestGameData.Files.ReadAllBytes(path));
                var image = file.OfType<M3gImage2D>().First(i => !i.IsPlaceholder);
                var decoded = DecodedImage.FromM3g(image);

                // Some chains have a blank base level, in which case a smaller level is decoded.
                Assert.That(decoded.Width, Is.LessThanOrEqualTo(image.Width), path);
                Assert.That(decoded.Rgba.Length, Is.EqualTo(decoded.Width * decoded.Height * 4), path);
                Assert.That(CountDistinctColors(decoded.Rgba), Is.GreaterThan(16), $"{path} looks flat ({image.Format})");

                WritePreview(decoded, Path.Combine(previewDir, Path.GetFileNameWithoutExtension(path) + ".png"));
            }
        }

        [Test]
        public void AllTextures_Decode()
        {
            var files = TestGameData.Files;
            var decoded = 0;
            foreach (var path in files.Enumerate(""))
            {
                if (!path.EndsWith(".m3g")) continue;
                foreach (var image in M3gFile.Parse(files.ReadAllBytes(path)).OfType<M3gImage2D>())
                {
                    if (image.IsPlaceholder) continue;
                    Assert.DoesNotThrow(() => DecodedImage.FromM3g(image), path);
                    decoded++;
                }
            }
            Assert.That(decoded, Is.GreaterThan(200));
        }

        private static int CountDistinctColors(byte[] rgba)
        {
            var step = System.Math.Max(4, rgba.Length / 4 / 4096 * 4);
            return Enumerable.Range(0, rgba.Length / step)
                .Select(i => i * step)
                .Select(o => rgba[o] << 24 | rgba[o + 1] << 16 | rgba[o + 2] << 8 | rgba[o + 3])
                .Distinct()
                .Count();
        }

        private static void WritePreview(DecodedImage image, string path)
        {
            // Decoded rows are already in Unity's order (first row = bottom).
            var texture = new Texture2D(image.Width, image.Height, TextureFormat.RGBA32, false);
            texture.SetPixelData(image.Rgba, 0);
            texture.Apply();
            File.WriteAllBytes(path, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);
        }
    }
}
