using System;
using System.Collections.Generic;
using System.IO;
using DeadSpace.DataSource;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.TextCore.Text;

namespace DeadSpace.UI
{
    /// <summary>
    /// The game's own fonts (fonts/*.ttf|otf in the APK, e.g. RussellSquare) as UI Toolkit font assets. Font
    /// files are copied once to the cache folder because TextCore loads fonts from a path.
    /// </summary>
    public sealed class GameFonts : IDisposable
    {
        private const string FontDirectory = "fonts/";
        private const int SamplingPointSize = 48;
        private const int AtlasPadding = 6;
        private const int AtlasSize = 1024;

        // The game's Unicode fonts, behind every other font; the Japanese one first for its kana and kanji.
        private static readonly string[] UnicodeFonts = { "hirakakupron-w3.otf", "Ascender_Uni.ttf" };

        private readonly IGameFileSystem _files;
        private readonly Dictionary<string, FontAsset> _fonts = new(StringComparer.OrdinalIgnoreCase);

        // Japanese, Korean and Chinese with only the iPad release, which has no Unicode font: the system's.
        private static readonly string[] SystemWideFonts =
        {
            "Yu Gothic UI", "Meiryo", "Malgun Gothic", "Microsoft YaHei", "Noto Sans CJK JP", "Noto Sans CJK KR",
            "Noto Sans CJK SC", "Hiragino Sans", "Apple SD Gothic Neo", "PingFang SC",
        };

        private List<FontAsset> _wideFallbacks;

        public GameFonts(IGameFileSystem files) => _files = files;

        /// <summary>The text is Japanese, Korean or Chinese: every font falls back on fonts that have its characters.</summary>
        public bool WideText { get; set; }

        /// <summary>The font asset for a file name such as "RussellSquare.ttf", or null if the game has no such file.</summary>
        public FontAsset Get(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return null;
            if (_fonts.TryGetValue(fileName, out var font)) return font;

            var source = FontDirectory + fileName;
            if (!_files.Exists(source)) return _fonts[fileName] = null;

            var folder = Path.Combine(Application.temporaryCachePath, "GameFonts");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, fileName);
            if (!File.Exists(path)) File.WriteAllBytes(path, _files.ReadAllBytes(source));

            font = FontAsset.CreateFontAsset(path, 0, SamplingPointSize, AtlasPadding, GlyphRenderMode.SDFAA, AtlasSize, AtlasSize);
            if (font == null) return _fonts[fileName] = null;
            font.name = fileName;
            // Japanese, Korean and Chinese text: the game ships its own Unicode fonts for it (Ascender Uni, and
            // Hiragino Kaku Gothic for Japanese). Characters the layout's font lacks are drawn from them, on as
            // many atlas pages as the text needs.
            font.isMultiAtlasTexturesEnabled = true;
            _fonts[fileName] = font;
            if (WideText && Array.IndexOf(UnicodeFonts, fileName) < 0)
            {
                var fallbacks = WideFallbacks();
                if (fallbacks.Count > 0) font.fallbackFontAssetTable = new List<FontAsset>(fallbacks);
            }
            return font;
        }

        /// <summary>The game's Unicode fonts if it has them (the APK), else those of the system that are installed.</summary>
        private List<FontAsset> WideFallbacks()
        {
            if (_wideFallbacks != null) return _wideFallbacks;
            _wideFallbacks = new List<FontAsset>();
            foreach (var name in UnicodeFonts)
            {
                var fallback = Get(name);
                if (fallback != null) _wideFallbacks.Add(fallback);
            }
            if (_wideFallbacks.Count > 0) return _wideFallbacks;
            foreach (var family in SystemWideFonts)
            {
                FontAsset system = null;
                try { system = FontAsset.CreateFontAsset(family, "Regular"); }
                catch (Exception) { system = null; }
                if (system == null) continue;
                system.isMultiAtlasTexturesEnabled = true;
                _fonts["system:" + family] = system;
                _wideFallbacks.Add(system);
            }
            return _wideFallbacks;
        }

        private readonly Dictionary<string, float> _topDrops = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// How far below where UI Toolkit puts it the original sets a top-aligned line, as a fraction of the font size.
        /// The original (EA::Text, TextAlignment::getY) puts the baseline at the top plus the font's ascent taken from
        /// its OS/2 win ascent; TextCore uses the hhea ascent. RussellSquare's are 957 and 720 per 1000, so the
        /// store's "Nodes"/"Credits" sat a few pixels too high in their bars.
        /// </summary>
        public float TopDrop(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return 0f;
            if (_topDrops.TryGetValue(fileName, out var drop)) return drop;
            drop = 0f;
            var source = FontDirectory + fileName;
            if (_files.Exists(source))
            {
                try { drop = AscentDifference(_files.ReadAllBytes(source)); }
                catch (Exception) { drop = 0f; }
            }
            return _topDrops[fileName] = drop;
        }

        /// <summary>(OS/2 usWinAscent - hhea ascender) / unitsPerEm of an sfnt file, or 0 if a table is missing.</summary>
        private static float AscentDifference(byte[] data)
        {
            int U16(int at) => (data[at] << 8) | data[at + 1];
            int S16(int at) => (short)U16(at);
            int U32(int at) => (U16(at) << 16) | U16(at + 2);
            int head = -1, hhea = -1, os2 = -1;
            var tables = U16(4);
            for (var i = 0; i < tables; i++)
            {
                var record = 12 + 16 * i;
                var tag = System.Text.Encoding.ASCII.GetString(data, record, 4);
                var offset = U32(record + 8);
                if (tag == "head") head = offset;
                else if (tag == "hhea") hhea = offset;
                else if (tag == "OS/2") os2 = offset;
            }
            if (head < 0 || hhea < 0 || os2 < 0) return 0f;
            var unitsPerEm = U16(head + 18);
            if (unitsPerEm <= 0) return 0f;
            var winAscent = U16(os2 + 74);
            var ascender = S16(hhea + 4);
            return Math.Max(0, winAscent - ascender) / (float)unitsPerEm;
        }

        public void Dispose()
        {
            foreach (var font in _fonts.Values)
                if (font != null) UnityEngine.Object.Destroy(font);
            _fonts.Clear();
        }
    }
}
