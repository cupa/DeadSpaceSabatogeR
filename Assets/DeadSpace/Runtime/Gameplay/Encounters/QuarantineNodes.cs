using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.Gameplay.Encounters
{
    /// <summary>
    /// The level's alarm lights (GameWorld::applyQuarantineNodes): every node named "..._quarantine..." (the
    /// blinking corridor strips, the sign lights, the turning beacons) is drawn only while a quarantine is on.
    /// Their own animation keeps running underneath, so they are already blinking and turning when shown.
    /// </summary>
    public sealed class QuarantineNodes
    {
        private const string Tag = "_quarantine";

        private readonly List<Renderer> _renderers = new();
        private int _active;

        public int Count => _renderers.Count;

        public bool On => _active > 0;

        public QuarantineNodes(Transform root)
        {
            foreach (var node in root.GetComponentsInChildren<Transform>(includeInactive: true))
            {
                if (node.name.IndexOf(Tag, StringComparison.OrdinalIgnoreCase) < 0) continue;
                // Scripts are named script_quarantine...; only drawn nodes count.
                foreach (var renderer in node.GetComponentsInChildren<Renderer>(includeInactive: true))
                    if (!_renderers.Contains(renderer)) _renderers.Add(renderer);
            }
            Apply();
        }

        /// <summary>A quarantine started (true) or lifted (false); the lights stay on while any is running.</summary>
        public void SetAlarm(bool on)
        {
            _active = Mathf.Max(0, _active + (on ? 1 : -1));
            Apply();
        }

        private void Apply()
        {
            var show = _active > 0;
            foreach (var renderer in _renderers)
                if (renderer != null) renderer.enabled = show;
        }
    }
}
