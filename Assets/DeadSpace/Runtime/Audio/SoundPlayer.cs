using System;
using DeadSpace.Formats.Audio;
using DeadSpace.Import;
using UnityEngine;

namespace DeadSpace.Audio
{
    /// <summary>Identifies a playing sound so it can be stopped or followed; stale handles are ignored.</summary>
    public readonly struct SoundHandle
    {
        internal readonly int Voice;
        internal readonly int Generation;

        internal SoundHandle(int voice, int generation)
        {
            Voice = voice;
            Generation = generation;
        }

        public bool IsValid => Generation != 0;
    }

    /// <summary>
    /// Plays the game's sound events by name (e.g. "deadspace/plasma_cutter/fire") on a fixed pool of voices.
    /// World sounds are 3D with the event's min/max range (linear fall-off); type-2 events (voice lines, the suit's
    /// voice, cinematic audio) play in 2D on a single stream: like im::SoundManager::playSound, starting one stops
    /// the one before, so lines never talk over each other. A sound can follow a transform. When a sound ends and its event names a next sound, that plays
    /// on the same voice (e.g. reload_intro → reload_lever). Effects are limited to six at once, as in the original;
    /// one asked for while six are playing is dropped, unless it is a priority sound (the player's own actions),
    /// which takes over the effect farthest from the listener instead.
    /// Mix, as im::SoundManager with the default settings (Settings::resetSettingsNotBrightness: sound effects
    /// and speech 0.75, music 0.5): voice lines play at the effects category volume, effects at half of it, music
    /// at the music volume. Positional effects (mode 2) fall off with the inverse square of the distance beyond
    /// 5 m, down to 30 m (SoundEngine::Set3DPos); mode 1 sounds are only panned; mode 0 ones aren't positioned.
    /// No allocations after Initialize.
    /// </summary>
    public sealed class SoundPlayer : MonoBehaviour
    {
        /// <summary>Sound table "type" used for non-positional sounds (suit voice, objectives, UI).</summary>
        private const int TwoDimensionalType = 2;

        private AudioLibrary _library;
        private Voice[] _voices;
        private int _generation;
        private SoundHandle _stream;

        [Range(0, 1)] public float volume = 1f;

        // Default category volumes and im::SoundManager::playSound's scaling of them.
        private const float EffectsCategoryVolume = 0.75f;
        private const float MusicCategoryVolume = 0.5f;
        private const float VoiceVolume = EffectsCategoryVolume;
        private const float EffectVolume = EffectsCategoryVolume * 0.5f;
        private const float MusicVolume = MusicCategoryVolume;

        // A level's endless background loops (placed emitters) sit under everything else, and lower again while
        // someone speaks: four computer-screen loops in one 01_gov_03 room drowned out the radio dialog.
        private const float BackgroundGain = 0.5f, SpeechDuck = 0.35f, DuckPerSecond = 3f;
        private float _duck = 1f;

        // Set3DPos: full volume up to 5 m, then (5 / distance)^2, held from 30 m.
        private const float FalloffStart = 5f;
        private const float FalloffEnd = 30f;
        private const int PannedMode = 1;
        private AnimationCurve _inverseSquare;
        private AnimationCurve _flat;

        /// <summary>
        /// A sound event was played (not the follow-ups it chains to: like Hud::startSubtitle, which only the call that
        /// plays a line reaches, a chained part never starts subtitles of its own). For subtitles.
        /// </summary>
        public event Action<string, float, SoundHandle> Started;

        /// <summary>
        /// How far into <paramref name="eventName"/> the sound <paramref name="handle"/> has played, on the audio's
        /// own clock; null once it has stopped or moved on to a follow-up.
        /// </summary>
        public float? PlaybackSeconds(SoundHandle handle, string eventName)
        {
            if (!TryGetVoice(handle, out var index)) return null;
            var voice = _voices[index];
            if (voice.Sound == null || voice.Sound.Name != eventName || voice.Source == null || voice.Source.clip == null) return null;
            return voice.Source.time;
        }

