using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace DeadSpace.DataSource
{
    /// <summary>
    /// Serves game files out of the user's iOS release (an .ipa, which is a zip). The iPhone and iPad builds keep
    /// their data under "Payload/&lt;name&gt;.app/published/"; the iPad build also has higher-resolution textures and
    /// models under "published_ipad2/" and UI packs under "published_ipad/", which are served as
    /// <see cref="HdPrefix"/> paths.
    /// </summary>
    public sealed class IpaFileSystem : IGameFileSystem
    {
        /// <summary>Paths under this prefix come from the iPad's high-resolution folders.</summary>
        public const string HdPrefix = "hd/";

        private readonly ZipArchive _zip;
        private readonly Dictionary<string, ZipArchiveEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
        private readonly object _lock = new();

        public string IpaPath { get; }

        /// <summary>True if this is the iPad release (it carries the high-resolution folders).</summary>
        public bool HasHdData { get; }

        public IpaFileSystem(string ipaPath)
        {
            IpaPath = ipaPath;
            var stream = new FileStream(ipaPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
            _zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
            foreach (var entry in _zip.Entries)
            {
                if (entry.Length <= 0) continue;
                var key = MapEntry(entry.FullName);
                if (key == null) continue;
                _entries[key] = entry;
                if (key.StartsWith(HdPrefix, StringComparison.Ordinal)) HasHdData = true;
            }
        }

        /// <summary>
        /// "Payload/Dead Space.app/published/x" -> "x"; ".../published_ipad2/x" and ".../published_ipad/x" -> "hd/x";
        /// anything else (the app's own files) -> null.
        /// </summary>
        internal static string MapEntry(string fullName)
        {
            if (!fullName.StartsWith("Payload/", StringComparison.OrdinalIgnoreCase)) return null;
            var app = fullName.IndexOf(".app/", StringComparison.OrdinalIgnoreCase);
            if (app < 0) return null;
            var rest = fullName.Substring(app + 5);
            if (rest.StartsWith("published/", StringComparison.OrdinalIgnoreCase)) return rest.Substring(10);
            if (rest.StartsWith("published_ipad2/", StringComparison.OrdinalIgnoreCase)) return HdPrefix + rest.Substring(16);
            if (rest.StartsWith("published_ipad/", StringComparison.OrdinalIgnoreCase)) return HdPrefix + rest.Substring(15);
            return null;
        }

        public int FileCount => _entries.Count;

        public bool Exists(string path) => _entries.ContainsKey(path);

        public byte[] ReadAllBytes(string path)
        {
            if (!_entries.TryGetValue(path, out var entry))
                throw new FileNotFoundException($"'{path}' was not found in the iOS game file.", path);
            var buffer = new byte[entry.Length];
            lock (_lock)
            {
                using var s = entry.Open();
                var read = 0;
                while (read < buffer.Length)
                {
                    var n = s.Read(buffer, read, buffer.Length - read);
                    if (n == 0) throw new EndOfStreamException($"Unexpected end of '{path}' in the iOS game file.");
                    read += n;
                }
            }
            return buffer;
        }

        public Stream OpenRead(string path) => new MemoryStream(ReadAllBytes(path), writable: false);

        public IEnumerable<string> Enumerate(string directoryPrefix)
        {
            foreach (var key in _entries.Keys)
                if (key.StartsWith(directoryPrefix, StringComparison.OrdinalIgnoreCase)) yield return key;
        }

        /// <summary>
        /// The app's own icon as PNG bytes (the largest "Payload/&lt;name&gt;.app/Icon*.png"), or null. iOS icons are
        /// Apple's crushed PNGs: <see cref="CrushedPng"/> reads them.
        /// </summary>
        public byte[] ReadAppIcon()
        {
            ZipArchiveEntry best = null;
            foreach (var entry in _zip.Entries)
            {
                var name = entry.FullName;
                var app = name.IndexOf(".app/", StringComparison.OrdinalIgnoreCase);
                if (!name.StartsWith("Payload/", StringComparison.OrdinalIgnoreCase) || app < 0) continue;
                var file = name.Substring(app + 5);
                if (file.Contains("/") || !file.StartsWith("Icon", StringComparison.Ordinal)
                    || !file.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
                if (best == null || entry.Length > best.Length) best = entry;
            }
            if (best == null) return null;
            lock (_lock)
            {
                using var s = best.Open();
                using var copy = new MemoryStream((int)best.Length);
                s.CopyTo(copy);
                return copy.ToArray();
            }
        }

        public void Dispose() => _zip.Dispose();
    }
}
