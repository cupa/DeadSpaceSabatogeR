using System;
using DeadSpace.World;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// Whether a level object is locked, driven by broadcast names (ActorData::load / GameObject::onTrigger):
    /// DSLockComponent{Name} means the object starts locked and that name unlocks it; DSUnlockComponent{Name}
    /// means that name locks it (the original's naming is the other way round from what it does).
    /// </summary>
    public sealed class LockState : IDisposable
    {
        private readonly LevelEvents _events;

        /// <summary>Broadcast that unlocks the object (from DSLockComponent), or empty.</summary>
        public string UnlockEvent { get; }

        /// <summary>Broadcast that locks the object (from DSUnlockComponent), or empty.</summary>
        public string LockEvent { get; }

        public bool IsLocked { get; private set; }

        /// <summary>Raised when the object is unlocked or locked.</summary>
        public event Action<bool> Changed;

        public LockState(ActorDefinition actor, LevelEvents events)
        {
            _events = events;
            UnlockEvent = actor.TryGetComponentData("DSLockComponent", out var lockData) ? lockData["Name"].AsString() : string.Empty;
            LockEvent = actor.TryGetComponentData("DSUnlockComponent", out var unlockData) ? unlockData["Name"].AsString() : string.Empty;
            IsLocked = UnlockEvent.Length > 0 && !events.HasBeenSent(UnlockEvent);
            if (UnlockEvent.Length > 0 || LockEvent.Length > 0) _events.Broadcast += OnBroadcast;
        }

        public bool HasLock => UnlockEvent.Length > 0 || LockEvent.Length > 0;

        public void Dispose()
        {
            if (_events != null) _events.Broadcast -= OnBroadcast;
        }

        private void OnBroadcast(string name)
        {
            if (IsLocked && Matches(name, UnlockEvent)) Set(false);
            else if (!IsLocked && Matches(name, LockEvent)) Set(true);
        }

        private void Set(bool locked)
        {
            IsLocked = locked;
            Changed?.Invoke(locked);
        }

        private static bool Matches(string name, string expected) =>
            expected.Length > 0 && string.Equals(name, expected, StringComparison.OrdinalIgnoreCase);
    }
}
