using System;
using System.Collections.Generic;
using System.Numerics;
using DeadSpace.Formats.Common;

namespace DeadSpace.Formats.M3g
{
    /// <summary>
    /// Parser for the engine's M3G files ("«IM-M3G»"). The container and object type ids follow JSR-184;
    /// a handful of objects carry engine-specific fields (see Node, Mesh/Submesh, SkinnedMesh, CompositingMode).
    /// </summary>
    public sealed class M3gFile
    {
        private static readonly byte[] IdentifierIronMonkey = { 0xAB, 0x49, 0x4D, 0x2D, 0x4D, 0x33, 0x47, 0xBB, 0x0D, 0x0A, 0x1A, 0x0A };
        private static readonly byte[] IdentifierJsr184 = { 0xAB, 0x4A, 0x53, 0x52, 0x31, 0x38, 0x34, 0xBB, 0x0D, 0x0A, 0x1A, 0x0A };

        private readonly List<M3gObject> _objects = new() { null };
        private readonly HashSet<int> _referenced = new();

        /// <summary>All objects; index 0 is null so file references can index directly.</summary>
        public IReadOnlyList<M3gObject> Objects => _objects;

        public M3gHeader Header { get; private set; }

        /// <summary>Objects not referenced by any other object (the file's top-level content).</summary>
        public IReadOnlyList<M3gObject> Roots { get; private set; }

        public static bool IsM3g(byte[] data) => StartsWith(data, IdentifierIronMonkey) || StartsWith(data, IdentifierJsr184);

        public static M3gFile Parse(byte[] data)
        {
            if (!IsM3g(data)) throw new FormatException("Not an M3G file.");
            var file = new M3gFile();
            file.ReadSections(data);
            return file;
        }

        public T Get<T>(int index) where T : M3gObject =>
            (uint)index < (uint)_objects.Count ? _objects[index] as T : null;

        public IEnumerable<T> OfType<T>() where T : M3gObject
        {
            foreach (var o in _objects)
                if (o is T t) yield return t;
        }

        public T FindByName<T>(string name) where T : M3gObject
        {
            foreach (var o in _objects)
                if (o is T t && t.Name == name) return t;
            return null;
        }

        // ---- container --------------------------------------------------------------------------

        private void ReadSections(byte[] data)
        {
            var pos = IdentifierIronMonkey.Length;
            while (pos < data.Length)
            {
                var section = new ByteReader(data, pos, data.Length - pos);
                var compression = section.U8();
                var totalLength = (int)section.U32();
                section.U32(); // uncompressed length
                if (compression != 0) throw new FormatException($"Compressed M3G sections ({compression}) are not supported.");
                if (totalLength < 13 || pos + totalLength > data.Length) throw new FormatException("Bad M3G section length.");

                var objects = new ByteReader(data, section.Position, totalLength - 13);
                while (objects.Remaining > 0)
                {
                    var type = (M3gObjectType)objects.U8();
                    var length = (int)objects.U32();
                    var body = new ByteReader(data, objects.Position, length);
                    var obj = ReadObject(type, body);
                    if (body.Remaining != 0)
                        throw new FormatException($"{type} object has {body.Remaining} unread bytes.");
                    obj.Index = _objects.Count;
                    _objects.Add(obj);
                    objects.Skip(length);
                }
                pos += totalLength;
            }

            var roots = new List<M3gObject>();
            for (var i = 1; i < _objects.Count; i++)
                if (!_referenced.Contains(i) && _objects[i] is not M3gHeader) roots.Add(_objects[i]);
            Roots = roots;
        }

        private M3gObject ReadObject(M3gObjectType type, ByteReader r)
        {
            switch (type)
            {
                case M3gObjectType.Header: return Header = ReadHeader(r);
                case M3gObjectType.AnimationController: return ReadAnimationController(r);
                case M3gObjectType.AnimationTrack: return ReadAnimationTrack(r);
                case M3gObjectType.Appearance: return ReadAppearance(r);
                case M3gObjectType.Camera: return ReadCamera(r);
                case M3gObjectType.CompositingMode: return ReadCompositingMode(r);
                case M3gObjectType.PolygonMode: return ReadPolygonMode(r);
                case M3gObjectType.Group: return ReadGroup(new M3gGroup(), r);
                case M3gObjectType.World: return ReadWorld(r);
                case M3gObjectType.Image2D: return ReadImage2D(r);
                case M3gObjectType.TriangleStripArray: return ReadTriangleStripArray(r);
                case M3gObjectType.Mesh: return ReadMesh(new M3gMesh(), r);
                case M3gObjectType.SkinnedMesh: return ReadSkinnedMesh(r);
                case M3gObjectType.Texture2D: return ReadTexture2D(r);
                case M3gObjectType.KeyframeSequence: return ReadKeyframeSequence(r);
                case M3gObjectType.VertexArray: return ReadVertexArray(r);
                case M3gObjectType.VertexBuffer: return ReadVertexBuffer(r);
                case M3gObjectType.Submesh: return ReadSubmesh(r);
                default: throw new FormatException($"Unsupported M3G object type {type}.");
            }
        }

