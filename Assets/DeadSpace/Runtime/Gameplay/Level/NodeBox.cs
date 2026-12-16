using System;
using System.Collections.Generic;
using DeadSpace.Audio;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// A power node box (intobj_powernode_box, opened like a locker by GameObjectLocker): Interact swings its door
    /// open (AC_intobj_powernode_box_open) and the Power Node inside can be taken.
    /// </summary>
    public sealed class NodeBox : MonoBehaviour, IInteractable, ICheckpointState
    {
        public string CheckpointKey => CheckpointKeys.Of(transform, "nodebox");

        public string SaveState()
        {
            if (!_open && !_opening) return null;
            var reward = RewardPoint != null ? RewardPoint.GetComponentInChildren<Pickup>() : null;
            return reward == null || reward.IsCollected ? "open,taken" : "open";
        }

        /// <summary>Already opened: the door stands open, with its node still there if it wasn't taken.</summary>
        public void RestoreState(string state)
        {
            if (!state.StartsWith("open") || _open) return;
            _opening = false;
            _open = true;
            _timeMs = _toMs;
            Pose();
            if (state.EndsWith("taken")) return;
            _spawnReward?.Invoke(this);
        }
        private const string OpenSound = "deadspace/props/lockers/locker_open";

        private readonly List<NodeTrackPlayer> _doors = new();
        private Transform _panel;
        private SoundPlayer _sounds;
        private Action<NodeBox> _spawnReward;
        private float _fromMs, _toMs, _timeMs;
        private bool _opening, _open;

        public bool IsOpen => _open;

        /// <summary>Where the reward appears (locator_pickup), or the box itself.</summary>
        public Transform RewardPoint { get; private set; }

        public void Initialize(IEnumerable<NodeTrackPlayer> doors, float openFromMs, float openToMs, Transform panel,
            Transform rewardPoint, SoundPlayer sounds, Action<NodeBox> spawnReward)
        {
            _doors.AddRange(doors);
            _fromMs = _timeMs = openFromMs;
            _toMs = openToMs;
            _panel = panel != null ? panel : transform;
            RewardPoint = rewardPoint != null ? rewardPoint : transform;
            _sounds = sounds;
            _spawnReward = spawnReward;
            Pose();
        }

        public Vector3 InteractPosition => _panel.position;

        /// <summary>Where the player reaches the box (its interaction marker, in front of the wall it sits in).</summary>
        public Transform Panel => _panel;
        public Transform Owner => transform;
        public InteractPrompt Prompt => new("PROMPT_OPEN");
        public bool CanInteract => !_opening && !_open;

        public void Interact()
        {
            if (!CanInteract) return;
            _opening = true;
            _sounds?.Play(OpenSound, transform.position);
        }

        private void Update()
        {
            if (!_opening) return;
            _timeMs = Mathf.MoveTowards(_timeMs, _toMs, Time.deltaTime * 1000f);
            Pose();
            if (!Mathf.Approximately(_timeMs, _toMs)) return;
            _opening = false;
            _open = true;
            _spawnReward?.Invoke(this);
        }

        private void Pose()
        {
            foreach (var door in _doors) door.Apply(_timeMs);
        }
    }
}
