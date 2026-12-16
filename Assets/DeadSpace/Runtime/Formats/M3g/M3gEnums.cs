namespace DeadSpace.Formats.M3g
{
    /// <summary>Object type ids. Same numbering as JSR-184, plus the engine's Submesh (100).</summary>
    public enum M3gObjectType : byte
    {
        Header = 0,
        AnimationController = 1,
        AnimationTrack = 2,
        Appearance = 3,
        Background = 4,
        Camera = 5,
        CompositingMode = 6,
        Fog = 7,
        PolygonMode = 8,
        Group = 9,
        Image2D = 10,
        TriangleStripArray = 11,
        Light = 12,
        Material = 13,
        Mesh = 14,
        MorphingMesh = 15,
        SkinnedMesh = 16,
        Texture2D = 17,
        Sprite3D = 18,
        KeyframeSequence = 19,
        VertexArray = 20,
        VertexBuffer = 21,
        World = 22,
        Submesh = 100,
        ExternalReference = 255,
    }

    public enum M3gImageFormat : byte
    {
        Alpha = 0x60,
        Luminance = 0x61,
        LuminanceAlpha = 0x62,
        Rgb = 0x63,
        Rgba = 0x64,
        Etc1 = 0x74,
        Pvrtc2Rgb = 0x7A,
        Pvrtc2Rgba = 0x7B,
        Pvrtc4Rgb = 0x7C,
        Pvrtc4Rgba = 0x7D,
    }

    public enum M3gBlending : byte
    {
        Alpha = 64,
        AlphaAdd = 65,
        Modulate = 66,
        ModulateX2 = 67,
        Replace = 68,
    }

    public enum M3gCulling : byte
    {
        Back = 160,
        Front = 161,
        None = 162,
    }

    public enum M3gWinding : byte
    {
        CounterClockwise = 168,
        Clockwise = 169,
    }

    public enum M3gTextureBlending : byte
    {
        Add = 224,
        Blend = 225,
        Decal = 226,
        Modulate = 227,
        Replace = 228,
    }

    public enum M3gTextureWrap : byte
    {
        Clamp = 240,
        Repeat = 241,
    }

    public enum M3gTextureFilter : byte
    {
        BaseLevel = 208,
        Linear = 209,
        Nearest = 210,
    }

    public enum M3gInterpolation : byte
    {
        Linear = 176,
        Slerp = 177,
        Spline = 178,
        Squad = 179,
        Step = 180,
    }

    public enum M3gRepeatMode : byte
    {
        Constant = 192,
        Loop = 193,
    }

    public enum M3gProjection : byte
    {
        Generic = 48,
        Parallel = 49,
        Perspective = 50,
    }

    /// <summary>Animation target properties (JSR-184 ids; 277 is engine-specific and not yet identified).</summary>
    public enum M3gAnimationProperty
    {
        Alpha = 256,
        AmbientColor = 257,
        Color = 258,
        Crop = 259,
        Density = 260,
        DiffuseColor = 261,
        EmissiveColor = 262,
        FarDistance = 263,
        FieldOfView = 264,
        Intensity = 265,
        MorphWeights = 266,
        NearDistance = 267,
        Orientation = 268,
        Pickability = 269,
        Scale = 270,
        Shininess = 271,
        SpecularColor = 272,
        SpotAngle = 273,
        SpotExponent = 274,
        Translation = 275,
        Visibility = 276,
        TextureOffset = 277, // IronMonkey extension on Appearance: texture scroll (u, v)
    }
}
