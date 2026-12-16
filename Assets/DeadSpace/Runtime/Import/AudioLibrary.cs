using System;
using System.Collections.Generic;
using DeadSpace.DataSource;
using DeadSpace.Formats.Audio;
using UnityEngine;

namespace DeadSpace.Import
{
    /// <summary>
    /// Turns the game's EA audio streams (.sps) into AudioClips, cached by path. Short sounds are decoded once into
    /// the clip; long ones (music, ambience) are streamed: Unity pulls samples from the decoder as it plays, so
    /// only the compressed data stays in memory. A looping stream repeats from its loop start (the SNR header's):
    /// Unity loops whole clips, so the clip of such a sound begins there, leaving out the few samples before it
    /// (at most 0.15 s, on the corer's drone; under 20 ms on the rest).
    /// </summary>
    public sealed class AudioLibrary : IDisposable
    {
        /// <summary>Sounds at least this long are streamed instead of decoded up front.</summary>
        public const float StreamThresholdSeconds = 10f;

        private readonly IGameFileSystem _files;
        private readonly Dictionary<string, AudioClip> _clips = new(StringComparer.Ordinal);
        private readonly HashSet<string> _looping = new(StringComparer.Ordinal);
        // A streamed clip has one feed, so Unity plays it on one source at a time: starting it on a second voice
        // stops the first. Each voice gets a clip of its own from these (05_tube_01's two gondolas share a loop, and
        // each restarted it every frame as the other took it: a buzz for the whole ride).
        private readonly Dictionary<string, Func<AudioClip>> _streamed = new(StringComparer.Ordinal);
        private readonly Dictionary<(string, int), AudioClip> _voiceClips = new();
        private SoundBank _bank;

        public AudioLibrary(IGameFileSystem files) => _files = files;

        private readonly Dictionary<string, FsbBank> _fsbBanks = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The sound event table, loaded on first use: the Android release's, with the iOS release's FMOD events it
        /// lacks added (all of them when only the iOS release was given).
        /// </summary>
        public SoundBank Bank => _bank ??= LoadBank();

        private SoundBank LoadBank()
        {
            var android = _files.Exists(SoundBank.Path) ? new SoundBank(_files.ReadAllBytes(SoundBank.Path)) : null;
            FmodEventProject fmod = null;
            if (_files.Exists(FmodEventProject.EventFilePath) && _files.Exists(FmodEventProject.ListingPath))
            {
                try
                {
                    fmod = new FmodEventProject(_files.ReadAllBytes(FmodEventProject.EventFilePath),
                        System.Text.Encoding.UTF8.GetString(_files.ReadAllBytes(FmodEventProject.ListingPath)));
                }
                catch (FormatException e)
                {
                    Debug.LogWarning($"[AudioLibrary] iOS sound events unreadable: {e.Message}");
                }
            }
            return fmod == null && android != null ? android : SoundBank.WithFmodEvents(android, fmod);
        }

        /// <summary>The clip for a stream file such as "sounds/music/01_Dead_Space_Theme.sps", or null if missing.</summary>
        public AudioClip Get(string spsPath)
        {
            if (_clips.TryGetValue(spsPath, out var clip)) return clip;
            if (spsPath.StartsWith(SoundBank.FsbScheme, StringComparison.Ordinal) ||
                spsPath.StartsWith(SoundBank.FsbNameScheme, StringComparison.Ordinal))
                return _clips[spsPath] = GetFsb(spsPath);
            if (!_files.Exists(spsPath))
            {
                Debug.LogWarning($"Sound '{spsPath}' not found.");
                return _clips[spsPath] = null;
            }

            var stream = new SnsStream(_files.ReadAllBytes(spsPath));
            if (stream.Header.Loops) _looping.Add(spsPath);
            var start = stream.Header.Loops ? Mathf.Clamp(stream.Header.LoopStartSample, 0, stream.SampleCount - 1) : 0;
            var name = System.IO.Path.GetFileNameWithoutExtension(spsPath);
            if (stream.SampleCount - start < StreamThresholdSeconds * stream.SampleRate)
                return _clips[spsPath] = CreateDecoded(name, stream, start);
            _streamed[spsPath] = () => CreateStreamed(name, stream, start);
            clip = _streamed[spsPath]();
            return _clips[spsPath] = clip;
        }

        /// <summary>
        /// The clip for <paramref name="spsPath"/> as voice <paramref name="voice"/> plays it: the shared clip, or for
        /// a streamed sound one with its own feed, so two voices can play it at once.
        /// </summary>
        public AudioClip Get(string spsPath, int voice)
        {
            var clip = Get(spsPath);
            if (clip == null || !_streamed.TryGetValue(spsPath, out var create)) return clip;
            if (_voiceClips.TryGetValue((spsPath, voice), out var own)) return own;
            return _voiceClips[(spsPath, voice)] = create();
        }

