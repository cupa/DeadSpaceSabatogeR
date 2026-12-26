using System.Collections.Generic;
using DeadSpace.Input;
using NUnit.Framework;
using UnityEngine;

namespace DeadSpace.Tests.EditMode
{
    /// <summary>The original's touch scheme as <see cref="TouchScheme"/> plays it, on a 640 x 320 screen (1 pixel = 1 reference pixel).</summary>
    public sealed class TouchSchemeTests
    {
        private static readonly Vector2 Screen = new(640f, 320f);
        private static readonly IReadOnlyList<TouchSpot> NoSpots = new List<TouchSpot>();

        private TouchScheme _scheme;
        private float _now;

        [SetUp]
        public void SetUp()
        {
            _scheme = new TouchScheme();
            _now = 10f;
        }

        private TouchFrame Step(float seconds, IReadOnlyList<TouchSpot> spots, bool aiming, params TouchPoint[] touches)
        {
            _now += seconds;
            _scheme.Update(touches, Screen, _now, spots ?? NoSpots, aiming);
            return _scheme.Frame;
        }

        private TouchFrame Step(float seconds, params TouchPoint[] touches) => Step(seconds, null, false, touches);

        private static TouchPoint Down(int id, float x, float y) => new(id, new Vector2(x, y), began: true, ended: false);
        private static TouchPoint Hold(int id, float x, float y) => new(id, new Vector2(x, y), began: false, ended: false);
        private static TouchPoint Up(int id, float x, float y) => new(id, new Vector2(x, y), began: false, ended: true);

        [TestCase(true)]
        [TestCase(false)]
        public void AFingerDownAsAMenuOpensOrCloses_TapsNothingWhenLifted(bool seenBefore)
        {
            var pause = new List<TouchSpot> { new(1, new Vector2(600f, 300f), 30f) };
            if (seenBefore) Step(0.016f, pause, false, Down(1, 600f, 300f));
            _scheme.SpendFingers();
            Step(0.016f, pause, false, Hold(1, 600f, 300f));
            var frame = Step(0.05f, pause, false, Up(1, 600f, 300f));
            Assert.IsEmpty(frame.SpotTaps, "the finger that closed the menu taps no button");
            Assert.IsFalse(frame.FireTap, "nor raises the weapon");
            Step(0.016f, pause, false);
            Step(0.016f, pause, false, Down(2, 600f, 300f));
            Assert.AreEqual(1, Step(0.05f, pause, false, Up(2, 600f, 300f)).SpotTaps.Count, "the next finger does");
        }

        [Test]
        public void AFingerOnTheMovePadAsAMenuCloses_GoesOnMoving()
        {
            Step(0.016f, Down(1, 80f, 100f));
            _scheme.SpendFingers();
            Assert.Greater(Step(0.016f, Hold(1, 80f, 160f)).Move.y, 0f);
        }

        [Test]
        public void SwappedTheRightSideMovesAndTheLeftFires()
        {
            _scheme.Mirrored = true;
            Step(0.016f, Down(1, 560f, 100f));
            var frame = Step(0.016f, Hold(1, 560f, 160f));
            Assert.Greater(frame.Move.y, 0f, "a drag on the right moves");
            Step(0.016f, Up(1, 560f, 160f));
            Step(0.016f, Down(2, 80f, 160f));
            Assert.IsTrue(Step(0.1f, Up(2, 82f, 161f)).FireTap, "a tap on the left fires");
        }

        [Test]
        public void ATapOnTheCharacterIsReported_TheSecondTurnsRound()
        {
            Step(0.016f, Down(1, 80f, 100f));
            var first = Step(0.1f, Up(1, 81f, 100f));
            Assert.IsTrue(first.CharacterTap, "one tap on the move side (lowers the weapon)");
            Assert.IsFalse(first.QuickTurn);
            Step(0.05f, Down(2, 80f, 100f));
            var second = Step(0.1f, Up(2, 80f, 101f));
            Assert.IsTrue(second.QuickTurn, "the second turns him round");
            Assert.IsFalse(second.CharacterTap);
        }

