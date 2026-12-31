using System;
using System.Collections.Generic;
using System.IO;

namespace DeadSpace.DataSource
{
    /// <summary>
    /// The player's game data: the Android release, the iOS release, or both. A plain path is served from the APK
    /// when it has the file and from the iOS release otherwise, so content only the iOS release has (the Heavy Pulse
    /// Rifle, the Survival maps) is there exactly when an iOS release was given. A path starting with
    /// <see cref="IosPrefix"/> always reads the iOS copy, for files both releases have in different versions (the
    /// level index with the Survival levels, UI packs with the Survival art, Isaac's model with the rifle's clips).
    /// </summary>
    public sealed class LayeredFileSystem : IGameFileSystem
    {
        public const string IosPrefix = "ios/";

        private readonly IGameFileSystem _android;
        private readonly IpaFileSystem _ios;

        public LayeredFileSystem(IGameFileSystem android, IpaFileSystem ios)
        {
            if (android == null && ios == null) throw new ArgumentException("No game data given.");
            _android = android;
            _ios = ios;
        }

        public bool HasAndroid => _android != null;
        public bool HasIos => _ios != null;

        /// <summary>The iOS release is the iPad's, with its high-resolution art.</summary>
        public bool HasHd => _ios != null && _ios.HasHdData;

        /// <summary>
        /// Serve the iPad 2's high-resolution art in place of the normal files (models, textures, particle textures):
        /// characters and weapons at 2-4x the texture size with about twice the detail in their models, the
        /// environments with denser geometry. Same names, same rigs and nodes: the iPad 2 drew the same maps with them.
        /// </summary>
        public bool UseHd { get; set; }

        private static readonly string[] HdFolders = { "models/", "textures/", "textures_uncompressed/", "ParticleBaseTextures/", "particles/" };

        private bool TryHdPath(string path, out string hdPath)
        {
            hdPath = null;
            if (!UseHd || !HasHd || path == null) return false;
            foreach (var folder in HdFolders)
            {
                if (!path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) continue;
                hdPath = IpaFileSystem.HdPrefix + path;
                return _ios.Exists(hdPath);
            }
            return false;
        }

        /// <summary>The iOS release, or null.</summary>
        public IpaFileSystem Ios => _ios;

        /// <summary>
        /// The game data the player gave, whichever release it is. Content checks go through this: something only
        /// the iOS release has exists here only when an iOS release was given.
        /// </summary>
        public static bool HasIosRelease(IGameFileSystem files) => files is LayeredFileSystem { HasIos: true } or IpaFileSystem;

        public bool Exists(string path)
        {
            if (TryIosPath(path, out var iosPath)) return _ios != null && _ios.Exists(TryHdPath(iosPath, out var hd) ? hd : iosPath);
            if (TryHdPath(path, out _)) return true;
            return (_android != null && _android.Exists(path)) || (_ios != null && _ios.Exists(path));
        }

        public byte[] ReadAllBytes(string path)
        {
            if (TryIosPath(path, out var iosPath))
                return _ios != null ? _ios.ReadAllBytes(TryHdPath(iosPath, out var iosHd) ? iosHd : iosPath) : throw new FileNotFoundException("No iOS game file given.", path);
            if (TryHdPath(path, out var hdPath)) return _ios.ReadAllBytes(hdPath);
            if (_android != null && (_ios == null || _android.Exists(path))) return _android.ReadAllBytes(path);
            return _ios.ReadAllBytes(path);
        }

        /// <summary>The normal copy of a file whose high-resolution one is being served; null when that isn't so.</summary>
        public byte[] ReadNormalCopy(string path)
        {
            if (TryIosPath(path, out var iosPath)) return TryHdPath(iosPath, out _) && _ios.Exists(iosPath) ? _ios.ReadAllBytes(iosPath) : null;
            if (!TryHdPath(path, out _)) return null;
            if (_android != null && _android.Exists(path)) return _android.ReadAllBytes(path);
            return _ios.Exists(path) ? _ios.ReadAllBytes(path) : null;
        }

        public Stream OpenRead(string path) => new MemoryStream(ReadAllBytes(path), writable: false);

        /// <summary>
        /// The APK's files, then the iOS files it lacks. With an <see cref="IosPrefix"/> prefix, the iOS files only
        /// (returned with the prefix, so they can be read back). The iPad's high-resolution folders are never listed
        /// as plain paths.
        /// </summary>
        public IEnumerable<string> Enumerate(string directoryPrefix)
        {
            if (TryIosPath(directoryPrefix, out var iosPrefix))
            {
                if (_ios == null) yield break;
                foreach (var p in _ios.Enumerate(iosPrefix)) yield return IosPrefix + p;
                yield break;
            }
            if (_android != null)
                foreach (var p in _android.Enumerate(directoryPrefix)) yield return p;
            if (_ios == null) yield break;
            foreach (var p in _ios.Enumerate(directoryPrefix))
                if ((_android == null || !_android.Exists(p)) && !p.StartsWith(IpaFileSystem.HdPrefix, StringComparison.OrdinalIgnoreCase))
                    yield return p;
        }

        /// <summary>The icon of the release given (the Android one first), as PNG bytes, or null.</summary>
        public byte[] ReadAppIcon() => (_android as ApkFileSystem)?.ReadAppIcon() ?? _ios?.ReadAppIcon();

        public void Dispose()
        {
            _android?.Dispose();
            _ios?.Dispose();
        }

        private static bool TryIosPath(string path, out string iosPath)
        {
            if (path != null && path.StartsWith(IosPrefix, StringComparison.OrdinalIgnoreCase))
            {
                iosPath = path.Substring(IosPrefix.Length);
                return true;
            }
            iosPath = null;
            return false;
        }
    }
}
