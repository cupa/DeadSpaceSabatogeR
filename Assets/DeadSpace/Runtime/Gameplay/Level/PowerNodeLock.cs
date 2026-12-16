using DeadSpace.Audio;
using DeadSpace.Gameplay.Player;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// The sign outside a power node room (intobj_powernodeRoomSign, GameObjectPowerNodeLock). Interact asks to
    /// spend a power node on it (or says there is none to spend); spending one plays the lock sound, swaps the
    /// sign from "activate" to "activated" and fires its "use" trigger, which unlocks the room's door.
    /// </summary>
    public sealed class PowerNodeLock : MonoBehaviour, IInteractable
    {
        private const string UnlockSound = "deadspace/props/power_node_lock";

        private Transform _point;
        private LevelTriggers _triggers;
        private SoundPlayer _sounds;
        private PlayerInventory _inventory;
        private GameObject _lockedSign, _unlockedSign;

        public bool IsUnlocked { get; private set; }

        /// <summary>Isaac has a node to spend.</summary>
        public bool CanAfford => _inventory != null && _inventory.Nodes > 0;

        /// <summary>The player asked to open it: the game asks whether to spend a node (or says there is none).</summary>
        public event System.Action<PowerNodeLock> Requested;

        public void Initialize(LevelTriggers triggers, SoundPlayer sounds, PlayerInventory inventory)
        {
            _triggers = triggers;
            _sounds = sounds;
            _inventory = inventory;
            foreach (Transform part in transform)
            {
                if (part.name.StartsWith("locator_interactive", System.StringComparison.OrdinalIgnoreCase)) _point = part;
                else if (part.name == "powernodeSign_activate") _lockedSign = part.gameObject;
                else if (part.name == "powernodeSign_activated") _unlockedSign = part.gameObject;
            }
            if (_point == null) _point = transform;
            ShowState();
        }

        public Vector3 InteractPosition => _point.position;
        public Transform Owner => transform;
        public InteractPrompt Prompt => new("PROMPT_USE");
        public bool CanInteract => !IsUnlocked && (_triggers == null || _triggers.Lock == null || !_triggers.Lock.IsLocked);

        public void Interact()
        {
            if (CanInteract) Requested?.Invoke(this);
        }

        /// <summary>Spends a node and opens the room; false without a node to spend.</summary>
        public bool Unlock()
        {
            if (IsUnlocked || _inventory == null || !_inventory.TrySpendNode()) return false;
            IsUnlocked = true;
            _sounds?.Play(UnlockSound, transform.position);
            _triggers?.Fire(TriggerKind.Use);
            ShowState();
            return true;
        }

        private void ShowState()
        {
            if (_lockedSign != null) _lockedSign.SetActive(!IsUnlocked);
            if (_unlockedSign != null) _unlockedSign.SetActive(IsUnlocked);
        }
    }
}
