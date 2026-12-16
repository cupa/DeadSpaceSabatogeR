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

        public JsonFileStore(string fileName)
        {
            _path = Path.Combine(Application.persistentDataPath, fileName);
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
