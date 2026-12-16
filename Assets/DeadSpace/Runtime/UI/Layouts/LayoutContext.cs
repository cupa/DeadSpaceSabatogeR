using System;
using DeadSpace.Formats.Ui;
using DeadSpace.Import;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Layouts
{
    /// <summary>What original layouts need to be drawn: the layout data, the UI atlases, the fonts and text.</summary>
    public sealed class LayoutContext
    {
        public LayoutDocument Document { get; }
        public UiSpriteLibrary Sprites { get; }
        public GameFonts Fonts { get; }

        /// <summary>String table lookup (ids → text in the current language).</summary>
        public Func<string, string> Localize { get; }

        public LayoutContext(LayoutDocument document, UiSpriteLibrary sprites, GameFonts fonts, Func<string, string> localize)
        {
            Document = document;
            Sprites = sprites;
            Fonts = fonts;
            Localize = localize;
        }

        public Color Color(string colorId) => Argb(Document.Color(colorId));

        /// <summary>A layout font style (FONT_NORMAL_WHITE...): the font, its size in reference pixels, colour and casing.</summary>
        public TextStyle Text(string fontId)
        {
            if (!Document.TryGetFont(fontId, out var description)) return new TextStyle(default, 12f, UnityEngine.Color.white, false);
            var index = FontFile(description.FontIndex) != null ? description.FontIndex : description.FallbackFontIndex;
            var font = FontFile(index);
            var size = description.FontIndex >= 0 && description.FontIndex < Document.Fonts.Count ? Document.Fonts[description.FontIndex].Size : 12f;
            var definition = font != null ? FontDefinition.FromSDFFont(font) : default;
            var upper = string.Equals(description.CaseTransform, "UPPERCASE", StringComparison.OrdinalIgnoreCase);
            var drop = font != null ? Fonts.TopDrop(Document.Fonts[index].FileName) * size : 0f;
            return new TextStyle(definition, size, Argb(description.Argb), upper, drop);
        }

        private UnityEngine.TextCore.Text.FontAsset FontFile(int index)
        {
            if (index < 0 || index >= Document.Fonts.Count) return null;
            var file = Document.Fonts[index].FileName;
            return string.IsNullOrEmpty(file) ? null : Fonts.Get(file);
        }

        private static Color Argb(uint argb) =>
            new Color32((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, (byte)(argb >> 24));

        public readonly struct TextStyle
        {
            public readonly FontDefinition Font;
            public readonly float Size;
            public readonly Color Color;
            public readonly bool UpperCase;
            /// <summary>How much lower than UI Toolkit the original sets a top-aligned line (reference pixels).</summary>
            public readonly float TopDrop;

            public TextStyle(FontDefinition font, float size, Color color, bool upperCase, float topDrop = 0f)
            {
                Font = font;
                Size = size;
                Color = color;
                UpperCase = upperCase;
                TopDrop = topDrop;
            }
        }
    }
}
