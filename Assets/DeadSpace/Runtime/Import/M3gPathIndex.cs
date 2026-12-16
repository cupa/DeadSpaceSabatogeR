using System;
using System.Collections.Generic;
using DeadSpace.Formats.M3g;

namespace DeadSpace.Import
{
    /// <summary>
    /// Resolves the node paths used by scene files, e.g. "intobj_locker_col/door_left/mesh".
    /// Conventions of the exporter that wrote those paths:
    /// - paths start below the file's single root group (its name is optional);
    /// - unnamed mesh nodes are called "mesh";
    /// - repeated sibling names get "_2", "_3"... suffixes.
    /// Mesh parts are addressed as "&lt;mesh path&gt;/vertices", "/indices", "/indices_2", "/&lt;appearance&gt;"; resolve
    /// those with <see cref="FindMeshFor"/> and pick submeshes by position.
    /// </summary>
    public sealed class M3gPathIndex
    {
        private readonly Dictionary<string, M3gNode> _nodes = new(StringComparer.Ordinal);

        public M3gPathIndex(M3gFile file)
        {
            foreach (var root in file.Roots)
            {
                if (root is not M3gNode node || node.Parent != null) continue;
                var rootName = DefaultName(node);
                _nodes.TryAdd(rootName, node);
                if (node is M3gGroup group)
                {
                    AddChildren(group, "");          // paths relative to the root (what scenes use)
                    AddChildren(group, rootName);    // and fully qualified paths
                }
            }
        }

        public M3gNode FindNode(string path) =>
            path != null && _nodes.TryGetValue(path.Trim('/'), out var node) ? node : null;

        /// <summary>The mesh that owns a mesh-part path such as "a/b/mesh/indices_2".</summary>
        public M3gMesh FindMeshFor(string partPath)
        {
            if (string.IsNullOrEmpty(partPath)) return null;
            var trimmed = partPath.Trim('/');
            var slash = trimmed.LastIndexOf('/');
            return slash < 0 ? null : FindNode(trimmed.Substring(0, slash)) as M3gMesh;
        }

        private void AddChildren(M3gGroup group, string prefix)
        {
            var seen = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var child in group.Children)
            {
                if (child == null) continue;
                var name = DefaultName(child);
                seen[name] = seen.TryGetValue(name, out var n) ? n + 1 : 1;
                if (seen[name] > 1) name += "_" + seen[name];

                var path = prefix.Length == 0 ? name : prefix + "/" + name;
                _nodes.TryAdd(path, child);
                if (child is M3gGroup childGroup) AddChildren(childGroup, path);
            }
        }

        private static string DefaultName(M3gNode node) => node.Name ?? (node is M3gMesh ? "mesh" : node.Type.ToString());
    }
}
