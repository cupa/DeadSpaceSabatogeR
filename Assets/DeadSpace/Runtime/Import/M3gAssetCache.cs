using System;
using System.Collections.Generic;
using DeadSpace.DataSource;
using DeadSpace.Formats.M3g;

namespace DeadSpace.Import
{
    /// <summary>Parses each M3G file once and keeps it, with its path index, for the lifetime of the cache.</summary>
    public sealed class M3gAssetCache
    {
        private readonly IGameFileSystem _files;
        private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);

        public M3gAssetCache(IGameFileSystem files)
        {
            _files = files;
        }

        public M3gFile Get(string path) => GetEntry(path)?.File;

        public M3gPathIndex GetIndex(string path) => GetEntry(path)?.Index;

        /// <summary>Resolves a node by file and path, e.g. a scene prefab reference.</summary>
        public M3gNode FindNode(string file, string nodePath) => GetIndex(file)?.FindNode(nodePath);

        /// <summary>Resolves the mesh owning a mesh-part reference ("…/mesh/vertices"), e.g. a scene ComponentReference.</summary>
        public M3gMesh FindMeshFor(string file, string partPath) => GetIndex(file)?.FindMeshFor(partPath);

        /// <summary>
        /// The same mesh in the normal copy of a model whose high-resolution copy is in use, or null. The scenes were
        /// laid out with the normal models.
        /// </summary>
        public M3gMesh FindNormalMeshFor(string file, string partPath)
        {
            file = AssetPaths.Normalize(file);
            if (!_normal.TryGetValue(file, out var index))
            {
                var data = (_files as LayeredFileSystem)?.ReadNormalCopy(file);
                _normal[file] = index = data != null ? new M3gPathIndex(M3gFile.Parse(data)) : null;
            }
            return index?.FindMeshFor(partPath);
        }

        private readonly Dictionary<string, M3gPathIndex> _normal = new(StringComparer.OrdinalIgnoreCase);

        public void Clear()
        {
            _entries.Clear();
            _normal.Clear();
        }

        private Entry GetEntry(string path)
        {
            path = AssetPaths.Normalize(path);
            if (_entries.TryGetValue(path, out var entry)) return entry;
            if (!_files.Exists(path))
            {
                _entries[path] = null;
                return null;
            }

            var file = M3gFile.Parse(_files.ReadAllBytes(path));
            entry = new Entry(file);
            _entries[path] = entry;
            return entry;
        }

        private sealed class Entry
        {
            public readonly M3gFile File;
            private M3gPathIndex _index;

            public Entry(M3gFile file) => File = file;

            public M3gPathIndex Index => _index ??= new M3gPathIndex(File);
        }
    }
}