        public void Initialize(AudioLibrary library, int voiceCount = 32)
        {
            _library = library;
            _voices = new Voice[voiceCount];
            for (var i = 0; i < voiceCount; i++)
            {
                var go = new GameObject("Voice " + i);
                go.transform.SetParent(transform, false);
                var source = go.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.dopplerLevel = 0f;
                source.rolloffMode = AudioRolloffMode.Custom;
                _voices[i] = new Voice { Source = source };
            }
            _inverseSquare = InverseSquareFalloff();
            _flat = AnimationCurve.Constant(0f, 1f, 1f);
        }

        private static AnimationCurve InverseSquareFalloff()
        {
            // Keys over the normalised distance (0..1 of FalloffEnd), with the curve's own slopes.
            float[] distances = { 0f, FalloffStart, 6f, 7.5f, 10f, 12.5f, 15f, 20f, 25f, FalloffEnd };
            var keys = new Keyframe[distances.Length];
            for (var i = 0; i < keys.Length; i++)
            {
                var d = distances[i];
                var gain = d <= FalloffStart ? 1f : FalloffStart * FalloffStart / (d * d);
                var slope = d <= FalloffStart ? 0f : -2f * FalloffStart * FalloffStart / (d * d * d) * FalloffEnd;
                keys[i] = new Keyframe(d / FalloffEnd, gain, slope, slope);
            }
            return new AnimationCurve(keys);
        }

        /// <summary>Plays an event at a world position. A priority sound is never dropped for lack of a voice.</summary>
        public SoundHandle Play(string eventName, Vector3 position, bool priority = false) =>
            StartVoice(eventName, position, null, false, priority: priority);

        /// <summary>
        /// A level's repeating background sound (a placed emitter that plays forever): it only takes a voice that is
        /// free, and gives it up to any other effect when all are busy. Four computer-screen loops in one 01_gov_03
        /// room held four of the six voices, and Isaac's own sounds were dropped.
        /// </summary>
        public SoundHandle PlayBackground(string eventName, Vector3 position)
        {
            var handle = StartVoice(eventName, position, null, false);
            if (TryGetVoice(handle, out var index))
            {
                _voices[index].Background = true;
                _voices[index].Source.volume = VolumeOf(false, false) * BackgroundGain * _duck;
            }
            return handle;
        }

        /// <summary>Plays an event that moves with <paramref name="follow"/> (e.g. an enemy's voice).</summary>
        public SoundHandle PlayAttached(string eventName, Transform follow, bool priority = false) =>
            follow != null ? StartVoice(eventName, follow.position, follow, false, priority: priority) : default;

        /// <summary>Plays an event without positioning (menus, suit voice).</summary>
        public SoundHandle Play2D(string eventName) => StartVoice(eventName, Vector3.zero, null, true);

        /// <summary>A menu sound: heard while the game is paused.</summary>
        public SoundHandle PlayUI(string eventName)
        {
            // Menu sounds don't wait for one of the six effect voices: behind a menu the paused game's sounds hold
            // them, and the menu's clicks were dropped.
            var handle = StartVoice(eventName, Vector3.zero, null, true, ui: true);
            if (TryGetVoice(handle, out var index)) _voices[index].Source.ignoreListenerPause = true;
            return handle;
        }

        /// <summary>The options' music level (0-1), applied to what is playing.</summary>
        public float MusicLevel
        {
            get => _musicLevel;
            set { _musicLevel = Mathf.Clamp01(value); Relevel(); }
        }

        /// <summary>The options' voice level (0-1): spoken lines, logs and the radio.</summary>
        public float VoiceLevel
        {
            get => _voiceLevel;
            set { _voiceLevel = Mathf.Clamp01(value); Relevel(); }
        }

        /// <summary>The options' sound effects level (0-1), applied to what is playing.</summary>
        public float EffectsLevel
        {
            get => _effectsLevel;
            set { _effectsLevel = Mathf.Clamp01(value); Relevel(); }
        }

        private float _musicLevel = 1f, _effectsLevel = 1f, _voiceLevel = 1f;

        private float VolumeOf(bool music, bool voiceLine) =>
            volume * (music ? MusicVolume * _musicLevel : voiceLine ? VoiceVolume * _voiceLevel : EffectVolume * _effectsLevel);

