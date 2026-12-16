using System;
using DeadSpace.Formats.Binx;
using DeadSpace.Formats.M3g;
using DeadSpace.Import;
using UnityEngine;

namespace DeadSpace.Animation
{
    /// <summary>
    /// Plays an <see cref="AnimationSet"/>'s clips on a model. Two layers:
    /// - base: drives the whole body (idle, walk, run, death...);
    /// - upper body: optional overlay on the bones selected by a mask (aiming, firing, reloading while walking).
    /// Each layer cross-fades between clips. Keyframes are sampled directly each frame without allocations.
    /// When the set has animation definitions, clip triggers ("footstep", "reload"...) are raised as playback
    /// passes them, and windows ("deal_damage", "hide_weapon"...) can be queried.
    /// </summary>
    public sealed class CharacterAnimator : MonoBehaviour
    {
        private AnimationSet _set;
        private bool[] _upperMask;
        private readonly Layer _base = new();
        private readonly Layer _upper = new();

        public float Speed { get; set; } = 1f;
        public AnimationSet Set => _set;

        /// <summary>A trigger in the playing base clip, or in the active upper-body clip, was passed.</summary>
        public event Action<string> Triggered;

        public string CurrentClip => _base.ClipName(_set);
        public string CurrentUpperClip => _upper.Active ? _upper.ClipName(_set) : null;

        /// <summary>0..1 progress of the base clip (fraction of a cycle for loops).</summary>
        public float NormalizedTime => _base.Normalized(_set);
        public bool IsFinished => _base.IsFinished(_set);

        /// <summary>Seconds since the base clip started, counting on across loops.</summary>
        public float ClipTime => _base.Seconds;

        public float UpperNormalizedTime => _upper.Normalized(_set);
        public bool IsUpperFinished => _upper.IsFinished(_set);

        /// <param name="isUpperBody">Selects the bones the upper-body layer may drive. Null disables the layer.</param>
        public void Initialize(AnimationSet set, Func<Transform, bool> isUpperBody = null)
        {
            _set = set;
            _upperMask = new bool[set.Targets.Length];
            if (isUpperBody == null) return;
            for (var i = 0; i < _upperMask.Length; i++)
                _upperMask[i] = set.Targets[i].Transform != null && isUpperBody(set.Targets[i].Transform);
        }

        /// <summary>Starts a full-body clip, cross-fading from the current one.</summary>
        public bool Play(string clip, float fadeSeconds = 0.15f, bool restart = false) =>
            _base.Play(_set, clip, fadeSeconds, restart, reverse: false);

        /// <summary>
        /// Plays a one-shot full-body clip backwards from its end (AnimPlayer3D::setReverse); its triggers don't fire.
        /// </summary>
        /// <summary>Jumps the playing clip to <paramref name="seconds"/> in.</summary>
        public void Seek(float seconds) => _base.Seek(seconds * 1000f);

        public bool PlayReversed(string clip, float fadeSeconds = 0.15f) =>
            _base.Play(_set, clip, fadeSeconds, restart: true, reverse: true);

        /// <summary>
        /// Holds a full-body clip at <paramref name="seconds"/> instead of playing it (AnimPlayer3D::setAnim then
        /// updateAnim to a position): a struggle scrubs its clip back and forth. Call every frame to move it.
        /// </summary>
        public bool Scrub(string clip, float seconds, float fadeSeconds = 0.1f)
        {
            if (!_base.Play(_set, clip, fadeSeconds, restart: false, reverse: false)) return false;
            _base.Hold(seconds * 1000f);
            return true;
        }

        /// <summary>
        /// Holds a pose part way between two still clips (AnimPlayer3D::setBlend): <paramref name="weight"/> 0 is
        /// <paramref name="from"/>, 1 is <paramref name="to"/>. Call every frame to move it.
        /// </summary>
        public bool PoseBlend(string from, string to, float weight, float fadeSeconds = 0.1f)
        {
            var target = _set?.IndexOf(to) ?? -1;
            if (target < 0 || !_base.Play(_set, from, fadeSeconds, restart: false, reverse: false)) return false;
            _base.Hold(0f);
            _base.SetBlend(target, weight);
            return true;
        }

