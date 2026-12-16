using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.Gameplay.Navigation
{
    /// <summary>
    /// Steers an agent towards a moving target: straight there when the way is clear, otherwise along
    /// the level's path graph, replanning periodically. Returns the point to head for this frame.
    /// </summary>
    public sealed class PathFollower
    {
        private const float ReplanInterval = 0.5f;
        private const float WaypointReachedDistance = 0.6f;

        private readonly PathGraph _graph;
        private readonly int _obstacleMask;
        private readonly List<Vector3> _waypoints = new();
        private int _next;
        private float _replanTimer;

        public PathFollower(PathGraph graph, int obstacleMask)
        {
            _graph = graph;
            _obstacleMask = obstacleMask;
        }

        public Vector3 Steer(Vector3 position, Vector3 target, float deltaTime)
        {
            if (_graph == null || _graph.NodeCount == 0 || PathGraph.HasLineOfSight(position, target, _obstacleMask))
            {
                _waypoints.Clear();
                return target;
            }

            _replanTimer -= deltaTime;
            if (_replanTimer <= 0f || _next >= _waypoints.Count)
            {
                _replanTimer = ReplanInterval;
                Replan(position, target);
            }
            if (_next >= _waypoints.Count) return target;

            // Skip ahead when the next waypoint is reached or the one after it is already visible.
            while (_next < _waypoints.Count)
            {
                var flat = _waypoints[_next] - position;
                flat.y = 0;
                var reached = flat.magnitude < WaypointReachedDistance;
                var canSkip = _next + 1 < _waypoints.Count && PathGraph.HasLineOfSight(position, _waypoints[_next + 1], _obstacleMask);
                if (!reached && !canSkip) break;
                _next++;
            }
            return _next < _waypoints.Count ? _waypoints[_next] : target;
        }

        private void Replan(Vector3 position, Vector3 target)
        {
            _next = 0;
            var from = _graph.Nearest(position, _obstacleMask);
            var to = _graph.Nearest(target, _obstacleMask);
            if (from < 0) from = _graph.Nearest(position);
            if (to < 0) to = _graph.Nearest(target);
            if (!_graph.FindPath(from, to, _waypoints)) _waypoints.Clear();
            else _waypoints.Insert(0, _graph[from]);
        }
    }
}