        private void Relevel()
        {
            if (_voices == null) return;
            foreach (var voice in _voices)
                if (voice.Active && voice.Sound != null)
                    voice.Source.volume = VolumeOf(voice.Music, voice.Sound.Type == TwoDimensionalType);
        }

        // ---- music: one track at a time (im::SoundManager::promptMusicCue / MusicManager) ----

        private string _levelMusic;
        private string _overrideMusic;
        private string _musicPlaying;
        private SoundHandle _music;

        /// <summary>
        /// The level's own music or ambience (an audio_cue emitter). Asking again for the track that is already on
        /// changes nothing, so several emitters of the same cue don't fight over it.
        /// </summary>
        public void SetLevelMusic(string cue)
        {
            _levelMusic = cue;
            if (_overrideMusic == null) PlayMusic(cue);
        }

        /// <summary>A script's music (a quarantine's combat music) over the level's, until <see cref="EndOverrideMusic"/>.</summary>
        public void StartOverrideMusic(string cue)
        {
            _overrideMusic = cue;
            PlayMusic(cue);
        }

        public void EndOverrideMusic()
        {
            _overrideMusic = null;
            PlayMusic(_levelMusic);
        }

        public void StopMusic()
        {
            Stop(_music);
            _musicPlaying = _levelMusic = _overrideMusic = null;
        }

        private void PlayMusic(string cue)
        {
            if (string.Equals(cue, _musicPlaying, StringComparison.OrdinalIgnoreCase) && IsPlaying(_music)) return;
            Stop(_music);
            _musicPlaying = cue;
            _music = string.IsNullOrEmpty(cue) || _musicHeld ? default : StartVoice(cue, Vector3.zero, null, true, music: true);
        }

        private bool _musicHeld;

        /// <summary>
        /// Holds the music back (the opening cinematic carries its own score): cues asked for meanwhile are kept,
        /// and the one wanted last starts when the hold ends.
        /// </summary>
        public void HoldMusic(bool held)
        {
            if (_musicHeld == held) return;
            _musicHeld = held;
            if (held) Stop(_music);
            else if (_musicPlaying != null) _music = StartVoice(_musicPlaying, Vector3.zero, null, true, music: true);
        }

        /// <summary>Tracks that end (the combat pieces) start again with another of their files.</summary>
        private void UpdateMusic()
        {
            if (_musicPlaying != null && !_musicHeld && !IsPlaying(_music))
                _music = StartVoice(_musicPlaying, Vector3.zero, null, true, music: true);
        }

        public bool IsPlaying(SoundHandle handle) => TryGetVoice(handle, out _);

        /// <summary>Whether the sound table has this event (a failed play may just mean no voice was free).</summary>
        /// <summary>Whether an event fades with distance and is dropped out of range (mode 2); panned ones (mode 1) aren't.</summary>
        public bool IsPositional(string eventName) =>
            _library != null && !string.IsNullOrEmpty(eventName) && _library.Bank.TryGet(eventName, out var sound) && sound.Mode == PositionalMode;

        public bool HasEvent(string eventName) =>
            _library != null && !string.IsNullOrEmpty(eventName) && _library.Bank.TryGet(eventName, out var sound) && sound.Files.Count > 0;

        /// <summary>Loads every variation of an event into the clip cache without playing it.</summary>
        public void Preload(string eventName)
        {
            if (_library == null || !_library.Bank.TryGet(eventName, out var sound)) return;
            foreach (var file in sound.Files) _library.Get(file);
        }

        public void Stop(SoundHandle handle)
        {
            if (!TryGetVoice(handle, out var index)) return;
            Release(index);
        }

        /// <summary>Stops the world's sound effects, leaving music, voice lines and menu sounds playing.</summary>
        public void StopEffects()
        {
            if (_voices == null) return;
            for (var i = 0; i < _voices.Length; i++)
                if (_voices[i].Active && _voices[i].Effect) Release(i);
        }

        public void StopAll()
        {
            _musicPlaying = _levelMusic = _overrideMusic = null;
            if (_voices == null) return;
            for (var i = 0; i < _voices.Length; i++) Release(i);
        }

