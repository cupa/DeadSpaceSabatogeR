using System;
using System.Collections.Generic;
using DeadSpace.Formats.Sbin;

namespace DeadSpace.Formats.Ui
{
    public enum LayoutEntityType
    {
        Unknown,
        Image,          // one vertex: the image at its own size
        Stretch,        // two vertices: image stretched over the rectangle
        Text,           // fixed string (stringId)
        WrapText,
        MutableText,    // text set by code (ammo count, names...)
        MutableWrapText,
        SubLayout,      // another layout placed in the rectangle
        HelperRect,     // invisible region (buttons, touch areas)
        HelperPoint,
    }

    [Flags]
    public enum LayoutAlign
    {
        None = 0,
        Left = 1,
        Right = 2,
        HCenter = 4,
        Top = 8,
        Bottom = 16,
        VCenter = 32,
    }

    /// <summary>
    /// A layout position: <see cref="AnchorX"/>/<see cref="AnchorY"/> are fractions of the parent's size and
    /// <see cref="X"/>/<see cref="Y"/> a pixel offset from that point (original screen 480x320, y down).
    /// </summary>
    public readonly struct LayoutVertex
    {
        public readonly float X, Y, AnchorX, AnchorY;

        public LayoutVertex(float x, float y, float anchorX, float anchorY)
        {
            X = x;
            Y = y;
            AnchorX = anchorX;
            AnchorY = anchorY;
        }

        /// <summary>Resolves to pixels inside a parent of the given size.</summary>
        public (float x, float y) Resolve(float parentWidth, float parentHeight) =>
            (AnchorX * parentWidth + X, AnchorY * parentHeight + Y);
    }

    public sealed class LayoutEntity
    {
        public string Name { get; internal set; }
        public LayoutEntityType Type { get; internal set; }
        public string TypeName { get; internal set; }

        /// <summary>UI image name (atlas sprite), e.g. "items/item_ammo_corer.tif".</summary>
        public string Image { get; internal set; }

        /// <summary>Font description id, e.g. "FONT_LARGE_WHITE".</summary>
        public string Font { get; internal set; }

        /// <summary>String table id for fixed text.</summary>
        public string StringId { get; internal set; }

        /// <summary>Layout id placed by a SubLayout entity.</summary>
        public string SubLayout { get; internal set; }

        public LayoutAlign Align { get; internal set; }
        public bool IsScrolling { get; internal set; }
        public string BlendMode { get; internal set; }
        public string ColorId { get; internal set; }
        public float Width { get; internal set; }
        public float Height { get; internal set; }
        public int Flags { get; internal set; }
        public bool IsVisible { get; internal set; }
        public string CaseTransformOverride { get; internal set; }
        public IReadOnlyList<LayoutVertex> Vertices { get; internal set; }
    }

    public sealed class Layout
    {
        public string Id { get; internal set; }
        public IReadOnlyList<LayoutEntity> Entities { get; internal set; }

        public LayoutEntity Find(string entityName)
        {
            foreach (var e in Entities)
                if (string.Equals(e.Name, entityName, StringComparison.OrdinalIgnoreCase)) return e;
            return null;
        }
    }

    public readonly struct LayoutFont
    {
        public readonly string FileName;
        public readonly string Face;
        public readonly float Size;

        public LayoutFont(string fileName, string face, float size)
        {
            FileName = fileName;
            Face = face;
            Size = size;
        }
    }

    public sealed class FontDescription
    {
        public string Id { get; internal set; }
        public int FontIndex { get; internal set; }
        public int FallbackFontIndex { get; internal set; }
        public uint Argb { get; internal set; }
        public string CaseTransform { get; internal set; }
        public bool UseDropShadow { get; internal set; }
        public float DropShadowX { get; internal set; }
        public float DropShadowY { get; internal set; }
        public float DropShadowBlur { get; internal set; }
        public uint DropShadowArgb { get; internal set; }
    }

    /// <summary>
    /// The UI layouts (layoutdata/layouts.xml.sb, SBIN): every screen, HUD element and button as a tree of
    /// entities (images, stretched images, text, sub-layouts, helper regions) positioned by anchored vertices,
    /// plus the fonts, font descriptions and named colours they use.
    /// </summary>
    public sealed class LayoutDocument
    {
        public const string Path = "layoutdata/layouts.xml.sb";

        /// <summary>Screen size the layouts were authored for (iPhone landscape).</summary>
        public const float ReferenceWidth = 480f;
        public const float ReferenceHeight = 320f;