        /// <summary>Overrides the upper body with a clip (fades the layer in).</summary>
        public bool PlayUpperBody(string clip, float fadeSeconds = 0.1f, bool restart = false)
        {
            if (!_upper.Play(_set, clip, fadeSeconds, restart, reverse: false)) return false;
            _upper.TargetWeight = 1f;
            _upper.WeightFadeSpeed = fadeSeconds > 0 ? 1f / fadeSeconds : float.MaxValue;
            return true;
        }

        /// <summary>
        /// The base layer plays the upper body's clip in step with it, so that clip drives the whole body
        /// (GameObjectPlayable::getAnim gives the legs the action's own clip unless they walk). Call every frame
        /// while it should; false when the upper body has no clip.
        /// </summary>
        public bool FollowUpperBody(float fadeSeconds = 0.15f)
        {
            if (!_upper.HasClip || _upper.TargetWeight <= 0f) return false;
            if (_base.Current != _upper.Current)
                _base.Play(_set, _set.NameOf(_upper.Current), fadeSeconds, restart: true, reverse: false);
            _base.Seek(_upper.Seconds * 1000f);
            return true;
        }

        /// <summary>Hands the upper body back to the base layer.</summary>
        public void StopUpperBody(float fadeSeconds = 0.15f)
        {
            _upper.TargetWeight = 0f;
            _upper.WeightFadeSpeed = fadeSeconds > 0 ? 1f / fadeSeconds : float.MaxValue;
        }

        /// <summary>Whether the base clip is inside its window <paramref name="id"/> (false if it has none).</summary>
        public bool IsInWindow(string id) => _base.IsInWindow(_set, id);

        /// <summary>Whether the active upper-body clip is inside its window <paramref name="id"/>.</summary>
        public bool IsUpperInWindow(string id) => _upper.Active && _upper.IsInWindow(_set, id);

        private void LateUpdate() => Advance(Time.deltaTime);

        /// <summary>Advances playback and poses the model. Called every frame; public for tools and tests.</summary>
        public void Advance(float deltaSeconds)
        {
            if (_set == null || !_base.HasClip) return;
            var dt = deltaSeconds * Speed;
            _base.Advance(dt);
            _upper.Advance(dt);
            _upper.Weight = Mathf.MoveTowards(_upper.Weight, _upper.TargetWeight, _upper.WeightFadeSpeed * deltaSeconds);
            Apply();

            if (Triggered == null) return;
            // A base layer following the upper body's clip would raise its triggers a second time.
            if (!_upper.Active || _base.Current != _upper.Current) RaiseTriggers(_base);
            if (_upper.Active) RaiseTriggers(_upper);
        }

        private void RaiseTriggers(Layer layer)
        {
            var definition = _set.DefinitionOf(layer.Current);
            if (definition == null || layer.Reversed) return;
            var triggers = definition.Triggers;
            var duration = _set.Clips[layer.Current].Duration;
            var loops = _set.Loops(layer.Current);
            for (var i = 0; i < triggers.Count; i++)
            {
                if (layer.Passed(triggers[i].Time * 1000f, duration, loops))
                    Triggered?.Invoke(triggers[i].Id);
            }
        }

        private void Apply()
        {
            Span<float> baseValue = stackalloc float[4];
            Span<float> upperValue = stackalloc float[4];
            var upperWeight = _upper.HasClip ? _upper.Weight : 0f;

            for (var i = 0; i < _set.Targets.Length; i++)
            {
                var target = _set.Targets[i];
                if (target.Transform == null) continue;

                var hasBase = _base.Sample(_set, i, baseValue, out var components);
                var useUpper = upperWeight > 0f && _upperMask[i] && _upper.Sample(_set, i, upperValue, out components);
                if (!hasBase && !useUpper) continue;

                if (!hasBase) upperValue.CopyTo(baseValue);
                var weight = useUpper ? (hasBase ? upperWeight : 1f) : 0f;
                Write(target, baseValue, upperValue, weight, components);
            }
        }