        private SoundHandle StartVoice(string eventName, Vector3 position, Transform follow, bool force2D, bool music = false,
            bool priority = false, bool ui = false)
        {
            if (_library == null || string.IsNullOrEmpty(eventName)) return default;
            if (!_library.Bank.TryGet(eventName, out var sound) || sound.Files.Count == 0) return default;

            // Like im::SoundManager::playSound: effects share six voices and are dropped when those are busy;
            // positional ones (mode 2) out of their range aren't played at all. Voice lines and music have their own.
            var effect = !music && !ui && sound.Type != TwoDimensionalType;
            if (effect)
            {
                if (sound.Mode == PositionalMode && !force2D && OutOfRange(follow != null ? follow.position : position, sound.MaxRange)) return default;
                if (ActiveEffects() >= MaxEffects && !FreeBackgroundEffect() && !(priority && FreeFarthestEffect())) return default;
            }

            if (sound.Type == TwoDimensionalType) Stop(_stream);
            var index = FindVoice();
            if (index < 0) return default;
            if (!Begin(index, sound, position, follow, force2D, music, chained: false)) return default;
            _voices[index].Effect = effect;
            var handle = new SoundHandle(index, _voices[index].Generation);
            if (sound.Type == TwoDimensionalType) _stream = handle;
            return handle;
        }

        private bool Begin(int index, SoundDefinition sound, Vector3 position, Transform follow, bool force2D, bool music,
            bool chained)
        {
            var file = sound.Files[sound.Files.Count == 1 ? 0 : UnityEngine.Random.Range(0, sound.Files.Count)];
            var clip = _library.Get(file, index);
            if (clip == null) return false;

            ref var voice = ref _voices[index];
            var source = voice.Source;
            source.Stop();
            source.clip = clip;
            source.loop = _library.Loops(file);
            var voiceLine = sound.Type == TwoDimensionalType;
            source.volume = VolumeOf(music, voiceLine);
            source.ignoreListenerPause = false;

            var twoD = force2D || music || voiceLine || sound.Mode < PannedMode;
            source.spatialBlend = twoD ? 0f : 1f;
            if (!twoD)
            {
                var falloff = sound.Mode == PositionalMode;
                source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, falloff ? _inverseSquare : _flat);
                source.minDistance = 0.01f;
                source.maxDistance = falloff ? FalloffEnd : Mathf.Max(1f, sound.MaxRange);
            }
            source.transform.position = follow != null ? follow.position : position;
            source.Play();

            voice.Sound = sound;
            voice.Follow = follow;
            voice.Following = follow != null;
            voice.TwoD = force2D;
            voice.Music = music;
            voice.StartTime = Time.unscaledTime;
            if (!chained) voice.Generation = ++_generation == 0 ? ++_generation : _generation; // a chain keeps its handle
            if (!chained) voice.Background = false; // a chain keeps what it was
            voice.Active = true;
            if (!chained) Started?.Invoke(sound.Name, clip.length, new SoundHandle(index, voice.Generation));
            return true;
        }

        private void UpdateBackgroundLevel()
        {
            var speaking = false;
            foreach (var v in _voices)
                if (v.Active && v.Sound != null && v.Sound.Type == TwoDimensionalType && !v.Music) { speaking = true; break; }
            _duck = Mathf.MoveTowards(_duck, speaking ? SpeechDuck : 1f, DuckPerSecond * Time.unscaledDeltaTime);
            var level = VolumeOf(false, false) * BackgroundGain * _duck;
            foreach (var v in _voices)
                if (v.Active && v.Background) v.Source.volume = level;
        }

        private void Update()
        {
            // Paused sources report not playing: hold them all rather than taking them for finished.
            if (_voices == null || AudioListener.pause) return;
            UpdateMusic();
            UpdateBackgroundLevel();
            for (var i = 0; i < _voices.Length; i++)
            {
                ref var voice = ref _voices[i];
                if (!voice.Active) continue;

                if (voice.Following)
                {
                    if (voice.Follow == null)
                    {
                        // The owner is gone: let one-shots finish where they are, stop loops.
                        voice.Following = false;
                        if (voice.Source.loop) { Release(i); continue; }
                    }
                    else
                    {
                        voice.Source.transform.position = voice.Follow.position;
                    }
                }

                if (voice.Source.isPlaying) continue;

                // Finished: chain to the next sound if the event names one.
                var next = voice.Sound.NextSound;
                if (next.Length > 0 && _library.Bank.TryGet(next, out var nextSound) && nextSound.Files.Count > 0)
                {
                    var position = voice.Source.transform.position;
                    var follow = voice.Following ? voice.Follow : null;
                    if (Begin(i, nextSound, position, follow, voice.TwoD, voice.Music, chained: true)) continue;
                }
                Release(i);
            }
        }

