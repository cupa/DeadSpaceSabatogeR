using System.Collections.Generic;
using DeadSpace.World;
using UnityEngine;

namespace DeadSpace.Gameplay.Navigation
{
    /// <summary>
    /// The level's authored navigation graph: path nodes (DSPathNodeComponent actors) joined by
    /// DSPathConnectionComponent links. Enemies route through it when they can't walk straight to a target.
    /// Search buffers are reused, so path queries don't allocate.
    /// </summary>
    public sealed class PathGraph
    {
        private readonly Vector3[] _positions;
        private readonly Vector3[] _ups;
        private readonly int[][] _neighbours;

        // A* working state, sized to the graph once.
        private readonly float[] _cost;
        private readonly float[] _estimate;
        private readonly int[] _cameFrom;
        private readonly bool[] _closed;
        private readonly List<int> _open = new();

        public int NodeCount => _positions.Length;
        public Vector3 this[int node] => _positions[node];

        private PathGraph(Vector3[] positions, Vector3[] ups, int[][] neighbours)
        {
            _positions = positions;
            _ups = ups;
            _neighbours = neighbours;
            _cost = new float[positions.Length];
            _estimate = new float[positions.Length];
            _cameFrom = new int[positions.Length];
            _closed = new bool[positions.Length];
        }

        public static PathGraph Build(LoadedLevel level)
        {
            var index = new Dictionary<string, int>();
            var positions = new List<Vector3>();
            var ups = new List<Vector3>();
            var actors = level.Root.GetComponentsInChildren<ActorDefinition>(includeInactive: true);

            foreach (var actor in actors)
            {
                if (!actor.HasComponentData("DSPathNodeComponent")) continue;
                index[actor.name] = positions.Count;
                positions.Add(actor.transform.position);
                ups.Add(actor.transform.up);
            }

            var links = new List<int>[positions.Count];
            for (var i = 0; i < links.Length; i++) links[i] = new List<int>();

            foreach (var actor in actors)
            {
                if (!actor.TryGetComponentData("DSPathConnectionComponent", out var connection)) continue;
                if (!index.TryGetValue(NodeName(connection["From"].AsObject()["path"].AsString()), out var a)) continue;
                if (!index.TryGetValue(NodeName(connection["To"].AsObject()["path"].AsString()), out var b)) continue;
                if (a == b) continue;
                if (!links[a].Contains(b)) links[a].Add(b);
                if (!links[b].Contains(a)) links[b].Add(a);
            }

            var neighbours = new int[links.Length][];
            for (var i = 0; i < links.Length; i++) neighbours[i] = links[i].ToArray();
            return new PathGraph(positions.ToArray(), ups.ToArray(), neighbours);
        }

        /// <summary>The closest node to <paramref name="position"/> (optionally requiring a clear line to it), or -1.</summary>
        public int Nearest(Vector3 position, int lineOfSightMask = 0)
        {
            var best = -1;
            var bestDistance = float.MaxValue;
            for (var i = 0; i < _positions.Length; i++)
            {
                var distance = (position - _positions[i]).sqrMagnitude;
                if (distance >= bestDistance) continue;
                if (lineOfSightMask != 0 && !HasLineOfSight(position, _positions[i], lineOfSightMask)) continue;
                best = i;
                bestDistance = distance;
            }
            return best;
        }

        /// <summary>
        /// Where a walker stands on the graph (PathFinder::findShortestPath from an object): the closest node it can
        /// see (aiCanSee) on a surface facing its own up (the node's up within acos 0.95 of it), or -1.
        /// </summary>
        public int NearestStandable(Vector3 position, Vector3 up, int lineOfSightMask)
        {
            var best = -1;
            var bestDistance = float.MaxValue;
            for (var i = 0; i < _positions.Length; i++)
            {
                if (Vector3.Dot(_ups[i], up) <= StandableFacing) continue;
                var distance = (position - _positions[i]).sqrMagnitude;
                if (distance >= bestDistance || !CanSee(position, _positions[i], lineOfSightMask)) continue;
                best = i;
                bestDistance = distance;
            }
            return best;
        }

        private const float StandableFacing = 0.95f;

        /// <summary>
        /// A* from node <paramref name="from"/> to node <paramref name="to"/>. Fills <paramref name="path"/> with
        /// node positions (excluding the start). Returns false if the nodes aren't connected.
        /// </summary>
        public bool FindPath(int from, int to, List<Vector3> path) => FindPath(from, to, path, LinkBlocked);

        public bool FindPath(int from, int to, List<Vector3> path, System.Func<Vector3, Vector3, bool> linkBlocked)
        {
            path.Clear();
            if (!Search(from, to, linkBlocked)) return false;
            if (from == to)
            {
                path.Add(_positions[to]);
                return true;
            }
            for (var node = to; node != from; node = _cameFrom[node]) path.Add(_positions[node]);
            path.Reverse();
            return true;
        }

