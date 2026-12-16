namespace DeadSpace.Formats.Sbin
{
    /// <summary>A homogeneous array in an SBIN document. Header: u16 element type, u16 type arg, u32 count.</summary>
    public readonly struct SbinArray
    {
        private readonly SbinDocument _doc;
        private readonly int _at;
        private readonly int _stride;

        public SbinFieldType ElementType { get; }
        public int ElementTypeArg { get; }
        public int Count { get; }

        internal SbinArray(SbinDocument doc, int at)
        {
            _doc = doc;
            _at = at;
            ElementType = (SbinFieldType)doc.ReadU16(at);
            ElementTypeArg = doc.ReadU16(at + 2);
            Count = (int)doc.ReadU32(at + 4);
            _stride = doc.StrideOf(ElementType, ElementTypeArg);
        }

        public bool IsValid => _doc != null;

        public SbinValue this[int index] =>
            _doc != null && (uint)index < (uint)Count
                ? new SbinValue(_doc, ElementType, ElementTypeArg, _at + SbinDocument.ArrayHeaderSize + index * _stride)
                : default;

        /// <summary>Shortcut for arrays of objects or structs.</summary>
        public SbinObject GetObject(int index) => this[index].AsObject();

        public Enumerator GetEnumerator() => new(this);

        public struct Enumerator
        {
            private readonly SbinArray _array;
            private int _index;

            internal Enumerator(SbinArray array)
            {
                _array = array;
                _index = -1;
            }

            public SbinValue Current => _array[_index];
            public bool MoveNext() => ++_index < _array.Count;
        }
    }
}
