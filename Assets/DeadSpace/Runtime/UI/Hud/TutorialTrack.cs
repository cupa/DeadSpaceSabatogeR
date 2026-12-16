using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.UI.Hud
{
    /// <summary>
    /// One of TutorialAnim's KeyframeTracks: values at times (milliseconds), straight between them, played once from
    /// the start; it holds its last value when done.
    /// </summary>
    public sealed class TutorialTrack
    {
        private readonly List<(float Ms, float Value)> _keys = new();
        private float _time;
        private bool _playing;

        /// <summary>Replaces the keyframes with (milliseconds, value) pairs and plays from the start.</summary>
        public TutorialTrack Play(params float[] pairs)
        {
            _keys.Clear();
            for (var i = 0; i + 1 < pairs.Length; i += 2) _keys.Add((pairs[i], pairs[i + 1]));
            Restart();
            return this;
        }

        /// <summary>KeyframeTrack::clearKeyframes: no keyframes (add them with <see cref="Key"/>, then <see cref="Restart"/>).</summary>
        public TutorialTrack Clear()
        {
            _keys.Clear();
            return this;
        }

        /// <summary>KeyframeTrack::addKeyframe: one more value at a time (milliseconds) after the others.</summary>
        public TutorialTrack Key(float milliseconds, float value)
        {
            _keys.Add((milliseconds, value));
            return this;
        }

        /// <summary>KeyframeTrack::reset then play: from the start again.</summary>
        public void Restart()
        {
            _time = 0f;
            _playing = true;
        }

        public void Update(float milliseconds)
        {
            if (_playing) _time += milliseconds;
        }

        public bool Finished => _keys.Count == 0 || _time >= _keys[^1].Ms;

        public float Value
        {
            get
            {
                if (_keys.Count == 0) return 0f;
                if (_time <= _keys[0].Ms) return _keys[0].Value;
                for (var i = 1; i < _keys.Count; i++)
                {
                    var (ms, value) = _keys[i];
                    if (_time > ms) continue;
                    var (fromMs, from) = _keys[i - 1];
                    return ms <= fromMs ? value : Mathf.Lerp(from, value, (_time - fromMs) / (ms - fromMs));
                }
                return _keys[^1].Value;
            }
        }
    }
}
