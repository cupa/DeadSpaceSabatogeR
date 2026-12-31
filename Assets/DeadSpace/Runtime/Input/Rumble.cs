using UnityEngine;
using UnityEngine.InputSystem;

namespace DeadSpace.Input
{
    /// <summary>
    /// The port's vibration, for shots, wounds and blasts (Options > Controls): a pad's motors, or a phone's own. The
    /// original never vibrates (its engine has the code, but the game doesn't call it), so it is off unless chosen.
    /// </summary>
    public sealed class Rumble : MonoBehaviour
    {
        /// <summary>The options' Vibration.</summary>
        public static bool Enabled { get; set; }

        /// <summary>What is being asked of the motors now: the deep one and the light one, 0-1.</summary>
        public static float Low { get; private set; }
        public static float High { get; private set; }

        private static float _left;
        private static bool _fresh;

        private GameInput _input;
        private Gamepad _shaking;
        private float _sentLow, _sentHigh;

        public void Initialize(GameInput input) => _input = input;

        /// <summary>A shake; with one still running, the stronger of the two for the longer.</summary>
        public static void Pulse(float low, float high, float seconds)
        {
            if (!Enabled || seconds <= 0f) return;
            low = Mathf.Clamp01(low);
            high = Mathf.Clamp01(high);
            // A phone's motor is started anew only by a shake that adds to the one it is on.
            if (_left <= 0f || Mathf.Max(low, high) >= Mathf.Max(Low, High)) _fresh = true;
            Low = _left > 0f ? Mathf.Max(Low, low) : low;
            High = _left > 0f ? Mathf.Max(High, high) : high;
            _left = Mathf.Max(_left, seconds);
        }

        public static void Stop()
        {
            Low = High = _left = 0f;
            _fresh = false;
        }

        private void LateUpdate()
        {
            // Nothing shakes in a pause or a menu, nor in the hands of someone at the keyboard.
            if (!Enabled || Time.timeScale == 0f || _input == null || _input.IsMenuMode || _input.CurrentDevice == ControlDevice.KeyboardMouse) Stop();
            Send(Low, High);
            if (_left > 0f && (_left -= Time.unscaledDeltaTime) <= 0f) Stop();
        }

        private void Send(float low, float high)
        {
            var pad = _input != null && _input.CurrentDevice == ControlDevice.Gamepad ? Gamepad.current : null;
            if (_shaking != null && _shaking != pad)
            {
                if (_shaking.added) _shaking.ResetHaptics();
                _shaking = null;
                _sentLow = _sentHigh = 0f;
            }
            var fresh = _fresh;
            _fresh = false;
            if (fresh && low + high > 0f) PhoneVibration.Pulse(Mathf.Max(low, high), _left, pad != null);
            if (Mathf.Approximately(low, _sentLow) && Mathf.Approximately(high, _sentHigh)) return;
            if (low + high <= 0f) PhoneVibration.Stop();
            _sentLow = low;
            _sentHigh = high;
            if (pad != null)
            {
                pad.SetMotorSpeeds(low, high);
                _shaking = pad;
            }
            // Unity has no rumble for pads on Linux: the Steam Deck's own motors are driven directly.
            DeckMotion.Rumble(pad != null ? low : 0f, pad != null ? high : 0f);
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused) Silence();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) Silence();
        }

        private void OnDisable() => Silence();

        private void Silence()
        {
            Stop();
            Send(0f, 0f);
        }
    }
}
