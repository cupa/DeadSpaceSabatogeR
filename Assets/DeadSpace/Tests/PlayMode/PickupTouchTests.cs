using System.Collections;
using System.Linq;
using System.Reflection;
using DeadSpace.DataSource;
using DeadSpace.Gameplay.Level;
using DeadSpace.Gameplay.Player;
using DeadSpace.Input;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace DeadSpace.Tests
{
    /// <summary>
    /// A finger on an item's card takes the item. Most items lie on the floor below the view while the card is held
    /// up on screen, so the card is touched where it is really drawn.
    /// </summary>
    public class PickupTouchTests
    {
        private const int Level = 15; // the sixteenth: credits and a power node loose on open floor
        private const float SettleSeconds = 0.4f;

        private Touchscreen _screen;
        private bool _added, _background;
        private int _finger = 700;

        [TearDown]
        public void TearDown()
        {
            if (_added && _screen != null) InputSystem.RemoveDevice(_screen);
            Application.runInBackground = _background;
        }

        private void Touch(TouchPhase phase, Vector2 at)
        {
            // An editor without the focus switches the device off.
            if (!_screen.enabled) InputSystem.EnableDevice(_screen);
            InputSystem.QueueStateEvent(_screen, new TouchState { touchId = _finger, phase = phase, position = at });
        }

        [UnityTest]
        public IEnumerator AFingerOnTheCard_TakesTheItem()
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
            var player = Object.FindAnyObjectByType<PlayerController>();
            // The finger first makes touch the device in use, away from any item.
            yield return Tap(new Vector2(Screen.width * 0.5f, Screen.height * 0.5f));

            var items = Pickup.All.Where(p => p.CanInteract && p.ItemType != null && !p.ItemType.StartsWith("AMMO")).ToList();
            Assert.That(items, Is.Not.Empty);
            var below = 0;
            foreach (var item in items)
            {
                var target = item.InteractPosition;
                if (!TryStandBeside(target, out var stand)) continue;
                player.Teleport(stand, Quaternion.LookRotation(Vector3.ProjectOnPlane(target - stand, Vector3.up)));
                yield return new WaitForSecondsRealtime(SettleSeconds);
                var card = Card();
                Assert.That(card, Is.Not.Null, $"no card for {item.ItemType}");
                if (UnityEngine.Camera.main.WorldToScreenPoint(target).y < 0f) below++;
                yield return Tap(card.Value.center);
                yield return new WaitForSecondsRealtime(0.1f);
                Assert.That(item.IsCollected, Is.True, $"{item.ItemType}: the card at {card.Value.center} was touched and nothing was taken ({State()})");
            }
            Assert.That(below, Is.GreaterThan(0), "no item was below the view: the case this is for wasn't met");
        }

        /// <summary>What the game was doing, for a failure's message.</summary>
        private static string State()
        {
            var game = (GameInput)typeof(TouchControls).GetField("_input", BindingFlags.NonPublic | BindingFlags.Instance)
                ?.GetValue(Object.FindAnyObjectByType<TouchControls>());
            var player = Object.FindAnyObjectByType<PlayerController>();
            return $"device {game?.CurrentDevice}, menu {game?.IsMenuMode}, time {Time.timeScale}, screen {Screen.width}x{Screen.height}, " +
                   $"frozen {player.Frozen}, grappled {player.IsGrappled}, dead {player.Health.IsDead}, touch on {game?.TouchEnabled}, " +
                   $"last touch {game?.LastTouchTime} of {Time.unscaledTime}, clock {InputState.currentTime}, " +
                   $"finger {Touchscreen.current?.primaryTouch.startTime.ReadValue()}, screens {InputSystem.devices.Count(d => d is Touchscreen)}, focus {Application.isFocused}";
        }

        private IEnumerator Tap(Vector2 at)
        {
            _finger++;
            Touch(TouchPhase.Began, at);
            yield return null;
            yield return null;
            yield return null;
            Touch(TouchPhase.Ended, at);
            yield return null;
            yield return null;
            yield return null;
        }

        private static bool TryStandBeside(Vector3 target, out Vector3 stand)
        {
            for (var i = 0; i < 16; i++)
            {
                var from = target + Quaternion.Euler(0f, i * 22.5f, 0f) * Vector3.forward;
                if (!Physics.Raycast(from + Vector3.up, Vector3.down, out var floor, 3.5f)) continue;
                if (Physics.CheckCapsule(floor.point + Vector3.up * 0.5f, floor.point + Vector3.up * 1.5f, 0.3f)) continue;
                stand = floor.point;
                return true;
            }
            stand = default;
            return false;
        }

        /// <summary>The item card as drawn, in screen pixels (bottom-left origin), or null.</summary>
        private static Rect? Card()
        {
            foreach (var document in Object.FindObjectsByType<UIDocument>(FindObjectsSortMode.None))
            {
                var root = document.rootVisualElement;
                var card = root?.Q("pickup-card");
                if (card == null || card.resolvedStyle.display == DisplayStyle.None) continue;
                var pixels = Screen.height / root.panel.visualTree.worldBound.height;
                var bound = card.worldBound;
                return new Rect(bound.x * pixels, Screen.height - bound.yMax * pixels, bound.width * pixels, bound.height * pixels);
            }
            return null;
        }
    }
}
