using System;
using System.Collections.Generic;
using System.Linq;
using DeadSpace.DataSource;
using DeadSpace.Formats.Audio;
using DeadSpace.Import;
using UnityEditor;
using UnityEngine;

namespace DeadSpace.Editor
{
    /// <summary>
    /// Development tool: lists every sound stream in the APK with the events that use it, and plays them in the
    /// editor through the same decoder and AudioClip import the game uses.
    /// </summary>
    public sealed class SoundBrowser : EditorWindow
    {
        private IGameFileSystem _files;
        private AudioLibrary _audio;
        private List<Entry> _entries;
        private string _filter = "";
        private Vector2 _scroll;
        private AudioSource _source;
        private string _playing;
        private string _error;

        [MenuItem("Dead Space/Debug/Sound Browser")]
        public static void Open() => GetWindow<SoundBrowser>("Sound Browser");

        private void OnEnable() => Load();

        private void OnDisable()
        {
            if (_source != null) DestroyImmediate(_source.gameObject);
            _audio?.Dispose();
            _files?.Dispose();
            _audio = null;
            _files = null;
        }

        private void Load()
        {
            try
            {
                var apk = Environment.GetEnvironmentVariable("DEADSPACE_APK");
                if (string.IsNullOrEmpty(apk)) apk = new GameDataLocator().SavedApkPath;
                if (!ApkValidator.Validate(apk).IsValid) throw new InvalidOperationException("No valid APK configured (run the game once or set DEADSPACE_APK).");

                _files = new ApkFileSystem(apk);
                _audio = new AudioLibrary(_files);
                var events = _audio.Bank.Sounds
                    .SelectMany(s => s.Files.Select(f => (file: f, name: s.Name)))
                    .GroupBy(x => x.file)
                    .ToDictionary(g => g.Key, g => string.Join(", ", g.Select(x => x.name).Distinct()));

                _entries = _files.Enumerate("sounds/")
                    .Where(p => p.EndsWith(".sps", StringComparison.Ordinal))
                    .OrderBy(p => p, StringComparer.Ordinal)
                    .Select(p =>
                    {
                        var header = SnrHeader.Parse(_files.ReadAllBytes(p.Substring(0, p.Length - 4) + ".sph"));
                        return new Entry(p, header, events.TryGetValue(p, out var names) ? names : "");
                    })
                    .ToList();
                _error = null;
            }
            catch (Exception e)
            {
                _error = e.Message;
                _entries = new List<Entry>();
            }
        }

        private void OnGUI()
        {
            if (_error != null)
            {
                EditorGUILayout.HelpBox(_error, MessageType.Error);
                if (GUILayout.Button("Retry")) Load();
                return;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                _filter = EditorGUILayout.TextField("Filter", _filter);
                if (GUILayout.Button("Stop", GUILayout.Width(60))) Stop();
            }
            EditorGUILayout.LabelField(_playing != null ? $"Playing: {_playing}" : $"{_entries.Count} streams, {_audio.Bank.Sounds.Count} events");

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            foreach (var entry in _entries)
            {
                if (_filter.Length > 0 && entry.Path.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) < 0 &&
                    entry.Events.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) < 0) continue;

                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("▶", GUILayout.Width(28))) Play(entry.Path);
                    var seconds = entry.Header.SampleCount / (float)entry.Header.SampleRate;
                    GUILayout.Label($"{seconds,6:F1}s {(entry.Header.Channels == 2 ? "st" : "mo")}{(entry.Header.Loops ? " loop" : "")}", GUILayout.Width(110));
                    GUILayout.Label(entry.Path.Substring("sounds/".Length));
                    if (entry.Events.Length > 0) GUILayout.Label(entry.Events, EditorStyles.miniLabel);
                }
            }
            EditorGUILayout.EndScrollView();
        }

        private void Play(string path)
        {
            var clip = _audio.Get(path);
            if (clip == null) return;
            if (_source == null)
            {
                var go = new GameObject("SoundBrowser Preview") { hideFlags = HideFlags.HideAndDontSave };
                _source = go.AddComponent<AudioSource>();
                _source.spatialBlend = 0f;
            }
            _source.Stop();
            _source.clip = clip;
            _source.Play();
            _playing = path;
        }

        private void Stop()
        {
            if (_source != null) _source.Stop();
            _playing = null;
        }

        private readonly struct Entry
        {
            public readonly string Path;
            public readonly SnrHeader Header;
            public readonly string Events;

            public Entry(string path, SnrHeader header, string events)
            {
                Path = path;
                Header = header;
                Events = events;
            }
        }
    }
}
