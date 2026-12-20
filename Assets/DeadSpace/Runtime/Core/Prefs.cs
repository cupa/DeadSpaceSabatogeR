using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace DeadSpace.Core
{
    /// <summary>
    /// The game's stored settings (options, key bindings, DLC claims, Survival bests, volume). Started normally they are
    /// Unity's PlayerPrefs, exactly as before. Started with a data folder (<see cref="DataFolder"/>, RecompLauncher's
    /// <c>{data}</c>) they are also kept in <c>settings.ini</c> there, under [Settings], one <c>key=value</c> a line, which
    /// the launcher's settings screen edits before each start: that file wins. A key the file doesn't have yet is taken
    /// from PlayerPrefs and written in, so every existing setting carries over. Writes go to both, so starting the
    /// game the usual way afterwards still finds the latest settings.
    /// INI keys are the PlayerPrefs keys without "DeadSpace." and with dots as underscores
    /// ("DeadSpace.MusicLevel" is Settings/MusicLevel, "DeadSpace.Dlc.Attack" is Settings/Dlc_Attack).
    /// </summary>
    public static class Prefs
    {
        public const string Section = "Settings";
        public const string FileName = "settings.ini";
        private const string KeyPrefix = "DeadSpace.";

        private static Dictionary<string, string> _values;
        private static bool _dirty;
        private static string _path;

        private static bool UseFile => DataFolder.IsLauncher;

        public static int GetInt(string key, int fallback = 0)
        {
            if (!UseFile) return PlayerPrefs.GetInt(key, fallback);
            if (TryRead(key, out var text) && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)) return value;
            if (text == null && PlayerPrefs.HasKey(key)) return Import(key, PlayerPrefs.GetInt(key, fallback).ToString(CultureInfo.InvariantCulture), fallback);
            return fallback;
        }

        public static float GetFloat(string key, float fallback = 0f)
        {
            if (!UseFile) return PlayerPrefs.GetFloat(key, fallback);
            if (TryRead(key, out var text) && float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) return value;
            if (text == null && PlayerPrefs.HasKey(key))
            {
                var old = PlayerPrefs.GetFloat(key, fallback);
                Store(key, old.ToString("R", CultureInfo.InvariantCulture));
                return old;
            }
            return fallback;
        }

        public static string GetString(string key, string fallback = "")
        {
            if (!UseFile) return PlayerPrefs.GetString(key, fallback);
            if (TryRead(key, out var text)) return text;
            if (PlayerPrefs.HasKey(key))
            {
                var old = PlayerPrefs.GetString(key, fallback);
                Store(key, old);
                return old;
            }
            return fallback;
        }

        public static bool HasKey(string key) => UseFile ? TryRead(key, out _) || PlayerPrefs.HasKey(key) : PlayerPrefs.HasKey(key);

        public static void SetInt(string key, int value)
        {
            PlayerPrefs.SetInt(key, value);
            if (UseFile) Store(key, value.ToString(CultureInfo.InvariantCulture));
        }

        public static void SetFloat(string key, float value)
        {
            PlayerPrefs.SetFloat(key, value);
            if (UseFile) Store(key, value.ToString("R", CultureInfo.InvariantCulture));
        }

        public static void SetString(string key, string value)
        {
            PlayerPrefs.SetString(key, value ?? string.Empty);
            if (UseFile) Store(key, value ?? string.Empty);
        }

        public static void DeleteKey(string key)
        {
            PlayerPrefs.DeleteKey(key);
            if (!UseFile) return;
            Load();
            if (_values.Remove(IniKey(key))) _dirty = true;
        }

        /// <summary>Forgets the loaded file (writing out what changed first), for a new data folder.</summary>
        public static void Reset()
        {
            Flush();
            if (_values != null) Application.quitting -= Flush;
            _values = null;
            _path = null;
            _dirty = false;
        }

        /// <summary>Writes what changed: PlayerPrefs, and settings.ini when there is a data folder.</summary>
        public static void Save()
        {
            PlayerPrefs.Save();
            if (UseFile) Flush();
        }

        // ---- the file ----

        private static int Import(string key, string text, int fallback)
        {
            Store(key, text);
            return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;
        }

        private static bool TryRead(string key, out string text)
        {
            Load();
            return _values.TryGetValue(IniKey(key), out text);
        }

        private static void Store(string key, string text)
        {
            Load();
            var ini = IniKey(key);
            if (_values.TryGetValue(ini, out var old) && old == text) return;
            _values[ini] = text;
            _dirty = true;
        }

        /// <summary>"DeadSpace.Dlc.Attack" -> "Dlc_Attack": the launcher reads a dot as nothing special, but plain names are safest.</summary>
        public static string IniKey(string key)
        {
            if (key == null) return string.Empty;
            if (key.StartsWith(KeyPrefix, StringComparison.Ordinal)) key = key.Substring(KeyPrefix.Length);
            return key.Replace('.', '_');
        }

        private static void Load()
        {
            if (_values != null) return;
            _values = new Dictionary<string, string>(StringComparer.Ordinal);
            _path = Path.Combine(DataFolder.LauncherFolder, FileName);
            // Changes are written on Save; whatever is left (settings carried over from PlayerPrefs) goes on quit.
            Application.quitting += Flush;
            if (!File.Exists(_path)) return;
            try
            {
                var section = string.Empty;
                foreach (var raw in File.ReadAllLines(_path))
                {
                    var line = raw.Trim();
                    if (line.Length == 0 || line[0] == ';' || line[0] == '#') continue;
                    if (line[0] == '[' && line.EndsWith("]", StringComparison.Ordinal))
                    {
                        section = line.Substring(1, line.Length - 2).Trim();
                        continue;
                    }
                    var equals = line.IndexOf('=');
                    if (equals <= 0) continue;
                    // Keys outside [Settings] (none are written there) are ignored rather than mixed in.
                    if (section.Length > 0 && !string.Equals(section, Section, StringComparison.OrdinalIgnoreCase)) continue;
                    _values[line.Substring(0, equals).Trim()] = Unescape(line.Substring(equals + 1).Trim());
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Prefs] Couldn't read {_path} ({e.Message}); using the stored settings.");
                _values.Clear();
            }
        }

        private static void Flush()
        {
            if (!_dirty || _values == null || _path == null) return;
            try
            {
                // Keep the lines and comments the launcher or the player wrote; change values in place, add new keys at
                // the end of [Settings].
                var lines = File.Exists(_path) ? new List<string>(File.ReadAllLines(_path)) : new List<string>
                {
                    "; Dead Space SabatogeR settings. RecompLauncher's settings screen edits these; the game reads them at start.",
                    "[" + Section + "]",
                };
                var written = new HashSet<string>(StringComparer.Ordinal);
                var section = string.Empty;
                var sectionEnd = -1;
                for (var i = 0; i < lines.Count; i++)
                {
                    var line = lines[i].Trim();
                    if (line.StartsWith("[", StringComparison.Ordinal) && line.EndsWith("]", StringComparison.Ordinal))
                    {
                        section = line.Substring(1, line.Length - 2).Trim();
                        if (string.Equals(section, Section, StringComparison.OrdinalIgnoreCase)) sectionEnd = i + 1;
                        continue;
                    }
                    if (!string.Equals(section, Section, StringComparison.OrdinalIgnoreCase)) continue;
                    var equals = line.IndexOf('=');
                    if (equals > 0)
                    {
                        var key = line.Substring(0, equals).Trim();
                        if (_values.TryGetValue(key, out var value))
                        {
                            lines[i] = key + "=" + Escape(value);
                            written.Add(key);
                        }
                        else
                        {
                            // Deleted.
                            lines.RemoveAt(i--);
                            continue;
                        }
                    }
                    sectionEnd = i + 1;
                }
                if (sectionEnd < 0)
                {
                    lines.Add("[" + Section + "]");
                    sectionEnd = lines.Count;
                }
                var add = new List<string>();
                foreach (var pair in _values)
                    if (!written.Contains(pair.Key)) add.Add(pair.Key + "=" + Escape(pair.Value));
                lines.InsertRange(sectionEnd, add);

                var tmp = _path + ".tmp";
                File.WriteAllText(tmp, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
                if (File.Exists(_path)) File.Replace(tmp, _path, null);
                else File.Move(tmp, _path);
                _dirty = false;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Prefs] Couldn't write {_path}: {e.Message}");
            }
        }

        // One value a line: line breaks (none of the settings has them, but key bindings are JSON) are written as \n.
        private static string Escape(string value) => value.Replace("\\", "\\\\").Replace("\r", "").Replace("\n", "\\n");

        private static string Unescape(string value)
        {
            if (value.IndexOf('\\') < 0) return value;
            var text = new StringBuilder(value.Length);
            for (var i = 0; i < value.Length; i++)
            {
                if (value[i] == '\\' && i + 1 < value.Length)
                {
                    var next = value[++i];
                    text.Append(next == 'n' ? '\n' : next);
                }
                else text.Append(value[i]);
            }
            return text.ToString();
        }
    }
}
