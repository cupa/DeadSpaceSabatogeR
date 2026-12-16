using System.Globalization;
using DeadSpace.Audio;
using DeadSpace.World;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// A placed sound (DSSoundComponent{Identifier, SoundType, Delay, DelayVariation, PlayCount, TriggerStart,
    /// TriggerStop}): once active it plays its event after Delay (+ a random part of DelayVariation, ms), PlayCount
    /// times (0 = forever). It becomes active when unlocked and, if it has a TriggerStart, when that name is
    /// broadcast; TriggerStop silences it. Audio cues and logs (voice lines) play without positioning. Like the
    /// original, a sound plays when it is due wherever the player is (its range just fades it); only endlessly
    /// repeating ones wait for the player to be within earshot, so distant loops don't take up voices.
    /// An audio cue with a box or radius (locator_audio_cue, GameObjectLocator type 0x26) is a music zone: while
    /// the player is inside it its music plays over the level's (MusicManager::startOverrideMusic), and leaving
    /// it goes back to the level's music (endOverrideMusic).
    /// </summary>
    public sealed class SoundEmitter : MonoBehaviour, ICheckpointState
    {
        private const float AudibleRange = 32f;

        // Endless emitters by event: of several playing the same loop, only the one nearest the player sounds
        // (four screens in one room were four copies of two loops).
        private static readonly System.Collections.Generic.List<SoundEmitter> Looping = new();

        private SoundPlayer _sounds;
        private LevelEvents _events;
        private LockState _lock;
        private Transform _player;

        private string _sound;
        private bool _twoD;
        private bool _cue, _cueSent;
        private int _delayMs;
        private int _variationMs;
        private int _playCount;
        private string _startEvent;
        private string _stopEvent;

        private bool _zone;
        private Bounds _box;
        private float _radius;
        private bool _inZone;

        private bool _started;
        private bool _stopped;
        private int _played;
        private float _nextAt = -1f;
        private SoundHandle _handle;

        public string CheckpointKey { get; private set; }
        private bool HasFinitePlayback => _playCount > 0 && !_cue;

        public void Initialize(ActorDefinition actor, SoundPlayer sounds, LevelEvents events, LockState lockState,
            Transform player, bool restoringCheckpoint)
        {
            _player = player;
            _sounds = sounds;
            _events = events;
            _lock = lockState;
            CheckpointKey = CheckpointKeys.Of(actor.transform, "sound");

            actor.TryGetComponentData("DSSoundComponent", out var data);
            _sound = data["Identifier"].AsString();
            var type = data["SoundType"].AsString();
            _cue = type == "audio_cue";
            _twoD = _cue || type == "audio_log";
            _delayMs = data["Delay"].AsInt();
            _variationMs = data["DelayVariation"].AsInt();
            _playCount = data["PlayCount"].AsInt(1);
            _startEvent = data["TriggerStart"].AsString();
            _stopEvent = data["TriggerStop"].AsString();

            if (_cue)
            {
                if (SceneShapes.TryGetBox(actor, out _box)) _zone = true;
                else if (actor.TryGetComponentData("DSRadiusComponent", out var radius) && radius["Radius"].AsFloat() > 0f)
                {
                    _radius = radius["Radius"].AsFloat();
                    _zone = true;
                }
            }

            _started = _startEvent.Length == 0 || events.HasBeenSent(_startEvent);
            // Older checkpoints without emitter records only have broadcasts. Suppress eligible finite sounds
            // on those saves unless an explicit emitter record says the sound was still active.
            _stopped = events.HasBeenSent(_stopEvent) ||
                (restoringCheckpoint && HasFinitePlayback && _started && (_lock == null || !_lock.IsLocked));
            if (_startEvent.Length > 0 || _stopEvent.Length > 0) _events.Broadcast += OnBroadcast;
        }

        public string SaveState()
        {
            // An explicit ready record distinguishes unfinished emitters from saves made before audio records.
            if (!HasFinitePlayback) return null;
            return _stopped ? "stopped" : "ready";
        }

        public void RestoreState(string state)
        {
            // The original only keeps a record once an emitter retires. Everything else starts fresh.
            // Checkpoints from the previous format wrote exhausted counts without a timer.
            _stopped = _events.HasBeenSent(_stopEvent) || state == "stopped" ||
                state == _playCount.ToString(CultureInfo.InvariantCulture);
        }

        private void OnEnable()
        {
            if (!Looping.Contains(this)) Looping.Add(this);
        }

        private void OnDisable() => Looping.Remove(this);

        /// <summary>Another endless emitter of the same sound is nearer the player.</summary>
        private bool NearerCopy()
        {
            if (_player == null) return false;
            var mine = (transform.position - _player.position).sqrMagnitude;
            foreach (var other in Looping)
            {
                if (other == this || other._playCount != 0 || other._twoD || other._stopped || !other._started) continue;
                if (!string.Equals(other._sound, _sound, System.StringComparison.OrdinalIgnoreCase)) continue;
                var theirs = (other.transform.position - _player.position).sqrMagnitude;
                if (theirs < mine || (theirs == mine && other.GetInstanceID() < GetInstanceID())) return true;
            }
            return false;
        }

        private void OnDestroy()
        {
            if (_events != null) _events.Broadcast -= OnBroadcast;
            if (_sounds != null) _sounds.Stop(_handle);
        }

        /// <summary>A music zone: its music while the player is inside (and it is unlocked).</summary>
        private void UpdateZone()
        {
            var inside = _player != null && !_stopped && _started && (_lock == null || !_lock.IsLocked) &&
                         (_radius > 0f
                             ? (_player.position - transform.position).sqrMagnitude <= _radius * _radius
                             : _box.Contains(_player.position + Vector3.up * 0.1f));
            if (inside == _inZone) return;
            _inZone = inside;
            if (inside) _sounds.StartOverrideMusic(_sound);
            else _sounds.EndOverrideMusic();
        }

        private void OnBroadcast(string name)
        {
            if (!_started && string.Equals(name, _startEvent, System.StringComparison.OrdinalIgnoreCase)) _started = true;
            if (!_stopped && string.Equals(name, _stopEvent, System.StringComparison.OrdinalIgnoreCase))
            {
                _stopped = true;
                _sounds?.Stop(_handle);
            }
        }

        private void Update()
        {
            if (_sounds == null) return;
            if (_zone)
            {
                UpdateZone();
                return;
            }
            if (_stopped || !_started || (_lock != null && _lock.IsLocked)) return;
            if (_sounds.IsPlaying(_handle)) return;
            if (_cue)
            {
                if (_cueSent) return;
                // A music cue: hand it to the music track, once (MusicManager plays it on from there).
                if (_nextAt < 0f) _nextAt = Time.time + _delayMs / 1000f;
                if (Time.time < _nextAt) return;
                _cueSent = true;
                _sounds.SetLevelMusic(_sound);
                return;
            }

            if (_nextAt < 0f)
            {
                _nextAt = Time.time + (_delayMs + Random.Range(0, _variationMs + 1)) / 1000f;
                return;
            }
            if (Time.time < _nextAt) return;

            // The original retires the emitter on its next scheduled attempt after the last clip finishes.
            if (_playCount > 0 && _played >= _playCount)
            {
                _stopped = true;
                return;
            }
            // A loop waits for the player to come within earshot, except a panned (not positional) one the level's
            // script starts: that is heard wherever he is, as the original pans such sounds without fading them.
            // 06_titan_01's oasis wind (ambient/wind, started as the oasis door opens) is placed over 100 m from the
            // oasis and was never heard. Unscripted panned loops (alarms, flies, screens) keep the range.
            var scripted = _startEvent.Length > 0 && !_sounds.IsPositional(_sound);
            if (_playCount == 0 && !_twoD && !scripted && _player != null &&
                (_player.position - transform.position).sqrMagnitude > AudibleRange * AudibleRange) return;

            var endless = _playCount == 0 && !_twoD;
            if (endless && NearerCopy()) return;

            _nextAt = -1f;
            _played++;
            _handle = _twoD ? _sounds.Play2D(_sound)
                : endless ? _sounds.PlayBackground(_sound, transform.position)
                : _sounds.Play(_sound, transform.position);
            // An unknown event never will play; one dropped for want of a free voice just counts as played.
            if (!_handle.IsValid && !_sounds.HasEvent(_sound)) _stopped = true;
        }
    }
}
