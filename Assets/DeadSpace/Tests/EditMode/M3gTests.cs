using System;
using System.Linq;
using DeadSpace.Formats.M3g;
using NUnit.Framework;

namespace DeadSpace.Tests
{
    public class M3gTests
    {
        [Test]
        public void AllM3gFiles_Parse()
        {
            var files = TestGameData.Files;
            var count = 0;
            foreach (var path in files.Enumerate(""))
            {
                if (!path.EndsWith(".m3g")) continue;
                var file = M3gFile.Parse(files.ReadAllBytes(path));
                Assert.That(file.Header, Is.Not.Null, path);
                Assert.That(file.Roots.Count, Is.GreaterThan(0), path);
                count++;
            }
            Assert.That(count, Is.EqualTo(265));
        }

        [Test]
        public void Model_HasMeshesWithValidIndices()
        {
            var file = M3gFile.Parse(TestGameData.Files.ReadAllBytes("models/corer.m3g"));
            var meshes = file.OfType<M3gMesh>().ToList();
            Assert.That(meshes, Is.Not.Empty);

            foreach (var mesh in meshes)
            {
                var vertexCount = mesh.VertexBuffer.Positions.VertexCount;
                foreach (var submesh in mesh.Submeshes)
                {
                    var triangles = submesh.Indices.ToTriangleList();
                    Assert.That(triangles.Length % 3, Is.EqualTo(0));
                    Assert.That(triangles.All(i => i >= 0 && i < vertexCount), Is.True, mesh.ToString());
                }
            }
        }

        [Test]
        public void SlerpKeyframes_DecodeToUnitQuaternions()
        {
            var file = M3gFile.Parse(TestGameData.Files.ReadAllBytes("models/brute.m3g"));
            var checkedCount = 0;
            foreach (var seq in file.OfType<M3gKeyframeSequence>())
            {
                if (seq.Interpolation != M3gInterpolation.Slerp || seq.ComponentCount != 4) continue;
                for (var k = 0; k < seq.KeyframeCount; k++)
                {
                    double lengthSq = 0;
                    for (var c = 0; c < 4; c++) lengthSq += seq.Value(k, c) * seq.Value(k, c);
                    Assert.That(Math.Sqrt(lengthSq), Is.EqualTo(1.0).Within(0.02), seq.ToString());
                    checkedCount++;
                }
            }
            Assert.That(checkedCount, Is.GreaterThan(0));
        }

        [Test]
        public void SkinnedMesh_WeightsAreNormalized()
        {
            var file = M3gFile.Parse(TestGameData.Files.ReadAllBytes("models/brute.m3g"));
            var skinned = file.OfType<M3gSkinnedMesh>().FirstOrDefault();
            Assume.That(skinned, Is.Not.Null, "brute.m3g has no skinned mesh");

            var weights = skinned.BoneWeights;
            var indices = skinned.BoneIndices;
            TestContext.WriteLine($"weights: size {weights.ComponentSize} x{weights.ComponentCount}; " +
                                  $"indices: size {indices.ComponentSize} x{indices.ComponentCount}; palette {skinned.BonePalette.Count}");
            Assert.That(weights.VertexCount, Is.EqualTo(skinned.VertexBuffer.Positions.VertexCount));
            for (var v = 0; v < indices.VertexCount; v++)
            {
                for (var c = 0; c < indices.ComponentCount; c++)
                    Assert.That(indices.GetUnsigned(v, c), Is.LessThan(skinned.BonePalette.Count));

                var sum = 0f;
                for (var c = 0; c < weights.ComponentCount; c++) sum += weights.Get(v, c);
                Assert.That(sum, Is.EqualTo(1f).Within(0.01f), $"vertex {v}");
            }
        }

        [Test]
        public void TextureFiles_ContainRealImages()
        {
            var file = M3gFile.Parse(TestGameData.Files.ReadAllBytes("textures/texture_boss_01.m3g"));
            var image = file.OfType<M3gImage2D>().Single();
            Assert.That(image.Format, Is.EqualTo(M3gImageFormat.Etc1));
            Assert.That(image.Width, Is.EqualTo(1024));
            Assert.That(image.IsPlaceholder, Is.False);
        }
    }
}