        [Test]
        public void ANewFingerTakesTheMovePadFromOneThatNeverLifted()
        {
            // A finger the platform keeps reporting after it was lifted (a Steam Deck): it stops dead.
            Step(0.016f, Down(1, 80f, 100f));
            Step(0.5f, Hold(1, 80f, 100f));
            // Within the stale time a second finger on the move side only taps and swipes.
            Step(0.016f, Hold(1, 80f, 100f), Down(2, 90f, 100f));
            var frame = Step(0.016f, Hold(1, 80f, 100f), Hold(2, 90f, 160f));
            Assert.AreEqual(Vector2.zero, frame.Move, "the pad is still the first finger's");
            Step(0.1f, Hold(1, 80f, 100f), Up(2, 90f, 160f));
            Step(0.1f, Hold(1, 80f, 100f));
            // Once it has stood still past the stale time, a new finger takes the pad.
            Step(TouchScheme.StaleSeconds, Hold(1, 80f, 100f));
            Step(0.016f, Hold(1, 80f, 100f), Down(3, 100f, 100f));
            frame = Step(0.016f, Hold(1, 80f, 100f), Hold(3, 100f, 160f));
            Assert.Greater(frame.Move.y, 0f, "the new finger moves");
        }

        [Test]
        public void SwappedSwipesStartOnTheMoveSide()
        {
            _scheme.Mirrored = true;
            Step(0.016f, Down(1, 600f, 200f));
            var frame = Step(0.1f, Up(1, 600f, 150f));
            Assert.IsTrue(frame.Swiped);
            Assert.AreEqual(40f, frame.SwipeStart.x, 0.01f, "measured from the right edge");
        }

        [Test]
        public void TapOnTheLookSideFires()
        {
            Step(0.016f, Down(1, 500f, 160f));
            var frame = Step(0.1f, Up(1, 503f, 161f));
            Assert.IsTrue(frame.FireTap);
        }

        [Test]
        public void ATapWithinOneFrameCountsOnce()
        {
            Assert.IsTrue(Step(0.016f, Up(5, 500f, 160f)).FireTap);
            Assert.IsFalse(Step(0.016f, Up(5, 500f, 160f)).FireTap);
        }

        [Test]
        public void LongPressIsNoTap()
        {
            Step(0.016f, Down(1, 500f, 160f));
            Step(0.3f, Hold(1, 500f, 160f));
            Assert.IsFalse(Step(0.016f, Up(1, 500f, 160f)).FireTap);
        }

        [Test]
        public void MovePadHasADeadZoneAndRunsWhenSlidUp()
        {
            Step(0.016f, Down(1, 100f, 100f));
            Assert.AreEqual(Vector2.zero, Step(0.016f, Hold(1, 105f, 100f)).Move);
            var walk = Step(0.016f, Hold(1, 100f, 140f));
            Assert.Greater(walk.Move.y, 0.5f);
            Assert.IsFalse(walk.Run);
            var run = Step(0.016f, Hold(1, 100f, 180f));
            Assert.AreEqual(1f, run.Move.y, 1e-4f);
            Assert.IsTrue(run.Run);
        }

        [Test]
        public void AimingTakesTheMoveDeadZoneAway()
        {
            Step(0.016f, null, true, Down(1, 100f, 100f));
            Assert.Greater(Step(0.016f, null, true, Hold(1, 105f, 100f)).Move.x, 0f);
        }

        [Test]
        public void DoubleTapOnTheCharacterSideTurnsRound()
        {
            Step(0.016f, Down(1, 100f, 100f));
            Assert.IsFalse(Step(0.1f, Up(1, 100f, 100f)).QuickTurn);
            Step(0.1f, Down(2, 102f, 100f));
            Assert.IsTrue(Step(0.1f, Up(2, 102f, 100f)).QuickTurn);
        }

