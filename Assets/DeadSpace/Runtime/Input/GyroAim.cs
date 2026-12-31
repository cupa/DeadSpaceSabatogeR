using UnityEngine;
using UnityEngine.InputSystem;

namespace DeadSpace.Input
{
    /// <summary>
    /// The port's gyro aiming: with the weapon raised, turning the device itself (a phone, a Steam Deck, a controller with a sensor)
    /// turns the aim. Turning is about the vertical, however the device is held, and tipping it is about its own long
    /// side. Not in the original; off unless chosen (Options > Controls).
    /// </summary>
    public static class GyroAim
    {
        /// <summary>Turns slower than this (degrees a second) are scaled down, so a sensor's noise and drift don't creep.</summary>
        public const float SteadyRate = 1.5f;
        private const float SensorHz = 100f;
        // How quickly the vertical follows the accelerometer (which also feels the hand's own jolts).
        private const float UprightSeconds = 0.25f;

        /// <summary>How far the aim turns for the device's turn (1 = the same angle); 0 is off.</summary>
        public static float Scale { get; set; }

        /// <summary>There is a gyro to aim with.</summary>
        public static bool Available => UnityEngine.InputSystem.Gyroscope.current != null || PadMotion.Available || DeckMotion.Available;

        private static Vector3 _up = Vector3.up;
        private static bool _hasUp;

        /// <summary>
        /// The view's turn for one frame, in degrees: x to the right, y up. <paramref name="rate"/> is the turning in
        /// degrees a second in the screen's frame (x right, y up, z out of it, counterclockwise about each), and
        /// <paramref name="up"/> the way up in that frame.
        /// </summary>
        public static Vector2 Turn(Vector3 rate, Vector3 up, float seconds)
        {
            var turn = new Vector2(-Vector3.Dot(rate, up.normalized), rate.x);
            return turn * (Mathf.Clamp01(turn.magnitude / SteadyRate) * seconds);
        }

        /// <summary>
        /// This frame's turn, scaled as the options say; zero while <paramref name="active"/> is false. A controller's
        /// sensor counts only while it is the device in use (<paramref name="padInUse"/>).
        /// </summary>
        internal static Vector2 Read(bool active, bool padInUse, bool hasGravity, Vector3 gravity)
        {
            var sensor = UnityEngine.InputSystem.Gyroscope.current;
            if (sensor != null && sensor.enabled != Scale > 0f)
            {
                if (Scale > 0f)
                {
                    InputSystem.EnableDevice(sensor);
                    sensor.samplingFrequency = SensorHz;
                }
                else InputSystem.DisableDevice(sensor);
            }
            if (Scale > 0f && sensor == null) PadMotion.KeepOn();
            if (!active || Scale <= 0f)
            {
                _hasUp = false;
                return Vector2.zero;
            }
            Vector3 rate;
            if (sensor != null) rate = TouchControls.ToScreen(sensor.angularVelocity.ReadValue()) * Mathf.Rad2Deg;
            else if (padInUse && PadMotion.TryRead(out rate, out var padUp))
            {
                hasGravity = true;
                gravity = padUp;
            }
            else if (!DeckMotion.TryReadTurn(out rate)) return Vector2.zero;

            if (hasGravity && gravity.sqrMagnitude > 0.01f)
            {
                // Phones read which way is down, the Deck and controllers which way is up.
                var up = (sensor != null && Accelerometer.current != null ? -gravity : gravity).normalized;
                _up = _hasUp ? Vector3.Slerp(_up, up, 1f - Mathf.Exp(-Time.unscaledDeltaTime / UprightSeconds)) : up;
                _hasUp = true;
            }
            else if (!_hasUp) _up = Vector3.up;
            return Turn(rate, _up, Time.unscaledDeltaTime) * Scale;
        }
    }
}