        private T Ref<T>(ByteReader r) where T : M3gObject
        {
            var index = (int)r.U32();
            if (index == 0) return null;
            if (index >= _objects.Count) throw new FormatException($"Forward reference to object {index}.");
            _referenced.Add(index);
            return _objects[index] as T ?? throw new FormatException(
                $"Object {index} is {_objects[index]?.Type}, expected {typeof(T).Name}.");
        }

        private T[] RefList<T>(ByteReader r, int count) where T : M3gObject
        {
            var list = new T[count];
            for (var i = 0; i < count; i++) list[i] = Ref<T>(r);
            return list;
        }

        // ---- base classes -----------------------------------------------------------------------

        private void ReadObject3D(M3gObject o, ByteReader r)
        {
            o.UserId = r.U32();
            o.AnimationTracks = RefList<M3gAnimationTrack>(r, (int)r.U32());

            var parameterCount = (int)r.U32();
            Dictionary<uint, byte[]> parameters = null;
            for (var i = 0; i < parameterCount; i++)
            {
                var id = r.U32();
                var value = r.Bytes((int)r.U32());
                if (id == 0)
                {
                    var end = Array.IndexOf(value, (byte)0);
                    o.Name = System.Text.Encoding.UTF8.GetString(value, 0, end < 0 ? value.Length : end);
                }
                else
                {
                    (parameters ??= new Dictionary<uint, byte[]>())[id] = value;
                }
            }
            if (parameters != null) o.UserParameters = parameters;
        }

        private void ReadTransformable(M3gTransformable o, ByteReader r)
        {
            ReadObject3D(o, r);
            o.HasComponentTransform = r.Bool();
            if (o.HasComponentTransform)
            {
                o.Translation = r.Vec3();
                o.Scale = r.Vec3();
                o.OrientationAngle = r.F32();
                o.OrientationAxis = r.Vec3();
            }
            if (r.Bool()) o.GeneralTransform = r.Matrix();
        }

        private void ReadNode(M3gNode o, ByteReader r)
        {
            ReadTransformable(o, r);
            o.RenderingEnabled = r.Bool();
            o.PickingEnabled = r.Bool();
            o.AlphaFactor = r.U8() / 255f;
            o.Scope = r.U32();
            if (r.Bool()) o.AnimationGroup = ReadAnimationGroup(r);
        }

        private M3gAnimationGroup ReadAnimationGroup(ByteReader r)
        {
            var targets = new M3gAnimationGroup.Target[r.U16()];
            for (var i = 0; i < targets.Length; i++)
            {
                var property = (M3gAnimationProperty)r.U32();
                targets[i] = new M3gAnimationGroup.Target(property, Ref<M3gObject>(r));
            }

            var animations = new M3gAnimationGroup.Animation[r.U16()];
            for (var i = 0; i < animations.Length; i++)
            {
                var name = System.Text.Encoding.UTF8.GetString(r.Bytes(r.U16()));
                var duration = r.F32();
                var repeat = (M3gRepeatMode)r.U8();
                var sequences = RefList<M3gKeyframeSequence>(r, r.I16());
                animations[i] = new M3gAnimationGroup.Animation
                {
                    Name = name, Duration = duration, RepeatMode = repeat, Sequences = sequences,
                };
            }
            return new M3gAnimationGroup { Targets = targets, Animations = animations };
        }

        private M3gGroup ReadGroup(M3gGroup o, ByteReader r)
        {
            ReadNode(o, r);
            var children = RefList<M3gNode>(r, (int)r.U32());
            foreach (var child in children)
                if (child != null) child.Parent = o;
            o.Children = children;
            return o;
        }

        // ---- objects ----------------------------------------------------------------------------

        private static M3gHeader ReadHeader(ByteReader r)
        {
            var h = new M3gHeader
            {
                VersionMajor = r.U8(),
                VersionMinor = r.U8(),
                HasExternalReferences = r.Bool(),
            };
            r.U32(); // total file size
            r.U32(); // approximate content size
            h.AuthoringInfo = r.NullTerminatedString();
            return h;
        }

        private M3gAnimationController ReadAnimationController(ByteReader r)
        {
            var o = new M3gAnimationController();
            ReadObject3D(o, r);
            o.Speed = r.F32();
            o.Weight = r.F32();
            o.ActiveIntervalStart = r.I32();
            o.ActiveIntervalEnd = r.I32();
            o.ReferenceSequenceTime = r.F32();
            o.ReferenceWorldTime = r.I32();
            return o;
        }