        private readonly Dictionary<string, Layout> _layouts = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, FontDescription> _fontDescriptions = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, uint> _colors = new(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyCollection<Layout> Layouts => _layouts.Values;
        public IReadOnlyList<LayoutFont> Fonts { get; }

        public LayoutDocument(byte[] data)
        {
            var root = new SbinDocument(data).Root;

            foreach (var value in root["layouts"].AsArray())
            {
                var layout = ReadLayout(value.AsObject());
                if (layout.Id.Length > 0) _layouts[layout.Id] = layout;
            }

            var fonts = new List<LayoutFont>();
            foreach (var value in root["fonts"].AsArray())
            {
                var f = value.AsObject();
                fonts.Add(new LayoutFont(f["fileName"].AsString(), f["face"].AsString(), f["size"].AsFloat()));
            }
            Fonts = fonts;

            foreach (var value in root["fontdescriptions"].AsArray())
            {
                var d = value.AsObject();
                var description = new FontDescription
                {
                    Id = d["descriptionId"].AsString(),
                    FontIndex = d["fontIndex"].AsInt(-1),
                    FallbackFontIndex = d["fallbackFontIndex"].AsInt(-1),
                    Argb = unchecked((uint)d["argb"].AsInt(-1)),
                    CaseTransform = d["caseTransform"].AsString(),
                    UseDropShadow = d["useDropShadow"].AsBool(),
                    DropShadowX = d["dropShadowXOffset"].AsFloat(),
                    DropShadowY = d["dropShadowYOffset"].AsFloat(),
                    DropShadowBlur = d["dropShadowBlurRadius"].AsFloat(),
                    DropShadowArgb = unchecked((uint)d["dropShadowColor"].AsInt()),
                };
                _fontDescriptions[description.Id] = description;
            }

            foreach (var value in root["colors"].AsArray())
            {
                var c = value.AsObject();
                _colors[c["colorId"].AsString()] = unchecked((uint)c["argb"].AsInt(-1));
            }
        }

        public bool TryGetLayout(string id, out Layout layout) => _layouts.TryGetValue(id ?? string.Empty, out layout);
        public bool TryGetFont(string id, out FontDescription font) => _fontDescriptions.TryGetValue(id ?? string.Empty, out font);

        /// <summary>A named colour as 0xAARRGGBB; white when the id is empty or unknown.</summary>
        public uint Color(string id) => id != null && _colors.TryGetValue(id, out var argb) ? argb : 0xFFFFFFFF;

        private static Layout ReadLayout(SbinObject o)
        {
            var entities = new List<LayoutEntity>();
            foreach (var value in o["entities"].AsArray())
            {
                var e = value.AsObject();
                var vertices = new List<LayoutVertex>();
                foreach (var v in e["vertices"].AsArray())
                {
                    var vertex = v.AsObject();
                    vertices.Add(new LayoutVertex(vertex["x"].AsFloat(), vertex["y"].AsFloat(),
                        vertex["anchorx"].AsFloat(), vertex["anchory"].AsFloat()));
                }

                var typeName = e["type"].AsString();
                entities.Add(new LayoutEntity
                {
                    Name = e["entityName"].AsString(),
                    TypeName = typeName,
                    Type = ParseType(typeName),
                    Image = e["image"].AsString(),
                    Font = e["font"].AsString(),
                    StringId = e["stringId"].AsString(),
                    SubLayout = e["layout"].AsString(),
                    Align = ParseAlign(e["align"].AsString()),
                    IsScrolling = e["isScrolling"].AsBool(),
                    BlendMode = e["blendMode"].AsString(),
                    ColorId = e["colorId"].AsString(),
                    Width = e["width"].AsFloat(),
                    Height = e["height"].AsFloat(),
                    Flags = e["flags"].AsInt(),
                    IsVisible = e["isVisible"].AsBool(true),
                    CaseTransformOverride = e["caseTransformOverride"].AsString(),
                    Vertices = vertices,
                });
            }
            return new Layout { Id = o["layoutId"].AsString(), Entities = entities };
        }

        private static LayoutEntityType ParseType(string type) => type switch
        {
            "IMAGE" => LayoutEntityType.Image,
            "STRETCH" => LayoutEntityType.Stretch,
            "TEXT" => LayoutEntityType.Text,
            "WRAPTEXT" => LayoutEntityType.WrapText,
            "MUTABLETEXT" => LayoutEntityType.MutableText,
            "MUTABLEWRAPTEXT" => LayoutEntityType.MutableWrapText,
            "SUBLAYOUT" => LayoutEntityType.SubLayout,
            "HELPERRECT" => LayoutEntityType.HelperRect,
            "HELPERPOINT" => LayoutEntityType.HelperPoint,
            _ => LayoutEntityType.Unknown,
        };

        private static LayoutAlign ParseAlign(string align)
        {
            var result = LayoutAlign.None;
            if (string.IsNullOrEmpty(align)) return result;
            foreach (var part in align.Split('|'))
            {
                result |= part.Trim() switch
                {
                    "LEFT" => LayoutAlign.Left,
                    "RIGHT" => LayoutAlign.Right,
                    "HCENTER" => LayoutAlign.HCenter,
                    "TOP" => LayoutAlign.Top,
                    "BOTTOM" => LayoutAlign.Bottom,
                    "VCENTER" => LayoutAlign.VCenter,
                    _ => LayoutAlign.None,
                };
            }
            return result;
        }
    }
}
