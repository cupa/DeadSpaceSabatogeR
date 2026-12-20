using System;
using System.IO;
using UnityEngine;

namespace DeadSpace.Core
{
    /// <summary>
    /// Loads and saves a serializable settings object as JSON under Application.persistentDataPath.
    /// Each module owns its own settings type and file name, so settings stay decoupled.
    /// </summary>
    public sealed class JsonFileStore<T> where T : class, new()
    {
        private readonly string _path;

        /// <param name="playerSave">
        /// A save (profiles, achievements, unlocks): kept in the launcher's data folder when there is one
        /// (<see cref="DataFolder.Saves"/>), so it is backed up. Off for files about this PC only (where the game copy is).
        /// </param>
        public JsonFileStore(string fileName, bool playerSave = true)
        {
            _path = Path.Combine(playerSave ? DataFolder.Saves : Application.persistentDataPath, fileName);
        }

        public string FilePath => _path;

        public T Load()
        {
            try
            {
                if (File.Exists(_path))
                    return JsonUtility.FromJson<T>(File.ReadAllText(_path)) ?? new T();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Settings file '{_path}' could not be read, using defaults. {e.Message}");
            }
            return new T();
        }

        public void Save(T value)
        {
            // Write to a temp file first so a crash mid-write never corrupts existing settings.
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonUtility.ToJson(value, prettyPrint: true));
            if (File.Exists(_path)) File.Replace(tmp, _path, null);
            else File.Move(tmp, _path);
        }
    }
}
