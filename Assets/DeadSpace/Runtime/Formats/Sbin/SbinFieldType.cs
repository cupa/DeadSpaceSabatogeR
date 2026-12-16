namespace DeadSpace.Formats.Sbin
{
    /// <summary>Value types used by fields in SBIN files.</summary>
    public enum SbinFieldType : ushort
    {
        None = 0,
        Int8 = 1,
        UInt8 = 2,
        Int16 = 3,
        UInt16 = 4,
        Int32 = 5,
        UInt32 = 6,
        Int64 = 7,
        UInt64 = 8,
        Bool = 9,
        Float = 10,
        Double = 11,
        Unknown12 = 12,  // 2 bytes, not seen in shipped data so far
        String = 13,     // u16 index into the string table
        Blob = 14,       // raw bytes, length = type argument
        ObjectRef = 15,  // i32 index into the object table (object or array)
        Struct = 16,     // inline struct, struct index = type argument
        ArrayRef = 17,   // i32 index into the object table (array)
        Symbol = 18,     // 4 bytes, symbol id (SYMB section); unverified
        Enum = 19,       // u32 value/bit set, enum index = type argument
        Unknown20 = 20,  // 2 bytes, not seen in shipped data so far
    }
}
