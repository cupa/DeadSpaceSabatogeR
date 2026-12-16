using System;
using DeadSpace.Audio;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// A wall switch (intobj_control_panel_01, GameObjectControlPanel). Until it is used its hologram shows
    /// "hol_switch_on" in the usable cyan (onToggleOff); using it fires its "use" triggers (already wired as an
    /// interactable), plays the activate sound and turns the hologram to "hol_switch_off" in orange (setOnState).
    /// While locked it reads "offline". A panel with no triggers of its own (one that only counts for its team,
    /// like the control room's pair in 01_gov_03) is used directly, as GameObjectControlPanel always is.
    /// </summary>
    public sealed class ControlPanel : MonoBehaviour, IInteractable, ICheckpointState
    {
        public string CheckpointKey => CheckpointKeys.Of(transform, "panel");

        /// <summary>A panel used directly stays used (one with triggers is kept by them).</summary>
        public string SaveState() => _standalone && _switched ? "used" : null;

        public void RestoreState(string state)
        {
            if (state != "used" || _switched) return;
            Switch();
            Used?.Invoke();
        }
        /// <summary>It was switched (a panel used directly: its team counts it done).</summary>
        public event Action Used;

        /// <summary>It turned on (setOnState), by being used or by its triggers; also when restored from a save.</summary>
        public event Action Switched;

        public bool IsSwitched => _switched;

        /// <summary>
        /// Once switched it shows neither "on" nor "off" (GameObjectCinematic2Desk::setOnState: the control room's
        /// desk shows its warning instead).
        /// </summary>
        public bool HidesWhenSwitched { get; set; }

        private bool _standalone;
        private Transform _point;

        public Vector3 InteractPosition => _point != null ? _point.position : transform.position;
        public Transform Owner => transform;
        public InteractPrompt Prompt => new("PROMPT_USE");
        public bool CanInteract => _standalone && !_switched && (_lock == null || !_lock.IsLocked);

        public void Interact()
        {
            if (!CanInteract) return;
            Switch();
            Used?.Invoke();
        }
        private const string ActivateSound = "deadspace/props/control_panels/activate";

        private GameObject _hologram, _on, _off, _offline;
        private LockState _lock;
        private SoundPlayer _sounds;
        private bool _switched;

        public void Initialize(LevelTriggers triggers, LockState lockState, SoundPlayer sounds)
        {
            _lock = lockState;
            _sounds = sounds;
            _hologram = Find(transform, "hol_switch_modulate_ani");
            _on = Find(transform, "hol_switch_on");
            _off = Find(transform, "hol_switch_off");
            _offline = Find(transform, "hol_switch_offline");
            if (triggers != null) triggers.Fired += kind => { if (kind == TriggerKind.Use) Switch(); };
            _standalone = triggers == null;
            foreach (var t in GetComponentsInChildren<Transform>(includeInactive: true))
                if (t.name.StartsWith("locator_interactive", StringComparison.OrdinalIgnoreCase)) { _point = t; break; }
            if (_lock != null) _lock.Changed += _ => Show();
            Show();
        }

        private void Switch()
        {
            if (_switched) return;
            _switched = true;
            _sounds?.Play(ActivateSound, transform.position);
            Show();
            Switched?.Invoke();
        }

        private void Show()
        {
            var locked = _lock != null && _lock.IsLocked;
            SetActive(_offline, locked && !_switched);
            SetActive(_on, !locked && !_switched);
            SetActive(_off, _switched && !HidesWhenSwitched);
            HologramTint.Apply(_hologram, _switched || locked ? HologramTint.Unusable : HologramTint.Usable);
        }

        private static void SetActive(GameObject node, bool active)
        {
            if (node != null && node.activeSelf != active) node.SetActive(active);
        }

        private static GameObject Find(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(includeInactive: true))
                if (t.name == name) return t.gameObject;
            return null;
        }
    }
}
