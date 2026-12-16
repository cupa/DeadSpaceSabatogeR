using System;
using System.Collections.Generic;
using DeadSpace.Audio;
using DeadSpace.Gameplay.Navigation;
using DeadSpace.Input;
using UnityEngine;

namespace DeadSpace.Gameplay.Player
{
    /// <summary>
    /// The locator (GameObjectPlayable::doLocatorMeshAnim + LocatorMesh): Isaac raises his wrist and a glowing
    /// line runs from it along the level's paths to the current objective, lying on the floor. It is drawn like
    /// the laser sight (the aiming-beam strip, teal 32/160/160, added on), follows Isaac while he holds the
    /// pose, and fades out over five seconds once he lowers it (tweak 0xe74). At most seven segments are shown,
    /// as the original's sixteen-vertex strip allows.
    /// </summary>
    public sealed class PlayerLocator : MonoBehaviour
    {
        private const string Sound = "deadspace/props/locator";
        private const string Wrist = "Lwrist";
        private const float Width = 0.2f;
        private const float FloorLift = 0.05f;
        private const int MaxPoints = 8;
        private const float ClimbLimit = 4f;
        // How long the pose (and the line) is held unless Isaac moves first (tweak 0xe60, ms).
        private const float HoldSeconds = 2f;
        private const float FadeSeconds = 5f;
        private static readonly Color LineColor = new Color32(32, 160, 160, 255);
        private static readonly int BaseMapST = Shader.PropertyToID("_BaseMap_ST");

        private enum Phase { Idle, Raising, Holding, Lowering }

        private readonly List<int> _path = new();
        private readonly List<Vector3> _points = new();
        private GameInput _input;
        private PlayerController _player;
        private PathGraph _paths;
        private SoundPlayer _sounds;
        private Func<Transform> _target;
        private Transform _wrist;
        private LineRenderer _line;
        private Phase _phase;
        private float _timer;
        private float _alpha;

        /// <summary>The locator line was called up (doLocatorMeshAnim, the locator tutorial's flag 0x400).</summary>
        public event Action Used;

        /// <param name="target">The current objective's target, or null when there is none.</param>
        /// <param name="material">Additive material with the aiming-beam texture.</param>
        public void Initialize(GameInput input, PlayerController player, PathGraph paths, SoundPlayer sounds,
            Func<Transform> target, Material material)
        {
            _input = input;
            _player = player;
            _paths = paths;
            _sounds = sounds;
            _target = target;
            _wrist = FindDeep(player.transform, Wrist) ?? player.transform;

            var lineObject = new GameObject("LocatorLine");
            // A flat ribbon facing up, lying on the floor.
            lineObject.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            _line = lineObject.AddComponent<LineRenderer>();
            var lineMaterial = new Material(material) { name = material.name + " (locator)" };
            lineMaterial.SetVector(BaseMapST, new Vector4(1f, 0.5f, 0f, 0.5f)); // the strip is the texture's lower half
            _line.sharedMaterial = lineMaterial;
            _line.useWorldSpace = true;
            _line.alignment = LineAlignment.TransformZ;
            _line.widthMultiplier = Width;
            _line.textureMode = LineTextureMode.Stretch;
            _line.numCornerVertices = 2;
            _line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _line.receiveShadows = false;
            _line.enabled = false;
        }

        private void OnDestroy()
        {
            if (_line != null) Destroy(_line.gameObject);
        }

