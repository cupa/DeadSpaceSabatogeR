using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.Input
{
    /// <summary>One finger this frame, in screen pixels (origin bottom-left).</summary>
    public readonly struct TouchPoint
    {
        public readonly int Id;
        public readonly Vector2 Position;
        public readonly bool Began;
        public readonly bool Ended;

        public TouchPoint(int id, Vector2 position, bool began, bool ended)
        {
            Id = id;
            Position = position;
            Began = began;
            Ended = ended;
        }
    }

    /// <summary>
    /// Something on screen a tap acts on (a RIG button, the stasis ring on Isaac's back, the ammo indicator, the
    /// interaction icon...): a circle in screen pixels (origin bottom-left) with the caller's id for it. A finger that
    /// lands on one belongs to it and neither moves nor looks.
    /// </summary>
    public readonly struct TouchSpot
    {
        public readonly int Id;
        public readonly Vector2 Centre;
        public readonly float Radius;
        /// <summary>
        /// Something out in the world to take (a pickup): the finger may rest and slide more than a tap's worth and
        /// still take it; dragged further it lets go of the spot and moves or looks as if it had landed beside it.
        /// </summary>
        public readonly bool Easy;

        public TouchSpot(int id, Vector2 centre, float radius, bool easy = false)
        {
            Easy = easy;
            Id = id;
            Centre = centre;
            Radius = radius;
        }

        public bool Contains(Vector2 point) => (point - Centre).sqrMagnitude <= Radius * Radius;
    }

    /// <summary>What the fingers did this frame (see <see cref="TouchScheme"/>).</summary>
    public sealed class TouchFrame
    {
        /// <summary>The move pad, -1..1 each way (up is +y).</summary>
        public Vector2 Move;
        /// <summary>The move finger is slid up past the run mark.</summary>
        public bool Run;
        /// <summary>How far the look finger moved, in reference pixels (the original's 320 high screen), right and up.</summary>
        public Vector2 Look;
        /// <summary>A tap on the look side (event 6: raise the weapon, or fire it).</summary>
        public bool FireTap;
        /// <summary>A double tap on the character side (event 8, the quick turn).</summary>
        public bool QuickTurn;
        /// <summary>
        /// A single tap on the character side (the first of a quick turn's two): the port lowers the weapon with it,
        /// which the phone left to its 3.5 s auto-lower.
        /// </summary>
        public bool CharacterTap;
        /// <summary>A quick flick up (event 0xe, the saw's slash) or down (0xd, the stomp).</summary>
        public bool SwipeUp, SwipeDown;
        /// <summary>
        /// A quick flick in any direction (InputForwarderGestures): where it started and how far it went, in reference
        /// pixels from the top-left corner, y down (the original's own screen space). Valid when <see cref="Swiped"/>.
        /// </summary>
        public bool Swiped;
        public Vector2 SwipeStart, SwipeTravel;
        /// <summary>The spots tapped (their ids).</summary>
        public readonly List<int> SpotTaps = new();
        /// <summary>A finger is on the screen.</summary>
        public bool Touching;
        /// <summary>A finger came down this frame.</summary>
        public bool Landed;
        /// <summary>Where the fingers that came down this frame landed, in screen pixels.</summary>
        public readonly List<Vector2> Landings = new();

        public void Clear()
        {
            Move = Look = Vector2.zero;
            Run = FireTap = QuickTurn = CharacterTap = SwipeUp = SwipeDown = Swiped = Touching = Landed = false;
            SwipeStart = SwipeTravel = Vector2.zero;
            SpotTaps.Clear();
            Landings.Clear();
        }
    }

    /// <summary>
    /// The original's touch scheme (InputSchemeDPadsRel on InputSchemeBasic), as pure logic: fingers in, intents out.
    /// <list type="bullet">
    /// <item>The left 42.5% of the screen (Tweaks 0x1c0) is the move pad: centred where the finger lands, a dead zone of
    /// 10 pixels (0x178; none while aiming, 0x17c), and slid up more than 70 (0x180) he runs (InputForwarderTouchDPad
    /// type 1).</item>
    /// <item>The rest is the look pad: the finger turns him by as far as it moves (type 3, relative).</item>
    /// <item>A tap (up within 250 ms, 0x1dc, having moved no more than 10 pixels, 0x1d8; InputForwarderTaps) on the
    /// look side raises or fires the weapon (event 6); a second tap on the character side within 350 ms (0x1e4)
    /// turns him round (event 8).</item>
    /// <item>A flick within 500 ms of at least 10 pixels is a swipe; at least 0.8 along the vertical
    /// (InputForwarderGestureToAction) it is up (the slash, 0xe) or down (the stomp, 0xd).</item>
    /// <item>A finger landing on a <see cref="TouchSpot"/> belongs to it; tapped, the spot's id is reported.</item>
    /// </list>
    /// Pixel distances are the original's, on its 320 pixel high screen, scaled to this one.
    /// </summary>
    public sealed class TouchScheme
    {
        public const float ReferenceHeight = 320f;
        public const float MoveRegion = 0.425f;
        public const float DeadZone = 10f, DeadZoneAiming = 0f;
        public const float RunMark = 70f;
        /// <summary>How far past the dead zone the finger goes for full speed.</summary>
        public const float FullMove = 50f;
        public const float TapSeconds = 0.25f, TapSlop = 10f, DoubleTapSeconds = 0.35f;
        // InputForwarderGestureToAction: 0.8 along the way (0xcb4), at least 10 pixels (0xcb8), within 500 ms (0xcbc).
        public const float SwipeSeconds = 0.5f, SwipeDistance = 10f, SwipeStraightness = 0.8f;

        /// <summary>How long a finger may stay, and how far it may slide (reference pixels), and still tap an easy spot.</summary>
        public const float EasyTapSeconds = 1f, EasyTapSlop = 30f;

        private enum Role { None, Move, Look, Spot }

        private sealed class Finger
        {
            public Role Role;
            public int Spot;
            public bool Easy;
            public Vector2 Start, Anchor, Last, Position;
            public float Down;
            // When it last moved at all (a finger the platform never reports lifting stops dead).
            public float ChangedAt;
            public bool Moved;
            // Down since before a menu opened or closed: it works a pad, but lifting it taps and swipes nothing.
            public bool Spent;
        }

        /// <summary>
        /// A pad's finger that hasn't moved at all for this long gives the pad up to a new finger landing on its side:
        /// some platforms (a Steam Deck) leave a lifted finger reported forever, which would hold the pad.
        /// </summary>
        public const float StaleSeconds = 1.5f;

        // Fingers given up as stale, ignored while the platform still reports them.
        private readonly HashSet<int> _dropped = new();
        private readonly List<int> _seen = new();

        private readonly Dictionary<int, Finger> _fingers = new();
        private readonly List<int> _gone = new();
        private readonly HashSet<int> _lifted = new();
        private float _lastCharacterTap = float.NegativeInfinity;

        public TouchFrame Frame { get; } = new();

        /// <summary>
        /// Left-handed: the move pad on the right and the look side on the left (the options' Touch layout). Swipe
        /// starts are reported mirrored too, so the stomp / saw box sits on the move side either way.
        /// </summary>
        public bool Mirrored { get; set; }

        private float Across(Vector2 position, Vector2 screen) => Mirrored ? screen.x - position.x : position.x;

        /// <summary>Where the move finger landed and is now, in screen pixels, while one is down.</summary>
        public (Vector2 Anchor, Vector2 Position)? MoveFinger
        {
            get
            {
                foreach (var finger in _fingers.Values)
                    if (finger.Role == Role.Move) return (finger.Anchor, finger.Position);
                return null;
            }
        }

        // Set by SpendFingers, for the next update.
        private bool _spend;

        /// <summary>
        /// A menu opened or closed: the fingers down now have done what they came down for. The menus act as a finger
        /// lands, so the one that closed a menu is still down when play goes on, and lifting it must not tap whatever
        /// is under it by then (the pause button, where the pause list's play button was).
        /// </summary>
        public void SpendFingers() => _spend = true;

        /// <summary>Lets go of every finger (the controls were switched off, a menu opened).</summary>
        public void Reset()
        {
            // Touches already seen stay spent: one let go of may still be reported ended next frame, and must not
            // come back as a fresh tap on whatever is under it then (the play button over the pause list).
            foreach (var id in _fingers.Keys) _lifted.Add(id);
            _fingers.Clear();
            _spend = false;
            _lastCharacterTap = float.NegativeInfinity;
            Frame.Clear();
        }

        /// <param name="touches">The fingers this frame.</param>
        /// <param name="screen">The screen's size in pixels.</param>
        /// <param name="now">The time in seconds.</param>
        /// <param name="spots">What a tap can land on this frame.</param>
        /// <param name="aiming">Aiming (the move pad loses its dead zone).</param>
        public void Update(IReadOnlyList<TouchPoint> touches, Vector2 screen, float now, IReadOnlyList<TouchSpot> spots, bool aiming)
        {
            Frame.Clear();
            var unit = Mathf.Max(1f, screen.y) / ReferenceHeight;
            _seen.Clear();
            foreach (var touch in touches) _seen.Add(touch.Id);
            _dropped.RemoveWhere(id => !_seen.Contains(id));
            var spend = _spend;
            _spend = false;
            if (spend)
                foreach (var finger in _fingers.Values) finger.Spent = true;
            foreach (var touch in touches)
            {
                if (_dropped.Contains(touch.Id)) continue;
                if (!_fingers.TryGetValue(touch.Id, out var finger))
                {
                    // A touch can come down and go up within one frame: first seen ended, it is a whole tap. One
                    // already let go of may still be reported ended; it counts once.
                    if (touch.Ended && _lifted.Contains(touch.Id)) continue;
                    finger = Land(touch.Position, screen, now, spend ? null : spots);
                    finger.Spent = spend;
                    _fingers[touch.Id] = finger;
                    if (!spend)
                    {
                        Frame.Landed = true;
                        Frame.Landings.Add(touch.Position);
                    }
                }
                finger.Last = finger.Position;
                if ((touch.Position - finger.Position).sqrMagnitude > 0.25f) finger.ChangedAt = now;
                finger.Position = touch.Position;
                if ((finger.Position - finger.Start).magnitude > TapSlop * unit) finger.Moved = true;
                if (finger.Role == Role.Spot && finger.Easy && (finger.Position - finger.Start).magnitude > EasyTapSlop * unit)
                {
                    TakePad(finger, finger.Start, screen, now);
                    finger.Anchor = finger.Last = finger.Position;
                }
                if (touch.Ended) _gone.Add(touch.Id);
            }
            // Fingers no longer reported have been lifted too.
            foreach (var pair in _fingers)
            {
                var seen = false;
                foreach (var touch in touches) seen |= touch.Id == pair.Key;
                if (!seen && !_gone.Contains(pair.Key)) _gone.Add(pair.Key);
            }

            foreach (var pair in _fingers)
            {
                var finger = pair.Value;
                var lifted = _gone.Contains(pair.Key);
                if (!lifted) Frame.Touching = true;
                switch (finger.Role)
                {
                    case Role.Move when !lifted:
                    {
                        var offset = (finger.Position - finger.Anchor) / unit;
                        var dead = aiming ? DeadZoneAiming : DeadZone;
                        var length = offset.magnitude;
                        if (length > dead) Frame.Move = offset / length * Mathf.Clamp01((length - dead) / FullMove);
                        Frame.Run = offset.y > RunMark;
                        break;
                    }
                    case Role.Look:
                        // It turns once it has clearly moved, so a tap doesn't nudge the view.
                        if (finger.Moved) Frame.Look += (finger.Position - finger.Last) / unit;
                        break;
                }
                if (lifted) Lift(finger, now, unit, screen);
            }
            foreach (var id in _gone)
            {
                _fingers.Remove(id);
                if (_lifted.Count > 64) _lifted.Clear();
                _lifted.Add(id);
            }
            _gone.Clear();
        }

        private Finger Land(Vector2 position, Vector2 screen, float now, IReadOnlyList<TouchSpot> spots)
        {
            var finger = new Finger { Start = position, Anchor = position, Last = position, Position = position, Down = now, ChangedAt = now };
            if (spots != null)
                foreach (var spot in spots)
                    if (spot.Contains(position))
                    {
                        finger.Role = Role.Spot;
                        finger.Spot = spot.Id;
                        finger.Easy = spot.Easy;
                        return finger;
                    }
            TakePad(finger, position, screen, now);
            return finger;
        }

        /// <summary>Gives a finger that came down at <paramref name="position"/> the pad on that side of the screen.</summary>
        private void TakePad(Finger finger, Vector2 position, Vector2 screen, float now)
        {
            var moveSide = Across(position, screen) < MoveRegion * screen.x;
            var role = moveSide ? Role.Move : Role.Look;
            // One finger per pad: a second landing on the same side only taps and swipes, unless the pad's finger
            // has stopped dead (never reported lifted): then the new one takes the pad and the old is let go.
            var stale = -1;
            foreach (var pair in _fingers)
            {
                if (pair.Value.Role != role) continue;
                if (now - pair.Value.ChangedAt >= StaleSeconds) stale = pair.Key;
                else role = Role.None;
            }
            if (stale >= 0 && role != Role.None)
            {
                _fingers.Remove(stale);
                _dropped.Add(stale);
            }
            finger.Role = role;
            // Remember which side a pad-less finger is on, for its tap.
            if (role == Role.None) finger.Spot = moveSide ? -1 : -2;
        }

        private void Lift(Finger finger, float now, float unit, Vector2 screen)
        {
            if (finger.Spent) return;
            var held = now - finger.Down;
            var travel = (finger.Position - finger.Start) / unit;
            if (finger.Role == Role.Spot)
            {
                if (finger.Easy ? held <= EasyTapSeconds : held <= TapSeconds * 2f && !finger.Moved) Frame.SpotTaps.Add(finger.Spot);
                return;
            }
            var lookSide = finger.Role == Role.Look || (finger.Role == Role.None && finger.Spot == -2);
            if (held <= TapSeconds && !finger.Moved)
            {
                if (lookSide)
                {
                    Frame.FireTap = true;
                    return;
                }
                if (now - _lastCharacterTap <= DoubleTapSeconds)
                {
                    Frame.QuickTurn = true;
                    _lastCharacterTap = float.NegativeInfinity;
                }
                else
                {
                    _lastCharacterTap = now;
                    Frame.CharacterTap = true;
                }
                return;
            }
            var distance = travel.magnitude;
            if (held > SwipeSeconds || distance < SwipeDistance) return;
            Frame.Swiped = true;
            Frame.SwipeStart = new Vector2(Across(finger.Start, screen), screen.y - finger.Start.y) / unit;
            Frame.SwipeTravel = new Vector2(travel.x, -travel.y);
            if (Mathf.Abs(travel.y) >= SwipeStraightness * distance)
            {
                if (travel.y > 0f) Frame.SwipeUp = true;
                else Frame.SwipeDown = true;
            }
        }
    }
}
