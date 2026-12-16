using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace DeadSpace.Formats.Sbin
{
    /// <summary>
    /// A parsed SBIN file: the self-describing binary database used for levels, game data and UI layouts.
    ///
    /// Layout: "SBIN" + u32 version, then chunks of (tag, u32 size, u32 checksum, data padded to 4 bytes).
    ///   STRU  struct table:  { u16 name, u16 firstField, u16 fieldCount }
    ///   ENUM  enum table:    { u16 name, u16, u16, u16 }
    ///   FIEL  field table:   { u16 name, u16 type, u16 offset, u16 typeArg }
    ///   OHDR  object table:  u32 per object = (offset into DATA &lt;&lt; 3) | kind
    ///   DATA  object storage
    ///   STRS  u32 count, then { u32 length, UTF-8 bytes }. Index 0 is the implicit empty string.
    /// Object 0 is the root and is always a dynamic object.
    /// </summary>
    public sealed class SbinDocument
    {
        private static readonly uint MagicSbin = Tag("SBIN");

        internal readonly byte[] Bytes;
        internal readonly int DataStart;

        private readonly StructDef[] _structs;
        private readonly FieldDef[] _fields;
        private readonly EnumDef[] _enums;
        private readonly uint[] _objects;
        private readonly string[] _strings;
        private Dictionary<string, int> _stringLookup;

        public SbinDocument(byte[] bytes)
        {
            Bytes = bytes ?? throw new ArgumentNullException(nameof(bytes));
            if (bytes.Length < 8 || ReadU32(0) != MagicSbin)
                throw new FormatException("Not an SBIN file.");

            int structsAt = -1, structsLen = 0, fieldsAt = -1, fieldsLen = 0, enumsAt = -1, enumsLen = 0;
            int objectsAt = -1, objectsLen = 0, stringsAt = -1;
            DataStart = -1;

            var pos = 8;
            while (pos + 12 <= bytes.Length)
            {
                var tag = ReadU32(pos);
                var size = (int)ReadU32(pos + 4);
                var body = pos + 12;
                if (body + size > bytes.Length) throw new FormatException("Truncated SBIN chunk.");

                if (tag == Tag("STRU")) { structsAt = body; structsLen = size; }
                else if (tag == Tag("FIEL")) { fieldsAt = body; fieldsLen = size; }
                else if (tag == Tag("ENUM")) { enumsAt = body; enumsLen = size; }
                else if (tag == Tag("OHDR")) { objectsAt = body; objectsLen = size; }
                else if (tag == Tag("DATA")) DataStart = body;
                else if (tag == Tag("STRS")) stringsAt = body;

                pos = body + ((size + 3) & ~3);
            }

            if (objectsAt < 0 || DataStart < 0) throw new FormatException("SBIN file has no objects.");

            _structs = new StructDef[structsLen / 6];
            for (var i = 0; i < _structs.Length; i++)
            {
                var p = structsAt + i * 6;
                _structs[i] = new StructDef(ReadU16(p), ReadU16(p + 2), ReadU16(p + 4));
            }

            _fields = new FieldDef[fieldsLen / 8];
            for (var i = 0; i < _fields.Length; i++)
                _fields[i] = ReadFieldDef(fieldsAt + i * 8);

            _enums = new EnumDef[enumsLen / 8];
            for (var i = 0; i < _enums.Length; i++)
                _enums[i] = new EnumDef(ReadU16(enumsAt + i * 8));

            _objects = new uint[objectsLen / 4];
            for (var i = 0; i < _objects.Length; i++)
                _objects[i] = ReadU32(objectsAt + i * 4);

            _strings = stringsAt < 0 ? new[] { "" } : ReadStrings(stringsAt);
        }

        /// <summary>True if the bytes start with the SBIN signature. Some ".sb" files (e.g. the sound table) are not SBIN.</summary>
        public static bool IsSbin(byte[] bytes) =>
            bytes != null && bytes.Length >= 8 && BinaryPrimitives.ReadUInt32LittleEndian(bytes) == MagicSbin;

        /// <summary>The root object (object 0).</summary>
        public SbinObject Root => GetObject(0);

        public int StructCount => _structs.Length;
        public int ObjectCount => _objects.Length;
        public IReadOnlyList<string> Strings => _strings;

        public string GetString(int index) => (uint)index < (uint)_strings.Length ? _strings[index] : "";

        public string GetStructName(int structIndex) => GetString(_structs[structIndex].Name);

        public string GetEnumName(int enumIndex) =>
            (uint)enumIndex < (uint)_enums.Length ? GetString(_enums[enumIndex].Name) : "";

        /// <summary>Finds the string-table index of <paramref name="value"/>, or -1. Used for fast field lookup.</summary>
        public int FindString(string value)
        {
            if (_stringLookup == null)
            {
                _stringLookup = new Dictionary<string, int>(_strings.Length, StringComparer.Ordinal);
                for (var i = _strings.Length - 1; i >= 1; i--) _stringLookup[_strings[i]] = i;
            }
            return _stringLookup.TryGetValue(value, out var index) ? index : -1;
        }

        /// <summary>Resolves an object-table entry. Arrays return an invalid object; use <see cref="GetArray"/>.</summary>
        public SbinObject GetObject(int objectIndex)
        {
            if (!TryGetObjectEntry(objectIndex, out var kind, out var at)) return default;
            return kind switch
            {
                ObjectKind.Struct => new SbinObject(this, ReadU16(at), at + StructHeaderSize),
                ObjectKind.Dynamic => new SbinObject(this, SbinObject.DynamicStruct, at),
                _ => default,
            };
        }

        public SbinArray GetArray(int objectIndex) =>
            TryGetObjectEntry(objectIndex, out var kind, out var at) && kind == ObjectKind.Array
                ? new SbinArray(this, at)
                : default;

        internal bool IsArray(int objectIndex) =>
            TryGetObjectEntry(objectIndex, out var kind, out _) && kind == ObjectKind.Array;

        // ---- schema helpers -------------------------------------------------------------------

        internal ref readonly StructDef Struct(int index) => ref _structs[index];
        internal ref readonly FieldDef Field(int index) => ref _fields[index];

        internal FieldDef ReadFieldDef(int at) =>
            new(ReadU16(at), (SbinFieldType)ReadU16(at + 2), ReadU16(at + 4), ReadU16(at + 6));

        internal int SizeOf(SbinFieldType type, int arg)
        {
            switch (type)
            {
                case SbinFieldType.Int8:
                case SbinFieldType.UInt8:
                case SbinFieldType.Bool:
                    return 1;
                case SbinFieldType.Int16:
                case SbinFieldType.UInt16:
                case SbinFieldType.Unknown12:
                case SbinFieldType.String:
                case SbinFieldType.Unknown20:
                    return 2;
                case SbinFieldType.Int64:
                case SbinFieldType.UInt64:
                case SbinFieldType.Double:
                    return 8;
                case SbinFieldType.Blob:
                    return arg;
                case SbinFieldType.Struct:
                    return StructSize(arg);
                case SbinFieldType.None:
                    return 0;
                default:
                    return 4;
            }
        }

        internal int AlignOf(SbinFieldType type, int arg)
        {
            switch (type)
            {
                case SbinFieldType.Blob:
                    return arg > 2 ? 4 : Math.Max(arg, 1);
                case SbinFieldType.Struct:
                {
                    ref readonly var s = ref _structs[arg];
                    var align = 1;
                    for (var i = 0; i < s.FieldCount; i++)
                    {
                        ref readonly var f = ref _fields[s.FirstField + i];
                        align = Math.Max(align, AlignOf(f.Type, f.Arg));
                    }
                    return align;
                }
                default:
                    return Math.Max(SizeOf(type, arg), 1);
            }
        }

        internal int StrideOf(SbinFieldType type, int arg)
        {
            var size = SizeOf(type, arg);
            var align = AlignOf(type, arg);
            return (size + align - 1) / align * align;
        }

        private int StructSize(int structIndex)
        {
            ref readonly var s = ref _structs[structIndex];
            if (s.FieldCount == 0) return 0;
            ref readonly var last = ref _fields[s.FirstField + s.FieldCount - 1];
            return last.Offset + SizeOf(last.Type, last.Arg);
        }

        // ---- raw reads ------------------------------------------------------------------------

        internal ushort ReadU16(int at) => BinaryPrimitives.ReadUInt16LittleEndian(Bytes.AsSpan(at, 2));
        internal uint ReadU32(int at) => BinaryPrimitives.ReadUInt32LittleEndian(Bytes.AsSpan(at, 4));
        internal int ReadI32(int at) => BinaryPrimitives.ReadInt32LittleEndian(Bytes.AsSpan(at, 4));

        private bool TryGetObjectEntry(int objectIndex, out ObjectKind kind, out int dataPosition)
        {
            if ((uint)objectIndex >= (uint)_objects.Length)
            {
                kind = default;
                dataPosition = 0;
                return false;
            }
            var entry = _objects[objectIndex];
            kind = (ObjectKind)(entry & 7);
            dataPosition = DataStart + (int)(entry >> 3);
            return true;
        }

        private string[] ReadStrings(int at)
        {
            var count = (int)ReadU32(at);
            var result = new string[count + 1];
            result[0] = "";
            var pos = at + 4;
            for (var i = 1; i <= count; i++)
            {
                var length = (int)ReadU32(pos);
                result[i] = Encoding.UTF8.GetString(Bytes, pos + 4, length);
                pos += 4 + length;
            }
            return result;
        }

        private static uint Tag(string s) => (uint)(s[0] | s[1] << 8 | s[2] << 16 | s[3] << 24);

        internal const int StructHeaderSize = 2;   // u16 struct index
        internal const int DynamicHeaderSize = 4;  // u16 field count, u16 byte size
        internal const int ArrayHeaderSize = 8;    // u16 type, u16 type arg, u32 count

        private enum ObjectKind : byte
        {
            Struct = 0,
            Dynamic = 1,
            Array = 2,
        }

        internal readonly struct StructDef
        {
            public readonly ushort Name;
            public readonly ushort FirstField;
            public readonly ushort FieldCount;

            public StructDef(ushort name, ushort firstField, ushort fieldCount)
            {
                Name = name;
                FirstField = firstField;
                FieldCount = fieldCount;
            }
        }

        internal readonly struct FieldDef
        {
            public readonly ushort Name;
            public readonly SbinFieldType Type;
            public readonly ushort Offset;
            public readonly ushort Arg;

            public FieldDef(ushort name, SbinFieldType type, ushort offset, ushort arg)
            {
                Name = name;
                Type = type;
                Offset = offset;
                Arg = arg;
            }
        }

        private readonly struct EnumDef
        {
            public readonly ushort Name;
            public EnumDef(ushort name) => Name = name;
        }
    }
}
