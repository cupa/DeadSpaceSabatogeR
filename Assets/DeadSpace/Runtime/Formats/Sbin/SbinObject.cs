namespace DeadSpace.Formats.Sbin
{
    /// <summary>
    /// A record in an SBIN document. It's either a typed struct (fixed field list from the schema)
    /// or a dynamic object (each field carries its own definition inline).
    /// </summary>
    public readonly struct SbinObject
    {
        internal const int DynamicStruct = -1;

        private readonly SbinDocument _doc;
        private readonly int _struct;  // schema struct index, or DynamicStruct
        private readonly int _at;      // struct: start of field data; dynamic: start of object header

        internal SbinObject(SbinDocument doc, int structIndex, int at)
        {
            _doc = doc;
            _struct = structIndex;
            _at = at;
        }

        public bool IsValid => _doc != null;

        /// <summary>Schema type name (e.g. "TransformComponent"), or null for dynamic objects.</summary>
        public string TypeName => _doc != null && _struct >= 0 ? _doc.GetStructName(_struct) : null;

        public int FieldCount
        {
            get
            {
                if (_doc == null) return 0;
                if (_struct >= 0) return _doc.Struct(_struct).FieldCount;
                return _doc.ReadU16(_at);
            }
        }

        /// <summary>Gets a field by name. Returns an invalid value if the field doesn't exist.</summary>
        public SbinValue this[string name] => TryGet(name, out var value) ? value : default;

        public bool Has(string name) => TryGet(name, out _);

        public bool TryGet(string name, out SbinValue value)
        {
            value = default;
            if (_doc == null) return false;
            var nameIndex = _doc.FindString(name);
            if (nameIndex < 0) return false;

            foreach (var field in Fields)
            {
                if (field.NameIndex != nameIndex) continue;
                value = field.Value;
                return true;
            }
            return false;
        }

        public FieldEnumerable Fields => new(this);

        public readonly struct Field
        {
            private readonly SbinDocument _doc;
            internal readonly int NameIndex;
            public readonly SbinValue Value;

            internal Field(SbinDocument doc, int nameIndex, SbinValue value)
            {
                _doc = doc;
                NameIndex = nameIndex;
                Value = value;
            }

            public string Name => _doc.GetString(NameIndex);
        }

        public readonly struct FieldEnumerable
        {
            private readonly SbinObject _owner;
            internal FieldEnumerable(SbinObject owner) => _owner = owner;
            public FieldEnumerator GetEnumerator() => new(_owner);
        }

        /// <summary>Allocation-free enumerator over an object's fields.</summary>
        public struct FieldEnumerator
        {
            private readonly SbinObject _o;
            private int _index;  // struct: field ordinal; dynamic: byte position of next definition
            private Field _current;

            internal FieldEnumerator(SbinObject owner)
            {
                _o = owner;
                _index = owner._struct >= 0 ? 0 : SbinDocument.DynamicHeaderSize;
                _current = default;
            }

            public Field Current => _current;

            public bool MoveNext()
            {
                var doc = _o._doc;
                if (doc == null) return false;

                if (_o._struct >= 0)
                {
                    ref readonly var s = ref doc.Struct(_o._struct);
                    if (_index >= s.FieldCount) return false;
                    ref readonly var f = ref doc.Field(s.FirstField + _index++);
                    _current = new Field(doc, f.Name, new SbinValue(doc, f.Type, f.Arg, _o._at + f.Offset));
                    return true;
                }

                // Dynamic object: {fieldDef, value} pairs until the object's byte size. The value position
                // is stored in the definition; the next definition follows the value (2-byte aligned).
                // Deleted fields have name 0xFFFF and are skipped.
                var byteSize = doc.ReadU16(_o._at + 2);
                while (_index < byteSize)
                {
                    var def = doc.ReadFieldDef(_o._at + _index);
                    var end = def.Offset + doc.SizeOf(def.Type, def.Arg);
                    _index = end + (end & 1);
                    if (def.Name == 0xFFFF) continue;
                    _current = new Field(doc, def.Name, new SbinValue(doc, def.Type, def.Arg, _o._at + def.Offset));
                    return true;
                }
                return false;
            }
        }
    }
}
