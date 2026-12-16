using System;
using System.Collections.Generic;
using DeadSpace.Formats.Sbin;

namespace DeadSpace.Formats.Ui
{
    /// <summary>Integer pixel rectangle (top-left origin, as authored).</summary>
    public readonly struct PixelRect
    {
        public readonly int X, Y, Width, Height;

        public PixelRect(int x, int y, int width, int height)
        {
            X = x;
            Y = y;
            Width = width;
            Height = height;
        }

        public override string ToString() => $"({X}, {Y}, {Width}x{Height})";
    }

    /// <summary>One packed UI image, e.g. "framework/endscrn_bg.tif".</summary>
    public readonly struct AtlasSprite
    {
        /// <summary>Name layouts refer to the image by.</summary>
        public readonly string Name;

        /// <summary>Index of the atlas page (the pack's Image2D objects, in file order).</summary>
        public readonly int Page;

        /// <summary>Size of the original image before transparent borders were trimmed.</summary>
        public readonly int SourceWidth, SourceHeight;

        /// <summary>The kept part of the original image (offset of the trimmed content).</summary>
        public readonly PixelRect SourceRect;

        /// <summary>Where the kept part sits on the page.</summary>
        public readonly PixelRect DestRect;

        public readonly float ContentScale;

        public AtlasSprite(string name, int page, int sourceWidth, int sourceHeight, PixelRect sourceRect, PixelRect destRect, float contentScale)
        {
            Name = name;
            Page = page;
            SourceWidth = sourceWidth;
            SourceHeight = sourceHeight;
            SourceRect = sourceRect;
            DestRect = destRect;
            ContentScale = contentScale;
        }
    }

    /// <summary>
    /// The sprite table of a UI texture pack (texturepacks_ui/*.m3g). Stored as an SBIN document in user
    /// parameter 500 of the pack's first Image2D: "boxes" of Image {name, texture (page), content_scale,
    /// source_width, source_height, source_rect, dest_rect}.
    /// </summary>
    public sealed class UiAtlas
    {
        /// <summary>M3G user parameter that holds the sprite table.</summary>
        public const uint SpriteTableParameter = 500;

        private readonly Dictionary<string, AtlasSprite> _byName = new(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyCollection<AtlasSprite> Sprites => _byName.Values;

        public UiAtlas(byte[] spriteTable)
        {
            var doc = new SbinDocument(spriteTable);
            foreach (var value in doc.Root["boxes"].AsArray())
            {
                var box = value.AsObject();
                var name = box["name"].AsString();
                if (name.Length == 0) continue;
                _byName[name] = new AtlasSprite(name, box["texture"].AsInt(), box["source_width"].AsInt(),
                    box["source_height"].AsInt(), Rect(box["source_rect"].AsObject()), Rect(box["dest_rect"].AsObject()),
                    box["content_scale"].AsFloat(1f));
            }
        }

        public bool TryGet(string name, out AtlasSprite sprite) => _byName.TryGetValue(name ?? string.Empty, out sprite);

        private static PixelRect Rect(SbinObject r) =>
            new(r["x"].AsInt(), r["y"].AsInt(), r["width"].AsInt(), r["height"].AsInt());
    }
}
