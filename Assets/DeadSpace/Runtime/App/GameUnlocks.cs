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
        }

        private readonly JsonFileStore<Data> _store = new("unlocks.json");
        private readonly Data _data;

        public GameUnlocks() => _data = _store.Load();

        public bool HardUnlocked => _data.HardUnlocked;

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
