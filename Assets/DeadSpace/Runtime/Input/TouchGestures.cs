using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.Input
{
    public enum TouchGestureKind
    {
        None,
        Tap,
        SwipeLeft,
        SwipeRight,
        SwipeUp,
        SwipeDown,
    }

    /// <summary>A finger that came off the screen this frame: a tap, or a swipe one way (screen pixels, origin bottom-left).</summary>
    public readonly struct TouchGesture
    {
        public readonly TouchGestureKind Kind;
        public readonly Vector2 Start;
        public readonly Vector2 End;

        public TouchGesture(TouchGestureKind kind, Vector2 start, Vector2 end)
        {
            Kind = kind;
            Start = start;
            End = end;
        }
    }

    /// <summary>
    /// Taps and swipes of one finger, for screens that read the touchscreen themselves (the loading screen's tap to
    /// go on and its swipe through the hints). It follows the latest finger down until it lifts; a finger that goes
    /// without its end being seen counts as lifted where it was last. It also says when a new finger came down, so a
    /// finger that is only still resting on the screen doesn't keep taking over from another device.
    /// </summary>
    public sealed class TouchGestures
    {
        /// <summary>A swipe travels at least this much of the screen's smaller side, mostly one way.</summary>
        public const float SwipeFraction = 0.08f;
        /// <summary>A tap travels less than this much of the screen's smaller side.</summary>
        public const float TapFraction = 0.04f;

        private readonly HashSet<int> _previous = new();
        private readonly HashSet<int> _current = new();
        private bool _tracking;
        private int _id;
        private Vector2 _start, _last;

        /// <summary>What finished this frame.</summary>
        public TouchGesture Gesture { get; private set; }

        /// <summary>A finger came down this frame.</summary>
        public bool NewTouch { get; private set; }

        public void Update(IReadOnlyList<TouchPoint> touches, Vector2 screen)
        {
            Gesture = default;
            NewTouch = false;
            _current.Clear();
            var trackedSeen = false;
            foreach (var touch in touches)
            {
                _current.Add(touch.Id);
                var fresh = touch.Began || !_previous.Contains(touch.Id);
                if (fresh) NewTouch = true;
                // A new finger takes over from the one followed till now: one the platform never reported lifting
                // (seen on a Steam Deck across a level reload) would otherwise leave every later tap unread.
                if (fresh)
                {
                    _tracking = true;
                    _id = touch.Id;
                    _start = touch.Position;
                }
                if (!_tracking || touch.Id != _id) continue;
                trackedSeen = true;
                _last = touch.Position;
                if (touch.Ended) Finish(screen);
            }
            // Gone without an end (the platform dropped it): lifted where it was last.
            if (_tracking && !trackedSeen) Finish(screen);
            _previous.Clear();
            foreach (var id in _current) _previous.Add(id);
        }

        public void Reset()
        {
            _tracking = false;
            _previous.Clear();
            Gesture = default;
            NewTouch = false;
        }

        private void Finish(Vector2 screen)
        {
            _tracking = false;
            var size = Mathf.Min(screen.x, screen.y);
            var travel = _last - _start;
            var kind = TouchGestureKind.None;
            if (travel.magnitude < size * TapFraction) kind = TouchGestureKind.Tap;
            else if (Mathf.Abs(travel.x) >= size * SwipeFraction && Mathf.Abs(travel.x) > 1.2f * Mathf.Abs(travel.y))
                kind = travel.x < 0f ? TouchGestureKind.SwipeLeft : TouchGestureKind.SwipeRight;
            else if (Mathf.Abs(travel.y) >= size * SwipeFraction && Mathf.Abs(travel.y) > 1.2f * Mathf.Abs(travel.x))
                kind = travel.y < 0f ? TouchGestureKind.SwipeDown : TouchGestureKind.SwipeUp;
            Gesture = new TouchGesture(kind, _start, _last);
        }
    }
}
