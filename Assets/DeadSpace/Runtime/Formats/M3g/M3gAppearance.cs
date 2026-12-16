using System;
using System.Collections.Generic;

namespace DeadSpace.Formats.M3g
{
    public sealed class M3gAppearance : M3gObject
    {
        public override M3gObjectType Type => M3gObjectType.Appearance;

        /// <summary>Render layer; lower layers draw first.</summary>
        public int Layer { get; internal set; }
        public M3gCompositingMode Compositing { get; internal set; }
        public M3gPolygonMode Polygon { get; internal set; }
        public IReadOnlyList<M3gTexture2D> Textures { get; internal set; } = Array.Empty<M3gTexture2D>();
    }

    public sealed class M3gCompositingMode : M3gObject
    {
        public override M3gObjectType Type => M3gObjectType.CompositingMode;
        public bool DepthTest { get; internal set; }
        public bool DepthWrite { get; internal set; }
        public bool ColorWrite { get; internal set; }
        public bool AlphaWrite { get; internal set; }
        public M3gBlending Blending { get; internal set; }

        /// <summary>Alpha test threshold, 0..1 (0 = off).</summary>
        public float AlphaThreshold { get; internal set; }
        public float DepthOffsetFactor { get; internal set; }
        public float DepthOffsetUnits { get; internal set; }
    }

    public sealed class M3gPolygonMode : M3gObject
    {
        public override M3gObjectType Type => M3gObjectType.PolygonMode;
        public M3gCulling Culling { get; internal set; }
        public bool SmoothShading { get; internal set; }
        public M3gWinding Winding { get; internal set; }
        public bool TwoSidedLighting { get; internal set; }
    }

    public sealed class M3gTexture2D : M3gTransformable
    {
        public override M3gObjectType Type => M3gObjectType.Texture2D;
        public M3gImage2D Image { get; internal set; }
        public uint BlendColor { get; internal set; }
        public M3gTextureBlending Blending { get; internal set; }
        public M3gTextureWrap WrapS { get; internal set; }
        public M3gTextureWrap WrapT { get; internal set; }
        public M3gTextureFilter LevelFilter { get; internal set; }
        public M3gTextureFilter ImageFilter { get; internal set; }
    }

    /// <summary>
    /// An image. Raw formats hold one level; compressed formats (ETC1, PVRTC) hold the whole mip chain,
    /// largest first. Images in model files are usually 1x1 placeholders whose <see cref="M3gObject.Name"/>
    /// names the real texture, which lives in a separate texture file.
    /// </summary>
    public sealed class M3gImage2D : M3gObject
    {
        public override M3gObjectType Type => M3gObjectType.Image2D;
        public M3gImageFormat Format { get; internal set; }
        public bool IsMutable { get; internal set; }
        public int Width { get; internal set; }
        public int Height { get; internal set; }
        public byte[] Palette { get; internal set; }
        public byte[] Pixels { get; internal set; }

        public bool IsPlaceholder => Width * Height <= 1;
    }
}
