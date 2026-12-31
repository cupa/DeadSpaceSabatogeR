using System.Collections;
using System.Reflection;
using DeadSpace.App;
using DeadSpace.Gameplay.Camera;
using DeadSpace.Gameplay.Combat;
using DeadSpace.Gameplay.Player;
using DeadSpace.Input;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace DeadSpace.Tests
{
    /// <summary>The gyro turns him only with the weapon raised, and shots, wounds and blasts shake the pad.</summary>
    public class GyroRumbleTests
    {
        private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;

        private Gamepad _pad;
        private UnityEngine.InputSystem.Gyroscope _gyro;
        private bool _background;

        [TearDown]
        public void TearDown()
        {
            Rumble.Enabled = false;
            Rumble.Stop();
            GyroAim.Scale = 0f;
            if (_pad != null) InputSystem.RemoveDevice(_pad);
            if (_gyro != null) InputSystem.RemoveDevice(_gyro);
            _pad = null;
            _gyro = null;
            Application.runInBackground = _background;
        }

        [UnityTest]
        public IEnumerator GyroAndVibration()
        {
            _background = Application.runInBackground;
            Application.runInBackground = true;
            yield return GameUnderTest.Start(15);
            var player = Object.FindAnyObjectByType<PlayerController>();
            var health = player.GetComponent<PlayerHealth>();
            var view = Object.FindAnyObjectByType<ThirdPersonCamera>();
            _pad = InputSystem.AddDevice<Gamepad>();
            _gyro = InputSystem.AddDevice<UnityEngine.InputSystem.Gyroscope>();
            GyroAim.Scale = 1f;
            Rumble.Enabled = true;
            for (var until = Time.time + 0.5f; Time.time < until;) yield return null;

            // Turning right at 40 degrees a second, weapon down: nothing.
            yield return Hold(new GamepadState(), 0.4f);
            var before = player.transform.eulerAngles.y;
            yield return Hold(new GamepadState(), 0.5f);
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(before, player.transform.eulerAngles.y)), Is.LessThan(0.5f), "weapon down");

            // Raised: he turns with it.
            var aim = new GamepadState { leftTrigger = 1f };
            yield return Hold(aim, 0.6f);
            Assert.That(view.IsAiming, Is.True, "the weapon is up");
            before = player.transform.eulerAngles.y;
            var began = Time.unscaledTime;
            yield return Hold(aim, 0.5f);
            var turned = Mathf.DeltaAngle(before, player.transform.eulerAngles.y);
            Assert.That(turned, Is.EqualTo(40f * (Time.unscaledTime - began)).Within(6f), "raised");

            // A shot.
            Assert.That(Rumble.Low + Rumble.High, Is.Zero, "still before the shot");
            aim.rightTrigger = 1f;
            var shook = 0f;
            for (var until = Time.time + 0.4f; Time.time < until;)
            {
                Send(aim, 0f);
                yield return null;
                shook = Mathf.Max(shook, Rumble.Low + Rumble.High);
            }
            Assert.That(shook, Is.GreaterThan(0.2f), "the shot");
            yield return Hold(new GamepadState(), 1f);
            Assert.That(Rumble.Low + Rumble.High, Is.Zero, "and it stops");

            health.TakeHit(new HitInfo(5f, player.transform.position, Vector3.up, Vector3.down, null, Vector3.zero));
            Assert.That(Rumble.Low, Is.GreaterThan(0.2f), "a wound");
            yield return Hold(new GamepadState(), 1f);

            RangeHit.Explode(player.transform.position + Vector3.right * 6f, 3f, 0f, DamageSource.Explosion, 0);
            Assert.That(Rumble.Low, Is.GreaterThan(0.1f), "a blast near him");
            Rumble.Stop();
            RangeHit.Explode(player.transform.position + Vector3.right * 40f, 3f, 0f, DamageSource.Explosion, 0);
            Assert.That(Rumble.Low, Is.Zero, "a blast far off");
        }

        private IEnumerator Hold(GamepadState state, float seconds)
        {
            for (var until = Time.time + seconds; Time.time < until;)
            {
                Send(state, 40f);
                yield return null;
            }
        }

        private void Send(GamepadState state, float degreesRight)
        {
            if (!_pad.enabled) InputSystem.EnableDevice(_pad);
            // A stick barely off its rest keeps the pad the device in use.
            InputSystem.QueueStateEvent(_pad, state);
            if (!_gyro.enabled) return;
            using (StateEvent.From(_gyro, out var e))
            {
                _gyro.angularVelocity.WriteValueIntoEvent(new Vector3(0f, -degreesRight * Mathf.Deg2Rad, 0f), e);
                InputSystem.QueueEvent(e);
            }
        }
    }
}