        [Test]
        public void TwoTapsTooFarApartInTimeDontTurn()
        {
            Step(0.016f, Down(1, 100f, 100f));
            Step(0.1f, Up(1, 100f, 100f));
            Step(0.5f, Down(2, 100f, 100f));
            Assert.IsFalse(Step(0.1f, Up(2, 100f, 100f)).QuickTurn);
        }

        [Test]
        public void FlicksDownStompAndUpSlash()
        {
            Step(0.016f, Down(1, 500f, 250f));
            Step(0.1f, Hold(1, 502f, 180f));
            Assert.IsTrue(Step(0.1f, Up(1, 503f, 120f)).SwipeDown);

            Step(0.016f, Down(2, 500f, 80f));
            Step(0.1f, Hold(2, 500f, 150f));
            var up = Step(0.1f, Up(2, 500f, 200f));
            Assert.IsTrue(up.SwipeUp);
            Assert.IsFalse(up.FireTap);
        }

        [Test]
        public void SwipeReportsItsStartFromTheTopLeftAndItsWayYDown()
        {
            // The screen is 320 high, so a pixel is a reference pixel. Lands near the top-left, flicks down-right.
            Step(0.016f, Down(1, 30f, 260f));
            var frame = Step(0.1f, Up(1, 60f, 230f));
            Assert.IsTrue(frame.Swiped);
            Assert.AreEqual(new Vector2(30f, 60f), frame.SwipeStart);
            Assert.AreEqual(new Vector2(30f, 30f), frame.SwipeTravel);
            Assert.IsTrue(DeadSpace.Input.TouchControls.StompSlashBox.Contains(frame.SwipeStart));
            // atan2(dx, dy) = 45°: the Slasher's way (12..78°).
            Assert.AreEqual(45f, Mathf.Atan2(frame.SwipeTravel.x, frame.SwipeTravel.y) * Mathf.Rad2Deg, 0.01f);
        }

        [Test]
        public void ATapStillReportedEndedAfterAResetIsNotTappedAgain()
        {
            var spots = new List<TouchSpot> { new(7, new Vector2(600f, 300f), 20f) };
            Step(0.016f, spots, false, Down(1, 600f, 300f));
            Assert.AreEqual(1, Step(0.05f, spots, false, Up(1, 600f, 300f)).SpotTaps.Count);
            _scheme.Reset();
            Assert.AreEqual(0, Step(0.016f, spots, false, Up(1, 600f, 300f)).SpotTaps.Count);
        }

        [Test]
        public void SidewaysDragIsNoSwipe()
        {
            Step(0.016f, Down(1, 400f, 160f));
            Step(0.1f, Hold(1, 470f, 170f));
            var frame = Step(0.1f, Up(1, 520f, 175f));
            Assert.IsFalse(frame.SwipeUp || frame.SwipeDown);
        }

        [Test]
        public void LookFollowsTheFingerOnceItHasMoved()
        {
            Step(0.016f, Down(1, 400f, 160f));
            Assert.AreEqual(Vector2.zero, Step(0.016f, Hold(1, 405f, 160f)).Look);
            var frame = Step(0.016f, Hold(1, 430f, 150f));
            Assert.AreEqual(25f, frame.Look.x, 1e-4f);
            Assert.AreEqual(-10f, frame.Look.y, 1e-4f);
        }

        [Test]
        public void ATapOnASpotGoesToTheSpotNotTheGun()
        {
            var spots = new List<TouchSpot> { new(7, new Vector2(600f, 300f), 20f) };
            Step(0.016f, spots, false, Down(1, 605f, 295f));
            var frame = Step(0.1f, spots, false, Up(1, 605f, 295f));
            CollectionAssert.AreEqual(new[] { 7 }, frame.SpotTaps);
            Assert.IsFalse(frame.FireTap);
        }