        // GameObject-level sounds the original mixes at once (im::SoundManager's six SFX slots).
        private const int MaxEffects = 6;
        private const int PositionalMode = 2;
        private AudioListener _listener;

        private int ActiveEffects()
        {
            var count = 0;
            for (var i = 0; i < _voices.Length; i++)
                if (_voices[i].Active && _voices[i].Effect) count++;
            return count;
        }

        /// <summary>Stops a background sound (the farthest) to make room for another effect. False if none plays.</summary>
        private bool FreeBackgroundEffect()
        {
            if (_listener == null || !_listener.isActiveAndEnabled) _listener = FindAnyObjectByType<AudioListener>();
            var ear = _listener != null ? _listener.transform.position : Vector3.zero;
            var farthest = -1;
            var farthestDistance = -1f;
            for (var i = 0; i < _voices.Length; i++)
            {
                if (!_voices[i].Active || !_voices[i].Effect || !_voices[i].Background) continue;
                var distance = (_voices[i].Source.transform.position - ear).sqrMagnitude;
                if (distance <= farthestDistance) continue;
                farthestDistance = distance;
                farthest = i;
            }
            if (farthest < 0) return false;
            Release(farthest);
            return true;
        }

        /// <summary>Stops the playing effect farthest from the listener to make room. False if there is none.</summary>
        private bool FreeFarthestEffect()
        {
            if (_listener == null || !_listener.isActiveAndEnabled) _listener = FindAnyObjectByType<AudioListener>();
            var ear = _listener != null ? _listener.transform.position : Vector3.zero;
            var farthest = -1;
            var farthestDistance = -1f;
            for (var i = 0; i < _voices.Length; i++)
            {
                if (!_voices[i].Active || !_voices[i].Effect) continue;
                var distance = _voices[i].TwoD ? 0f : (_voices[i].Source.transform.position - ear).sqrMagnitude;
                if (distance <= farthestDistance) continue;
                farthestDistance = distance;
                farthest = i;
            }
            if (farthest < 0) return false;
            Release(farthest);
            return true;
        }

        private bool OutOfRange(Vector3 position, float maxRange)
        {
            if (_listener == null || !_listener.isActiveAndEnabled) _listener = FindAnyObjectByType<AudioListener>();
            return _listener != null && maxRange > 0f && (position - _listener.transform.position).sqrMagnitude > maxRange * maxRange;
        }

        private int FindVoice()
        {
            var oldest = -1;
            var oldestTime = float.MaxValue;
            for (var i = 0; i < _voices.Length; i++)
            {
                if (!_voices[i].Active) return i;
                if (_voices[i].Source.loop) continue;
                if (_voices[i].StartTime < oldestTime)
                {
                    oldestTime = _voices[i].StartTime;
                    oldest = i;
                }
            }
            return oldest;
        }

        private bool TryGetVoice(SoundHandle handle, out int index)
        {
            index = handle.Voice;
            return handle.IsValid && _voices != null && index >= 0 && index < _voices.Length &&
                   _voices[index].Active && _voices[index].Generation == handle.Generation;
        }

        private void Release(int index)
        {
            ref var voice = ref _voices[index];
            voice.Source.Stop();
            voice.Source.clip = null;
            voice.Active = false;
            voice.Follow = null;
            voice.Following = false;
            voice.Sound = null;
        }

        private struct Voice
        {
            public AudioSource Source;
            public SoundDefinition Sound;
            public Transform Follow;
            public bool Following;
            public bool TwoD;
            public bool Music;
            public bool Active;
            public bool Effect;
            public bool Background;
            public float StartTime;
            public int Generation;
        }
    }
}
