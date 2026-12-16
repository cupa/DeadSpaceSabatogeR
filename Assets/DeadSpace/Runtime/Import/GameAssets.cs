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

        /// <summary>The game's text (objectives, tutorials, menus) in the current language. English until a language option exists.</summary>
        public StringTable Strings => _strings ??= new StringTable(Files.ReadAllBytes(
            Files.Exists(StringTable.PathFor(Locale)) ? StringTable.PathFor(Locale) : StringTable.IosPathFor(Locale)));

        public string Locale { get; } = "en-us";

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
