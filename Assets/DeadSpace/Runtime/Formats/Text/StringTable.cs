using System;
using System.Collections.Generic;
using DeadSpace.Formats.Sbin;

namespace DeadSpace.Formats.Text
{
    /// <summary>
    /// The game's localized text (stringdata/&lt;locale&gt;/deadspace.bin, an SBIN document): a StringTable with
    /// StringPair records of (stringid, string). Ids are matched case-insensitively ("BTN_QUIT" = "btn_quit").
    /// </summary>
    public sealed class StringTable
    {
        /// <summary>Locale folders shipped with the game.</summary>
        public static readonly string[] Locales = { "en-us", "de-de", "es-es", "fr-fr", "it-it", "ja-jp", "ko-kr", "zh-cn" };

        private readonly Dictionary<string, string> _strings = new(StringComparer.OrdinalIgnoreCase);

        public string Name { get; }
        public int Count => _strings.Count;
        public IEnumerable<string> Ids => _strings.Keys;

        public static string PathFor(string locale) => $"stringdata/{locale}/deadspace.bin";

        /// <summary>The iOS release's copy: "stringdata/ENG_US/deadspace_iphone.bin" for "en-us".</summary>
        public static string IosPathFor(string locale)
        {
            var folder = locale switch
            {
                "de-de" => "GER_DE",
                "es-es" => "SPA_ES",
                "fr-fr" => "FRE_FR",
                "it-it" => "ITA_IT",
                "ja-jp" => "JPN_JP",
                "ko-kr" => "KOR_KR",
                "zh-cn" => "CHS_CN",
                _ => "ENG_US",
            };
            return $"stringdata/{folder}/deadspace_iphone.bin";
        }

        public StringTable(byte[] data)
        {
            var table = new SbinDocument(data).Root["stringdata"].AsObject();
            if (!table.IsValid || table.TypeName != "StringTable") throw new FormatException("Not a string table.");
            Name = table["name"].AsString();

            foreach (var pair in table["stringpairs"].AsArray())
            {
                var record = pair.AsObject();
                var id = record["stringid"].AsString();
                if (id.Length > 0) _strings[id] = record["string"].AsString();
            }
        }

        public bool TryGet(string id, out string text) => _strings.TryGetValue(id ?? string.Empty, out text);

        /// <summary>The text for <paramref name="id"/>, or the id itself so missing strings are visible.</summary>
        public string Get(string id) => TryGet(id, out var text) ? text : id;
    }
}
