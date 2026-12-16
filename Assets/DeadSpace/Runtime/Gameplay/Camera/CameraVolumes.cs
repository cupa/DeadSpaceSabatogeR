using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.Gameplay.Camera
{
    /// <summary>
    /// Spaces the camera must not sit in while the player is outside them: door frames. A doorway is open space,
    /// so collision lets the camera into it, but from inside the wall's thickness, looking along the wall, both
    /// sides of the view open onto the rooms and the frame's pillars seem to stand in empty space.
    /// </summary>
    public static class CameraVolumes
    {
        private struct Volume
        {
            public Matrix4x4 WorldToLocal;
            public Matrix4x4 LocalToWorld;
            public Bounds Local;
            public Vector3 Across; // world direction along the wall (the frame's local X)
        }

        private static readonly List<Volume> Volumes = new();

        /// <param name="frame">The frame's transform; <paramref name="localBounds"/> is in its space.</param>
        public static void Add(Transform frame, Bounds localBounds) =>
            Volumes.Add(new Volume { WorldToLocal = frame.worldToLocalMatrix, LocalToWorld = frame.localToWorldMatrix, Local = localBounds, Across = frame.right });

        public static void Clear() => Volumes.Clear();

        /// <summary>
        /// Keeps <paramref name="camera"/> out of every volume <paramref name="pivot"/> is outside of, counting
        /// only volumes the camera is looking along (<paramref name="viewForward"/> within 60° of the wall). A camera
        /// that would end up inside one moves out to the face on the player's side; one whose boom would pass
        /// right through one (into the next room) stops short of it.
        /// </summary>
        public static Vector3 KeepOut(Vector3 pivot, Vector3 shoulder, Vector3 camera, Vector3 viewForward, float gap)
        {
            viewForward.y = 0f;
            if (viewForward.sqrMagnitude < 1e-6f) return camera;
            viewForward.Normalize();
            for (var i = 0; i < Volumes.Count; i++)
            {
                var v = Volumes[i];
                if (Mathf.Abs(Vector3.Dot(viewForward, v.Across)) < 0.5f) continue;
                var localPivot = v.WorldToLocal.MultiplyPoint3x4(pivot);
                if (v.Local.Contains(localPivot)) continue;

                var local = v.WorldToLocal.MultiplyPoint3x4(camera);
                if (v.Local.Contains(local))
                {
                    camera = v.LocalToWorld.MultiplyPoint3x4(OutTowards(v.Local, local, localPivot, gap));
                    continue;
                }
                if (!v.Local.Contains(v.WorldToLocal.MultiplyPoint3x4(shoulder)) && Entry(v, shoulder, camera, out var t))
                    camera = shoulder + (camera - shoulder) * t - (camera - shoulder).normalized * gap;
            }
            return camera;
        }

        /// <summary>Moves a point inside the box across the face on the side the pivot lies beyond.</summary>
        private static Vector3 OutTowards(Bounds box, Vector3 point, Vector3 pivot, float gap)
        {
            var best = -1;
            var bestOutside = 0f;
            for (var axis = 0; axis < 3; axis++)
            {
                var outside = Mathf.Max(box.min[axis] - pivot[axis], pivot[axis] - box.max[axis]);
                if (outside > bestOutside) { bestOutside = outside; best = axis; }
            }
            if (best < 0) return point;
            point[best] = pivot[best] < box.min[best] ? box.min[best] - gap : box.max[best] + gap;
            return point;
        }

        /// <summary>Slab test of the segment against the volume's box, in the volume's space.</summary>
        private static bool Entry(in Volume v, Vector3 from, Vector3 to, out float t)
        {
            var a = v.WorldToLocal.MultiplyPoint3x4(from);
            var d = v.WorldToLocal.MultiplyPoint3x4(to) - a;
            var min = v.Local.min;
            var max = v.Local.max;
            float enter = 0f, exit = 1f;
            for (var axis = 0; axis < 3; axis++)
            {
                if (Mathf.Abs(d[axis]) < 1e-6f)
                {
                    if (a[axis] < min[axis] || a[axis] > max[axis]) { t = 1f; return false; }
                    continue;
                }
                var t0 = (min[axis] - a[axis]) / d[axis];
                var t1 = (max[axis] - a[axis]) / d[axis];
                if (t0 > t1) (t0, t1) = (t1, t0);
                enter = Mathf.Max(enter, t0);
                exit = Mathf.Min(exit, t1);
                if (enter > exit) { t = 1f; return false; }
            }
            t = enter;
            return true;
        }
    }
}
