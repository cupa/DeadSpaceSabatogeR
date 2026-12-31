using System;
using System.Linq;
using System.Reflection;
using DeadSpace.DataSource;
using DeadSpace.Formats.M3g;
using DeadSpace.Formats.Textures;
using DeadSpace.Import;
using NUnit.Framework;
using UnityEngine;

namespace DeadSpace.Tests
{
    /// <summary>
    /// The iPad's reflections: the six pictures of each cube must carry on into one another across every edge. Out of
    /// place, a reflection is cut off along a hard line wherever it crosses from one to the next.
    /// </summary>
    public sealed class ReflectionCubeTests
    {
        [TestCase("Env", 2f)]
        [TestCase("Char", 20f)]
        public void Faces_MeetAtTheirEdges(string which, float most)
        {
            var path = Environment.GetEnvironmentVariable("DEADSPACE_IPA");
            if (string.IsNullOrEmpty(path)) path = new GameDataLocator().SavedIpaPath;
            if (!IpaValidator.Validate(path).IsValid) Assert.Ignore("No valid IPA configured (set DEADSPACE_IPA).");
            using var files = new LayeredFileSystem(null, new IpaFileSystem(path));
            if (!files.HasHd) Assert.Ignore("Not the iPad release.");
            files.UseHd = true;

            const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Static;
            var prefix = (string)typeof(SpecularMaps).GetField(which + "Cube", hidden).GetValue(null);
            var names = (string[])typeof(SpecularMaps).GetField(which + "Faces", hidden).GetValue(null);
            Assert.That(names.Distinct().Count(), Is.EqualTo(6));
            var faces = names.Select(n => DecodedImage.FromM3g(M3gFile.Parse(files.ReadAllBytes(prefix + n + ".m3g"))
                .OfType<M3gImage2D>().First(i => !i.IsPlaceholder && i.Pixels != null))).ToArray();

            var size = faces[0].Width;
            float apart = 0f;
            var count = 0;
            for (var face = 0; face < 6; face++)
            for (var side = 0; side < 4; side++)
            for (var k = 0; k < size; k++)
            {
                // A pixel on the edge, and the one half a pixel over it, on whichever face that is.
                var along = (k + 0.5f) / size * 2f - 1f;
                var edge = side % 2 == 0 ? -1f : 1f;
                var inside = side < 2 ? new Vector2(edge, along) : new Vector2(along, edge);
                var over = inside + (side < 2 ? new Vector2(edge, 0f) : new Vector2(0f, edge)) / size;
                var (next, there) = Lookup(Direction(face, over));
                Assert.That(next, Is.Not.EqualTo(face));
                Color32 a = Pixel(faces[face], inside), b = Pixel(faces[next], there);
                apart += (Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b)) / 3f;
                count++;
            }
            Assert.That(apart / count, Is.LessThan(most), "mean difference across the edges, of 255");
        }

        private static Color32 Pixel(DecodedImage image, Vector2 at)
        {
            int Place(float v) => Mathf.Clamp((int)((v + 1f) * 0.5f * image.Width), 0, image.Width - 1);
            var i = (Place(at.y) * image.Width + Place(at.x)) * 4;
            return new Color32(image.Rgba[i], image.Rgba[i + 1], image.Rgba[i + 2], 255);
        }

        // The cube map layout every graphics API shares: faces +X, -X, +Y, -Y, +Z, -Z, rows from the top.
        private static Vector3 Direction(int face, Vector2 at) => face switch
        {
            0 => new Vector3(1f, -at.y, -at.x),
            1 => new Vector3(-1f, -at.y, at.x),
            2 => new Vector3(at.x, 1f, at.y),
            3 => new Vector3(at.x, -1f, -at.y),
            4 => new Vector3(at.x, -at.y, 1f),
            _ => new Vector3(-at.x, -at.y, -1f),
        };

        private static (int Face, Vector2 At) Lookup(Vector3 d)
        {
            float x = Mathf.Abs(d.x), y = Mathf.Abs(d.y), z = Mathf.Abs(d.z);
            if (x >= y && x >= z) return d.x > 0f ? (0, new Vector2(-d.z, -d.y) / x) : (1, new Vector2(d.z, -d.y) / x);
            if (y >= z) return d.y > 0f ? (2, new Vector2(d.x, d.z) / y) : (3, new Vector2(d.x, -d.z) / y);
            return d.z > 0f ? (4, new Vector2(d.x, -d.y) / z) : (5, new Vector2(-d.x, -d.y) / z);
        }
    }
}
