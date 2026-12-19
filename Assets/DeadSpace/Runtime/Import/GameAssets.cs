using System;
using DeadSpace.DataSource;
using DeadSpace.Formats.Text;
using UnityEngine;

namespace DeadSpace.Import
{
    /// <summary>
    /// The asset services built over the player's game data, created once by the composition root and
    /// handed to factories (level loader, player, weapons, enemies).
    /// </summary>
    public sealed class GameAssets : IDisposable
    {
        public IGameFileSystem Files { get; }
        public M3gAssetCache Models { get; }
        public TextureLibrary Textures { get; }
        public MeshBuilder Meshes { get; }
        public MaterialLibrary Materials { get; }
        public ModelBuilder ModelBuilder { get; }
        public AudioLibrary Audio { get; }
        public AnimationDefinitionCache Animations { get; }

        /// <summary>The game's text (objectives, tutorials, menus) in <see cref="Locale"/>, English if the data lacks it.</summary>
        public StringTable Strings => _strings ??= new StringTable(Files.ReadAllBytes(StringPath(Locale) ?? StringPath(English)));

        private const string English = "en-us";

        /// <summary>The language of the game's text: one of <see cref="StringTable.Locales"/> (Options > Language).</summary>
        public string Locale { get; private set; } = English;

        /// <summary>Switches the text to <paramref name="locale"/>; false if it was already that language.</summary>
        public bool SetLocale(string locale)
        {
            if (string.IsNullOrEmpty(locale) || Array.IndexOf(StringTable.Locales, locale) < 0 || !HasLocale(locale)) locale = English;
            if (locale == Locale) return false;
            Locale = locale;
            _strings = null;
            return true;
        }

        /// <summary>English, behind <see cref="Strings"/> for the few ids a translation leaves blank.</summary>
        public StringTable EnglishStrings => Locale == English ? Strings : _english ??= new StringTable(Files.ReadAllBytes(StringPath(English)));

        /// <summary>
        /// Whether the game data has text in <paramref name="locale"/>: a table with something in it (the iPad
        /// release's Japanese table names its ids but leaves every one blank).
        /// </summary>
        public bool HasLocale(string locale)
        {
            if (string.IsNullOrEmpty(locale)) return false;
            if (_hasLocale.TryGetValue(locale, out var has)) return has;
            has = false;
            var path = StringPath(locale);
            if (path != null)
            {
                try
                {
                    var table = new StringTable(Files.ReadAllBytes(path));
                    foreach (var id in table.Ids)
                        if (table.TryGet(id, out var text) && !string.IsNullOrEmpty(text)) { has = true; break; }
                }
                catch (Exception) { has = false; }
            }
            return _hasLocale[locale] = has;
        }

        /// <summary>Japanese, Korean or Chinese: text the Latin fonts can't draw.</summary>
        public bool WideText => Locale is "ja-jp" or "ko-kr" or "zh-cn";

        private readonly System.Collections.Generic.Dictionary<string, bool> _hasLocale = new();
        private StringTable _english;

        private string StringPath(string locale) =>
            Files.Exists(StringTable.PathFor(locale)) ? StringTable.PathFor(locale)
            : Files.Exists(StringTable.IosPathFor(locale)) ? StringTable.IosPathFor(locale) : null;

        private StringTable _strings;

        public GameAssets(IGameFileSystem files, Shader unlitShader)
        {
            Animations = new AnimationDefinitionCache(files);
            Files = files;
            Models = new M3gAssetCache(files);
            Textures = new TextureLibrary(Models) { FileExists = files.Exists };
            Meshes = new MeshBuilder();
            Materials = new MaterialLibrary(unlitShader, Textures);
            ModelBuilder = new ModelBuilder(Meshes, Materials);
            Audio = new AudioLibrary(files);
        }

        public void Dispose()
        {
            Audio.Dispose();
            Materials.Dispose();
            Meshes.Dispose();
            Textures.Dispose();
            Models.Clear();
        }
    }
}