        /// <summary>As <see cref="FindPath(int,int,List{Vector3})"/>, but lists the nodes themselves (excluding the start).</summary>
        public bool FindPath(int from, int to, List<int> nodes) => FindPath(from, to, nodes, LinkBlocked);

        public bool FindPath(int from, int to, List<int> nodes, System.Func<Vector3, Vector3, bool> linkBlocked)
        {
            nodes.Clear();
            if (!Search(from, to, linkBlocked)) return false;
            if (from == to)
            {
                nodes.Add(to);
                return true;
            }
            for (var node = to; node != from; node = _cameFrom[node]) nodes.Add(node);
            nodes.Reverse();
            return true;
        }

        /// <summary>The nodes inside <paramref name="box"/> (PathFinder::findNodesInside).</summary>
        public List<int> NodesInside(Bounds box)
        {
            var inside = new List<int>();
            for (var i = 0; i < _positions.Length; i++)
                if (box.Contains(_positions[i])) inside.Add(i);
            return inside;
        }

        /// <summary>Moves <paramref name="nodes"/> by <paramref name="delta"/> (GameObjectLift::offsetPathNodes: a gondola's ride with it).</summary>
        public void Offset(IReadOnlyList<int> nodes, Vector3 delta)
        {
            foreach (var node in nodes) _positions[node] += delta;
            Offsetted?.Invoke(nodes, delta);
        }

        /// <summary>Some nodes were moved (<see cref="Offset"/>): for networks built over these nodes.</summary>
        public event System.Action<IReadOnlyList<int>, Vector3> Offsetted;

        /// <summary>The nodes linked to <paramref name="node"/>.</summary>
        public IReadOnlyList<int> NeighboursOf(int node) => _neighbours[node];

        /// <summary>A* from <paramref name="from"/>; afterwards <see cref="_cameFrom"/> leads back from <paramref name="to"/>.</summary>
        private bool Search(int from, int to, System.Func<Vector3, Vector3, bool> linkBlocked)
        {
            if (from < 0 || to < 0) return false;
            if (from == to) return true;

            for (var i = 0; i < _positions.Length; i++)
            {
                _cost[i] = float.MaxValue;
                _cameFrom[i] = -1;
                _closed[i] = false;
            }
            _open.Clear();
            _cost[from] = 0;
            _estimate[from] = Vector3.Distance(_positions[from], _positions[to]);
            _open.Add(from);

            while (_open.Count > 0)
            {
                var current = PopLowest();
                if (current == to) break;
                _closed[current] = true;

                foreach (var next in _neighbours[current])
                {
                    if (_closed[next]) continue;
                    if (linkBlocked != null && linkBlocked(_positions[current], _positions[next])) continue;
                    var cost = _cost[current] + Vector3.Distance(_positions[current], _positions[next]);
                    if (cost >= _cost[next]) continue;
                    if (_cost[next] == float.MaxValue) _open.Add(next);
                    _cost[next] = cost;
                    _estimate[next] = cost + Vector3.Distance(_positions[next], _positions[to]);
                    _cameFrom[next] = current;
                }
            }

            return _cameFrom[to] >= 0;
        }

        /// <summary>A link that can't be taken now (through a shut door); set by the level's doors.</summary>
        public static System.Func<Vector3, Vector3, bool> LinkBlocked { get; set; }

        public static bool HasLineOfSight(Vector3 from, Vector3 to, int mask)
        {
            // Check at knee height so low props still count as obstacles but floors don't.
            var lift = Vector3.up * 0.5f;
            return !Physics.Linecast(from + lift, to + lift, mask, QueryTriggerInteraction.Ignore);
        }

        /// <summary>
        /// GameObject::aiCanSee: the level's triangle meshes stop the look from either side, as Bullet's do. Unity's
        /// mesh colliders let a ray through from behind, so from the tube a node on the floor above would show.
        /// </summary>
        public static bool CanSee(Vector3 from, Vector3 to, int mask)
        {
            var backfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            var clear = HasLineOfSight(from, to, mask);
            Physics.queriesHitBackfaces = backfaces;
            return clear;
        }

        private int PopLowest()
        {
            var best = 0;
            for (var i = 1; i < _open.Count; i++)
                if (_estimate[_open[i]] < _estimate[_open[best]]) best = i;
            var node = _open[best];
            _open[best] = _open[^1];
            _open.RemoveAt(_open.Count - 1);
            return node;
        }

        /// <summary>"/paths/nodes/PathNode19_51" → "PathNode19_51".</summary>
        private static string NodeName(string path)
        {
            var slash = path.LastIndexOf('/');
            return slash < 0 ? path : path.Substring(slash + 1);
        }
    }
}
