using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace DeadSpace.Formats.Binx
{
    /// <summary>Kinds of field in a BINX type.</summary>
    public enum BinxFieldKind { Primitive = 1, PrimitiveArray = 3, Children = 4 }

    /// <summary>Primitive value encodings.</summary>
    public enum BinxPrimitive { None = 0, UInt16 = 4, Int32 = 5, UInt32 = 6, Bool = 9, Float = 11, String = 14 }

    public readonly struct BinxField
    {
        public readonly string Name;
        public readonly BinxFieldKind Kind;
        public readonly BinxPrimitive Primitive;
        public readonly int Offset;

        public BinxField(string name, BinxFieldKind kind, BinxPrimitive primitive, int offset)
        {
            Name = name;
            Kind = kind;
            Primitive = primitive;
            Offset = offset;
        }
    }

    public sealed class BinxType
    {
        public string Name { get; }
        public int Size { get; }
        public IReadOnlyList<BinxField> Fields { get; }

        internal BinxType(string name, int size, BinxField[] fields)
        {
            Name = name;
            Size = size;
            Fields = fields;
        }

        public int IndexOf(string field)
        {
            for (var i = 0; i < Fields.Count; i++)
                if (Fields[i].Name == field) return i;
            return -1;
        }
    }

    /// <summary>
    /// IronMonkey's "BINX" serialization (models/*.bin animation data, particles/*.bin effects): an IFF FORM/MSTR
    /// container whose chunks are BINX (version), HEDR (types), DATA (records), RLC0 (relocations, unused here),
    /// ROOT (named root records) and STRT (strings). All values little-endian except the IFF chunk headers.
    /// HEDR: type count, then per type: native id, [checksum if id ≠ 0], name, size, field count,
    ///       fields of (name, kind, primitive, offset). Names index STRT, where 0 is the empty string.
    /// DATA: record count, a table of (type index + 1, offset, size, flags), then the record bytes. A record is its
    ///       type's struct; each array field is (0, count) and its elements follow the struct in field order
    ///       (child arrays hold 1-based record indices).
    /// </summary>
    public sealed class BinxDocument
    {
        private readonly byte[] _data;
        private readonly int _dataStart;
        private readonly int _payloadStart;
        private readonly RecordEntry[] _records;
        private readonly Dictionary<string, int> _roots = new(StringComparer.Ordinal);

        public IReadOnlyList<string> Strings { get; }
        public IReadOnlyList<BinxType> Types { get; }
        public int RecordCount => _records.Length;

        public static bool IsBinx(ReadOnlySpan<byte> data) =>
            data.Length >= 12 && data[0] == 'F' && data[1] == 'O' && data[2] == 'R' && data[3] == 'M' &&
            data[8] == 'M' && data[9] == 'S' && data[10] == 'T' && data[11] == 'R';

        public BinxDocument(byte[] data)
        {
            _data = data ?? throw new ArgumentNullException(nameof(data));
            if (!IsBinx(data)) throw new FormatException("Not a BINX (FORM/MSTR) file.");

            int hedr = -1, hedrSize = 0, dataChunk = -1, dataSize = 0, root = -1, strt = -1;
            var position = 8 + 8 + (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(12));
            while (position + 8 <= data.Length)
            {
                var id = Encoding.ASCII.GetString(data, position, 4);
                var size = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(position + 4));
                var body = position + 8;
                if (body + size > data.Length) throw new FormatException($"Chunk {id} runs past the end.");
                switch (id)
                {
                    case "HEDR": hedr = body; hedrSize = size; break;
                    case "DATA": dataChunk = body; dataSize = size; break;
                    case "ROOT": root = body; break;
                    case "STRT": strt = body; break;
                }
                position = body + size;
            }
            if (hedr < 0 || dataChunk < 0 || root < 0 || strt < 0) throw new FormatException("BINX file is missing a chunk.");

            Strings = ReadStrings(strt);
            Types = ReadTypes(hedr, hedrSize);

            var count = I32(dataChunk);
            _records = new RecordEntry[count];
            for (var i = 0; i < count; i++)
            {
                var entry = dataChunk + 4 + i * 16;
                var type = I32(entry) - 1;
                if (type < 0 || type >= Types.Count) throw new FormatException($"Record {i + 1} has bad type {type + 1}.");
                _records[i] = new RecordEntry(type, I32(entry + 4), I32(entry + 8));
            }
            _dataStart = dataChunk;
            _payloadStart = dataChunk + 4 + count * 16;
            foreach (var record in _records)
                if (record.Offset < 0 || _payloadStart + record.Offset + record.Size > dataChunk + dataSize)
                    throw new FormatException("BINX record runs past the DATA chunk.");

            var rootCount = I32(root);
            for (var i = 0; i < rootCount; i++)
                _roots[String(I32(root + 4 + i * 8))] = I32(root + 8 + i * 8);
        }

        /// <summary>The root record with this name ("data" in model files), or an invalid record.</summary>
        public BinxRecord Root(string name = "data") =>
            _roots.TryGetValue(name, out var index) ? Record(index) : default;

        /// <summary>Record by 1-based index (0 or out of range gives an invalid record).</summary>
        public BinxRecord Record(int index) =>
            index >= 1 && index <= _records.Length ? new BinxRecord(this, index) : default;

        internal BinxType TypeOf(int index) => Types[_records[index - 1].Type];
        internal int RecordSize(int index) => _records[index - 1].Size;
        internal int RecordStart(int index) => _payloadStart + _records[index - 1].Offset;

        internal int I32(int at) => BinaryPrimitives.ReadInt32LittleEndian(_data.AsSpan(at));
        internal ushort U16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(at));
        internal float F32(int at) => BitConverter.Int32BitsToSingle(I32(at));
        internal string String(int index) => index >= 0 && index < Strings.Count ? Strings[index] : string.Empty;

        /// <summary>Size in bytes of one element of an array, or of a primitive field.</summary>
        internal static int PrimitiveSize(BinxPrimitive primitive) => primitive == BinxPrimitive.UInt16 ? 2 : 4;

        private string[] ReadStrings(int at)
        {
            var count = I32(at);
            var strings = new string[count + 1];
            strings[0] = string.Empty;
            var position = at + 4;
            for (var i = 1; i <= count; i++)
            {
                var length = I32(position);
                strings[i] = Encoding.UTF8.GetString(_data, position + 4, length);
                position += 4 + length;
            }
            return strings;
        }

        private BinxType[] ReadTypes(int at, int size)
        {
            var count = I32(at);
            var types = new BinxType[count];
            var position = at + 4;
            for (var t = 0; t < count; t++)
            {
                var native = I32(position);
                position += native != 0 ? 8 : 4; // native types carry a checksum
                var name = String(I32(position));
                var typeSize = I32(position + 4);
                var fieldCount = I32(position + 8);
                position += 12;
                var fields = new BinxField[fieldCount];
                for (var f = 0; f < fieldCount; f++, position += 16)
                    fields[f] = new BinxField(String(I32(position)), (BinxFieldKind)I32(position + 4),
                        (BinxPrimitive)I32(position + 8), I32(position + 12));
                types[t] = new BinxType(name, typeSize, fields);
            }
            if (position != at + size) throw new FormatException("HEDR chunk has trailing bytes.");
            return types;
        }

        private readonly struct RecordEntry
        {
            public readonly int Type;
            public readonly int Offset;
            public readonly int Size;

            public RecordEntry(int type, int offset, int size)
            {
                Type = type;
                Offset = offset;
                Size = size;
            }
        }
    }

    /// <summary>A view of one record. Field lookups are by name; missing fields return the given default.</summary>
    public readonly struct BinxRecord
    {
        private readonly BinxDocument _document;
        private readonly int _index;

        internal BinxRecord(BinxDocument document, int index)
        {
            _document = document;
            _index = index;
        }

        public bool IsValid => _document != null;
        public string TypeName => IsValid ? Type.Name : string.Empty;
        public BinxType Type => _document.TypeOf(_index);

        /// <summary>Bytes the record occupies in DATA (struct plus array elements).</summary>
        public int Size => _document.RecordSize(_index);

        public string GetString(string field) =>
            TryField(field, out var f, out var at) && f.Primitive == BinxPrimitive.String ? _document.String(_document.I32(at)) : string.Empty;

        public int GetInt(string field, int fallback = 0)
        {
            if (!TryField(field, out var f, out var at)) return fallback;
            return f.Primitive switch
            {
                BinxPrimitive.UInt16 => _document.U16(at),
                BinxPrimitive.Int32 or BinxPrimitive.UInt32 or BinxPrimitive.Bool => _document.I32(at),
                BinxPrimitive.Float => (int)_document.F32(at),
                _ => fallback,
            };
        }

        public float GetFloat(string field, float fallback = 0f)
        {
            if (!TryField(field, out var f, out var at)) return fallback;
            return f.Primitive == BinxPrimitive.Float ? _document.F32(at) : GetInt(field, (int)fallback);
        }

        public bool GetBool(string field, bool fallback = false) =>
            TryField(field, out _, out _) ? GetInt(field) != 0 : fallback;

        /// <summary>Number of child records (the type's child array; empty if it has none).</summary>
        public int ChildCount => ArrayLength(BinxFieldKind.Children, null);

        public BinxRecord Child(int i)
        {
            var at = ArrayStart(BinxFieldKind.Children, null, out var count);
            return i >= 0 && i < count ? _document.Record(_document.I32(at + i * 4)) : default;
        }

        /// <summary>Elements of a primitive float array field (e.g. "UVs", "Acceleration").</summary>
        public float[] GetFloats(string field)
        {
            var at = ArrayStart(BinxFieldKind.PrimitiveArray, field, out var count);
            var values = new float[count];
            for (var i = 0; i < count; i++) values[i] = _document.F32(at + i * 4);
            return values;
        }

        /// <summary>Struct size plus all array elements; equals <see cref="Size"/> when the layout is understood.</summary>
        public int ComputedSize()
        {
            var size = Type.Size;
            foreach (var f in Type.Fields)
            {
                if (f.Kind == BinxFieldKind.Primitive) continue;
                var element = f.Kind == BinxFieldKind.Children ? 4 : BinxDocument.PrimitiveSize(f.Primitive);
                size += _document.I32(Start + f.Offset + 4) * element;
            }
            return size;
        }

        private int Start => _document.RecordStart(_index);

        private bool TryField(string name, out BinxField field, out int at)
        {
            field = default;
            at = 0;
            if (!IsValid) return false;
            var i = Type.IndexOf(name);
            if (i < 0) return false;
            field = Type.Fields[i];
            if (field.Kind != BinxFieldKind.Primitive) return false;
            at = Start + field.Offset;
            return true;
        }

        private int ArrayLength(BinxFieldKind kind, string name)
        {
            ArrayStart(kind, name, out var count);
            return count;
        }

        /// <summary>Elements of array fields follow the struct, in field order.</summary>
        private int ArrayStart(BinxFieldKind kind, string name, out int count)
        {
            count = 0;
            if (!IsValid) return 0;
            var at = Start + Type.Size;
            foreach (var f in Type.Fields)
            {
                if (f.Kind == BinxFieldKind.Primitive) continue;
                var length = _document.I32(Start + f.Offset + 4);
                if (f.Kind == kind && (name == null || f.Name == name))
                {
                    count = length;
                    return at;
                }
                at += length * (f.Kind == BinxFieldKind.Children ? 4 : BinxDocument.PrimitiveSize(f.Primitive));
            }
            return 0;
        }
    }
}
