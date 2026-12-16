using System;
using System.Collections.Generic;
using System.Numerics;

namespace DeadSpace.Formats.M3g
{
    public class M3gMesh : M3gNode
    {
        public override M3gObjectType Type => M3gObjectType.Mesh;
        public M3gVertexBuffer VertexBuffer { get; internal set; }
        public IReadOnlyList<M3gSubmesh> Submeshes { get; internal set; } = Array.Empty<M3gSubmesh>();
    }

    /// <summary>Palette-skinned mesh: per-vertex bone indices/weights index into <see cref="BonePalette"/>.</summary>
    public sealed class M3gSkinnedMesh : M3gMesh
    {
        public override M3gObjectType Type => M3gObjectType.SkinnedMesh;
        public M3gGroup Skeleton { get; internal set; }
        public M3gVertexArray BoneIndices { get; internal set; }
        public M3gVertexArray BoneWeights { get; internal set; }
        public IReadOnlyList<M3gNode> BonePalette { get; internal set; } = Array.Empty<M3gNode>();
    }

    /// <summary>Engine extension: one draw call of a mesh (index buffer + appearance).</summary>
    public sealed class M3gSubmesh : M3gObject
    {
        public override M3gObjectType Type => M3gObjectType.Submesh;
        public M3gTriangleStripArray Indices { get; internal set; }
        public M3gAppearance Appearance { get; internal set; }
    }

    public sealed class M3gVertexBuffer : M3gObject
    {
        public override M3gObjectType Type => M3gObjectType.VertexBuffer;

        /// <summary>RGBA used when there is no color array.</summary>
        public uint DefaultColor { get; internal set; }

        /// <summary>Decoded position = Positions * PositionScale + PositionBias.</summary>
        public M3gVertexArray Positions { get; internal set; }
        public Vector3 PositionBias { get; internal set; }
        public float PositionScale { get; internal set; } = 1f;

        public M3gVertexArray Normals { get; internal set; }
        public M3gVertexArray Colors { get; internal set; }
        public IReadOnlyList<TexCoordSet> TexCoords { get; internal set; } = Array.Empty<TexCoordSet>();

        public readonly struct TexCoordSet
        {
            public readonly M3gVertexArray Array;
            public readonly Vector3 Bias;
            public readonly float Scale;

            public TexCoordSet(M3gVertexArray array, Vector3 bias, float scale)
            {
                Array = array;
                Bias = bias;
                Scale = scale;
            }
        }
    }

    /// <summary>Packed per-vertex data. Component size is 1 (signed byte), 2 (signed short) or 4 (float).</summary>
    public sealed class M3gVertexArray : M3gObject
    {
        public override M3gObjectType Type => M3gObjectType.VertexArray;
        public int ComponentSize { get; internal set; }
        public int ComponentCount { get; internal set; }
        public int VertexCount { get; internal set; }

        /// <summary>Raw little-endian component data, VertexCount * ComponentCount * ComponentSize bytes.</summary>
        public byte[] Data { get; internal set; }

        /// <summary>Component as a signed integer (sizes 1 and 2) or float bits converted (size 4).</summary>
        public float Get(int vertex, int component)
        {
            var i = (vertex * ComponentCount + component) * ComponentSize;
            return ComponentSize switch
            {
                1 => (sbyte)Data[i],
                2 => (short)(Data[i] | Data[i + 1] << 8),
                _ => BitConverter.ToSingle(Data, i),
            };
        }

        /// <summary>Component interpreted as unsigned (colors, bone indices).</summary>
        public int GetUnsigned(int vertex, int component)
        {
            var i = (vertex * ComponentCount + component) * ComponentSize;
            return ComponentSize switch
            {
                1 => Data[i],
                2 => Data[i] | Data[i + 1] << 8,
                _ => BitConverter.ToInt32(Data, i),
            };
        }
    }

    /// <summary>Index buffer. Strips in the shipped data always have length 3, i.e. plain triangle lists.</summary>
    public sealed class M3gTriangleStripArray : M3gObject
    {
        public override M3gObjectType Type => M3gObjectType.TriangleStripArray;

        /// <summary>Explicit indices, or null when the strips use consecutive indices from <see cref="FirstIndex"/>.</summary>
        public int[] Indices { get; internal set; }
        public int FirstIndex { get; internal set; }
        public int[] StripLengths { get; internal set; }

        /// <summary>Converts the strips into a triangle list with consistent winding.</summary>
        public int[] ToTriangleList()
        {
            var triangles = new List<int>();
            var cursor = 0;
            foreach (var length in StripLengths)
            {
                for (var i = 2; i < length; i++)
                {
                    var a = IndexAt(cursor + i - 2);
                    var b = IndexAt(cursor + i - 1);
                    var c = IndexAt(cursor + i);
                    // Every other triangle in a strip has reversed winding.
                    if ((i & 1) == 0) { triangles.Add(a); triangles.Add(b); triangles.Add(c); }
                    else { triangles.Add(b); triangles.Add(a); triangles.Add(c); }
                }
                cursor += length;
            }
            return triangles.ToArray();
        }

        private int IndexAt(int i) => Indices != null ? Indices[i] : FirstIndex + i;
    }
}
