using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// Closes the gaps between door frames and the rooms and corridors around them. The level data leaves a frame
    /// (0.82 m deep) recessed inside a thicker wall: the rooms' door surrounds sit up to 0.5 m in front of it and
    /// corridor ends a few centimetres, and those pieces have no faces across the hollow in between. Looking past
    /// a frame's pillars you saw into the hollow, or straight through to the next room. Each frame gets its own
    /// copy of its mesh, stretched in depth so its faces reach the nearest wall on each side.
    /// </summary>
    public static class DoorFrameFitter
    {
        private const float MaxStretch = 1f;      // never move a face further than this
        private const float Clearance = 0.01f;    // stop just short of the wall so the faces don't fight

        /// <summary>Static level geometry: rooms and corridors (env_* prefabs other than doors).</summary>
        public sealed class Walls
        {
            internal readonly List<(MeshFilter Filter, Bounds Bounds)> Meshes = new();
            private readonly Dictionary<Mesh, (Vector3[] Vertices, int[] Triangles)> _data = new();

            public Walls(Transform levelRoot)
            {
                foreach (var filter in levelRoot.GetComponentsInChildren<MeshFilter>(includeInactive: false))
                {
                    var renderer = filter.GetComponent<MeshRenderer>();
                    if (filter.sharedMesh == null || renderer == null || !renderer.enabled) continue;
                    var actor = filter.GetComponentInParent<DeadSpace.World.ActorDefinition>();
                    var top = actor;
                    while (top != null && top.transform.parent != null &&
                           top.transform.parent.GetComponent<DeadSpace.World.ActorDefinition>() is { } parent) top = parent;
                    var prefab = top?.Prefab;
                    if (prefab == null || prefab.Contains("env_door") || !Leaf(prefab).StartsWith("env_")) continue;
                    Meshes.Add((filter, renderer.bounds));
                }
            }

            internal (Vector3[] Vertices, int[] Triangles) Data(Mesh mesh)
            {
                if (!_data.TryGetValue(mesh, out var d))
                {
                    d = (mesh.vertices, mesh.triangles);
                    _data[mesh] = d;
                }
                return d;
            }

            private static string Leaf(string prefab)
            {
                var slash = prefab.LastIndexOf('/');
                return slash < 0 ? prefab : prefab.Substring(slash + 1);
            }
        }

        /// <summary>Stretches the frame's own "mesh" part to meet the walls in front of and behind it.</summary>
        public static void Fit(Transform frame, Walls walls)
        {
            var part = frame.Find("mesh");
            var filter = part != null ? part.GetComponent<MeshFilter>() : null;
            if (filter == null || filter.sharedMesh == null) return;

            var source = filter.sharedMesh;
            var b = source.bounds; // in the part's space, which is the frame's (no offset in the data)
            var near = new List<(MeshFilter, Bounds)>();
            var reach = new Bounds(part.TransformPoint(b.center), Vector3.zero);
            for (var i = 0; i < 8; i++)
                reach.Encapsulate(part.TransformPoint(b.center + Vector3.Scale(b.extents,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1))));
            reach.Expand(2f * (MaxStretch + 0.5f));
            foreach (var w in walls.Meshes)
                if (w.Bounds.Intersects(reach)) near.Add(w);
            if (near.Count == 0) return;

            // Probe from inside the frame's pillars and header, along its depth axis, both ways.
            var front = float.MaxValue;
            var back = float.MaxValue;
            float[] xs = { b.min.x + 0.15f, b.max.x - 0.15f, b.center.x };
            float[] ys = { 0.5f, 1.5f, b.max.y - 0.15f };
            foreach (var x in xs)
            foreach (var y in ys)
            {
                if (x == b.center.x && y < b.max.y - 0.2f) continue; // the passage itself is open
                var origin = part.TransformPoint(new Vector3(x, y, b.center.z));
                var forward = part.TransformDirection(Vector3.forward);
                front = Mathf.Min(front, Nearest(walls, near, origin, forward, b.extents.z + MaxStretch));
                back = Mathf.Min(back, Nearest(walls, near, origin, -forward, b.extents.z + MaxStretch));
            }

            var frontZ = front < float.MaxValue ? Mathf.Max(b.max.z, b.center.z + front - Clearance) : b.max.z;
            var backZ = back < float.MaxValue ? Mathf.Min(b.min.z, b.center.z - back + Clearance) : b.min.z;
            if (frontZ - b.max.z < 0.005f && b.min.z - backZ < 0.005f) return;

            var mesh = Object.Instantiate(source);
            mesh.name = source.name + " (fitted)";
            var vertices = mesh.vertices;
            var frontScale = (frontZ - b.center.z) / (b.max.z - b.center.z);
            var backScale = (b.center.z - backZ) / (b.center.z - b.min.z);
            for (var i = 0; i < vertices.Length; i++)
            {
                var v = vertices[i];
                var d = v.z - b.center.z;
                v.z = b.center.z + d * (d >= 0f ? frontScale : backScale);
                vertices[i] = v;
            }
            mesh.vertices = vertices;
            mesh.RecalculateBounds();
            filter.sharedMesh = mesh;
            part.gameObject.AddComponent<OwnedMesh>().Mesh = mesh;
        }

        /// <summary>Distance to the nearest face (either side) of the nearby walls along the ray, or MaxValue.</summary>
        private static float Nearest(Walls walls, List<(MeshFilter Filter, Bounds Bounds)> near, Vector3 origin, Vector3 direction, float max)
        {
            var best = float.MaxValue;
            var ray = new Ray(origin, direction);
            foreach (var (filter, bounds) in near)
            {
                if (!bounds.IntersectRay(ray, out var enter) || enter > max) continue;
                var t = filter.transform;
                var (vertices, triangles) = walls.Data(filter.sharedMesh);
                var o = t.InverseTransformPoint(origin);
                var d = t.InverseTransformDirection(direction);
                var scale = d.magnitude;
                if (scale < 1e-6f) continue;
                d /= scale;
                for (var i = 0; i + 2 < triangles.Length; i += 3)
                {
                    if (!Intersect(o, d, vertices[triangles[i]], vertices[triangles[i + 1]], vertices[triangles[i + 2]], out var dist)) continue;
                    var world = dist / scale;
                    if (world > 1e-4f && world <= max && world < best) best = world;
                }
            }
            return best;
        }

        /// <summary>Möller–Trumbore, both faces.</summary>
        private static bool Intersect(Vector3 o, Vector3 d, Vector3 a, Vector3 b, Vector3 c, out float t)
        {
            t = 0f;
            var e1 = b - a;
            var e2 = c - a;
            var p = Vector3.Cross(d, e2);
            var det = Vector3.Dot(e1, p);
            if (Mathf.Abs(det) < 1e-8f) return false;
            var inv = 1f / det;
            var s = o - a;
            var u = Vector3.Dot(s, p) * inv;
            if (u < 0f || u > 1f) return false;
            var q = Vector3.Cross(s, e1);
            var v = Vector3.Dot(d, q) * inv;
            if (v < 0f || u + v > 1f) return false;
            t = Vector3.Dot(e2, q) * inv;
            return t > 0f;
        }

        /// <summary>Destroys a mesh made for one object along with it.</summary>
        private sealed class OwnedMesh : MonoBehaviour
        {
            public Mesh Mesh;
            private void OnDestroy() { if (Mesh != null) Destroy(Mesh); }
        }
    }
}
