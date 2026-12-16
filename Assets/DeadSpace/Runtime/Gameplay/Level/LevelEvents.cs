using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// The level's named-event broadcast, as in the original's GameWorld::sendBroadcastTrigger: triggers, doors,
    /// pickups and scripts send a name ("OBJ_GOV_05", "unlock_server_door_02") with an optional delay, and every
    /// listener sees it once the delay has passed. Locks, sound emitters, spawn zones and scripts react to names.
    /// </summary>
    public sealed class LevelEvents : MonoBehaviour
    {
        private readonly List<Pending> _pending = new();
        private readonly HashSet<string> _sent = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>A name was broadcast (after its delay).</summary>
        public event Action<string> Broadcast;

        /// <summary>
        /// A name was broadcast, with the object that sent it (null if none): dementia teleports place the player
        /// relative to the trigger that fired them (DementiaTeleport::onTrigger).
        /// </summary>
        public event Action<string, Transform> BroadcastFrom;

        /// <summary>Whether a name has been broadcast in this level (e.g. for objects created later).</summary>
        public bool HasBeenSent(string name) => !string.IsNullOrEmpty(name) && _sent.Contains(name);

        /// <summary>Every name broadcast so far (for a checkpoint).</summary>
        public IEnumerable<string> Sent => _sent;

        /// <summary>
        /// Starts the level as if these had been broadcast already (a checkpoint): before anything is built, so locks,
        /// doors and objectives read them as they set themselves up. Nothing is told now.
        /// </summary>
        public void Preload(IEnumerable<string> sent)
        {
            if (sent == null) return;
            foreach (var name in sent)
                if (!string.IsNullOrEmpty(name)) _sent.Add(name);
        }

        /// <summary>Sends <paramref name="name"/> after <paramref name="delayMs"/> milliseconds (the data's unit).</summary>
        public void Send(string name, int delayMs = 0, Transform sender = null)
        {
            if (string.IsNullOrEmpty(name)) return;
            if (delayMs <= 0)
            {
                Deliver(name, sender);
                return;
            }
            _pending.Add(new Pending(name, Time.time + delayMs / 1000f, sender));
        }

        private void Update()
        {
            var now = Time.time;
            for (var i = 0; i < _pending.Count; i++)
            {
                if (_pending[i].At > now) continue;
                var pending = _pending[i];
                _pending.RemoveAt(i--);
                Deliver(pending.Name, pending.Sender);
            }
        }

        private void Deliver(string name, Transform sender)
        {
            _sent.Add(name);
            Broadcast?.Invoke(name);
            BroadcastFrom?.Invoke(name, sender);
        }

        private readonly struct Pending
        {
            public readonly string Name;
            public readonly float At;
            public readonly Transform Sender;

            public Pending(string name, float at, Transform sender)
            {
                Name = name;
                At = at;
                Sender = sender;
            }
        }
    }
}
