using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace DeadSpace.DataSource
{
    /// <summary>
    /// Serves game files straight out of the user's APK (a zip archive) without extracting it to disk.
    /// </summary>
    public sealed class ApkFileSystem : IGameFileSystem
    {
        /// <summary>Folder inside the APK that holds every game asset.</summary>
        public const string AssetRoot = "assets/published/";

        private readonly ZipArchive _zip;
        private readonly Dictionary<string, ZipArchiveEntry> _entries;
        private readonly object _lock = new();

        public string ApkPath { get; }

        public ApkFileSystem(string apkPath)
        {
            ApkPath = apkPath;
            var stream = new FileStream(apkPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
            _zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
            _entries = new Dictionary<string, ZipArchiveEntry>(_zip.Entries.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var entry in _zip.Entries)
            {
                if (entry.FullName.StartsWith(AssetRoot, StringComparison.OrdinalIgnoreCase) && entry.Length > 0)
                    _entries[entry.FullName.Substring(AssetRoot.Length)] = entry;
            }
        }

        public int FileCount => _entries.Count;

        public bool Exists(string path) => _entries.ContainsKey(path);

        public byte[] ReadAllBytes(string path)
        {
            var entry = GetEntry(path);
            var buffer = new byte[entry.Length];
            // ZipArchive is not thread-safe; decompression is serialized.
            lock (_lock)
            {
                using var s = entry.Open();
                var read = 0;
                while (read < buffer.Length)
                {
                    var n = s.Read(buffer, read, buffer.Length - read);
                    if (n == 0) throw new EndOfStreamException($"Unexpected end of '{path}' in APK.");
                    read += n;
                }
            }
            return buffer;
        }

        public Stream OpenRead(string path) => new MemoryStream(ReadAllBytes(path), writable: false);

        public IEnumerable<string> Enumerate(string directoryPrefix)
        {
            foreach (var key in _entries.Keys)
            {
                if (key.StartsWith(directoryPrefix, StringComparison.OrdinalIgnoreCase))
                    yield return key;
            }
        }

        /// <summary>
        /// The app's own icon as PNG bytes (the largest "res/.../icon.png"), or null: the player's release shows its
        /// icon on the game window.
        /// </summary>
        public byte[] ReadAppIcon()
        {
            ZipArchiveEntry best = null;
            foreach (var entry in _zip.Entries)
                if (entry.FullName.StartsWith("res/", StringComparison.OrdinalIgnoreCase)
                    && entry.FullName.EndsWith("/icon.png", StringComparison.OrdinalIgnoreCase)
                    && (best == null || entry.Length > best.Length)) best = entry;
            return best == null ? null : ReadEntry(best);
        }

        private byte[] ReadEntry(ZipArchiveEntry entry)
        {
            lock (_lock)
            {
                using var s = entry.Open();
                using var copy = new MemoryStream((int)entry.Length);
                s.CopyTo(copy);
                return copy.ToArray();
            }
        }

        public void Dispose() => _zip.Dispose();

        private ZipArchiveEntry GetEntry(string path)
        {
            if (_entries.TryGetValue(path, out var entry)) return entry;
            throw new FileNotFoundException($"'{path}' was not found in the APK.", path);
        }
    }
}
