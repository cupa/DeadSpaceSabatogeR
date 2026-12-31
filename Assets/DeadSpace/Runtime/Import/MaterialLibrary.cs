using System;
using System.Collections.Generic;
using DeadSpace.Formats.M3g;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeadSpace.Import
{
    /// <summary>
    /// Maps M3G appearances onto materials using the project's unlit shader. Materials with identical
    /// render state and texture are shared so the SRP batcher can group them.
    /// </summary>
    public sealed class MaterialLibrary : IDisposable
    {
        private const uint ColorParameter = 601;

        private static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly int Cutoff = Shader.PropertyToID("_Cutoff");
        private static readonly int SrcBlend = Shader.PropertyToID("_SrcBlend");
        private static readonly int DstBlend = Shader.PropertyToID("_DstBlend");
        private static readonly int ZWrite = Shader.PropertyToID("_ZWrite");
        private static readonly int ZTest = Shader.PropertyToID("_ZTest");
        private static readonly int Cull = Shader.PropertyToID("_Cull");
        private static readonly int FogAmount = Shader.PropertyToID("_FogAmount");
        private static readonly int SpecMap = Shader.PropertyToID("_SpecMap");
        private static readonly int ReflectCube = Shader.PropertyToID("_ReflectCube");
        private static readonly int SpecStrength = Shader.PropertyToID("_SpecStrength");

        /// <summary>The iPad 2's specular reflections, when its HD art is used (null otherwise).</summary>
        public SpecularMaps Specular { get; set; }

        private readonly Shader _shader;
        private readonly TextureLibrary _textures;
        private readonly Dictionary<Key, Material> _materials = new();
        private readonly Dictionary<(Material, Texture), Material> _retextured = new();
        // Appearances named "..._nofog" keep out of the world fog; they get their own materials so they never share
        // one with an otherwise identical fogged appearance.
        private readonly Dictionary<M3gAppearance, Material> _unfogged = new();
        private Material _fallback;

        public MaterialLibrary(Shader shader, TextureLibrary textures)
        {
            _shader = shader != null ? shader : throw new ArgumentNullException(nameof(shader));
            _textures = textures;
        }

        /// <summary>The texture library the materials draw from.</summary>
        public TextureLibrary Textures => _textures;

        /// <summary>Asks for the appearance's texture ahead of <see cref="Get"/> (see TextureLibrary.Request). True when ready.</summary>
        public bool Prepare(M3gAppearance appearance, string modelPath) =>
            appearance == null || appearance.Textures.Count == 0 || appearance.Textures[0] == null ||
            _textures.Request(appearance.Textures[0].Image, modelPath);

        public Material Get(M3gAppearance appearance, string modelPath)
        {
            if (appearance == null) return Fallback;

            var texture = appearance.Textures.Count > 0 && appearance.Textures[0] != null
                ? _textures.Get(appearance.Textures[0].Image, modelPath)
                : null;
            var key = new Key(appearance, texture);
            var noFog = appearance.Name != null && appearance.Name.IndexOf("nofog", StringComparison.OrdinalIgnoreCase) >= 0;
            if (noFog && _unfogged.TryGetValue(appearance, out var material)) return material;
            if (!noFog && _materials.TryGetValue(key, out material)) return material;

            material = new Material(_shader) { name = appearance.Name ?? "m3g" };
            Configure(material, key, texture);
            if (Specular != null && key.Blending == M3gBlending.Replace && Specular.For(texture) is { } shine)
            {
                material.SetTexture(SpecMap, shine.Mask);
                material.SetTexture(ReflectCube, shine.Cube);
                material.SetFloat(SpecStrength, shine.Strength);
                material.EnableKeyword("_SPECCUBE_ON");
            }
            if (noFog)
            {
                material.SetFloat(FogAmount, 0f);
                _unfogged[appearance] = material;
            }
            else _materials[key] = material;
            return material;
        }

        /// <summary>
        /// The appearance layer of everything the game builds in code (Model::createQuadMesh, Weapon::initBeamBuffers,
        /// LocatorMesh): after the levels' own blended surfaces (the tram platforms' grime is on 10), which would
        /// otherwise be laid over them.
        /// </summary>
        public const int EffectLayer = 50;

        /// <summary>
        /// A material for runtime effects (laser sights, tracers, the reload icon) using the same shader:
        /// textured, double-sided, no depth writes, with the given blending and appearance layer.
        /// </summary>
        public Material GetEffect(Texture texture, M3gBlending blending, int layer = EffectLayer)
        {
            var key = new Key(texture, blending, layer);
            if (_materials.TryGetValue(key, out var material)) return material;

            material = new Material(_shader) { name = (texture != null ? texture.name : "effect") + " " + blending };
            Configure(material, key, texture);
            _materials[key] = material;
            return material;
        }

        /// <summary>
        /// <paramref name="source"/> drawing <paramref name="texture"/> instead: a model whose texture the game
        /// swaps in code (Model::replaceTexture, e.g. an enemy's alternative skin).
        /// </summary>
        public Material WithTexture(Material source, Texture texture)
        {
            if (source == null || texture == null) return source;
            if (_retextured.TryGetValue((source, texture), out var material)) return material;
            material = new Material(source) { name = source.name + " (" + texture.name + ")" };
            material.SetTexture(BaseMap, texture);
            _retextured[(source, texture)] = material;
            return material;
        }

        /// <summary>Whether <paramref name="material"/> draws <paramref name="texture"/>.</summary>
        public static bool Draws(Material material, Texture texture) =>
            material != null && material.HasProperty(BaseMap) && material.GetTexture(BaseMap) == texture;

        public void Dispose()
        {
            foreach (var m in _materials.Values) Destroy(m);
            _materials.Clear();
            foreach (var m in _retextured.Values) Destroy(m);
            _retextured.Clear();
            foreach (var m in _unfogged.Values) Destroy(m);
            _unfogged.Clear();
            Destroy(_fallback);
        }

        private Material Fallback => _fallback ??= new Material(_shader) { name = "missing appearance" };

        private static void Configure(Material m, Key key, Texture texture)
        {
            m.SetTexture(BaseMap, texture != null ? texture : Texture2D.whiteTexture);
            m.SetColor(BaseColor, key.Color);
            m.SetFloat(ZWrite, key.DepthWrite ? 1 : 0);
            m.SetFloat(ZTest, (float)(key.DepthTest ? CompareFunction.LessEqual : CompareFunction.Always));
            m.SetFloat(Cull, (float)(key.Culling switch
            {
                M3gCulling.None => CullMode.Off,
                M3gCulling.Front => CullMode.Front,
                _ => CullMode.Back,
            }));

            var (src, dst, transparent) = key.Blending switch
            {
                M3gBlending.Alpha => (BlendMode.SrcAlpha, BlendMode.OneMinusSrcAlpha, true),
                M3gBlending.AlphaAdd => (BlendMode.SrcAlpha, BlendMode.One, true),
                M3gBlending.Modulate => (BlendMode.DstColor, BlendMode.Zero, true),
                M3gBlending.ModulateX2 => (BlendMode.DstColor, BlendMode.SrcColor, true),
                _ => (BlendMode.One, BlendMode.Zero, false),
            };
            m.SetFloat(SrcBlend, (float)src);
            m.SetFloat(DstBlend, (float)dst);
            // registerFoggedAppearances leaves only modulating layers (blending 0x42) unfogged: additive ones (0x41)
            // are skipped on tier 2 alone, and Application::getTier is 1. So far glows fade into the black fog too
            // (05_tube_01's spotlight beams stay unseen from the gondola until it nears them). The proximity-fade
            // exemption never applies to the level: initBasics fogs it before addVisualNode registers any fade.
            m.SetFloat(FogAmount, key.Blending == M3gBlending.Modulate ? 0f : 1f);

            m.SetFloat(Cutoff, key.AlphaThreshold);
            if (key.AlphaThreshold > 0) m.EnableKeyword("_ALPHATEST_ON");

            // The appearance layer orders drawing within opaque and transparent groups.
            m.renderQueue = (transparent ? (int)RenderQueue.Transparent : key.AlphaThreshold > 0
                ? (int)RenderQueue.AlphaTest
                : (int)RenderQueue.Geometry) + key.Layer;
            m.SetOverrideTag("RenderType", transparent ? "Transparent" : "Opaque");
        }

        private static Color ReadColor(M3gAppearance appearance)
        {
            if (!appearance.UserParameters.TryGetValue(ColorParameter, out var raw) || raw.Length < 16) return Color.white;
            return new Color(
                BitConverter.ToSingle(raw, 0),
                BitConverter.ToSingle(raw, 4),
                BitConverter.ToSingle(raw, 8),
                BitConverter.ToSingle(raw, 12));
        }

        private static void Destroy(UnityEngine.Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(o);
            else UnityEngine.Object.DestroyImmediate(o);
        }

        /// <summary>Everything that makes two materials different.</summary>
        private readonly struct Key : IEquatable<Key>
        {
            public readonly Texture Texture;
            public readonly M3gBlending Blending;
            public readonly M3gCulling Culling;
            public readonly bool DepthTest;
            public readonly bool DepthWrite;
            public readonly float AlphaThreshold;
            public readonly int Layer;
            public readonly Color Color;
            // Appearances with their own animation (texture scroll, fades) get a material of their own.
            public readonly M3gAppearance Animated;

            public Key(M3gAppearance a, Texture texture)
            {
                Animated = a.AnimationTracks.Count > 0 ? a : null;
                Texture = texture;
                Blending = a.Compositing?.Blending ?? M3gBlending.Replace;
                DepthTest = a.Compositing?.DepthTest ?? true;
                DepthWrite = a.Compositing?.DepthWrite ?? true;
                AlphaThreshold = a.Compositing?.AlphaThreshold ?? 0;
                Culling = a.Polygon?.Culling ?? M3gCulling.Back;
                Layer = a.Layer;
                Color = ReadColor(a);
            }

            /// <summary>Effect material: double-sided, depth-tested, no depth writes, white tint.</summary>
            public Key(Texture texture, M3gBlending blending, int layer)
            {
                Texture = texture;
                Blending = blending;
                Culling = M3gCulling.None;
                DepthTest = true;
                DepthWrite = false;
                AlphaThreshold = 0;
                Layer = layer;
                Color = Color.white;
                Animated = null;
            }

            public bool Equals(Key o) =>
                Texture == o.Texture && Blending == o.Blending && Culling == o.Culling && DepthTest == o.DepthTest &&
                DepthWrite == o.DepthWrite && AlphaThreshold.Equals(o.AlphaThreshold) && Layer == o.Layer && Color == o.Color &&
                ReferenceEquals(Animated, o.Animated);

            public override bool Equals(object obj) => obj is Key k && Equals(k);

            public override int GetHashCode() =>
                HashCode.Combine(HashCode.Combine(Texture, (int)Blending, (int)Culling, DepthTest, DepthWrite, AlphaThreshold, Layer, Color), Animated);
        }
    }
}
