using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// A floor vent's hatch (intobj_floor_vent_*): its two doors stay shut until something climbs out, then swing
    /// open once over the model's "intobj_floor_vent_open" clip (GameObjectSpawnZone::spawnOnLocator plays it on
    /// the vent when it spawns there).
    /// </summary>
    public sealed class VentHatch : MonoBehaviour
    {
        private readonly List<NodeTrackPlayer> _doors = new();
        private float _fromMs, _toMs, _timeMs;
        private bool _opening;

        public bool IsOpen { get; private set; }

        public void Initialize(IEnumerable<NodeTrackPlayer> doors, float openFromMs, float openToMs)
        {
            _doors.AddRange(doors);
            _fromMs = _timeMs = openFromMs;
            _toMs = openToMs;
            Pose();
        }

        public void Open()
        {
            if (_opening || IsOpen) return;
            _opening = true;
            _timeMs = _fromMs;
        }

        private void Update()
        {
            if (!_opening) return;
            _timeMs = Mathf.MoveTowards(_timeMs, _toMs, Time.deltaTime * 1000f);
            Pose();
            if (!Mathf.Approximately(_timeMs, _toMs)) return;
            _opening = false;
            IsOpen = true;
        }

        private void Pose()
        {
            foreach (var door in _doors) door.Apply(_timeMs);
        }
    }
}
