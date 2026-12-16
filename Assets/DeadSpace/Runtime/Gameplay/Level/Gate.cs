using System.Collections.Generic;
using DeadSpace.Audio;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// A sliding barred gate (intobj_gate) that stands open until its event (the actor's DSLockComponent name)
    /// arrives, then slides shut for good, closing the way back.
    /// </summary>
    public sealed class Gate : MonoBehaviour
    {
        private const string CloseSound = "deadspace/props/door/door_close";
        private const string ClosedSound = "deadspace/props/door/door_close_complete";

        private readonly List<NodeTrackPlayer> _bars = new();
        private readonly List<Collider> _blockers = new();
        private SoundPlayer _sounds;
        private float _fromMs, _toMs;
        private float _progress;
        private bool _closing;

        public bool IsClosed => _progress >= 1f;

        public void Initialize(LockState trigger, SoundPlayer sounds, IEnumerable<NodeTrackPlayer> bars,
            IEnumerable<Collider> blockers, float closingFromMs, float closingToMs)
        {
            _sounds = sounds;
            _bars.AddRange(bars);
            _blockers.AddRange(blockers);
            _fromMs = closingFromMs;
            _toMs = closingToMs;

            // Without an event the gate just stands open (its idle pose).
            if (trigger != null && !trigger.IsLocked) _progress = 1f; // its event has already happened
            else if (trigger != null) trigger.Changed += locked => { if (!locked) Close(); };
            Pose();
        }

        private void Close()
        {
            if (_closing || IsClosed) return;
            _closing = true;
            _sounds?.Play(CloseSound, transform.position);
        }

        private void Update()
        {
            if (!_closing) return;
            var lengthMs = Mathf.Abs(_toMs - _fromMs);
            _progress = lengthMs > 0f ? Mathf.Min(1f, _progress + Time.deltaTime * 1000f / lengthMs) : 1f;
            if (IsClosed)
            {
                _closing = false;
                _sounds?.Play(ClosedSound, transform.position);
            }
            Pose();
        }

        private void Pose()
        {
            var timeMs = Mathf.Lerp(_fromMs, _toMs, _progress);
            foreach (var bar in _bars) bar.Apply(timeMs);
            var blocking = _progress >= 0.5f;
            foreach (var c in _blockers)
                if (c != null) c.enabled = blocking;
        }
    }
}
