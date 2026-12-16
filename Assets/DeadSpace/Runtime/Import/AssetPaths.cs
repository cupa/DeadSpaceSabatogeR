using System;
using System.Collections.Generic;

namespace DeadSpace.Import
{
    /// <summary>
    /// Normalizes the different ways game data refers to files ("published/models/x.m3g",
    /// "/x.m3g/node", "../textures/x.m3g") into paths for <see cref="DataSource.IGameFileSystem"/>.
    /// </summary>
    public static class AssetPaths
    {
        private const string PublishedPrefix = "published/";

        /// <summary>Converts any engine path into a game-file-system path ("models/x.m3g").</summary>
        public static string Normalize(string path, string relativeTo = "")
        {
            if (string.IsNullOrEmpty(path)) return path;
            path = path.Replace('\\', '/').TrimEnd('\0');

            var leadingSlash = path.StartsWith("/", StringComparison.Ordinal);
            path = path.TrimStart('/');
            if (path.StartsWith(PublishedPrefix, StringComparison.OrdinalIgnoreCase))
                path = path.Substring(PublishedPrefix.Length);
            else if (!leadingSlash && relativeTo.Length > 0)
                path = relativeTo.TrimEnd('/') + "/" + path;

            // Resolve "." and ".." segments.
            var parts = new List<string>();
            foreach (var part in path.Split('/'))
            {
                if (part.Length == 0 || part == ".") continue;
                if (part == "..")
                {
                    if (parts.Count > 0) parts.RemoveAt(parts.Count - 1);
                    continue;
                }
                parts.Add(part);
            }
            return string.Join("/", parts);
        }

        /// <summary>Directory of a game path ("models/x.m3g" → "models").</summary>
        public static string Directory(string path)
        {
            var slash = path.LastIndexOf('/');
            return slash < 0 ? "" : path.Substring(0, slash);
        }

        /// <summary>
        /// Splits a prefab reference "/x.m3g/node/child" into the model file ("models/x.m3g")
        /// and the node path inside it ("node/child"). Returns false for non-model prefabs.
        /// </summary>
        public static bool TrySplitModelPath(string prefab, out string modelFile, out string nodePath)
        {
            modelFile = nodePath = null;
            if (string.IsNullOrEmpty(prefab)) return false;
            var marker = prefab.IndexOf(".m3g", StringComparison.OrdinalIgnoreCase);
            if (marker < 0) return false;

            var fileEnd = marker + 4;
            modelFile = "models/" + prefab.Substring(0, fileEnd).TrimStart('/');
            nodePath = fileEnd < prefab.Length ? prefab.Substring(fileEnd).TrimStart('/') : "";
            return true;
        }
    }
}
