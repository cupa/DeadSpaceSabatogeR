using System;
using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace DeadSpace.Formats.Common
{
    /// <summary>Little-endian sequential reader over a byte array. Throws FormatException on overrun.</summary>
    public sealed class ByteReader
    {
        private readonly byte[] _data;
        private readonly int _end;

        public ByteReader(byte[] data) : this(data, 0, data.Length) { }

        public ByteReader(byte[] data, int start, int length)
        {
            _data = data ?? throw new ArgumentNullException(nameof(data));
            if (start < 0 || length < 0 || start + length > data.Length) throw new ArgumentOutOfRangeException(nameof(length));
            Position = start;
            _end = start + length;
        }

        public int Position { get; set; }
        public int End => _end;
        public int Remaining => _end - Position;
        public byte[] Buffer => _data;

        public byte U8() => _data[Take(1)];
        public sbyte I8() => (sbyte)_data[Take(1)];
        public bool Bool() => U8() != 0;
        public ushort U16() => BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(Take(2), 2));
        public short I16() => BinaryPrimitives.ReadInt16LittleEndian(_data.AsSpan(Take(2), 2));
        public uint U32() => BinaryPrimitives.ReadUInt32LittleEndian(_data.AsSpan(Take(4), 4));
        public int I32() => BinaryPrimitives.ReadInt32LittleEndian(_data.AsSpan(Take(4), 4));
        public float F32() => BitConverter.Int32BitsToSingle(I32());

        public Vector3 Vec3() => new(F32(), F32(), F32());

        public Matrix4x4 Matrix()
        {
            // Stored row-major, as in JSR-184.
            return new Matrix4x4(
                F32(), F32(), F32(), F32(),
                F32(), F32(), F32(), F32(),
                F32(), F32(), F32(), F32(),
                F32(), F32(), F32(), F32());
        }

        public byte[] Bytes(int count)
        {
            var at = Take(count);
            var result = new byte[count];
            System.Buffer.BlockCopy(_data, at, result, 0, count);
            return result;
        }

        /// <summary>A view of the next <paramref name="count"/> bytes without copying.</summary>
        public ArraySegment<byte> Segment(int count) => new(_data, Take(count), count);

        public void Skip(int count) => Take(count);

        public string NullTerminatedString()
        {
            var start = Position;
            while (U8() != 0) { }
            return Encoding.UTF8.GetString(_data, start, Position - start - 1);
        }

        private int Take(int count)
        {
            if (count < 0 || Position + count > _end)
                throw new FormatException($"Read of {count} bytes at {Position} runs past the end ({_end}).");
            var at = Position;
            Position += count;
            return at;
        }
    }
}
