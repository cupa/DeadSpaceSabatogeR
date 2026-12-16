using UnityEngine;

namespace DeadSpace.Input
{
    /// <summary>
    /// The original's motion gestures, as pure logic: accelerometer samples in, triggers out.
    /// <list type="bullet">
    /// <item>Tilt (InputForwarderAccelActionRollRate, event 7: the alt fire switch): the roll,
    /// atan2(x, √(y² + z²)) of the reading (Accelerometer::GetRoll), past 15° (Tweaks 0x1ac) while it turns faster
    /// than 3.49 rad/s (0x1b0); then not again for 1 s (0x1a8).</item>
    /// <item>Shake (two InputForwarderAccelActionMax, event 0xc: the zero-G jump): a jolt over 2 g (0x1b8) pointing
    /// within 0.75 (0x1b4) of the device's -z or -y; then not again for 500 ms.</item>
    /// </list>
    /// Readings are in g, in the screen's frame: x to the right, y up, z out of the screen.
    /// </summary>
    public sealed class TiltShake
    {
        public const float RollDegrees = 15f;
        public const float RollRate = 3.49f;
        public const float TiltCooldown = 1f;
        public const float ShakeDot = 0.75f, ShakeG = 2f;
        public const float ShakeCooldown = 0.5f;
        // Accelerometer::GetRoll gives 0 when the y-z part is all but nothing.
        private const float FlatEpsilon = 0.001f;

        private static readonly Vector3[] ShakeAxes = { new(0f, 0f, -1f), new(0f, -1f, 0f) };

        private float _lastRoll;
        private bool _hasRoll;
        private float _tiltWait;
        private readonly float[] _shakeWait = new float[ShakeAxes.Length];

        /// <summary>
        /// The Steam Deck's accelerometer reads only ±2 g an axis, so the phone's "over 2 g" is reached only with one
        /// axis already at its limit: a jolt of 1.5 g, half again gravity, does there what 2 g does on a phone.
        /// </summary>
        public const float DeckShakeG = 1.5f;

        /// <summary>How hard (g) a jolt must be to shake: <see cref="ShakeG"/>, or less for a sensor that tops out.</summary>
        public float ShakeThreshold { get; set; } = ShakeG;

        public bool Tilted { get; private set; }
        public bool Shaken { get; private set; }

        /// <summary>The roll of a reading, radians.</summary>
        public static float Roll(Vector3 g)
        {
            var yz = Mathf.Sqrt(g.y * g.y + g.z * g.z);
            return yz <= FlatEpsilon ? 0f : Mathf.Atan2(g.x, yz);
        }

        public void Reset()
        {
            _hasRoll = false;
            _tiltWait = 0f;
            for (var i = 0; i < _shakeWait.Length; i++) _shakeWait[i] = 0f;
            Tilted = Shaken = false;
        }

        /// <summary>One reading, <paramref name="deltaTime"/> seconds after the last.</summary>
        public void Update(Vector3 reading, float deltaTime)
        {
            Tilted = Shaken = false;
            if (_tiltWait > 0f) _tiltWait -= deltaTime;
            for (var i = 0; i < _shakeWait.Length; i++)
                if (_shakeWait[i] > 0f) _shakeWait[i] -= deltaTime;

            var roll = Roll(reading);
            var rate = _hasRoll && deltaTime > 0f ? (roll - _lastRoll) / deltaTime : 0f;
            _lastRoll = roll;
            _hasRoll = true;
            if (_tiltWait <= 0f && Mathf.Abs(roll) > RollDegrees * Mathf.Deg2Rad && Mathf.Abs(rate) > RollRate)
            {
                Tilted = true;
                _tiltWait = TiltCooldown;
            }

            var size = reading.magnitude;
            if (size <= ShakeThreshold) return;
            var way = reading / size;
            for (var i = 0; i < ShakeAxes.Length; i++)
            {
                if (_shakeWait[i] > 0f || Vector3.Dot(way, ShakeAxes[i]) <= ShakeDot) continue;
                Shaken = true;
                _shakeWait[i] = ShakeCooldown;
            }
        }
    }
}
