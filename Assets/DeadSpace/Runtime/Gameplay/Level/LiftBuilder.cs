using System;
using System.Collections.Generic;
using DeadSpace.Audio;
using DeadSpace.Import;
using DeadSpace.World;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>Assembles lifts (intobj_lift + the env_liftbase stops in its shaft) and gates (intobj_gate) from scene actors.</summary>
    public static class LiftBuilder
    {
        public const string LiftPrefab = "intobj_lift";
        public const string StopPrefab = "env_liftbase";

        /// <summary>
        /// A lift stop (GameObjectLiftStop): the government sector's env_liftbase, and the mines' walkway ends
        /// (env_walkway_s_liftbase, env_walkway_s_liftbase_02) with their call panels.
        /// </summary>
        public static bool IsStop(string leaf) =>
            leaf == StopPrefab || (leaf != null && leaf.Contains("_liftbase", StringComparison.Ordinal));
        public const string GatePrefab = "intobj_gate";
        public const string GondolaPrefab = "intobj_gondola";
        public const string GondolaStopPrefab = "env_tube_doorway";
        // A gondola's doorways line up with it on the other two axes (GameObjectLift::initPostLevel, 0.1 m).
        private const float GondolaAlignment = 0.1f;

        private const string LiftOpenClip = "AC_intobj_lift_open";
        private const string LiftCloseClip = "AC_intobj_lift_closed";
        private const string GateCloseClip = "AC_intobj_gate_closing";

        // A stop belongs to a lift when it sits in the same shaft (horizontal distance, metres).
        private const float ShaftTolerance = 1f;

        /// <summary>Builds one lift; null if no stops share its shaft.</summary>
        public static Lift BuildLift(ActorDefinition lift, LockState lockState, IReadOnlyList<ActorDefinition> stopActors,
            GameAssets assets, SoundPlayer sounds, Transform player)
        {
            var stops = new List<LiftStop>();
            foreach (var stop in stopActors)
            {
                var delta = stop.transform.position - lift.transform.position;
                delta.y = 0f;
                if (delta.magnitude > ShaftTolerance) continue;
                stops.Add(new LiftStop(stop.transform, FindPart(stop, "locator_interactive"), Colliders(stop, "collision_door"),
                    stop.GetComponent<LevelTriggers>()));
            }
            if (stops.Count == 0) return null;

            var doors = new List<NodeTrackPlayer>();
            foreach (var part in lift.GetComponentsInChildren<ActorDefinition>(includeInactive: true))
            {
                if (!part.name.StartsWith("door_0", StringComparison.OrdinalIgnoreCase)
                    || !part.TryGetComponentData("GroupComponent", out var group)) continue;
                var door = NodeTrackPlayer.ForGroup(assets.Models, group["FileName"].AsString(), group["GroupName"].AsString(), part.transform);
                if (door != null) doors.Add(door);
            }

            var timeline = ModelClips.Timeline(assets, lift.Prefab, LiftOpenClip, LiftCloseClip) ?? DoorTimeline.WholeTrack(0f);
            var car = new Bounds(lift.transform.position, Vector3.zero);
            var carColliders = Colliders(lift, "collision_movable");
            for (var i = 0; i < carColliders.Count; i++)
                if (i == 0) car = carColliders[i].bounds; else car.Encapsulate(carColliders[i].bounds);

            var component = lift.gameObject.AddComponent<Lift>();
            component.Initialize(stops, doors, timeline, Colliders(lift, "collision_door"), car,
                FindPart(lift, "locator_interactive"), lockState, sounds, player);
            if (lift.transform.Find("mesh") is { } bodyNode && bodyNode.TryGetComponent<MeshFilter>(out var body))
                component.OwnMesh(AddUnderside(body));
            return component;
        }

        /// <summary>
        /// A gondola (intobj_gondola): its doorways are the tube doorways in line with it, along whichever level axis
        /// they share; its own use trigger sends it on.
        /// </summary>
        public static Lift BuildGondola(ActorDefinition gondola, LockState lockState, LevelTriggers triggers,
            IReadOnlyList<ActorDefinition> doorways, GameAssets assets, SoundPlayer sounds, Transform player)
        {
            foreach (var axis in new[] { Vector3.right, Vector3.forward })
            {
                var stops = new List<LiftStop>();
                foreach (var doorway in doorways)
                {
                    var delta = doorway.transform.position - gondola.transform.position;
                    var across = delta - axis * Vector3.Dot(delta, axis);
                    if (Mathf.Abs(across.x) > GondolaAlignment || Mathf.Abs(across.y) > GondolaAlignment ||
                        Mathf.Abs(across.z) > GondolaAlignment) continue;
                    var stop = new LiftStop(doorway.transform, null, Colliders(doorway, "collision_door"));
                    AddDoorwayDoors(stop, doorway, assets);
                    stops.Add(stop);
                }
                if (stops.Count < 2) continue;

                var car = new Bounds(gondola.transform.position, Vector3.zero);
                var carColliders = Colliders(gondola, "collision_movable");
                for (var i = 0; i < carColliders.Count; i++)
                    if (i == 0) car = carColliders[i].bounds; else car.Encapsulate(carColliders[i].bounds);
                var component = gondola.gameObject.AddComponent<Lift>();
                component.MakeGondola(axis);
                component.Initialize(stops, new List<NodeTrackPlayer>(), DoorTimeline.WholeTrack(0f),
                    Colliders(gondola, "collision_door"), car, null, lockState, sounds, player);
                if (triggers != null) triggers.Fired += kind => { if (kind == TriggerKind.Use) component.RequestNext(); };
                return component;
            }
            return null;
        }

        private const string DoorwayOpenClip = "AC_env_tube_doorway_dooropen";

        /// <summary>The tube doorway's doors (tube_door1 / tube_door2), posed shut: the start of their opening clip.</summary>
        private static void AddDoorwayDoors(LiftStop stop, ActorDefinition doorway, GameAssets assets)
        {
            if (!ModelClips.TryGetRange(assets, doorway.Prefab, DoorwayOpenClip, out var fromMs, out var toMs)) return;
            foreach (var part in doorway.GetComponentsInChildren<ActorDefinition>(includeInactive: true))
            {
                if (part == doorway || !part.HasComponentData("M3GAnimatorComponent") ||
                    !part.TryGetComponentData("GroupComponent", out var group)) continue;
                var track = NodeTrackPlayer.ForGroup(assets.Models, group["FileName"].AsString(), group["GroupName"].AsString(), part.transform);
                if (track != null) stop.DoorParts.Add(track);
            }
            stop.DoorOpenFromMs = fromMs;
            stop.DoorOpenToMs = toMs;
            stop.PoseDoor(fromMs);
        }

        public static Gate BuildGate(ActorDefinition gate, LockState lockState, GameAssets assets, SoundPlayer sounds)
        {
            var bars = new List<NodeTrackPlayer>();
            foreach (var part in gate.GetComponentsInChildren<ActorDefinition>(includeInactive: true))
            {
                if (part == gate || !part.TryGetComponentData("GroupComponent", out var group)) continue;
                var track = NodeTrackPlayer.ForGroup(assets.Models, group["FileName"].AsString(), group["GroupName"].AsString(), part.transform);
                if (track != null) bars.Add(track);
            }
            if (!ModelClips.TryGetRange(assets, gate.Prefab, GateCloseClip, out var fromMs, out var toMs))
            {
                fromMs = 0f;
                foreach (var b in bars) toMs = Mathf.Max(toMs, b.Duration);
            }

            var component = gate.gameObject.AddComponent<Gate>();
            component.Initialize(lockState, sounds, bars, Colliders(gate, "collision_door"), fromMs, toMs);
            return component;
        }

        /// <summary>
        /// The car's model is open underneath (its skirt hangs 0.35 m below the floor with nothing across it, and it is
        /// drawn one-sided, so from below you see straight into the car; the original looks the same). Closes it with
        /// the floor plate's own faces turned to face down at the bottom of the skirt. Returns the new mesh, or null
        /// when the model already has a bottom.
        /// </summary>
        internal static Mesh AddUnderside(MeshFilter body)
        {
            var source = body.sharedMesh;
            if (source == null || !source.isReadable || source.subMeshCount == 0) return null;
            var vertices = source.vertices;
            if (vertices.Length == 0) return null;
            var bottom = float.MaxValue;
            foreach (var v in vertices) bottom = Mathf.Min(bottom, v.y);

            // The floor: the lowest plane of upward faces.
            const float flat = 0.7f, tolerance = 0.01f;
            var floor = float.MaxValue;
            var downAtBottom = false;
            for (var s = 0; s < source.subMeshCount; s++)
            {
                var t = source.GetTriangles(s);
                for (var i = 0; i < t.Length; i += 3)
                {
                    Vector3 a = vertices[t[i]], b = vertices[t[i + 1]], c = vertices[t[i + 2]];
                    var normal = Vector3.Cross(b - a, c - a).normalized;
                    var y = Mathf.Max(a.y, Mathf.Max(b.y, c.y));
                    if (normal.y > flat) floor = Mathf.Min(floor, y);
                    else if (normal.y < -flat && y <= bottom + tolerance) downAtBottom = true;
                }
            }
            if (downAtBottom || floor == float.MaxValue || floor - bottom < tolerance) return null;

            var normals = source.normals;
            var uv = source.uv;
            var colors = source.colors32;
            var newVertices = new List<Vector3>(vertices);
            var newNormals = normals.Length == vertices.Length ? new List<Vector3>(normals) : null;
            var newUv = uv.Length == vertices.Length ? new List<Vector2>(uv) : null;
            var newColors = colors.Length == vertices.Length ? new List<Color32>(colors) : null;
            var mesh = UnityEngine.Object.Instantiate(source);
            mesh.name = source.name + " (closed)";
            var triangles = new List<int>[source.subMeshCount];
            for (var s = 0; s < source.subMeshCount; s++)
            {
                var t = source.GetTriangles(s);
                triangles[s] = new List<int>(t);
                for (var i = 0; i < t.Length; i += 3)
                {
                    Vector3 a = vertices[t[i]], b = vertices[t[i + 1]], c = vertices[t[i + 2]];
                    if (Vector3.Cross(b - a, c - a).normalized.y <= flat) continue;
                    if (Mathf.Abs(a.y - floor) > tolerance || Mathf.Abs(b.y - floor) > tolerance || Mathf.Abs(c.y - floor) > tolerance) continue;
                    // Same face, dropped to the bottom and wound the other way round so it faces down.
                    var first = newVertices.Count;
                    foreach (var index in new[] { t[i], t[i + 2], t[i + 1] })
                    {
                        var v = vertices[index];
                        newVertices.Add(new Vector3(v.x, bottom, v.z));
                        newNormals?.Add(Vector3.down);
                        newUv?.Add(uv[index]);
                        newColors?.Add(colors[index]);
                    }
                    triangles[s].Add(first);
                    triangles[s].Add(first + 1);
                    triangles[s].Add(first + 2);
                }
            }
            if (newVertices.Count == vertices.Length)
            {
                UnityEngine.Object.Destroy(mesh);
                return null;
            }
            if (newVertices.Count > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(newVertices);
            if (newNormals != null) mesh.SetNormals(newNormals);
            if (newUv != null) mesh.SetUVs(0, newUv);
            if (newColors != null) mesh.SetColors(newColors);
            for (var s = 0; s < triangles.Length; s++) mesh.SetTriangles(triangles[s], s);
            mesh.RecalculateBounds();
            body.sharedMesh = mesh;
            return mesh;
        }

        private static Transform FindPart(ActorDefinition owner, string prefix)
        {
            foreach (var part in owner.GetComponentsInChildren<ActorDefinition>(includeInactive: true))
                if (part != owner && part.name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return part.transform;
            return null;
        }

        private static List<Collider> Colliders(ActorDefinition owner, string partPrefix)
        {
            var result = new List<Collider>();
            foreach (var part in owner.GetComponentsInChildren<ActorDefinition>(includeInactive: true))
                if (part != owner && part.name.StartsWith(partPrefix, StringComparison.OrdinalIgnoreCase))
                    result.AddRange(part.GetComponentsInChildren<Collider>(includeInactive: true));
            return result;
        }
    }
}
