using System;
using System.IO;
using DeadSpace.Core;
using UnityEngine;

namespace DeadSpace.App
{
    /// <summary>
    /// One profile's saved game (SaveGame): where the game stands (the level it resumes at and what Isaac carries
    /// into it), the time played, and whether the game has been finished, which offers New Game+ with
    /// everything kept. Saved as each level starts (SaveGame::markLevelEnd); the original's checkpoints inside a
    /// level aren't kept yet.
    /// </summary>
    [Serializable]
    public sealed class ProfileSave
    {
        public bool Used;
        public int Level;
        public float PlaySeconds;
        /// <summary>
        /// The game has been beaten in this profile (SaveGame "gameCompleted", which a New Game+ keeps: the profile
        /// card says NEW GAME+ from then on).
        /// </summary>
        public bool Completed;
        /// <summary>The game is at its end: playing the profile again starts a New Game+.</summary>
        public bool Finished;
        public bool Plus;
        /// <summary>The game's difficulty (SaveGame::Difficulty: 0 Normal, 1 Hard, 2 Easy, 3 Nightmare).</summary>
        public int Difficulty;
        public bool HasPlayer;
        public PlayerStateData Player = new();
        /// <summary>The ripper, line gun or corer has been fired in this game (SaveGame "nonPlasmaCutterUsed").</summary>
        public bool NonPlasmaCutterUsed;
        /// <summary>The first power node's tutorial has been shown (GameObjectPlayable tutorial flag 0x8000).</summary>
        public bool NodeTutorialSeen;
        /// <summary>Kinesis has been used (tutorial flag 4): its touch tutorial closes as soon as it has opened.</summary>
        public bool KinesisUsed;
        /// <summary>The last checkpoint in <see cref="Level"/> (SaveGame::saveCheckpoint), if there has been one.</summary>
        public SavedCheckpoint Checkpoint = new();

        public PlayerState PlayerState => HasPlayer ? PlayerState.FromData(Player) : null;
    }

    /// <summary>The three profiles of the profile select screen, each a file under the game's data folder.</summary>
    public static class ProfileSaves
    {
        public const int Count = 3;

        private static JsonFileStore<ProfileSave> Store(int profile) => new($"profile{profile + 1}.json");

        public static ProfileSave Load(int profile)
        {
            var save = Store(profile).Load();
            // Saves from before Finished: a New Game+ used to clear Completed, so a completed game that isn't a
            // plus one is one at its end.
            if (save.Completed && !save.Plus) save.Finished = true;
            return save;
        }

        public static void Save(int profile, ProfileSave save)
        {
            try
            {
                Store(profile).Save(save);
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning($"[ProfileSaves] Profile {profile + 1} could not be saved. {e.Message}");
            }
        }

        public static void Delete(int profile)
        {
            var path = Store(profile).FilePath;
            if (File.Exists(path)) File.Delete(path);
        }

        /// <summary>Whether any profile has a game in it (with none, the game opens straight into a new one).</summary>
        public static bool AnyUsed()
        {
            for (var i = 0; i < Count; i++)
                if (Load(i).Used) return true;
            return false;
        }
    }
}
