using System.Collections.Generic;
using DeadSpace.Input;
using NUnit.Framework;
using UnityEngine;

namespace DeadSpace.Tests.EditMode
{
    public sealed class TouchGestureTests
    {
        private static readonly Vector2 Screen = new(1280f, 800f);

        private static void Feed(TouchGestures g, params TouchPoint[] touches) => g.Update(new List<TouchPoint>(touches), Screen);

        [Test]
        public void ATapIsAFingerThatBarelyMoves()
        {
            var g = new TouchGestures();
            Feed(g, new TouchPoint(1, new Vector2(600, 400), true, false));
            Assert.IsTrue(g.NewTouch);
            Feed(g, new TouchPoint(1, new Vector2(605, 402), false, false));
            Assert.IsFalse(g.NewTouch);
            Assert.AreEqual(TouchGestureKind.None, g.Gesture.Kind);
            Feed(g, new TouchPoint(1, new Vector2(606, 402), false, true));
            Assert.AreEqual(TouchGestureKind.Tap, g.Gesture.Kind);
            Feed(g);
            Assert.AreEqual(TouchGestureKind.None, g.Gesture.Kind);
        }

        [Test]
        public void SwipesGoTheWayTheFingerTravelled()
        {
            var g = new TouchGestures();
            Feed(g, new TouchPoint(1, new Vector2(900, 400), true, false));
            Feed(g, new TouchPoint(1, new Vector2(700, 420), false, true));
            Assert.AreEqual(TouchGestureKind.SwipeLeft, g.Gesture.Kind);
            Feed(g, new TouchPoint(2, new Vector2(300, 200), true, false));
            Feed(g, new TouchPoint(2, new Vector2(310, 400), false, true));
            Assert.AreEqual(TouchGestureKind.SwipeUp, g.Gesture.Kind);
        }

        [Test]
        public void ATapOverWithinOneFrameStillCounts()
        {
            var g = new TouchGestures();
            Feed(g, new TouchPoint(7, new Vector2(100, 100), false, true));
            Assert.IsTrue(g.NewTouch);
            Assert.AreEqual(TouchGestureKind.Tap, g.Gesture.Kind);
        }

        [Test]
        public void AFingerLostWithoutItsEndIsLiftedWhereItWasLast()
        {
            var g = new TouchGestures();
            Feed(g, new TouchPoint(3, new Vector2(1000, 400), true, false));
            Feed(g, new TouchPoint(3, new Vector2(800, 400), false, false));
            Feed(g);
            Assert.AreEqual(TouchGestureKind.SwipeLeft, g.Gesture.Kind);
        }

        [Test]
        public void ANewFingerIsReadEvenWhileAnotherNeverLifted()
        {
            var g = new TouchGestures();
            // A finger whose lift was never reported (a Steam Deck across a level reload).
            Feed(g, new TouchPoint(1, new Vector2(300, 300), true, false));
            Feed(g, new TouchPoint(1, new Vector2(300, 300), false, false));
            Feed(g, new TouchPoint(1, new Vector2(300, 300), false, false), new TouchPoint(2, new Vector2(640, 400), true, false));
            Feed(g, new TouchPoint(1, new Vector2(300, 300), false, false), new TouchPoint(2, new Vector2(641, 401), false, true));
            Assert.AreEqual(TouchGestureKind.Tap, g.Gesture.Kind);
            Assert.AreEqual(new Vector2(640, 400), g.Gesture.Start);
        }

        [Test]
        public void ARestingFingerIsNotANewTouch()
        {
            var g = new TouchGestures();
            Feed(g, new TouchPoint(4, new Vector2(200, 200), true, false));
            for (var i = 0; i < 5; i++)
            {
                Feed(g, new TouchPoint(4, new Vector2(200, 200), false, false));
                Assert.IsFalse(g.NewTouch);
            }
        }
    }
}
