using System;
using System.Collections.Generic;
using DeadSpace.World;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>When a trigger fires.</summary>
    public enum TriggerKind { Enter, Use, Kill, Pickup, End, Destroy, Other }

    /// <summary>
    /// An actor's triggers (DSTriggerComponent and DSTriggerListComponent entries of {Type, Name, Delay}): each
    /// sends its name to <see cref="LevelEvents"/> when its condition happens. "enter" triggers watch the player
    /// against the actor's radius (DSRadiusComponent) or box; "use", "pickup", "kill" and "end" are fired by the
    /// owning object. Each trigger fires once, and none fire while the actor is locked.
    /// </summary>
    public sealed class LevelTriggers : MonoBehaviour, IInteractable, ICheckpointState
    {
        public string CheckpointKey => CheckpointKeys.Of(transform, "triggers");

        /// <summary>Which of its triggers have fired, as a bit mask (null when none have).</summary>
        public string SaveState()
        {
            long mask = 0;
            for (var i = 0; i < _entries.Count && i < 63; i++)
                if (_entries[i].Fired) mask |= 1L << i;
            return mask == 0 ? null : mask.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Marks the saved triggers fired without sending their names again; what listens to them (teams, control
        /// panels, power boxes) hears that they did, so it shows the same.
        /// </summary>
        public void RestoreState(string state)
        {
            if (!long.TryParse(state, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var mask)) return;
            var kinds = new HashSet<TriggerKind>();
            for (var i = 0; i < _entries.Count && i < 63; i++)
            {
                if ((mask & (1L << i)) == 0 || _entries[i].Fired) continue;
                var entry = _entries[i];
                entry.Fired = true;
                _entries[i] = entry;
                kinds.Add(entry.Kind);
            }
            _hasEnter = Has(TriggerKind.Enter);
            foreach (var kind in kinds) Fired?.Invoke(kind);
        }
        /// <summary>Radius for "enter" triggers on actors without a radius or box.</summary>
        public const float DefaultEnterRadius = 2f;

        private readonly List<Entry> _entries = new();
        private LevelEvents _events;
        private LockState _lock;
        private Transform _player;
        private Bounds _box;
        private bool _hasBox;
        private float _radius;
        private bool _hasEnter;
        private bool _playerInside;
        private Transform _panel;

        public LockState Lock => _lock;

        // Control panels mark where the player reaches (locator_interactive_*); the pivot is on the floor.
        Vector3 IInteractable.InteractPosition => _panel != null ? _panel.position : transform.position;
        Transform IInteractable.Owner => transform;
        InteractPrompt IInteractable.Prompt => new("PROMPT_USE");
        bool IInteractable.CanInteract => (_lock == null || !_lock.IsLocked) && Has(TriggerKind.Use);
        void IInteractable.Interact() => Fire(TriggerKind.Use);
        public bool Has(TriggerKind kind)
        {
            foreach (var e in _entries)
                if (e.Kind == kind && !e.Fired) return true;
            return false;
        }

        /// <summary>Whether a checkpoint already includes a broadcast from this actor's triggers.</summary>
        public bool WasBroadcast(TriggerKind kind)
        {
            foreach (var entry in _entries)
                if (entry.Kind == kind && _events.HasBeenSent(entry.Name)) return true;
            return false;
        }

        public void Initialize(ActorDefinition actor, LevelEvents events, LockState lockState, Transform player)
        {
            _events = events;
            _lock = lockState;
            _player = player;

            if (actor.TryGetComponentData("DSTriggerComponent", out var single))
                Add(single["Type"].AsString(), single["Name"].AsString(), single["Delay"].AsInt());
            if (actor.TryGetComponentData("DSTriggerListComponent", out var list))
            {
                foreach (var value in list["Triggers"].AsArray())
                {
                    var t = value.AsObject();
                    Add(t["Type"].AsString(), t["Name"].AsString(), t["Delay"].AsInt());
                }
            }

            _radius = actor.TryGetComponentData("DSRadiusComponent", out var radius) ? radius["Radius"].AsFloat(DefaultEnterRadius) : DefaultEnterRadius;
            _hasBox = SceneShapes.TryGetBox(actor, out _box);
            _hasEnter = Has(TriggerKind.Enter);
            // Its use point can sit on a part inside a part (the gondola's screen).
            foreach (var part in GetComponentsInChildren<Transform>(includeInactive: true))
                if (part != transform && part.name.StartsWith("locator_interactive", StringComparison.OrdinalIgnoreCase)) { _panel = part; break; }
        }

        /// <summary>Fires every unfired trigger of this kind. Returns whether any fired.</summary>
        public bool Fire(TriggerKind kind)
        {
            if (_lock != null && _lock.IsLocked) return false;
            var fired = false;
            for (var i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (entry.Kind != kind || entry.Fired) continue;
                entry.Fired = true;
                _entries[i] = entry;
                _events.Send(entry.Name, entry.DelayMs, transform);
                fired = true;
            }
            if (fired) Fired?.Invoke(kind);
            return fired;
        }

        /// <summary>Some of this actor's triggers of a kind fired (the actor did its part: used, entered...).</summary>
        public event Action<TriggerKind> Fired;

        private void Update()
        {
            if (!_hasEnter || _player == null) return;
            var inside = Contains(_player.position);
            // Still locked: the player counts as not yet in, so standing inside when it unlocks sets it off
            // (06_titan_01's brute exit opens with the player already in its box).
            if (inside && _lock != null && _lock.IsLocked) return;
            if (inside && !_playerInside && Fire(TriggerKind.Enter)) _hasEnter = Has(TriggerKind.Enter);
            _playerInside = inside;
        }

        private bool Contains(Vector3 point)
        {
            if (_hasBox)
            {
                // Test the player's body centre too, so a box that sits above the floor still catches them.
                return _box.Contains(point) || _box.Contains(point + Vector3.up);
            }
            var delta = point - transform.position;
            delta.y = 0;
            return delta.sqrMagnitude <= _radius * _radius && Mathf.Abs(point.y - transform.position.y) < 4f;
        }

        private void Add(string type, string name, int delayMs)
        {
            if (string.IsNullOrEmpty(name)) return;
            _entries.Add(new Entry(Parse(type), name, delayMs));
        }

        private static TriggerKind Parse(string type) => type?.ToLowerInvariant() switch
        {
            "enter" => TriggerKind.Enter,
            "use" => TriggerKind.Use,
            "kill" => TriggerKind.Kill,
            "pickup" => TriggerKind.Pickup,
            "end" => TriggerKind.End,
            "destroy" => TriggerKind.Destroy,
            _ => TriggerKind.Other,
        };

        private struct Entry
        {
            public readonly TriggerKind Kind;
            public readonly string Name;
            public readonly int DelayMs;
            public bool Fired;

            public Entry(TriggerKind kind, string name, int delayMs)
            {
                Kind = kind;
                Name = name;
                DelayMs = delayMs;
                Fired = false;
            }
        }
    }
}