        private M3gAnimationTrack ReadAnimationTrack(ByteReader r)
        {
            var o = new M3gAnimationTrack();
            ReadObject3D(o, r);
            o.Sequence = Ref<M3gKeyframeSequence>(r);
            o.Controller = Ref<M3gAnimationController>(r);
            o.Property = (M3gAnimationProperty)r.U32();
            return o;
        }

        private M3gAppearance ReadAppearance(ByteReader r)
        {
            var o = new M3gAppearance();
            ReadObject3D(o, r);
            o.Layer = r.I8();
            o.Compositing = Ref<M3gCompositingMode>(r);
            Ref<M3gObject>(r); // fog (unused by the game)
            o.Polygon = Ref<M3gPolygonMode>(r);
            Ref<M3gObject>(r); // material (unused by the game)
            o.Textures = RefList<M3gTexture2D>(r, (int)r.U32());
            return o;
        }

        private M3gCamera ReadCamera(ByteReader r)
        {
            var o = new M3gCamera();
            ReadNode(o, r);
            o.Projection = (M3gProjection)r.U8();
            if (o.Projection == M3gProjection.Generic)
            {
                o.ProjectionMatrix = r.Matrix();
            }
            else
            {
                o.FieldOfView = r.F32();
                o.AspectRatio = r.F32();
                o.Near = r.F32();
                o.Far = r.F32();
            }
            return o;
        }

        private M3gCompositingMode ReadCompositingMode(ByteReader r)
        {
            var o = new M3gCompositingMode();
            ReadObject3D(o, r);
            o.DepthTest = r.Bool();
            o.DepthWrite = r.Bool();
            o.ColorWrite = r.Bool();
            o.AlphaWrite = r.Bool();
            o.Blending = (M3gBlending)r.U8();
            o.AlphaThreshold = r.U8() / 255f;
            o.DepthOffsetFactor = r.F32();
            o.DepthOffsetUnits = r.F32();
            r.Skip(r.Remaining); // engine extension, always zero in shipped data
            return o;
        }

        private M3gPolygonMode ReadPolygonMode(ByteReader r)
        {
            var o = new M3gPolygonMode();
            ReadObject3D(o, r);
            o.Culling = (M3gCulling)r.U8();
            o.SmoothShading = r.U8() == 165;
            o.Winding = (M3gWinding)r.U8();
            o.TwoSidedLighting = r.Bool();
            r.Bool(); // local camera lighting
            r.Bool(); // perspective correction
            return o;
        }

        private M3gWorld ReadWorld(ByteReader r)
        {
            var o = new M3gWorld();
            ReadGroup(o, r);
            o.ActiveCamera = Ref<M3gCamera>(r);
            Ref<M3gObject>(r); // background
            return o;
        }

        private M3gImage2D ReadImage2D(ByteReader r)
        {
            var o = new M3gImage2D();
            ReadObject3D(o, r);
            o.Format = (M3gImageFormat)r.U8();
            o.IsMutable = r.Bool();
            o.Width = (int)r.U32();
            o.Height = (int)r.U32();
            if (!o.IsMutable)
            {
                o.Palette = r.Bytes((int)r.U32());
                o.Pixels = r.Bytes((int)r.U32());
            }
            return o;
        }

        private M3gTriangleStripArray ReadTriangleStripArray(ByteReader r)
        {
            var o = new M3gTriangleStripArray();
            ReadObject3D(o, r);
            var encoding = r.U8();
            switch (encoding)
            {
                case 0: o.FirstIndex = (int)r.U32(); break;
                case 1: o.FirstIndex = r.U8(); break;
                case 2: o.FirstIndex = r.U16(); break;
                case 128:
                case 129:
                case 130:
                {
                    var indices = new int[r.U32()];
                    for (var i = 0; i < indices.Length; i++)
                        indices[i] = encoding == 128 ? (int)r.U32() : encoding == 129 ? r.U8() : r.U16();
                    o.Indices = indices;
                    break;
                }
                default: throw new FormatException($"Unknown index encoding {encoding}.");
            }
            var strips = new int[r.U32()];
            for (var i = 0; i < strips.Length; i++) strips[i] = (int)r.U32();
            o.StripLengths = strips;
            return o;
        }

        private M3gMesh ReadMesh(M3gMesh o, ByteReader r)
        {
            ReadNode(o, r);
            o.VertexBuffer = Ref<M3gVertexBuffer>(r);
            o.Submeshes = RefList<M3gSubmesh>(r, (int)r.U32());
            return o;
        }