        /// <summary>Whether the stream is authored to loop (known once its clip has been loaded with <see cref="Get"/>).</summary>
        public bool Loops(string spsPath) => _looping.Contains(spsPath);

        /// <summary>A clip for a sound event, picking one of its variations at random.</summary>
        public AudioClip GetEvent(string eventName, System.Random random = null)
        {
            if (!Bank.TryGet(eventName, out var sound) || sound.Files.Count == 0) return null;
            var index = sound.Files.Count == 1 ? 0 : (random?.Next(sound.Files.Count) ?? UnityEngine.Random.Range(0, sound.Files.Count));
            return Get(sound.Files[index]);
        }

        /// <summary>A wave of an iOS FMOD bank ("fsb:weapons/41" or "fsbname:music/Combat_01").</summary>
        private AudioClip GetFsb(string path)
        {
            var byName = path.StartsWith(SoundBank.FsbNameScheme, StringComparison.Ordinal);
            var rest = path.Substring(byName ? SoundBank.FsbNameScheme.Length : SoundBank.FsbScheme.Length);
            var slash = rest.IndexOf('/');
            if (slash <= 0) return null;
            var bank = LoadFsb(rest.Substring(0, slash));
            if (bank == null) return null;
            var key = rest.Substring(slash + 1);
            var index = byName ? bank.IndexOf(key) : int.TryParse(key, out var i) ? i : -1;
            if (index < 0 || index >= bank.Samples.Count)
            {
                Debug.LogWarning($"Sound '{path}' not found.");
                return null;
            }
            var sample = bank.Samples[index];
            if (FmodSoundRules.Loops(sample.Name)) _looping.Add(path);
            if (sample.Seconds >= StreamThresholdSeconds)
            {
                AudioClip Create()
                {
                    var position = 0;
                    return AudioClip.Create(sample.Name, sample.SampleCount, sample.Channels, sample.SampleRate, stream: true,
                        data =>
                        {
                            var read = bank.Read(index, position, data);
                            position += read;
                            if (read * sample.Channels < data.Length) Array.Clear(data, read * sample.Channels, data.Length - read * sample.Channels);
                        },
                        p => position = p);
                }
                _streamed[path] = Create;
                return Create();
            }
            var samples = new float[sample.SampleCount * sample.Channels];
            bank.Read(index, 0, samples);
            var clip = AudioClip.Create(sample.Name, sample.SampleCount, sample.Channels, sample.SampleRate, stream: false);
            clip.SetData(samples, 0);
            return clip;
        }

        private FsbBank LoadFsb(string bank)
        {
            if (_fsbBanks.TryGetValue(bank, out var loaded)) return loaded;
            var file = "sounds/" + bank + ".fsb";
            try
            {
                loaded = _files.Exists(file) ? new FsbBank(_files.ReadAllBytes(file)) : null;
            }
            catch (FormatException e)
            {
                Debug.LogWarning($"[AudioLibrary] {file}: {e.Message}");
                loaded = null;
            }
            return _fsbBanks[bank] = loaded;
        }

        /// <summary>The stream from sample <paramref name="start"/> on, decoded into the clip.</summary>
        private static AudioClip CreateDecoded(string name, SnsStream stream, int start)
        {
            var length = stream.SampleCount - start;
            var samples = new float[length * stream.Channels];
            stream.Read(start, samples);
            var clip = AudioClip.Create(name, length, stream.Channels, stream.SampleRate, stream: false);
            clip.SetData(samples, 0);
            return clip;
        }

        private static AudioClip CreateStreamed(string name, SnsStream stream, int start)
        {
            var reader = new StreamFeed(stream, start);
            return AudioClip.Create(name, stream.SampleCount - start, stream.Channels, stream.SampleRate, stream: true,
                reader.Read, reader.SetPosition);
        }

        public void Dispose()
        {
            // Immediately, not deferred to the end of the frame: when play mode ends there may be no next frame
            // before the domain reload, and a streamed clip left behind keeps its callback registered.
            foreach (var clip in _clips.Values)
                if (clip != null) UnityEngine.Object.DestroyImmediate(clip);
            _clips.Clear();
            foreach (var clip in _voiceClips.Values)
                if (clip != null) UnityEngine.Object.DestroyImmediate(clip);
            _voiceClips.Clear();
            _streamed.Clear();
            _fsbBanks.Clear();
        }

        /// <summary>Feeds Unity's streaming callbacks from a decoder, tracking the play position.</summary>
        private sealed class StreamFeed
        {
            private readonly SnsStream _stream;
            private readonly int _start;
            private int _position;

            /// <param name="start">The stream sample the clip's first sample is.</param>
            public StreamFeed(SnsStream stream, int start)
            {
                _stream = stream;
                _start = start;
                _position = start;
            }

            public void Read(float[] data)
            {
                var read = _stream.Read(_position, data);
                _position += read;
            }

            public void SetPosition(int position) => _position = _start + position;
        }
    }
}
