using System;
using DeadSpace.Animation;
using DeadSpace.Audio;
using DeadSpace.Gameplay.Level;
using UnityEngine;

namespace DeadSpace.Gameplay.Player
{
    /// <summary>
    /// Isaac's air in a vacuum (GameObjectPlayable::updateOxygen / stateTransitionO2). Stepping into a vacuum his
    /// suit starts on a full supply (getO2Max: 60 s, Tweaks 0xc8, plus 10 s a RIG air node); the digits flash three
    /// times over 0xcc (500 ms, O2 state 3: AnimTimer ThreeFlashes as their alpha) and then the air runs down a second
    /// a second (state 2). An O2 station can be used whenever it is running down, as often as he likes
    /// (triggerO2Refill: no cooldown, no limit): the count climbs back to full at 60 s a second (state 4, Tweaks 0xc8)
    /// and the digits flash again. Under 30% left the warning plays,
    /// and at nothing he suffocates. Back in air the count shows for 0xcc more and goes (state 1).
    /// The count is cyan, orange under 20 s (0xc4) and red under 10 s (0xc0), as setDisplayedO2 colours it.
    /// </summary>
    public sealed class PlayerOxygen : MonoBehaviour
    {
        private enum State { None, Lingering, Breathing, RollingUp, Refilling }

        private const float BaseSeconds = 60f;
        private const float LowFraction = 0.3f;
        private const float LingerSeconds = 0.5f;
        private const float RollUpSeconds = 0.5f;
        private const float RefillPerSecond = 60f;
        private const float OrangeBelow = 20f, RedBelow = 10f;
        private const string EnterSound = "deadspace/suit/locations/enter_vacuum";
        private const string LeaveSound = "deadspace/suit/locations/leave_vacuum";
        private const string LowVoice = "deadspace/suit/status/oxygen_low";
        private const string CriticalVoice = "deadspace/suit/status/oxygen_critical";
        // GameObjectPlayable::updateOxygen: under half the air Isaac breathes hard until he is out or refilled.
        private const string BreathSound = "deadspace/player/low_breath";
        private const float BreathFraction = 0.5f;
        private const string RefillSound = "deadspace/props/oxygen_refill";
        private const string SuffocateClip = "AC_DEATH_SUFFOCATE_ZERO_G";
        private static readonly Color Normal = new Color32(0, 255, 255, 255);
        private static readonly Color Low = new Color32(250, 160, 50, 255);
        private static readonly Color Critical = new Color32(255, 0, 0, 255);

        private PlayerHealth _health;
        private PlayerUpgrades _upgrades;
        private CharacterAnimator _animator;
        private SoundPlayer _sounds;
        private State _state;
        private float _linger;
        private float _rollUp;
        private bool _warnedLow, _warnedCritical;
        private SoundHandle _breath;

        /// <summary>Seconds of air left.</summary>
        public float Seconds { get; private set; }

        public float MaxSeconds => _upgrades != null ? _upgrades.AirSeconds : BaseSeconds;

        /// <summary>Whether the count is on show (in a vacuum, or just out of one).</summary>
        public bool Shown => _state != State.None;

        /// <summary>What the count shows: the air left.</summary>
        public float DisplayedSeconds => Seconds;

        /// <summary>
        /// How strongly the digits show: 1, except while they flash after entering a vacuum or a refill
        /// (AnimTimer::getValueThreeFlashes: each third of the time a half sine, 0 up to 1 and back).
        /// </summary>
        public float DigitAlpha
        {
            get
            {
                if (_state != State.RollingUp) return 1f;
                var t = Mathf.Clamp01(_rollUp / RollUpSeconds);
                var third = t > 2f / 3f ? t - 2f / 3f : t > 1f / 3f ? t - 1f / 3f : t;
                return Mathf.Sin(third * 3f * Mathf.PI);
            }
        }

        /// <summary>The count's colour now.</summary>
        public Color DisplayColor => Seconds < RedBelow ? Critical : Seconds < OrangeBelow ? Low : Normal;

        /// <summary>In a vacuum now.</summary>
        public bool InVacuum => _state is State.Breathing or State.RollingUp or State.Refilling;

        /// <summary>An O2 station can refill him now (triggerO2Refill: only while the air is running down).</summary>
        public bool CanRefill => _state == State.Breathing && _health != null && !_health.IsDead;

        public void Initialize(PlayerHealth health, CharacterAnimator animator, SoundPlayer sounds)
        {
            _health = health;
            _upgrades = GetComponent<PlayerUpgrades>();
            _animator = animator;
            _sounds = sounds;
        }

        /// <summary>An O2 station starts refilling the suit; false unless the air is running down.</summary>
        public bool Refill()
        {
            if (!CanRefill) return false;
            _state = State.Refilling;
            StopBreathing();
            _sounds?.PlayUI(RefillSound);
            return true;
        }

        private void StartRollUp()
        {
            _state = State.RollingUp;
            _rollUp = 0f;
        }

        private void StopBreathing()
        {
            if (_breath.IsValid) _sounds?.Stop(_breath);
            _breath = default;
        }

        private void Update()
        {
            if (_health == null || _health.IsDead)
            {
                StopBreathing();
                return;
            }
            var environment = LevelEnvironment.Current;
            var vacuum = environment != null && environment.IsVacuum(transform.position + Vector3.up);
            switch (_state)
            {
                case State.None:
                    if (!vacuum) return;
                    Seconds = MaxSeconds;
                    _warnedLow = _warnedCritical = false;
                    StartRollUp();
                    _sounds?.Play2D(EnterSound);
                    return;
                case State.Lingering:
                    if (vacuum) _state = State.Breathing;
                    else if ((_linger -= Time.deltaTime) <= 0f) _state = State.None;
                    return;
                case State.RollingUp:
                    // State 3 holds the air where it is; only state 2 uses it up.
                    if ((_rollUp += Time.deltaTime) >= RollUpSeconds) _state = State.Breathing;
                    return;
                case State.Refilling:
                    Seconds = Mathf.Min(MaxSeconds, Seconds + RefillPerSecond * Time.deltaTime);
                    if (Seconds < MaxSeconds) return;
                    _warnedLow = _warnedCritical = false;
                    StartRollUp();
                    return;
            }
            if (!vacuum)
            {
                _state = State.Lingering;
                _linger = LingerSeconds;
                StopBreathing();
                _sounds?.Play2D(LeaveSound);
                return;
            }
            Seconds = Mathf.Max(0f, Seconds - Time.deltaTime);
            if (Seconds < MaxSeconds * BreathFraction && _sounds != null && !_sounds.IsPlaying(_breath))
                _breath = _sounds.Play2D(BreathSound);
            if (!_warnedLow && Seconds < MaxSeconds * LowFraction)
            {
                _warnedLow = true;
                _sounds?.Play2D(LowVoice);
            }
            if (!_warnedCritical && Seconds < RedBelow)
            {
                _warnedCritical = true;
                _sounds?.Play2D(CriticalVoice);
            }
            if (Seconds > 0f) return;
            _health.Kill();
            _animator?.Play(SuffocateClip, 0.1f, restart: true);
        }
    }
}
