using System;
using System.Collections.Generic;
using DeadSpace.DataSource;
using DeadSpace.Formats.Binx;

namespace DeadSpace.Import
{
    /// <summary>Loads and caches models' animation definitions (the .bin next to each .m3g).</summary>
    public sealed class AnimationDefinitionCache
    {
        private readonly IGameFileSystem _files;
        private readonly Dictionary<string, AnimationDefinitions> _cache = new(StringComparer.Ordinal);

        public AnimationDefinitionCache(IGameFileSystem files) => _files = files;

        /// <summary>Definitions for a model such as "models/slasher.m3g", or null if it has none.</summary>
        public AnimationDefinitions Get(string modelPath)
        {
            if (_cache.TryGetValue(modelPath, out var definitions)) return definitions;
            var path = System.IO.Path.ChangeExtension(modelPath, ".bin").Replace('\\', '/');
            if (_files.Exists(path))
            {
                var bytes = _files.ReadAllBytes(path);
                if (BinxDocument.IsBinx(bytes)) definitions = new AnimationDefinitions(new BinxDocument(bytes));
            }
            return _cache[modelPath] = definitions;
        }
    }
}
