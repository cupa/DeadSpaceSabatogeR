using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using DeadSpace.App;
using DeadSpace.DataSource;
using DeadSpace.Input;
using DeadSpace.UI.Hud;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace DeadSpace.Tests
{
    /// <summary>The touch pause list's corner buttons: play goes back to the game, and the RIG button to it with the RIG open.</summary>
    public class PauseTouchTests
    {
        private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        private const int Level = 15, RigButton = 0, PlayPauseButton = 1;

        private Touchscreen _screen;
        private bool _added, _background;
        private int _finger = 900;

        [TearDown]
        public void TearDown()
        {
            if (_added && _screen != null) InputSystem.RemoveDevice(_screen);
            Application.runInBackground = _background;
            Time.timeScale = 1f;
        }

        [UnityTest]
        public IEnumerator PlayAndRigButtons_LeaveThePauseList()
        {
            if (!new GameDataLocator().ValidateSaved().IsValid)
                Assert.Ignore("No saved APK path; pick the APK in the game once.");
            _background = Application.runInBackground;
            Application.runInBackground = true;
            _screen = Touchscreen.current;
            if (_screen == null)
            {
                _screen = InputSystem.AddDevice<Touchscreen>();
                _added = true;
            }
            yield return GameUnderTest.Start(Level);
            var game = Object.FindAnyObjectByType<GameBootstrap>();
            var rig = (TouchRigView)typeof(GameBootstrap).GetField("_touchRig", Hidden).GetValue(game);
            var input = (GameInput)typeof(GameBootstrap).GetField("_input", Hidden).GetValue(game);
            // The first finger makes touch the device in use.
            // The buttons come once the level change is over, and fade in.
            for (var from = Time.realtimeSinceStartup; !Shown(rig) && Time.realtimeSinceStartup - from < 10f;)
            {
                yield return Tap(new Vector2(Screen.width * 0.5f, Screen.height * 0.5f), 3);
                yield return new WaitForSecondsRealtime(0.5f);
            }

            // A quick tap and one held a little.
            foreach (var frames in new[] { 1, 3, 8 })
            foreach (var leaveBy in new[] { PlayPauseButton, RigButton })
            {
                if (!rig.IsOpen) yield return Tap(Spot(rig, RigButton), 3);
                Assert.That(rig.IsOpen, Is.True, "the RIG button opens the RIG");
                yield return Tap(Spot(rig, PlayPauseButton), 3);
                Assert.That(input.IsMenuMode, Is.True, "the pause button opens the pause list");
                yield return new WaitForSecondsRealtime(0.4f);
                yield return Tap(Spot(rig, leaveBy), frames);
                yield return new WaitForSecondsRealtime(0.4f);
                var what = $"button {leaveBy} held {frames} frames";
                Assert.That(input.IsMenuMode, Is.False, $"{what}: the pause list came back");
                Assert.That(Time.timeScale, Is.EqualTo(1f), $"{what}: play goes on");
                Assert.That(rig.IsOpen, Is.EqualTo(leaveBy == RigButton), $"{what}: the RIG");
            }
        }

        private static bool Shown(TouchRigView rig)
        {
            var spots = new List<TouchSpot>();
            rig.AddSpots(spots);
            return spots.Count > 0;
        }

        private static Vector2 Spot(TouchRigView rig, int id)
        {
            var spots = new List<TouchSpot>();
            rig.AddSpots(spots);
            foreach (var spot in spots)
                if (spot.Id == id) return spot.Centre;
            Assert.Fail($"button {id} is not on screen (it has {spots.Count})");
            return default;
        }

        private IEnumerator Tap(Vector2 at, int frames)
        {
            _finger++;
            Touch(TouchPhase.Began, at);
            for (var i = 0; i < frames; i++) yield return null;
            Touch(TouchPhase.Ended, at);
            for (var i = 0; i < 4; i++) yield return null;
        }

        private void Touch(TouchPhase phase, Vector2 at)
        {
            // An editor without the focus switches the device off.
            if (!_screen.enabled) InputSystem.EnableDevice(_screen);
            InputSystem.QueueStateEvent(_screen, new TouchState { touchId = _finger, phase = phase, position = at });
        }
    }
}
