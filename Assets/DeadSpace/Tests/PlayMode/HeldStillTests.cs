using System.Collections;
using System.Reflection;
using DeadSpace.Animation;
using DeadSpace.App;
using DeadSpace.Gameplay.Player;
using DeadSpace.Input;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace DeadSpace.Tests
{
    /// <summary>A pad's buttons in the pause list, the saw's swing and the locator's raised hand.</summary>
    public class HeldStillTests
    {
        private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        private const int Level = 15;

        private Gamepad _pad;
        private bool _background;
        private PlayerController _player;
        private CharacterAnimator _animator;
        private GameInput _input;

        [TearDown]
        public void TearDown()
        {
            if (_input != null && _input.IsMenuMode) _input.SetMenuMode(false);
            Time.timeScale = 1f;
            if (_pad != null) InputSystem.RemoveDevice(_pad);
            _pad = null;
            Application.runInBackground = _background;
        }

        private IEnumerator Begin()
        {
            _background = Application.runInBackground;
            Application.runInBackground = true;
            yield return GameUnderTest.Start(Level);
            _player = Object.FindAnyObjectByType<PlayerController>();
            _animator = (CharacterAnimator)typeof(PlayerController).GetField("_animator", Hidden).GetValue(_player);
            var game = Object.FindAnyObjectByType<GameBootstrap>();
            _input = (GameInput)typeof(GameBootstrap).GetField("_input", Hidden).GetValue(game);
            _pad = InputSystem.AddDevice<Gamepad>();
            for (var until = Time.time + 0.5f; Time.time < until;) yield return null;
        }

        private void Pad(GamepadState state)
        {
            if (!_pad.enabled) InputSystem.EnableDevice(_pad);
            InputSystem.QueueStateEvent(_pad, state);
        }

        /// <summary>Walking as the game is paused, then tabbing through the options with the bumpers.</summary>
        [UnityTest]
        public IEnumerator Bumpers_InAMenu_LeaveHisPoseAlone()
        {
            yield return Begin();
            Pad(new GamepadState { leftStick = Vector2.up });
            for (var until = Time.time + 0.6f; Time.time < until;) yield return null;
            Assert.That(_player.IsMoving, Is.True, "he walks");
            Time.timeScale = 0f;
            _input.SetMenuMode(true);
            yield return null;
            yield return null;
            var clip = _animator.CurrentClip;
            var at = _animator.NormalizedTime;
            for (var press = 0; press < 3; press++)
            foreach (var held in new[] { true, false })
            {
                var state = new GamepadState { leftStick = Vector2.up };
                if (held) state = state.WithButton(GamepadButton.LeftShoulder);
                Pad(state);
                for (var i = 0; i < 4; i++)
                {
                    yield return null;
                    Assert.That(_input.IsRunning, Is.False, "running in a menu");
                    Assert.That(_animator.CurrentClip, Is.EqualTo(clip), "his clip");
                    Assert.That(_animator.NormalizedTime, Is.EqualTo(at).Within(1e-4f), "his pose");
                }
            }
            _input.SetMenuMode(false);
            Time.timeScale = 1f;
            Pad(new GamepadState());
            yield return null;
        }

        /// <summary>The saw is swung the way he stands: neither he nor the view turns.</summary>
        [UnityTest]
        public IEnumerator SawSwing_TurnsNothing()
        {
            yield return Begin();
            Pad(new GamepadState());
            _player.SetHasSaw(true);
            for (var until = Time.time + 1f; Time.time < until;) yield return null;
            var facing = _player.transform.rotation;
            var view = _player.ViewCamera.transform;
            var (from, look) = (view.position, view.rotation);
            var cut = false;
            Assert.That(_player.TrySlash(() => cut = true), Is.True);
            for (var until = Time.time + 6f; _player.SequenceClip != null && Time.time < until;)
            {
                yield return null;
                Assert.That(Quaternion.Angle(_player.transform.rotation, facing), Is.LessThan(0.5f), "he turned");
                Assert.That(Quaternion.Angle(view.rotation, look), Is.LessThan(0.5f), "the view turned");
                Assert.That(Vector3.Distance(view.position, from), Is.LessThan(0.05f), "the view moved");
            }
            Assert.That(cut, Is.True, "the blade never connected");
        }

        /// <summary>The locator's hand goes up and straight back down (its hold, tweak 0xe70, is no time at all).</summary>
        [UnityTest]
        public IEnumerator LocatorHand_IsNotHeldUp()
        {
            yield return Begin();
            Assert.That(_player.CanUseLocator, Is.True);
            Pad(new GamepadState().WithButton(GamepadButton.RightStick));
            yield return null;
            yield return null;
            Pad(new GamepadState());
            for (var until = Time.time + 1f; _player.SequenceClip != IsaacRig.Clips.LocatorRaise && Time.time < until;) yield return null;
            Assert.That(_player.SequenceClip, Is.EqualTo(IsaacRig.Clips.LocatorRaise), "the locator never came up");
            var held = 0;
            var lowered = false;
            for (var until = Time.time + 6f; _player.SequenceClip != null && Time.time < until;)
            {
                if (_player.SequenceClip == IsaacRig.Clips.LocatorHold) held++;
                lowered |= _player.SequenceClip == IsaacRig.Clips.LocatorLower;
                yield return null;
            }
            Assert.That(lowered, Is.True, "his hand never came down");
            Assert.That(_player.SequenceClip, Is.Null, "still in the pose");
            Assert.That(held, Is.LessThanOrEqualTo(2), "frames held up");
        }
    }
}
