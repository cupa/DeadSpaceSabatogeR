using System;
using DeadSpace.Gameplay.Combat;
using UnityEngine;

namespace DeadSpace.Gameplay.Player
{
    /// <summary>
    /// The player's health. Enemies damage the player through <see cref="IDamageable"/>. There are no health packs
    /// to use: like the original (GameObjectPlayable::updateAutoHealthRefill) health refills on its own once Isaac
    /// has gone 5 s without being hurt (Tweaks 0xa8), at 2.5 a second (0xac), 3.5 from the third suit (0xb0, 0xb4)
    /// and 4.5 in the fourth (0xb8, 0xbc).
    /// </summary>
    public sealed class PlayerHealth : MonoBehaviour, IDamageable
    {
        // GameObjectPlayable::getHealthMax: 200 (Tweaks 0xe0), +25 a RIG hit point node (0xe4).
        [SerializeField] private float maxHealth = 200f;

        private const float RefillDelay = 5f;
        private const float RefillRate = 2.5f, SuitThreeRefillRate = 3.5f, SuitFourRefillRate = 4.5f;

        private PlayerOutfit _outfit;
        private float _sinceHurt;

        /// <summary>Whether health refills on its own (never on Nightmare, see <see cref="GameDifficulty"/>).</summary>
        public bool AutoRefill { get; set; } = true;

        /// <summary>Damage taken is scaled by this, on top of the suit, the Defense module and the difficulty.</summary>
        public float DamageScale { get; set; } = 1f;

        public float Health { get; private set; }
        public float MaxHealth => maxHealth;
        public bool IsDead => Health <= 0f;

        /// <summary>Raised with the damage amount after a hit lands.</summary>
        public event Action<float> Damaged;

        /// <summary>
        /// A blast hit him and he lived (GameObjectPlayable::onDamageReceived: an explosion's hit carries flag 4,
        /// which knocks him down, knockdown state 0). Raised before <see cref="Damaged"/>. His own Line Gun mines
        /// (object type 0x3d) never knock him down (Tweaks 0xb3d is off).
        /// </summary>
        public event Action Blasted;
        public event Action Died;

        private void Awake()
        {
            Health = maxHealth;
            _outfit = GetComponent<PlayerOutfit>();
        }

        private void Update()
        {
            _sinceHurt += Time.deltaTime;
            if (!AutoRefill || !GameDifficulty.AutoHealthRefill || IsDead || Health >= maxHealth || _sinceHurt <= RefillDelay) return;
            if (_outfit == null) _outfit = GetComponent<PlayerOutfit>();
            // The original counts suits from 0: levels 2 and 3 are the third and fourth suits.
            var suit = _outfit != null ? _outfit.Suit - 1 : 0;
            var rate = suit >= 3 ? SuitFourRefillRate : suit >= 2 ? SuitThreeRefillRate : RefillRate;
            Health = Mathf.Min(maxHealth, Health + rate * Time.deltaTime);
        }

        /// <summary>Takes no harm (a hallucination's monsters can't really hurt him).</summary>
        public bool Invulnerable { get; set; }

        // GameObjectPlayable::onDamageReceived: the second and third suits take 0.9x (Tweaks 0xd0, 0xd4), the fourth
        // 0.8x (0xd8, 0xdc); the Defense module 0.75x and the difficulty on top.
        private const float SuitDamageScale = 0.9f, BestSuitDamageScale = 0.8f;

        private float TotalDamageScale()
        {
            if (_outfit == null) _outfit = GetComponent<PlayerOutfit>();
            var suit = _outfit != null ? _outfit.Suit - 1 : 0;
            var scale = suit >= 3 ? BestSuitDamageScale : suit >= 1 ? SuitDamageScale : 1f;
            return scale * DlcModules.PlayerDamageScale * GameDifficulty.DamageTakenScale * DamageScale;
        }

        public void TakeHit(in HitInfo hit)
        {
            if (IsDead || hit.Damage <= 0 || Invulnerable) return;
            var damage = hit.Damage * TotalDamageScale();
            _sinceHurt = 0f;
            Health = Mathf.Max(0f, Health - damage);
            if (!IsDead && hit.Source is DamageSource.Explosion or DamageSource.ExplosiveCan) Blasted?.Invoke();
            Damaged?.Invoke(damage);
            if (IsDead) Died?.Invoke();
        }

        /// <summary>
        /// Steady damage that isn't a blow (a grapple's HitEvent::initGrapple every frame): no flinch or hurt sound.
        /// </summary>
        public void Drain(float amount)
        {
            if (IsDead || amount <= 0f || Invulnerable) return;
            _sinceHurt = 0f;
            Health = Mathf.Max(0f, Health - amount * TotalDamageScale());
            if (IsDead) Died?.Invoke();
        }

        /// <summary>Dies outright (a grapple lost: the enemy's finishing move has already played).</summary>
        public void Kill()
        {
            if (IsDead) return;
            Health = 0f;
            Died?.Invoke();
        }

        /// <summary>A new maximum (the bench's HP nodes): what was gained is added to the health too.</summary>
        public void SetMaxHealth(float max)
        {
            var gain = Mathf.Max(0f, max - maxHealth);
            maxHealth = Mathf.Max(1f, max);
            if (!IsDead) Health = Mathf.Min(maxHealth, Health + gain);
        }

        /// <summary>Health as a checkpoint kept it.</summary>
        public void SetHealth(float health)
        {
            if (IsDead) return;
            Health = Mathf.Clamp(health, 1f, maxHealth);
        }

        public void Heal(float amount)
        {
            if (IsDead) return;
            Health = Mathf.Min(maxHealth, Health + amount);
        }
    }
}
