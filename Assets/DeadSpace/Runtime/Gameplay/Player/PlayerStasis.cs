using DeadSpace.Audio;
using DeadSpace.Gameplay.Effects;
using UnityEngine;

namespace DeadSpace.Gameplay.Player
{
    /// <summary>
    /// The stasis module (WeaponStasis). Isaac fires it while aiming (AC_FIRE_STASIS_&lt;weapon&gt;); the blast
    /// leaves his palm at the clip's "fire_stasis" trigger. It holds one charge (Tweaks 0x148, plus one per
    /// upgrade, 0x154) that refills on its own: 10 s after the last refill (0x160), the clock starting 1 s after
    /// a shot (0x16c), with the "stasis full" chime when topped up. Stasis lasts 8 s (0x130, +2 s per
    /// upgrade, 0x13c). Times are Normal's; <see cref="GameDifficulty"/> has the others.
    /// </summary>
    public sealed class PlayerStasis : MonoBehaviour
    {
        public const string Item = "WEAPON_STASIS";
        public const string FirePoint = "locator_stasis_firepoint";

        private const int BaseCharges = 1;
        private const int ChargesPerLevel = 1;
        private static float RefillSeconds => GameDifficulty.StasisRefillSeconds;
        private const string FireSound = "deadspace/stasis/stasis";
        private const string FullSound = "deadspace/props/stasis_full";

        private PlayerInventory _inventory;
        private Transform _firePoint;
        private Transform _view;
        private StasisEffects _effects;
        private SoundPlayer _sounds;
        private int _mask;
        private bool _unlocked;
        private float _refill;   // seconds towards the next charge (negative right after a shot)

        public int Level { get; set; }

        /// <summary>Bench duration upgrades (DUR nodes): each holds a target in stasis longer.</summary>
        public int DurationLevel { get; set; }

        /// <summary>How long a blast holds what it catches.</summary>
        public float Duration => GameDifficulty.StasisSeconds + GameDifficulty.StasisSecondsPerLevel * DurationLevel;

        /// <summary>The bench's figures with more duration / energy nodes bought.</summary>
        public float DurationWith(int levels) => GameDifficulty.StasisSeconds + GameDifficulty.StasisSecondsPerLevel * (DurationLevel + levels);
        public int MaxChargesWith(int levels) => BaseCharges + ChargesPerLevel * (Level + levels);
        public int Charges { get; private set; }
        public int MaxCharges => BaseCharges + ChargesPerLevel * Level;
        public bool IsAvailable => _unlocked || (_inventory != null && _inventory.Has(Item));
        public bool CanFire => IsAvailable && Charges > 0;

        /// <summary>0..1, including the progress towards the next charge (WeaponStasis::getStasisLevel).</summary>
        public float Fill => MaxCharges <= 0 ? 0f
            : Mathf.Clamp01((Charges + (Charges < MaxCharges ? Mathf.Max(0f, _refill) / RefillSeconds : 0f)) / MaxCharges);

        /// <summary>A charge was used.</summary>
        public event System.Action Fired;

        public void Initialize(PlayerInventory inventory, Transform firePoint, Transform view, StasisEffects effects,
            SoundPlayer sounds, int mask)
        {
            _inventory = inventory;
            _firePoint = firePoint;
            _view = view;
            _effects = effects;
            _sounds = sounds;
            _mask = mask;
            Charges = MaxCharges;
        }

        /// <summary>Owns the module without having picked it up (starting past the level it is found in).</summary>
        public void Unlock() => _unlocked = true;

        /// <summary>Spends a charge and sends the blast towards <paramref name="aimPoint"/>.</summary>
        public bool Launch(Vector3 aimPoint)
        {
            if (!CanFire) return false;
            Charges--;
            _refill = -GameDifficulty.StasisRefillDelay;
            var origin = _firePoint != null ? _firePoint.position : transform.position + Vector3.up * 1.3f;
            var direction = aimPoint - origin;
            if (direction.sqrMagnitude < 0.01f && _view != null) direction = _view.forward;
            _effects?.Fire(origin, direction, Duration, _mask);
            _sounds?.Play(FireSound, origin, priority: true);
            Fired?.Invoke();
            return true;
        }

        private void Update()
        {
            if (!IsAvailable || Charges >= MaxCharges) return;
            _refill += Time.deltaTime;
            if (_refill < RefillSeconds) return;
            _refill = 0f;
            Charges++;
            if (Charges == MaxCharges) _sounds?.Play(FullSound, transform.position, priority: true);
        }
    }
}
