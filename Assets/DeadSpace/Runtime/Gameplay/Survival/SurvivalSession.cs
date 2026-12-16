using System;
using System.Collections.Generic;
using DeadSpace.Audio;
using DeadSpace.Gameplay.Player;
using UnityEngine;

namespace DeadSpace.Gameplay.Survival
{
    /// <summary>The two Survival games (GameModeSurvival::SurvivalType).</summary>
    public enum SurvivalMode { Endless = 1, Timed = 2 }

    /// <summary>What a Survival game ended with (TimedSurvivalResults / EndlessSurvivalResults).</summary>
    public sealed class SurvivalResults
    {
        public SurvivalMode Mode;
        public string LevelId;
        public readonly Dictionary<(EnemyKind Kind, bool Uber), int> Kills = new();
        public int Limbs;
        public int BestCombo;
        public float Seconds;
        public int ComboCredits;

        public int KillsOf(EnemyKind kind, bool uber) => Kills.TryGetValue((kind, uber), out var n) ? n : 0;

        /// <summary>
        /// The total (EndlessSurvivalResults::NextSum): each kill's worth by type (GameObject::getObjectSurvivalScore),
        /// 10 a severed limb (Tweaks 0x1060), 1000 for the best combo (0x1064), 10 a second survived (0.01 a ms, 0x1068).
        /// </summary>
        public int Total
        {
            get
            {
                var total = 0f;
                foreach (var pair in Kills) total += SurvivalSession.ScoreOf(pair.Key.Kind, pair.Key.Uber) * pair.Value;
                total += Limbs * 10f + BestCombo * 1000f + Seconds * 1000f * 0.01f;
                return Mathf.RoundToInt(total);
            }
        }

        /// <summary>Credits banked for the Story: a tenth of the total (0x106c) plus what combos paid out.</summary>
        public int Credits => Mathf.RoundToInt(Total * 0.1f) + ComboCredits;
    }

    /// <summary>
    /// A Survival game (GameModeSurvival, iOS release). Every hit on a necromorph (and on an explosive can, a won
    /// lurker tug of war, a swarm creature's death) adds to the combo, which lapses
    /// 6 s after the last hit (Tweaks 0xfc0; losing a combo of 10 or more plays combo_lost). Reaching 10/20/30/40/50
    /// pays 50/100/500/1000/5000 credits (0x1014.. / 0x1028..), and per mode: in "5 Minutes to Kill" (Timed) 1/2/5/10/20 s
    /// more time (0x1000..), on top of the time each kill buys by type (getObjectSurvivalTimePlus); in Endless, where
    /// health doesn't regenerate, 5/15/25/35/100 health (0xfc4..). Timed ends when the clock runs out (the alarm
    /// sounds in the last 20 s, 0x10cc); both end when Isaac dies.
    /// </summary>
    public sealed class SurvivalSession : MonoBehaviour
    {
        public const float TimedSeconds = 300f;
        private const float ComboSeconds = 6f;
        private const float AlarmSeconds = 20f;
        private const int MaxComboMilestone = 50;
        private const string ComboLostSound = "deadspace/ui/combo_lost";
        private const string ComboMaxSound = "deadspace/ui/combo_max";
        private const string HealthSound = "deadspace/ui/health_bonus";
        private const string AlarmSound = "deadspace/props/alarms/alarm_01";

        private static readonly int[] Milestones = { 10, 20, 30, 40, 50 };
        private static readonly int[] MilestoneCredits = { 50, 100, 500, 1000, 5000 };
        private static readonly float[] MilestoneSeconds = { 1f, 2f, 5f, 10f, 20f };
        private static readonly float[] MilestoneHealth = { 5f, 15f, 25f, 35f, 100f };

        /// <summary>Colours of the combo's payouts on the HUD (0x103c..0x104c / 0xfd8..).</summary>
        public static readonly Color[] MilestoneColors =
        {
            new Color32(0x00, 0xFF, 0x00, 0xFF), new Color32(0xFC, 0xFF, 0x00, 0xFF), new Color32(0xFF, 0x90, 0x00, 0xFF),
            new Color32(0xFF, 0x00, 0x00, 0xFF), Color.white,
        };

