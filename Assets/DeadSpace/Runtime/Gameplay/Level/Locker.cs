using System.Collections.Generic;
using DeadSpace.Audio;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// A locker (intobj_locker_col): Interact swings its doors open (the model's AC_intobj_locker_col_open
    /// clip) and frees the pickup inside. Opening also counts as its "use" (teams, triggers).
    /// </summary>
    public sealed class Locker : MonoBehaviour, IInteractable, ICheckpointState
    {
        public string CheckpointKey => CheckpointKeys.Of(transform, "locker");

        public string SaveState() => _open || _opening ? "open" : null;

        /// <summary>Already opened: its doors stand open. A locker that held nothing of its own stays empty.</summary>
        public void RestoreState(string state)
        {
            if (state != "open" || _open) return;
            _opening = false;
            _open = true;
            _timeMs = _toMs;
            Pose();
            _pickup?.Release();
        }
        private const string OpenSound = "deadspace/props/lockers/locker_open";

        private readonly List<NodeTrackPlayer> _doors = new();
        private Transform _panel;
        private Pickup _pickup;
        private LevelTriggers _triggers;
        private SoundPlayer _sounds;
        private float _fromMs, _toMs, _timeMs;
        private bool _opening, _open;

        public bool IsOpen => _open;

        /// <summary>Its doors finished opening (the level fills one that holds nothing of its own).</summary>
        public event System.Action<Locker> Opened;

        /// <summary>Whether a pickup was placed inside it.</summary>
        public bool HasPickup => _pickup != null;

        public void Initialize(IEnumerable<NodeTrackPlayer> doors, float openFromMs, float openToMs, Transform panel,
            Pickup pickup, LevelTriggers triggers, SoundPlayer sounds)
        {
            _doors.AddRange(doors);
            _fromMs = _timeMs = openFromMs;
            _toMs = openToMs;
            _panel = panel != null ? panel : transform;
            _pickup = pickup;
            _triggers = triggers;
            _sounds = sounds;
            _pickup?.Hold();
            Pose();
        }

        public Vector3 InteractPosition => _panel.position;
        public Transform Owner => transform;
        public InteractPrompt Prompt => new("PROMPT_OPEN");
        public bool CanInteract => !_opening && !_open;

        public void Interact()
        {
            if (!CanInteract) return;
            _opening = true;
            _sounds?.Play(OpenSound, transform.position);
            _triggers?.Fire(TriggerKind.Use);
        }

        private void Update()
        {
            if (!_opening) return;
            _timeMs = Mathf.MoveTowards(_timeMs, _toMs, Time.deltaTime * 1000f);
            Pose();
            if (!Mathf.Approximately(_timeMs, _toMs)) return;
            _opening = false;
            _open = true;
            _pickup?.Release();
            Opened?.Invoke(this);
        }

        private void Pose()
        {
            foreach (var door in _doors) door.Apply(_timeMs);
        }
    }
}
