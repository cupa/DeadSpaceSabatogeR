using System;
using DeadSpace.Core;

namespace DeadSpace.App
{
    /// <summary>
    /// What finishing the game opens up for every profile (the original's Settings "hard_unlocked",
    /// "notified_hard_unlocked", "plus_unlocked"): Hard (and Nightmare) on the difficulty screens, and New Game+.
    /// Each is announced once on the main menu (LayerMainMenu states 5 and 6).
    /// </summary>
    public sealed class GameUnlocks
    {
        [Serializable]
        private sealed class Data
        {
            public bool HardUnlocked;
            public bool HardNotified;
            /// <summary>New Game+ was just unlocked and not yet announced; the difficulty it was earned on.</summary>
            public bool PlusToAnnounce;
            public int PlusDifficulty;
            /// <summary>The difficulty screen's Unlock All was used (the port's own; finishing the game is separate).</summary>
            public bool UnlockedByButton;
        }

        private readonly JsonFileStore<Data> _store = new("unlocks.json");
        private readonly Data _data;

        public GameUnlocks() => _data = _store.Load();

        public bool HardUnlocked => _data.HardUnlocked;

        /// <summary>Hard and Nightmare are on the difficulty screen: earned by finishing the game, or unlocked by the button.</summary>
        public bool AllDifficulties => _data.HardUnlocked || _data.UnlockedByButton;

        /// <summary>
        /// The difficulty screen's button: "Unlock All" while some are locked and it hasn't been used, "Reset Unlock"
        /// once it has. Null (no button) when finishing the game unlocked them, as there is nothing to undo.
        /// </summary>
        public string UnlockButtonKey => _data.HardUnlocked ? null : _data.UnlockedByButton ? "RESET_UNLOCK" : "UNLOCK_ALL";

        /// <summary>The button was pressed (and confirmed): it unlocks, or undoes its own unlock.</summary>
        public void ToggleButtonUnlock()
        {
            if (_data.HardUnlocked) return;
            _data.UnlockedByButton = !_data.UnlockedByButton;
            Save();
        }

        /// <summary>
        /// The last level was finished (LayerGameWorld at the end of the game): Hard opens, and a first finish
        /// of this game (not already a New Game+) offers New Game+.
        /// </summary>
        public void GameFinished(bool wasPlusGame, int difficulty)
        {
            _data.HardUnlocked = true;
            if (!wasPlusGame)
            {
                _data.PlusToAnnounce = true;
                _data.PlusDifficulty = difficulty;
            }
            Save();
        }

        /// <summary>The notice to show on reaching the main menu (UNLOCK_HARD_TEXT, then UNLOCK_NEWGAME+_*), or null.</summary>
        public string TakeNotice()
        {
            if (_data.HardUnlocked && !_data.HardNotified)
            {
                _data.HardNotified = true;
                Save();
                return "UNLOCK_HARD_TEXT";
            }
            if (_data.PlusToAnnounce)
            {
                _data.PlusToAnnounce = false;
                Save();
                var name = (Gameplay.Difficulty)_data.PlusDifficulty switch
                {
                    Gameplay.Difficulty.Easy => "EASY",
                    Gameplay.Difficulty.Hard => "HARD",
                    Gameplay.Difficulty.Nightmare => "NIGHTMARE",
                    _ => "NORMAL",
                };
                return "UNLOCK_NEWGAME+_" + name;
            }
            return null;
        }

        private void Save()
        {
            try
            {
                _store.Save(_data);
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning($"[GameUnlocks] Not saved. {e.Message}");
            }
        }
    }
}