        private PlayerHealth _health;
        private PlayerGrapple _grapple;
        private SoundPlayer _sounds;
        private SoundHandle _alarm;
        private float _comboLeft;
        private int _lastFrameHit = -1;

        public SurvivalMode Mode { get; private set; }
        public SurvivalResults Results { get; } = new();
        public bool HasEnded { get; private set; }

        /// <summary>Seconds left (Timed) or survived (Endless).</summary>
        public float Clock { get; private set; }

        public int Combo { get; private set; }

        /// <summary>0..1 of the combo's time left (the HUD's cooldown bar).</summary>
        public float ComboFill => Combo > 0 ? Mathf.Clamp01(_comboLeft / ComboSeconds) : 0f;

        // The combo's pulse on the HUD (GameModeSurvival's AnimTimer, GetComboBarAnimFactor): each payout starts
        // three quick blips over 500 ms (AnimTimer type 0x11, sin(pi x) three times over); from 50 on it throbs
        // every 500 ms until the combo drops back (type 4, smoothstep up and down, looping).
        private const float PulseSeconds = 0.5f;
        private float _pulseClock;
        private bool _pulsing, _pulseLoops;

        /// <summary>0..1, how far into its pulse the combo is (0 when not pulsing).</summary>
        public float ComboPulse
        {
            get
            {
                if (!_pulsing) return 0f;
                var t = Mathf.Clamp01(_pulseClock / PulseSeconds);
                if (!_pulseLoops)
                {
                    var blip = PulseSeconds / 3f;
                    return Mathf.Sin(Mathf.PI * (_pulseClock % blip) / blip);
                }
                return Mathf.SmoothStep(0f, 1f, t <= 0.5f ? 2f * t : 2f - 2f * t);
            }
        }

        private void StartPulse(bool loops)
        {
            _pulsing = true;
            _pulseLoops = loops;
            _pulseClock = 0f;
        }

        private void UpdatePulse(float dt)
        {
            if (!_pulsing) return;
            _pulseClock += dt;
            if (_pulseClock <= PulseSeconds) return;
            if (_pulseLoops) _pulseClock %= PulseSeconds;
            else _pulsing = false;
        }

        public event Action<float> TimeAdded;
        public event Action<int, Color> CreditsAdded;
        public event Action<float> HealthAdded;
        public event Action ComboChanged;
        public event Action<SurvivalResults> Ended;

        public void Initialize(SurvivalMode mode, string levelId, PlayerHealth health, SoundPlayer sounds, PlayerGrapple grapple = null)
        {
            // What else the original counts in the combo, each one hit with no shot to share (registerHit's id -1):
            // winning a lurker's tug of war, any swarm creature dying, a shot on an explosive can.
            _grapple = grapple;
            if (_grapple != null) _grapple.TugOfWarWon += RegisterOtherHit;
            Enemies.SwarmBrain.AnyDied += RegisterOtherHit;
            Level.ExplosiveCan.ShotByPlayer += RegisterOtherHit;
            Mode = mode;
            Results.Mode = mode;
            Results.LevelId = levelId;
            _health = health;
            _sounds = sounds;
            Clock = mode == SurvivalMode.Timed ? TimedSeconds : 0f;
            // Endless: no health coming back by itself.
            if (mode == SurvivalMode.Endless && health != null) health.AutoRefill = false;
            if (health != null) health.Died += End;
        }

        private void OnDestroy()
        {
            if (_health != null) _health.Died -= End;
            if (_grapple != null) _grapple.TugOfWarWon -= RegisterOtherHit;
            Enemies.SwarmBrain.AnyDied -= RegisterOtherHit;
            Level.ExplosiveCan.ShotByPlayer -= RegisterOtherHit;
            _sounds?.Stop(_alarm);
        }

        /// <summary>A necromorph was hit (GameModeSurvival::registerHit; one count per shot, here per frame).</summary>
        public void RegisterHit()
        {
            if (Time.frameCount == _lastFrameHit) return;
            _lastFrameHit = Time.frameCount;
            CountHit();
        }

        private void RegisterOtherHit() => CountHit();

