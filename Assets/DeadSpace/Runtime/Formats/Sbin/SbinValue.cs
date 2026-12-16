using System;
using System.Buffers.Binary;

namespace DeadSpace.Formats.Sbin
{
    /// <summary>
    /// A typed reference to one value inside an SBIN document (a field or an array element).
    /// Numeric getters convert between numeric types, so callers don't need to know the stored width.
    /// </summary>
    public readonly struct SbinValue
    {
        private readonly SbinDocument _doc;
        private readonly int _at;

        public SbinFieldType Type { get; }

        /// <summary>Type argument: struct index (Struct), enum index (Enum) or byte length (Blob).</summary>
        public int TypeArg { get; }

        internal SbinValue(SbinDocument doc, SbinFieldType type, int typeArg, int at)
        {
            _doc = doc;
            Type = type;
            TypeArg = typeArg;
            _at = at;
        }

        public bool IsValid => _doc != null;

        public bool IsNumeric => Type is >= SbinFieldType.Int8 and <= SbinFieldType.Double or SbinFieldType.Enum;

        public long AsInt64(long fallback = 0)
        {
            if (_doc == null) return fallback;
            var span = _doc.Bytes.AsSpan(_at);
            return Type switch
            {
                SbinFieldType.Int8 => (sbyte)span[0],
                SbinFieldType.UInt8 or SbinFieldType.Bool => span[0],
                SbinFieldType.Int16 => BinaryPrimitives.ReadInt16LittleEndian(span),
                SbinFieldType.UInt16 => BinaryPrimitives.ReadUInt16LittleEndian(span),
                SbinFieldType.Int32 => BinaryPrimitives.ReadInt32LittleEndian(span),
                SbinFieldType.UInt32 or SbinFieldType.Enum => BinaryPrimitives.ReadUInt32LittleEndian(span),
                SbinFieldType.Int64 => BinaryPrimitives.ReadInt64LittleEndian(span),
                SbinFieldType.UInt64 => (long)BinaryPrimitives.ReadUInt64LittleEndian(span),
                SbinFieldType.Float => (long)AsDouble(),
                SbinFieldType.Double => (long)AsDouble(),
                _ => fallback,
            };
        }

        public int AsInt(int fallback = 0) => IsNumeric ? (int)AsInt64(fallback) : fallback;

        public double AsDouble(double fallback = 0)
        {
            if (_doc == null) return fallback;
            var span = _doc.Bytes.AsSpan(_at);
            return Type switch
            {
                SbinFieldType.Float => BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(span)),
                SbinFieldType.Double => BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(span)),
                _ => IsNumeric ? AsInt64() : fallback,
            };
        }

        public float AsFloat(float fallback = 0) => IsNumeric ? (float)AsDouble(fallback) : fallback;

        public bool AsBool(bool fallback = false) => IsNumeric ? AsInt64() != 0 : fallback;

        public string AsString(string fallback = "") =>
            _doc != null && Type == SbinFieldType.String ? _doc.GetString(_doc.ReadU16(_at)) : fallback;

        /// <summary>The object this value refers to (ObjectRef) or contains (inline Struct).</summary>
        public SbinObject AsObject()
        {
            if (_doc == null) return default;
            return Type switch
            {
                SbinFieldType.Struct => new SbinObject(_doc, TypeArg, _at),
                SbinFieldType.ObjectRef or SbinFieldType.ArrayRef => _doc.GetObject(_doc.ReadI32(_at)),
                _ => default,
            };
        }

        public SbinArray AsArray() =>
            _doc != null && Type is SbinFieldType.ArrayRef or SbinFieldType.ObjectRef
                ? _doc.GetArray(_doc.ReadI32(_at))
                : default;

        public ReadOnlySpan<byte> AsBytes() =>
            _doc == null ? default : _doc.Bytes.AsSpan(_at, _doc.SizeOf(Type, TypeArg));

        public override string ToString()
        {
            if (_doc == null) return "<none>";
            switch (Type)
            {
                case SbinFieldType.String:
                    return AsString();
                case SbinFieldType.Float:
                case SbinFieldType.Double:
                    return AsDouble().ToString(System.Globalization.CultureInfo.InvariantCulture);
                case SbinFieldType.Struct:
                    return AsObject().TypeName;
                case SbinFieldType.ObjectRef:
                case SbinFieldType.ArrayRef:
                    var index = _doc.ReadI32(_at);
                    return _doc.IsArray(index) ? $"[{AsArray().Count}]" : AsObject().TypeName ?? "object";
                default:
                    return IsNumeric ? AsInt64().ToString() : Type.ToString();
            }
        }
    }
}
