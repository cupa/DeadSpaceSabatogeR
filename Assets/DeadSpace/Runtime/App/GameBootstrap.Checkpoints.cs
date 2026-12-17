using System;
using System.Linq;
using DeadSpace.Gameplay.Level;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.App
{
    /// <summary>A checkpoint as a profile keeps it: the level's state and what Isaac had at that moment.</summary>
    [Serializable]
    public sealed class SavedCheckpoint
    {
        public CheckpointData Level = new();
        public PlayerStateData Player = new();

        public bool IsFor(int level) => Level != null && Level.Valid && Level.Level == level;
    }

    /// <summary>
    /// Checkpoints (LayerGameWorld::saveCheckpoint, SaveGame::saveCheckpoint). The game saves as each objective is
    /// completed (GameWorld::completeObjective) and on leaving a store or bench after spending there, with the save
    /// icon in the corner while it does; dying, or Continue from the profile, carries on from the last one.
    /// A checkpoint keeps where Isaac stood, his health and gear, every broadcast the level had sent (locks, doors
    /// and objectives follow from those) and the state of everything that changes: triggers fired, items taken,
    /// lockers and boxes opened, corpses fallen, scripts, waves and spawn zones done, gravity and air.
    /// Enemies still about are not kept, as in the original.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        private const string CheckpointSound = "deadspace/ui/checkpoint";

        // The last checkpoint of the level being played, and one waiting to be put back as the level is built.
        private SavedCheckpoint _checkpoint, _pendingCheckpoint;
        private int _objectivesDone;
        private bool _checkpointDue;
        // Something was bought at the store or bench now in use (it saves when left only then).
        private bool _boughtAtTerminal;

        /// <summary>The checkpoint to restore for the level about to be built, if any.</summary>
        private SavedCheckpoint PendingCheckpointFor(int level) =>
            _pendingCheckpoint != null && _pendingCheckpoint.IsFor(level) ? _pendingCheckpoint : null;

        /// <summary>Before the level's objects are built: the broadcasts it had seen.</summary>
        private void PrepareCheckpoint(LevelScripting scripting)
        {
            var pending = PendingCheckpointFor(_levelNumber);
            scripting.RestoredEvents = pending?.Level.Events;
            if (pending != null) scripting.PlayIntro = false;
        }

        /// <summary>After the level is built: everything put back as it was, and Isaac where he stood.</summary>
        private void ApplyCheckpoint()
        {
            var pending = PendingCheckpointFor(_levelNumber);
            _pendingCheckpoint = null;
            _objectivesDone = _scripting != null ? _scripting.Objectives.CompletedCount : 0;
            if (pending == null)
            {
                _checkpoint = null;
                return;
            }
            var data = pending.Level;
            var states = _scripting.CheckpointStates(_level);
            if (_encounters != null) states = states.Concat(_encounters.CheckpointStates());
            var stateList = states.ToList();
            var restored = data.Restore(stateList);
            foreach (var state in stateList)
            {
                if (state is Pickup pickup) pickup.RestoreOwnedWeapon();
                else if (state is CorpseCinematic corpse) corpse.RestoreBroadcast();
            }
            _scripting.Environment?.Set((EnvironmentFlags)data.Environment, true);
            if (data.HasPlayer)
            {
                _player.Teleport(data.Position, Quaternion.Euler(0f, data.Yaw, 0f));
                if (data.Health > 0f) _player.Health.SetHealth(data.Health);
            }
            _scripting.Objectives.Refresh();
            _objectivesDone = _scripting.Objectives.CompletedCount;
            _checkpoint = pending;
            _encounters?.ResumeInterrupted(data.Events);
            UnityEngine.Debug.Log($"[Checkpoint] Restored {restored} object states and {data.Events.Count} broadcasts in level {_levelNumber + 1}");
        }

        /// <summary>A new objective came up: completing the last one is a checkpoint (done next frame, once the level has settled).</summary>
        private void WatchObjectivesForCheckpoints()
        {
            if (_scripting == null) return;
            var done = _scripting.Objectives.CompletedCount;
            if (done <= _objectivesDone) return;
            _objectivesDone = done;
            _checkpointDue = true;
        }

        private void UpdateCheckpoints()
        {
            if (!_checkpointDue || _player == null || _player.Health.IsDead || _changingLevel || _menu != null) return;
            _checkpointDue = false;
            SaveCheckpoint();
        }

        /// <summary>Saves the game as it stands into the profile (and keeps it for a restart after dying).</summary>
        private void SaveCheckpoint()
        {
            if (_scripting == null || _player == null || _player.Health.IsDead || InTestMap) return;
            var data = new CheckpointData
            {
                Valid = true,
                Level = _levelNumber,
                Events = _scripting.Events.Sent.ToList(),
                Position = _player.transform.position,
                Yaw = _player.transform.eulerAngles.y,
                Health = _player.Health.Health,
                Environment = (int)(_scripting.Environment != null ? _scripting.Environment.Flags : EnvironmentFlags.None),
                HasPlayer = true,
            };
            foreach (var state in _scripting.CheckpointStates(_level)) data.Add(state);
            if (_encounters != null)
                foreach (var state in _encounters.CheckpointStates()) data.Add(state);
            _checkpoint = new SavedCheckpoint { Level = data, Player = PlayerState.Capture(_player).ToData() };
            if (_profile >= 0 && _save != null)
            {
                _save.Used = true;
                _save.Level = _levelNumber;
                _save.Checkpoint = _checkpoint;
                ProfileSaves.Save(_profile, _save);
            }
            _hud.ShowCheckpoint();
            _sounds?.PlayUI(CheckpointSound);
        }

        /// <summary>Dying: back to the last checkpoint of this level (or its start).</summary>
        private DeadSpace.UI.Screens.DeathScreen _deathScreen;

        /// <summary>
        /// After Isaac's death clip and camera (LayerGameWorld state 4): "You are dead. Continue?" Yes goes back to the
        /// last checkpoint, No to the main menu.
        /// </summary>
        private System.Collections.IEnumerator ShowDeathScreen()
        {
            var player = _player;
            yield return new WaitForSeconds(RestartDelay);
            if (player == null || player != _player || _changingLevel || InSurvival || InTestMap) yield break;
            _menu?.Close();
            _hud.Root.style.display = DisplayStyle.None;
            OpenMenu(_deathScreen, pauseWorld: false);
        }

        private void RestartFromCheckpoint(float delay = RestartDelay)
        {
            _pendingCheckpoint = _checkpoint != null && _checkpoint.IsFor(_levelNumber) ? _checkpoint : null;
            if (!_changingLevel) StartCoroutine(ChangeLevel(_levelNumber, delay));
        }
    }
}