        private static void Write(AnimationSet.Target target, Span<float> a, Span<float> b, float weight, int components)
        {
            var t = target.Transform;
            switch (target.Property)
            {
                case M3gAnimationProperty.Translation:
                    t.localPosition = Vector3.LerpUnclamped(
                        CoordinateSystem.Position(a[0], a[1], a[2]), CoordinateSystem.Position(b[0], b[1], b[2]), weight);
                    break;
                case M3gAnimationProperty.Orientation:
                    t.localRotation = Quaternion.Slerp(
                        CoordinateSystem.Rotation(a[0], a[1], a[2], a[3]), CoordinateSystem.Rotation(b[0], b[1], b[2], b[3]), weight);
                    break;
                case M3gAnimationProperty.Scale:
                    var from = components >= 3 ? new Vector3(a[0], a[1], a[2]) : Vector3.one * a[0];
                    var to = components >= 3 ? new Vector3(b[0], b[1], b[2]) : Vector3.one * b[0];
                    t.localScale = Vector3.LerpUnclamped(from, to, weight);
                    break;
            }
        }

        /// <summary>One clip slot with cross-fading from the previous clip.</summary>
        private sealed class Layer
        {
            private int _current = -1;
            private int _previous = -1;
            private float _time;          // ms
            private float _previousTime;  // ms
            private float _fade;          // ms
            private float _fadeDuration;  // ms
            private float _timeBefore;    // ms, playback time before the last Advance
            private bool _started;        // Play was called and no Advance has happened since
            private bool _reverse;
            private bool _previousReverse;
            private bool _held;           // time set from outside (Scrub / PoseBlend), not advanced
            private int _blend = -1;      // a second still pose mixed in (PoseBlend)
            private float _blendWeight;

            public float Weight;
            public float TargetWeight;
            public float WeightFadeSpeed;

            public bool HasClip => _current >= 0;
            public int Current => _current;
            public float Seconds => _current >= 0 ? _time / 1000f : 0f;
            public bool Active => _current >= 0 && (Weight > 0 || TargetWeight > 0);
            public bool Reversed => _reverse;

            public string ClipName(AnimationSet set) => _current >= 0 ? set.NameOf(_current) : null;

            public bool Play(AnimationSet set, string clip, float fadeSeconds, bool restart, bool reverse)
            {
                var index = set?.IndexOf(clip) ?? -1;
                if (index < 0) return false;
                // Playing releases a held clip (it carries on from where it was held) and drops a blended pose.
                _held = false;
                _blend = -1;
                if (index == _current && !restart && reverse == _reverse) return true;

                _previous = _current;
                _previousTime = _time;
                _previousReverse = _reverse;
                _reverse = reverse;
                _current = index;
                _time = 0;
                _started = true;
                _fade = 0;
                _fadeDuration = _previous >= 0 ? Mathf.Max(0, fadeSeconds) * 1000f : 0;
                return true;
            }

            /// <summary>Puts the current clip at <paramref name="timeMs"/> and keeps it there until it is played again.</summary>
            public void Hold(float timeMs)
            {
                _held = true;
                _time = Mathf.Max(0f, timeMs);
            }

            /// <summary>Moves the current clip to <paramref name="timeMs"/>; it plays on from there.</summary>
            public void Seek(float timeMs) => _time = Mathf.Max(0f, timeMs);

            public void SetBlend(int clip, float weight)
            {
                _blend = clip;
                _blendWeight = weight;
            }

            public void Advance(float seconds)
            {
                if (_current < 0) return;
                var ms = seconds * 1000f;
                _timeBefore = _started ? -1f : _time; // after Play, a trigger at the very start still fires
                _started = false;
                if (!_held) _time += ms;
                _previousTime += ms;
                _fade += ms;
                if (_fade >= _fadeDuration) _previous = -1;
            }

