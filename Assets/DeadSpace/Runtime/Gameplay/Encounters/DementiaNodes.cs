using System;
using System.Collections.Generic;
using DeadSpace.World;
using UnityEngine;

namespace DeadSpace.Gameplay.Encounters
{
    /// <summary>
    /// The level's hallucination props (PortalCulling::applyDementiaNodes): every object whose prefab is a
    /// "..._dementia" model (blood smears, severed hands) is only there while a hallucination shows it (the world's
    /// environment flag 0x40, set by a blood room). They are hidden when the level starts.
    /// </summary>
    public sealed class DementiaNodes
    {
        private const string Tag = "_dementia";

        private readonly List<Renderer> _renderers = new();

        public int Count => _renderers.Count;
        public bool Shown { get; private set; }

        public DementiaNodes(Transform root)
        {
            foreach (var actor in root.GetComponentsInChildren<ActorDefinition>(includeInactive: true))
            {
                if (actor.Prefab == null || actor.Prefab.IndexOf(Tag, StringComparison.OrdinalIgnoreCase) < 0) continue;
                // Parts of a dementia prefab carry the tag too: take each object once, from its outermost actor.
                if (actor.transform.parent != null && actor.transform.parent.GetComponentInParent<ActorDefinition>() is { } owner
                    && owner.Prefab != null && owner.Prefab.IndexOf(Tag, StringComparison.OrdinalIgnoreCase) >= 0) continue;
                _renderers.AddRange(actor.GetComponentsInChildren<Renderer>(includeInactive: true));
            }
            Apply();
        }

        /// <summary>Shows (true) or hides (false) the hallucination props.</summary>
        public void Show(bool shown)
        {
            Shown = shown;
            Apply();
        }

        private void Apply()
        {
            foreach (var renderer in _renderers)
                if (renderer != null) renderer.enabled = Shown;
        }
    }
}
