using System;
using System.Collections.Generic;
using DeadSpace.World;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// The level's objectives (DSObjectiveComponent {ObjectiveName, PrecedingObjective, TitleString,
    /// ObjectiveTarget}). They form a chain; an objective is completed when its name is broadcast (picking up
    /// the saw sends OBJ_GOV_01). The current one is the first open objective whose predecessor is done. Its
    /// target is the object the locator should point at. Like MapData's objective list, a lock on the objective
    /// object plays no part. Completing a later objective first skips the skippable ones before it (Skippable,
    /// GameWorld::completeObjective: picking up the stasis module before being sent for it).
    /// </summary>
    public sealed class ObjectiveTracker : IDisposable
    {
        private readonly List<Objective> _objectives = new();
        private readonly LevelEvents _events;
        private Objective _current;

        /// <summary>The current objective's title (a string table id), or null when there is none.</summary>
        public string CurrentTitle => _current?.Title;

        /// <summary>What the current objective is about (for the locator), or null.</summary>
        public Transform CurrentTarget => ResolveTarget != null ? ResolveTarget(_current?.Target) : _current?.Target;

        /// <summary>Turns an objective's target into what the locator leads to (a team's nearest member).</summary>
        public Func<Transform, Transform> ResolveTarget { get; set; }

        public int Count => _objectives.Count;
        public int CompletedCount { get; private set; }

        public event Action Changed;

        public ObjectiveTracker(LevelEvents events)
        {
            _events = events;
            _events.Broadcast += OnBroadcast;
        }

        public void Add(ActorDefinition actor, LockState lockState, IReadOnlyDictionary<string, Transform> objectsByName)
        {
            actor.TryGetComponentData("DSObjectiveComponent", out var data);
            var targetName = data["ObjectiveTarget"].AsString();
            var objective = new Objective
            {
                Name = data["ObjectiveName"].AsString(),
                Preceding = data["PrecedingObjective"].AsString(),
                Title = data["TitleString"].AsString(),
                Target = objectsByName.TryGetValue(targetName, out var target) ? target : null,
                Skippable = data["Skippable"].AsInt() != 0,
                Done = _events.HasBeenSent(data["ObjectiveName"].AsString()),
            };
            _objectives.Add(objective);
        }

        /// <summary>Picks the current objective; call once everything has been added.</summary>
        public void Refresh()
        {
            Objective next = null;
            foreach (var o in _objectives)
            {
                if (o.Done || !PrecedingDone(o)) continue;
                next = o;
                break;
            }
            if (next == _current) return;
            _current = next;
            Changed?.Invoke();
        }

        public void Dispose() => _events.Broadcast -= OnBroadcast;

        private void OnBroadcast(string name)
        {
            foreach (var o in _objectives)
            {
                if (o.Done || !string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
                // Skippable objectives standing before this one in the chain go with it.
                while (_current != null && _current != o && _current.Skippable && Leads(_current, o))
                {
                    _current.Done = true;
                    CompletedCount++;
                    Refresh();
                }
                o.Done = true;
                CompletedCount++;
                Refresh();
                return;
            }
        }

        /// <summary>Whether <paramref name="later"/> comes after <paramref name="earlier"/> in the chain.</summary>
        private bool Leads(Objective earlier, Objective later)
        {
            for (var o = later; o != null && !string.IsNullOrEmpty(o.Preceding); )
            {
                if (string.Equals(o.Preceding, earlier.Name, StringComparison.OrdinalIgnoreCase)) return true;
                o = _objectives.Find(x => string.Equals(x.Name, o.Preceding, StringComparison.OrdinalIgnoreCase));
            }
            return false;
        }

        private bool PrecedingDone(Objective objective)
        {
            if (string.IsNullOrEmpty(objective.Preceding)) return true;
            foreach (var o in _objectives)
                if (string.Equals(o.Name, objective.Preceding, StringComparison.OrdinalIgnoreCase)) return o.Done;
            return true; // the predecessor isn't in this level
        }

        private sealed class Objective
        {
            public string Name, Preceding, Title;
            public Transform Target;
            public bool Skippable;
            public bool Done;
        }
    }
}