            public float Normalized(AnimationSet set)
            {
                if (_current < 0) return 0;
                var length = set.Clips[_current].Duration;
                if (length <= 0) return 1;
                return set.Loops(_current) ? _time % length / length : Mathf.Clamp01(_time / length);
            }

            public bool IsFinished(AnimationSet set) =>
                _current >= 0 && !set.Loops(_current) && _time >= set.Clips[_current].Duration;

            /// <summary>Whether the last Advance moved playback past <paramref name="atMs"/> (every lap for loops).</summary>
            public bool Passed(float atMs, float durationMs, bool loops)
            {
                if (!loops || durationMs <= 0) return _timeBefore < atMs && atMs <= _time;
                return Mathf.FloorToInt((_time - atMs) / durationMs) > Mathf.FloorToInt((_timeBefore - atMs) / durationMs);
            }

            public bool IsInWindow(AnimationSet set, string id)
            {
                if (_current < 0) return false;
                var definition = set.DefinitionOf(_current);
                if (definition == null || !definition.TryGetWindow(id, out var window)) return false;
                var duration = set.Clips[_current].Duration;
                var time = set.Loops(_current) && duration > 0 ? _time % duration : Mathf.Min(_time, duration);
                return window.Contains(time / 1000f);
            }

            /// <summary>Samples target <paramref name="i"/>, blending in the previous clip while fading.</summary>
            public bool Sample(AnimationSet set, int i, Span<float> result, out int components)
            {
                components = 0;
                if (_current < 0) return false;
                var current = set.Clips[_current];
                var seq = i < current.Sequences.Count ? current.Sequences[i] : null;
                if (seq == null) return false;

                components = seq.ComponentCount;
                KeyframeSampler.Sample(seq, current.StartTime + ClipTime(current, _time, _reverse), result);

                if (_blend >= 0)
                {
                    var other = set.Clips[_blend];
                    var otherSeq = i < other.Sequences.Count ? other.Sequences[i] : null;
                    if (otherSeq != null && otherSeq.ComponentCount == components)
                    {
                        Span<float> pose = stackalloc float[4];
                        KeyframeSampler.Sample(otherSeq, other.StartTime, pose);
                        if (components == 4) BlendQuaternion(result, pose, _blendWeight);
                        else for (var c = 0; c < components; c++) pose[c] = result[c] + (pose[c] - result[c]) * _blendWeight;
                        pose.Slice(0, components).CopyTo(result);
                    }
                }

                if (_previous < 0 || _fadeDuration <= 0) return true;
                var previous = set.Clips[_previous];
                var prevSeq = i < previous.Sequences.Count ? previous.Sequences[i] : null;
                if (prevSeq == null || prevSeq.ComponentCount != components) return true;

                Span<float> old = stackalloc float[4];
                KeyframeSampler.Sample(prevSeq, previous.StartTime + ClipTime(previous, _previousTime, _previousReverse), old);
                var s = _fade / _fadeDuration;
                if (components == 4) BlendQuaternion(old, result, s);
                else for (var c = 0; c < components; c++) result[c] = old[c] + (result[c] - old[c]) * s;
                return true;
            }

            private static void BlendQuaternion(Span<float> from, Span<float> to, float s)
            {
                var q = Quaternion.Slerp(new Quaternion(from[0], from[1], from[2], from[3]), new Quaternion(to[0], to[1], to[2], to[3]), s);
                to[0] = q.x;
                to[1] = q.y;
                to[2] = q.z;
                to[3] = q.w;
            }

            /// <summary>One-shot clips hold their last frame (their first when reversed); looping clips wrap.</summary>
            private static float ClipTime(M3gAnimationGroup.Animation clip, float time, bool reverse)
            {
                if (clip.RepeatMode == M3gRepeatMode.Loop || clip.Duration <= 0) return time;
                var t = Mathf.Min(time, clip.Duration);
                return reverse ? clip.Duration - t : t;
            }
        }
    }
}