        [Test]
        public void AFingerOnASpotNeitherMovesNorLooks()
        {
            var spots = new List<TouchSpot> { new(3, new Vector2(50f, 50f), 20f) };
            Step(0.016f, spots, false, Down(1, 50f, 50f));
            var frame = Step(0.016f, spots, false, Hold(1, 50f, 120f));
            Assert.AreEqual(Vector2.zero, frame.Move);
            Assert.AreEqual(Vector2.zero, frame.Look);
        }

        [Test]
        public void ScalesToTheScreen()
        {
            // Twice the reference height: the same gesture is twice as many pixels.
            var big = new Vector2(1280f, 640f);
            _scheme.Update(new[] { Down(1, 200f, 200f) }, big, _now += 0.016f, NoSpots, false);
            _scheme.Update(new[] { Hold(1, 200f, 280f) }, big, _now += 0.016f, NoSpots, false);
            Assert.Greater(_scheme.Frame.Move.y, 0.5f);
            Assert.IsFalse(_scheme.Frame.Run);
        }

        [Test]
        public void APickupIsTakenByASlowSlidingTouch()
        {
            var spots = new List<TouchSpot> { new(9, new Vector2(400f, 150f), 40f, easy: true) };
            Step(0.016f, spots, true, Down(1, 400f, 150f));
            Step(0.4f, spots, true, Hold(1, 418f, 150f));
            var frame = Step(0.4f, spots, true, Up(1, 420f, 150f));
            CollectionAssert.AreEqual(new[] { 9 }, frame.SpotTaps);
            Assert.IsFalse(frame.FireTap, "and no shot");
        }

        [Test]
        public void ADragFromAPickupLooks_AndTakesNothing()
        {
            var spots = new List<TouchSpot> { new(9, new Vector2(400f, 150f), 40f, easy: true) };
            Step(0.016f, spots, false, Down(1, 400f, 150f));
            Step(0.05f, spots, false, Hold(1, 440f, 150f));
            Assert.Greater(Step(0.05f, spots, false, Hold(1, 460f, 150f)).Look.x, 0f);
            CollectionAssert.IsEmpty(Step(0.05f, spots, false, Up(1, 460f, 150f)).SpotTaps);
        }

        [Test]
        public void FingersComingDownReportWhere()
        {
            CollectionAssert.AreEqual(new[] { new Vector2(500f, 100f) }, Step(0.016f, Down(1, 500f, 100f)).Landings);
            CollectionAssert.IsEmpty(Step(0.016f, Hold(1, 500f, 100f)).Landings);
        }

        private sealed class Source : ITouchSpotSource
        {
            public readonly List<TouchSpot> Spots = new();
            public void AddSpots(List<TouchSpot> spots) => spots.AddRange(Spots);
            public void OnSpotTapped(int id) { }
        }

        /// <summary>
        /// A finger's spot is remembered from landing to lifting while others come and go before it: taken by its
        /// place in that frame's list, the tap went to whatever had moved into that place.
        /// </summary>
        [Test]
        public void ASpotKeepsItsNumberWhileOthersComeAndGo()
        {
            var go = new GameObject("touch");
            try
            {
                const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                var touch = go.AddComponent<TouchControls>();
                var source = new Source();
                touch.AddSource(source);
                var gather = typeof(TouchControls).GetMethod("GatherSpots", hidden);
                var spots = (List<TouchSpot>)typeof(TouchControls).GetField("_spots", hidden).GetValue(touch);
                source.Spots.Add(new TouchSpot(50, Vector2.zero, 10f, easy: true));
                gather.Invoke(touch, null);
                var number = spots[0].Id;
                source.Spots.Insert(0, new TouchSpot(60, Vector2.one, 10f));
                gather.Invoke(touch, null);
                Assert.AreEqual(number, spots[1].Id);
                Assert.AreNotEqual(number, spots[0].Id);
                Assert.IsTrue(spots[1].Easy);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
