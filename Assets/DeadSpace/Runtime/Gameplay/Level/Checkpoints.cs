using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using DeadSpace.World;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// Something in a level whose state a checkpoint keeps (the original's actor records, SaveGame::getActorRecord /
    /// GameObject::initPostCheckpoint): a pickup taken, a locker opened, a box broken, a trigger fired, a script done.
    /// The key names it the same way every time the level is built.
    /// </summary>
    public interface ICheckpointState
    {
        string CheckpointKey { get; }

        /// <summary>Its state now, or null when it is as the level starts (nothing to keep).</summary>
        string SaveState();

        /// <summary>Puts it back as saved, quietly: no sounds, scenes or broadcasts.</summary>
        void RestoreState(string state);
    }

    /// <summary>Keys for level objects: their path from the level root, with sibling indices to tell twins apart.</summary>
    public static class CheckpointKeys
    {
        private static readonly StringBuilder Path = new();
        private static readonly ConditionalWeakTable<Transform, string> ScenePaths = new();
        private static readonly Regex SiblingIndex = new(@"\.[0-9]+(?=/|#)");

        /// <summary>Freezes the authored paths before gameplay can remove or reparent actors.</summary>
        public static void Capture(ActorDefinition[] actors)
        {
            foreach (var actor in actors) ScenePaths.GetValue(actor.transform, BuildPath);
        }

        public static string Of(Transform actor, string kind) =>
            (ScenePaths.TryGetValue(actor, out var path) ? path : BuildPath(actor)) + "#" + kind;

        internal static string WithoutSiblingIndices(string key) => SiblingIndex.Replace(key, string.Empty);

        private static string BuildPath(Transform actor)
        {
            Path.Clear();
            Append(actor);
            return Path.ToString();
        }

        private static void Append(Transform t)
        {
            // The level root (no parent, or the level's own root object) ends the path.
            if (t.parent == null) return;
            if (t.parent.parent != null) Append(t.parent);
            Path.Append('/').Append(t.name).Append('.').Append(t.GetSiblingIndex());
        }
    }

    /// <summary>A checkpoint as written into a profile's save (SaveGame::saveCheckpoint).</summary>
    [Serializable]
    public sealed class CheckpointData
    {
        public bool Valid;
        /// <summary>The level it belongs to (index into the level list).</summary>
        public int Level;
        /// <summary>Every broadcast the level had sent: locks, objectives and doors follow from these.</summary>
        public List<string> Events = new();
        public List<string> Keys = new();
        public List<string> States = new();
        public Vector3 Position;
        public float Yaw;
        public float Health;
        public int Environment;
        public bool HasPlayer;

        public void Add(ICheckpointState state)
        {
            var saved = state?.SaveState();
            if (saved == null) return;
            Keys.Add(state.CheckpointKey);
            States.Add(saved);
        }

        /// <summary>Restores every saved state among <paramref name="states"/>.</summary>
        public int Restore(IEnumerable<ICheckpointState> states)
        {
            var byKey = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 0; i < Mathf.Min(Keys.Count, States.Count); i++) byKey[Keys[i]] = States[i];
            // Older saves took sibling indices from the running scene. Recover a shifted key only
            // when its path identifies a single actor of that kind in both the save and this level.
            var legacy = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var entry in byKey)
            {
                var path = CheckpointKeys.WithoutSiblingIndices(entry.Key);
                if (!legacy.TryAdd(path, entry.Value)) legacy[path] = null;
            }

            var live = new List<(ICheckpointState State, string Key, string Path)>();
            var paths = new HashSet<string>(StringComparer.Ordinal);
            var duplicates = new HashSet<string>(StringComparer.Ordinal);
            foreach (var state in states)
            {
                if (state == null) continue;
                var key = state.CheckpointKey;
                if (string.IsNullOrEmpty(key)) continue;
                var path = CheckpointKeys.WithoutSiblingIndices(key);
                live.Add((state, key, path));
                if (!paths.Add(path)) duplicates.Add(path);
            }

            var restored = 0;
            foreach (var (state, key, path) in live)
            {
                if (!byKey.TryGetValue(key, out var saved) &&
                    (duplicates.Contains(path) || !legacy.TryGetValue(path, out saved) || saved == null)) continue;
                try
                {
                    state.RestoreState(saved);
                    restored++;
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                }
            }
            return restored;
        }
    }
}