        private void CountHit()
        {
            if (HasEnded) return;
            Combo++;
            _comboLeft = ComboSeconds;
            Results.BestCombo = Mathf.Max(Results.BestCombo, Combo);
            var step = Array.IndexOf(Milestones, Combo);
            if (step >= 0)
            {
                if (Mode == SurvivalMode.Timed) AddTime(MilestoneSeconds[step]);
                else if (_health != null && !_health.IsDead)
                {
                    _health.Heal(MilestoneHealth[step]);
                    _sounds?.PlayUI(HealthSound);
                    HealthAdded?.Invoke(MilestoneHealth[step]);
                }
                Results.ComboCredits += MilestoneCredits[step];
                CreditsAdded?.Invoke(MilestoneCredits[step], MilestoneColors[step]);
                if (Combo == MaxComboMilestone) _sounds?.PlayUI(ComboMaxSound);
                StartPulse(loops: false);
            }
            // GameModeSurvival::RegisterHit: at 50 and over it keeps throbbing; under, a throb finishes its beat.
            if (Combo >= MaxComboMilestone) { if (!(_pulsing && _pulseLoops)) StartPulse(loops: true); }
            else if (_pulseLoops) _pulseLoops = false;
            ComboChanged?.Invoke();
        }

        public void RegisterKill(EnemyKind kind, bool uber)
        {
            if (HasEnded) return;
            Results.Kills[(kind, uber)] = Results.KillsOf(kind, uber) + 1;
            if (Mode == SurvivalMode.Timed) AddTime(TimeFor(kind, uber));
        }

        public void RegisterLimb()
        {
            if (!HasEnded) Results.Limbs++;
        }

        private void AddTime(float seconds)
        {
            if (seconds <= 0f) return;
            Clock += seconds;
            TimeAdded?.Invoke(seconds);
        }

        private void Update()
        {
            if (HasEnded) return;
            var dt = Time.deltaTime;
            UpdatePulse(dt);
            if (Mode == SurvivalMode.Timed)
            {
                Clock -= dt;
                if (Clock <= 0f)
                {
                    Clock = 0f;
                    End();
                    return;
                }
                var alarm = Clock <= AlarmSeconds;
                if (alarm && _sounds != null && !_sounds.IsPlaying(_alarm)) _alarm = _sounds.Play2D(AlarmSound);
                else if (!alarm) _sounds?.Stop(_alarm);
            }
            else Clock += dt;

            if (Combo > 0)
            {
                _comboLeft -= dt;
                if (_comboLeft <= 0f)
                {
                    if (Combo >= 10) _sounds?.PlayUI(ComboLostSound);
                    Combo = 0;
                    ComboChanged?.Invoke();
                }
            }
        }

        private void End()
        {
            if (HasEnded) return;
            HasEnded = true;
            _sounds?.Stop(_alarm);
            Results.Seconds = Mode == SurvivalMode.Timed ? TimedSeconds - Clock : Clock;
            if (Mode == SurvivalMode.Timed) Results.Seconds = Mathf.Max(0f, Results.Seconds);
            Ended?.Invoke(Results);
        }

        /// <summary>Time a kill buys in Timed (GameObject::getObjectSurvivalTimePlus, Tweaks 0xf64..0xf8c).</summary>
        public static float TimeFor(EnemyKind kind, bool uber) => kind switch
        {
            EnemyKind.Brute => uber ? 120f : 90f,
            EnemyKind.Exploder => uber ? 2f : 1f,
            EnemyKind.Lurker => uber ? 4f : 2f,
            EnemyKind.Pregnant => uber ? 10f : 5f,
            EnemyKind.Swarm => 0.5f,
            _ => 1f,
        };

        /// <summary>A kill's worth in the total (GameObject::getObjectSurvivalScore, Tweaks 0xf94..0xfbc).</summary>
        public static float ScoreOf(EnemyKind kind, bool uber) => kind switch
        {
            EnemyKind.Brute => uber ? 10000f : 5000f,
            EnemyKind.Exploder => uber ? 300f : 150f,
            EnemyKind.Lurker => uber ? 400f : 200f,
            EnemyKind.Pregnant => uber ? 1000f : 500f,
            EnemyKind.Swarm => 50f,
            _ => 150f,
        };
    }
}