        private M3gSkinnedMesh ReadSkinnedMesh(ByteReader r)
        {
            var o = new M3gSkinnedMesh();
            ReadMesh(o, r);
            o.Skeleton = Ref<M3gGroup>(r);
            o.BoneIndices = Ref<M3gVertexArray>(r);
            o.BoneWeights = Ref<M3gVertexArray>(r);
            o.BonePalette = RefList<M3gNode>(r, (int)r.U32());
            return o;
        }

        private M3gTexture2D ReadTexture2D(ByteReader r)
        {
            var o = new M3gTexture2D();
            ReadTransformable(o, r);
            o.Image = Ref<M3gImage2D>(r);
            o.BlendColor = (uint)(r.U8() << 16 | r.U8() << 8 | r.U8());
            o.Blending = (M3gTextureBlending)r.U8();
            o.WrapS = (M3gTextureWrap)r.U8();
            o.WrapT = (M3gTextureWrap)r.U8();
            o.LevelFilter = (M3gTextureFilter)r.U8();
            o.ImageFilter = (M3gTextureFilter)r.U8();
            return o;
        }

        private M3gKeyframeSequence ReadKeyframeSequence(ByteReader r)
        {
            var o = new M3gKeyframeSequence();
            ReadObject3D(o, r);
            o.Interpolation = (M3gInterpolation)r.U8();
            o.RepeatMode = (M3gRepeatMode)r.U8();
            var encoding = r.U8();
            o.Duration = (int)r.U32();
            o.ValidRangeFirst = (int)r.U32();
            o.ValidRangeLast = (int)r.U32();
            var components = o.ComponentCount = (int)r.U32();
            var count = o.KeyframeCount = (int)r.U32();

            var times = new int[count];
            var values = new float[count * components];
            if (encoding == 0)
            {
                for (var k = 0; k < count; k++)
                {
                    times[k] = (int)r.U32();
                    for (var c = 0; c < components; c++) values[k * components + c] = r.F32();
                }
            }
            else
            {
                // Quantized: value = bias + scale * (q / max), max = 255 (8-bit) or 65535 (16-bit).
                var bias = new float[components];
                var scale = new float[components];
                for (var c = 0; c < components; c++) bias[c] = r.F32();
                for (var c = 0; c < components; c++) scale[c] = r.F32();
                var max = encoding == 1 ? 255f : 65535f;
                for (var k = 0; k < count; k++)
                {
                    times[k] = (int)r.U32();
                    for (var c = 0; c < components; c++)
                    {
                        float q = encoding == 1 ? r.U8() : r.U16();
                        values[k * components + c] = bias[c] + scale[c] * (q / max);
                    }
                }
            }
            o.Times = times;
            o.Values = values;
            return o;
        }

        private M3gVertexArray ReadVertexArray(ByteReader r)
        {
            var o = new M3gVertexArray();
            ReadObject3D(o, r);
            o.ComponentSize = r.U8();
            o.ComponentCount = r.U8();
            var encoding = r.U8();
            o.VertexCount = r.U16();
            if (encoding != 0) throw new FormatException("Delta-encoded vertex arrays are not supported.");
            o.Data = r.Bytes(o.ComponentSize * o.ComponentCount * o.VertexCount);
            return o;
        }

        private M3gVertexBuffer ReadVertexBuffer(ByteReader r)
        {
            var o = new M3gVertexBuffer();
            ReadObject3D(o, r);
            o.DefaultColor = (uint)(r.U8() << 16 | r.U8() << 8 | r.U8() | r.U8() << 24);
            o.Positions = Ref<M3gVertexArray>(r);
            o.PositionBias = r.Vec3();
            o.PositionScale = r.F32();
            o.Normals = Ref<M3gVertexArray>(r);
            o.Colors = Ref<M3gVertexArray>(r);

            var sets = new M3gVertexBuffer.TexCoordSet[r.U32()];
            for (var i = 0; i < sets.Length; i++)
            {
                var array = Ref<M3gVertexArray>(r);
                sets[i] = new M3gVertexBuffer.TexCoordSet(array, r.Vec3(), r.F32());
            }
            o.TexCoords = sets;
            return o;
        }

        private M3gSubmesh ReadSubmesh(ByteReader r)
        {
            var o = new M3gSubmesh();
            ReadObject3D(o, r);
            o.Indices = Ref<M3gTriangleStripArray>(r);
            o.Appearance = Ref<M3gAppearance>(r);
            return o;
        }

        private static bool StartsWith(byte[] data, byte[] prefix)
        {
            if (data == null || data.Length < prefix.Length) return false;
            for (var i = 0; i < prefix.Length; i++)
                if (data[i] != prefix[i]) return false;
            return true;
        }
    }
}
