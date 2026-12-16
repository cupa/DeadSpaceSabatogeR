using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.Gameplay.Navigation
{
    /// <summary>The kind of surface a path node lies on (PathNode::TYPE).</summary>
    public enum SurfaceKind
    {
        Floor = 0,
        /// <summary>A wall or ceiling.</summary>
        Wall = 2,
        /// <summary>A wall or ceiling node linked to one on another plane (PathFinder::prepareConnection).</summary>
        WallCorner = 3,
    }

    /// <summary>How a creature gets along a link between two nodes (PathConnection::TYPE). Also used as a filter.</summary>
    [Flags]
    public enum CrawlLink
    {
        None = 0,
        /// <summary>Floor to floor.</summary>
        Walk = 0x2,
        /// <summary>Between surfaces that don't meet in a plane: a leap through the air.</summary>
        Jump = 0x4,
        /// <summary>Along a wall or ceiling.</summary>
        Crawl = 0x10,
        /// <summary>What a lurker may use (GameObjectLurker::getPathFilter).</summary>
        Any = Walk | Jump | Crawl,
    }

    /// <summary>
    /// The path graph as seen by creatures that crawl on any surface (lurkers). Each node is moved onto the surface
    /// it sits by and takes that surface's normal, found with axis rays as GameWorld::buildPathFindingNetwork does:
    /// a vertical ray first, then along Z, then X, each 1 m either way. Nodes whose normal points up are floor, the
    /// rest wall/ceiling. Links between wall nodes that are not on one plane mark both as corners, and the link type
    /// follows PathConnection::getConnectionType. Built once per level; queries don't allocate.
    /// </summary>
    public sealed class CrawlNetwork
    {
        /// <summary>The probe rays reach this far either side of a node.</summary>
        public const float ProbeLength = 1f;
        /// <summary>A crawler's centre is this far off the surface (Tweaks 0x9d8 and the lurker radius 0x540).</summary>
        public const float BodyOffset = 0.25f;
        /// <summary>Normals closer than this (cosine) count as one plane; also the floor test on normal.y.</summary>
        public const float SamePlane = 0.95f;
        /// <summary>Further than this out of a node's plane, a neighbour needs a jump (PathFinder::shouldUseJumpConnection).</summary>
        public const float OffPlaneJump = 0.1f;

        private readonly PathGraph _graph;
        private readonly Vector3[] _points;
        private readonly Vector3[] _normals;
        private readonly SurfaceKind[] _kinds;
        private readonly int _mask;

        public CrawlNetwork(PathGraph graph, int obstacleMask)
        {
            _graph = graph;
            _mask = obstacleMask;
            var count = graph?.NodeCount ?? 0;
            _points = new Vector3[count];
            _normals = new Vector3[count];
            _kinds = new SurfaceKind[count];
            for (var i = 0; i < count; i++)
            {
                if (!ProbeSurface(graph[i], obstacleMask, out _points[i], out _normals[i]))
                {
                    _points[i] = graph[i];
                    _normals[i] = Vector3.up;
                }
                _kinds[i] = Classify(_normals[i]);
            }
            for (var a = 0; a < count; a++)
                foreach (var b in graph.NeighboursOf(a))
                    if (IsWall(_kinds[a]) && IsWall(_kinds[b]) && !OnOnePlane(Centre(a), _normals[a], Centre(b), _normals[b]))
                        _kinds[a] = _kinds[b] = SurfaceKind.WallCorner;
            // A gondola carries its nodes (GameObjectLift::offsetPathNodes): their surface points ride with them,
            // so a crawler aboard keeps to the car instead of walking to where the car used to be.
            if (graph != null) graph.Offsetted += (nodes, delta) => { foreach (var node in nodes) _points[node] += delta; };
        }

        public int NodeCount => _points.Length;

        /// <summary>Where a crawler stands on node <paramref name="node"/>: the surface point.</summary>
        public Vector3 PointOf(int node) => _points[node];

        public Vector3 NormalOf(int node) => _normals[node];

        public SurfaceKind KindOf(int node) => _kinds[node];

        /// <summary>The node as the original stores it: a body radius off the surface.</summary>
        public Vector3 Centre(int node) => _points[node] + _normals[node] * BodyOffset;

        public CrawlLink LinkBetween(int a, int b) =>
            LinkBetween(_kinds[a], Centre(a), _normals[a], _kinds[b], Centre(b), _normals[b]);

        public bool FindPath(int from, int to, List<int> nodes) => _graph.FindPath(from, to, nodes);

        /// <summary>
        /// The node nearest <paramref name="from"/> (the player) that is more than <paramref name="min"/> and less
        /// than <paramref name="max"/> away, in sight of it, accepted by <paramref name="filter"/> and not
        /// <paramref name="exclude"/>; -1 if none (PathFinder::findClosestVisibleNodeInRange).
        /// </summary>
        public int ClosestVisibleInRange(Vector3 from, float min, float max, CrawlLink filter, int exclude)
        {
            var best = -1;
            var bestDistance = float.MaxValue;
            for (var i = 0; i < _points.Length; i++)
            {
                if (i == exclude || !Accepts(_kinds[i], filter)) continue;
                var distance = (Centre(i) - from).sqrMagnitude;
                if (distance >= bestDistance || distance <= min * min || distance >= max * max) continue;
                if (Physics.Linecast(from, Centre(i), _mask, QueryTriggerInteraction.Ignore)) continue;
                best = i;
                bestDistance = distance;
            }
            return best;
        }

        /// <summary>The node nearest <paramref name="position"/> whose surface faces the same way as <paramref name="up"/>; -1 if none.</summary>
        public int NearestOnSurface(Vector3 position, Vector3 up)
        {
            var best = -1;
            var bestDistance = float.MaxValue;
            for (var i = 0; i < _points.Length; i++)
            {
                if (Vector3.Dot(_normals[i], up) < SamePlane) continue;
                var distance = (_points[i] - position).sqrMagnitude;
                if (distance >= bestDistance) continue;
                best = i;
                bestDistance = distance;
            }
            return best;
        }

        /// <summary>Floor for normals pointing up, otherwise wall/ceiling.</summary>
        public static SurfaceKind Classify(Vector3 normal) => normal.y > SamePlane ? SurfaceKind.Floor : SurfaceKind.Wall;

        /// <summary>Whether a node of this kind may be a destination under <paramref name="filter"/> (PathNode::canConnectTo).</summary>
        public static bool Accepts(SurfaceKind kind, CrawlLink filter) =>
            kind == SurfaceKind.Floor ? (filter & CrawlLink.Walk) != 0 : (filter & (CrawlLink.Jump | CrawlLink.Crawl)) != 0;

        /// <summary>The link type between two nodes (PathConnection::getConnectionType).</summary>
        public static CrawlLink LinkBetween(SurfaceKind kindA, Vector3 centreA, Vector3 normalA, SurfaceKind kindB, Vector3 centreB, Vector3 normalB)
        {
            if (kindA == kindB)
            {
                if (kindA == SurfaceKind.Floor) return CrawlLink.Walk;
                if (kindA == SurfaceKind.Wall) return CrawlLink.Crawl;
                return OnOnePlane(centreA, normalA, centreB, normalB) ? CrawlLink.Crawl : CrawlLink.Jump;
            }
            // Floor to wall or ceiling (either way) is a jump; wall to corner is a crawl.
            return kindA == SurfaceKind.Floor || kindB == SurfaceKind.Floor ? CrawlLink.Jump : CrawlLink.Crawl;
        }

        /// <summary>Same facing, and <paramref name="b"/> lies in <paramref name="a"/>'s plane.</summary>
        public static bool OnOnePlane(Vector3 a, Vector3 normalA, Vector3 b, Vector3 normalB) =>
            Vector3.Dot(normalA, normalB) >= SamePlane && Mathf.Abs(Vector3.Dot(b - a, normalA)) <= OffPlaneJump;

        /// <summary>
        /// The surface a node at <paramref name="position"/> belongs to: along Y, then Z, then X, the hit nearest the
        /// positive end of a 2 m segment through the node. The normal is turned to face the node.
        /// </summary>
        public static bool ProbeSurface(Vector3 position, int mask, out Vector3 point, out Vector3 normal)
        {
            foreach (var axis in ProbeAxes)
                if (ProbeAxis(position, axis, mask, out point, out normal)) return true;
            point = position;
            normal = Vector3.up;
            return false;
        }

        /// <summary>
        /// The nearest surface to <paramref name="position"/> within <paramref name="range"/> along the six axis
        /// directions (where a creature spawned in mid-air clings, GameWorld::getNearestSurface).
        /// </summary>
        public static bool NearestSurface(Vector3 position, float range, int mask, out Vector3 point, out Vector3 normal)
        {
            point = position;
            normal = Vector3.up;
            var best = float.MaxValue;
            foreach (var axis in ProbeAxes)
                for (var sign = -1; sign <= 1; sign += 2)
                {
                    // From just off the point: one lying on a surface (a spawn zone on the floor) missed that surface
                    // and took a wall nearby, which left the lurker on the wall's plane down in the floor.
                    const float lift = 0.05f;
                    var direction = axis * sign;
                    if (!Physics.Raycast(position - direction * lift, direction, out var hit, range + lift, mask, QueryTriggerInteraction.Ignore))
                        continue;
                    var distance = Mathf.Max(0f, hit.distance - lift);
                    if (distance >= best) continue;
                    best = distance;
                    point = hit.point;
                    normal = hit.normal;
                }
            return best < float.MaxValue;
        }

        private static readonly Vector3[] ProbeAxes = { Vector3.up, Vector3.forward, Vector3.right };

        private static bool ProbeAxis(Vector3 position, Vector3 axis, int mask, out Vector3 point, out Vector3 normal)
        {
            point = position;
            normal = Vector3.up;
            var found = false;
            var best = float.MinValue;
            // The original's ray runs from the positive end to the negative one and sees triangle meshes from both
            // sides but solid shapes (collision boxes) only where it enters them. Unity rays only see faces turned
            // towards them, so look from inside the segment both ways, and on the way back keep meshes only. A node
            // lying on a surface is found from just off it.
            const float lift = 0.05f;
            for (var sign = -1; sign <= 1; sign += 2)
            {
                var direction = axis * sign;
                if (!Physics.Raycast(position - direction * lift, direction, out var hit, ProbeLength + lift, mask, QueryTriggerInteraction.Ignore))
                    continue;
                if (sign > 0 && hit.collider is not MeshCollider) continue;
                var along = Vector3.Dot(hit.point - position, axis);
                if (along <= best) continue;
                best = along;
                found = true;
                point = hit.point;
                normal = Vector3.Dot(position - hit.point, hit.normal) < -1e-3f ? -hit.normal : hit.normal;
            }
            return found;
        }

        private static bool IsWall(SurfaceKind kind) => kind != SurfaceKind.Floor;
    }
}
