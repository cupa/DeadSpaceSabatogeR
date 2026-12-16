using System.Collections.Generic;
using DeadSpace.Formats.Sbin;
using UnityEngine;

namespace DeadSpace.World
{
    /// <summary>
    /// The scene-file data behind an actor: its prefab and every component record (spawn points, triggers,
    /// scripts, pickups...). Gameplay systems read these to set themselves up; rendering and collision
    /// components are already turned into Unity components by <see cref="LevelLoader"/>.
    /// </summary>
    public sealed class ActorDefinition : MonoBehaviour
    {
        private readonly List<SbinObject> _components = new();

        public string Prefab { get; private set; }

        public IReadOnlyList<SbinObject> Components => _components;

        internal void Initialize(string prefab, SbinArray components)
        {
            Prefab = prefab;
            _components.Clear();
            foreach (var value in components)
            {
                var component = value.AsObject();
                if (component.IsValid) _components.Add(component);
            }
        }

        public bool TryGetComponentData(string typeName, out SbinObject data)
        {
            foreach (var c in _components)
            {
                if (c.TypeName != typeName) continue;
                data = c;
                return true;
            }
            data = default;
            return false;
        }

        public bool HasComponentData(string typeName) => TryGetComponentData(typeName, out _);
    }
}