        private void Update()
        {
            if (_player == null) return;
            switch (_phase)
            {
                case Phase.Idle:
                    if (_input.LocatorPressed && _player.CanUseLocator && BuildPath())
                    {
                        // Holding something with kinesis, he drops it (stateTransitionTelekinesis 3).
                        _player.GetComponent<PlayerKinesis>()?.Drop();
                        _sounds?.Play2D(Sound);
                        // Each clip is held on its last pose until the next is played: between them his own idle or
                        // walk would otherwise take a frame and the next clip blend in from it, a visible jitter.
                        _player.TryPlayFullBody(IsaacRig.Clips.LocatorRaise, holdAtEnd: true);
                        _phase = Phase.Raising;
                        Used?.Invoke();
                    }
                    break;
                case Phase.Raising:
                    if (_player.SequenceClip != IsaacRig.Clips.LocatorRaise) { _phase = Phase.Idle; break; } // something else took over
                    if (!_player.SequenceAtEnd) break;
                    _player.TryPlayFullBody(IsaacRig.Clips.LocatorHold, holdAtEnd: true);
                    _phase = Phase.Holding;
                    _timer = HoldSeconds;
                    _alpha = 1f;
                    break;
                case Phase.Holding:
                    _timer -= Time.deltaTime;
                    BuildPath();
                    if (_player.SequenceClip != IsaacRig.Clips.LocatorHold) { _phase = Phase.Idle; break; }
                    if (_timer <= 0f || _input.Move.sqrMagnitude > 0.04f)
                    {
                        _player.PlayFullBody(IsaacRig.Clips.LocatorLower);
                        _phase = Phase.Lowering;
                    }
                    break;
                case Phase.Lowering:
                    if (_player.SequenceClip != IsaacRig.Clips.LocatorLower) _phase = Phase.Idle;
                    break;
            }

            // The line shows while held, then fades.
            if (_phase is Phase.Holding) ShowLine(1f);
            else if (_alpha > 0f)
            {
                _alpha = Mathf.Max(0f, _alpha - Time.deltaTime / FadeSeconds);
                ShowLine(_alpha);
            }
            else if (_line.enabled) _line.enabled = false;
        }

        /// <summary>The route from Isaac to the objective along the path nodes; false if there is none.</summary>
        private bool BuildPath()
        {
            var target = _target?.Invoke();
            if (target == null || _paths == null) return false;
            // GameObjectPlayable::generateLocatorMesh: from the node Isaac stands by (the closest he can see, on a
            // surface facing his up: PathFinder::findShortestPath) to the node closest to the objective.
            var from = _paths.NearestStandable(_player.transform.position, _player.transform.up, GameLayers.EnemyObstacleMask);
            var to = _paths.Nearest(target.position);
            if (from < 0 || to < 0 || !_paths.FindPath(from, to, _path, Level.Door.BlocksLocatorRoute)) return false;
            if (from != to) _path.Insert(0, from);
            // ...then the route is pulled tight from its first node: the next node goes while the first can see both it
            // and the one after, unless that step climbs more than 4 m.
            while (_path.Count >= 3)
            {
                Vector3 start = _paths[_path[0]], next = _paths[_path[1]], after = _paths[_path[2]];
                if (!PathGraph.CanSee(start, next, GameLayers.EnemyObstacleMask) ||
                    !PathGraph.CanSee(start, after, GameLayers.EnemyObstacleMask)) break;
                if (after.y - next.y > ClimbLimit) break;
                _path.RemoveAt(1);
            }

            _points.Clear();
            _points.Add(_wrist.position);
            _points.Add(OnFloor(_player.transform.position + _player.transform.forward * 0.5f));
            foreach (var node in _path)
            {
                if (_points.Count >= MaxPoints - 1) break;
                _points.Add(OnFloor(_paths[node]));
            }
            if (_points.Count < MaxPoints) _points.Add(OnFloor(target.position));
            return true;
        }

        private static Vector3 OnFloor(Vector3 point)
        {
            if (Physics.Raycast(point + Vector3.up * 1f, Vector3.down, out var hit, 3f, GameLayers.CameraMask,
                    QueryTriggerInteraction.Ignore))
                point.y = hit.point.y;
            return point + Vector3.up * FloorLift;
        }

        private void ShowLine(float alpha)
        {
            if (_points.Count < 2) return;
            _line.positionCount = _points.Count;
            for (var i = 0; i < _points.Count; i++) _line.SetPosition(i, _points[i]);
            var color = LineColor;
            color.a = alpha;
            _line.startColor = _line.endColor = color;
            if (!_line.enabled) _line.enabled = true;
        }

        private static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform child in root)
            {
                var found = FindDeep(child, name);
                if (found != null) return found;
            }
            return null;
        }
    }
}
