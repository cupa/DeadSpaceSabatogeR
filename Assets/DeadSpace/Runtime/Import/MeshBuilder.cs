using System;
using System.Collections.Generic;
using DeadSpace.Formats.M3g;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeadSpace.Import
{
    /// <summary>
    /// Builds Unity meshes from M3G vertex buffers and index buffers. Positions and UVs are dequantized
    /// (value * scale + bias), Z is mirrored into Unity space and triangle winding is reversed to match.
    /// Meshes are cached per (vertex buffer, index buffers) combination.
    /// </summary>
    public sealed class MeshBuilder : IDisposable
    {
        private readonly Dictionary<Key, Mesh> _cache = new();

        public Mesh Build(M3gVertexBuffer vertices, IReadOnlyList<M3gTriangleStripArray> submeshes)
        {
            if (vertices?.Positions == null || submeshes == null || submeshes.Count == 0) return null;

            var key = new Key(vertices, submeshes);
            if (_cache.TryGetValue(key, out var cached)) return cached;

            var mesh = new Mesh { name = vertices.Name ?? "m3g mesh" };
            var count = vertices.Positions.VertexCount;
            if (count > ushort.MaxValue) mesh.indexFormat = IndexFormat.UInt32;

            mesh.SetVertices(ReadPositions(vertices, count));
            if (vertices.Normals != null) mesh.SetNormals(ReadNormals(vertices.Normals, count));
            mesh.SetColors(ReadColors(vertices, count));
            for (var set = 0; set < vertices.TexCoords.Count && set < 8; set++)
            {
                var uvs = ReadTexCoords(vertices.TexCoords[set], count);
                if (uvs != null) mesh.SetUVs(set, uvs);
            }

            mesh.subMeshCount = submeshes.Count;
            for (var i = 0; i < submeshes.Count; i++)
                mesh.SetTriangles(ReverseWinding(submeshes[i]?.ToTriangleList() ?? Array.Empty<int>()), i, calculateBounds: false);

            mesh.RecalculateBounds();
            mesh.UploadMeshData(markNoLongerReadable: false); // kept readable for collision baking
            _cache[key] = mesh;
            return mesh;
        }

        public void Dispose()
        {
            foreach (var mesh in _cache.Values)
            {
                if (mesh == null) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(mesh);
                else UnityEngine.Object.DestroyImmediate(mesh);
            }
            _cache.Clear();
        }

        private static Vector3[] ReadPositions(M3gVertexBuffer vb, int count)
        {
            var array = vb.Positions;
            var scale = vb.PositionScale;
            var bias = vb.PositionBias;
            var result = new Vector3[count];
            for (var v = 0; v < count; v++)
            {
                result[v] = CoordinateSystem.Position(
                    array.Get(v, 0) * scale + bias.X,
                    array.Get(v, 1) * scale + bias.Y,
                    array.Get(v, 2) * scale + bias.Z);
            }
            return result;
        }

        private static Vector3[] ReadNormals(M3gVertexArray array, int count)
        {
            // Byte and short normals are normalized to [-1, 1]; direction is all that matters.
            var result = new Vector3[count];
            for (var v = 0; v < count; v++)
                result[v] = CoordinateSystem.Direction(array.Get(v, 0), array.Get(v, 1), array.Get(v, 2)).normalized;
            return result;
        }

        private static Color32[] ReadColors(M3gVertexBuffer vb, int count)
        {
            var result = new Color32[count];
            var colors = vb.Colors;
            if (colors == null)
            {
                var c = vb.DefaultColor;
                var fill = new Color32((byte)(c >> 16), (byte)(c >> 8), (byte)c, (byte)(c >> 24));
                for (var v = 0; v < count; v++) result[v] = fill;
                return result;
            }

            var hasAlpha = colors.ComponentCount >= 4;
            for (var v = 0; v < count; v++)
            {
                result[v] = new Color32(
                    (byte)colors.GetUnsigned(v, 0),
                    (byte)colors.GetUnsigned(v, 1),
                    (byte)colors.GetUnsigned(v, 2),
                    hasAlpha ? (byte)colors.GetUnsigned(v, 3) : (byte)255);
            }
            return result;
        }

        private static Vector2[] ReadTexCoords(M3gVertexBuffer.TexCoordSet set, int count)
        {
            if (set.Array == null) return null;
            var result = new Vector2[count];
            for (var v = 0; v < count; v++)
            {
                result[v] = new Vector2(
                    set.Array.Get(v, 0) * set.Scale + set.Bias.X,
                    set.Array.Get(v, 1) * set.Scale + set.Bias.Y);
            }
            return result;
        }

        private static int[] ReverseWinding(int[] triangles)
        {
            for (var i = 0; i + 2 < triangles.Length; i += 3)
                (triangles[i + 1], triangles[i + 2]) = (triangles[i + 2], triangles[i + 1]);
            return triangles;
        }

        private readonly struct Key : IEquatable<Key>
        {
            private readonly M3gVertexBuffer _vertices;
            private readonly int _hash;
            private readonly M3gTriangleStripArray[] _submeshes;

            public Key(M3gVertexBuffer vertices, IReadOnlyList<M3gTriangleStripArray> submeshes)
            {
                _vertices = vertices;
                _submeshes = new M3gTriangleStripArray[submeshes.Count];
                var hash = vertices.GetHashCode();
                for (var i = 0; i < submeshes.Count; i++)
                {
                    _submeshes[i] = submeshes[i];
                    hash = HashCode.Combine(hash, submeshes[i]);
                }
                _hash = hash;
            }

            public bool Equals(Key other)
            {
                if (_vertices != other._vertices || _submeshes.Length != other._submeshes.Length) return false;
                for (var i = 0; i < _submeshes.Length; i++)
                    if (_submeshes[i] != other._submeshes[i]) return false;
                return true;
            }

            public override bool Equals(object obj) => obj is Key k && Equals(k);
            public override int GetHashCode() => _hash;
        }
    }
}
