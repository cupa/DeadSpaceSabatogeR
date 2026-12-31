using System;
using System.Collections.Generic;
using DeadSpace.Gameplay.Combat;
using DeadSpace.Gameplay.Weapons;
using DeadSpace.Input;
using UnityEngine;

namespace DeadSpace.Gameplay.Player
{
    /// <summary>What <see cref="Rumble"/> shakes for: his shots, his wounds, and blasts near him.</summary>
    public sealed class PlayerRumble : MonoBehaviour
    {
        // A blast is felt this many times as far off as it does harm.
        private const float FeltBeyond = 3f;
        // A hit this hard shakes as much as any.
        private const float HardHit = 50f;

        private PlayerArsenal _arsenal;
        private PlayerHealth _health;
        private readonly List<Action> _unhook = new();

        public void Initialize(PlayerArsenal arsenal, PlayerHealth health)
        {
            _arsenal = arsenal;
            _health = health;
            foreach (var weapon in arsenal.Weapons)
            {
                if (weapon == null) continue;
                var w = weapon;
                Action fired = () => OnFired(w);
                w.Fired += fired;
                _unhook.Add(() => w.Fired -= fired);
                if (w.PulseRifle is not { } rifle) continue;
                Action round = () => Rumble.Pulse(0.2f, 0.45f, 0.06f);
                rifle.RoundFired += round;
                _unhook.Add(() => rifle.RoundFired -= round);
            }
            _health.Damaged += OnDamaged;
            _health.Died += OnDied;
            RangeHit.Exploded += OnExploded;
        }

        private void OnDestroy()
        {
            foreach (var unhook in _unhook) unhook();
            _unhook.Clear();
            RangeHit.Exploded -= OnExploded;
            if (_health == null) return;
            _health.Damaged -= OnDamaged;
            _health.Died -= OnDied;
        }

        private void Update()
        {
            // The ripper's held blade and the corer's beam hum for as long as they run.
            var weapon = _arsenal != null ? _arsenal.Current : null;
            if (weapon != null && (weapon.HoldsBlade || weapon.HoldsBeam) && Time.deltaTime > 0f) Rumble.Pulse(0.15f, 0.35f, 0.1f);
        }

        private static void OnFired(Weapon weapon)
        {
            switch (weapon.Definition.Kind)
            {
                case WeaponKind.LineGun:
                    Rumble.Pulse(0.8f, 0.6f, 0.2f);
                    break;
                case WeaponKind.Corer:
                    Rumble.Pulse(0.7f, 0.5f, 0.2f);
                    break;
                case WeaponKind.BurstRifle: // each of its rounds
                    break;
                default:
                    Rumble.Pulse(0.35f, 0.55f, 0.1f);
                    break;
            }
        }

        private static void OnDamaged(float amount)
        {
            var hard = Mathf.Clamp01(amount / HardHit);
            Rumble.Pulse(Mathf.Lerp(0.4f, 1f, hard), Mathf.Lerp(0.3f, 0.8f, hard), Mathf.Lerp(0.15f, 0.35f, hard));
        }

        private static void OnDied() => Rumble.Pulse(1f, 0.8f, 0.5f);

        private void OnExploded(Vector3 centre, float radius)
        {
            var near = 1f - Vector3.Distance(centre, transform.position) / (radius * FeltBeyond);
            if (near > 0f) Rumble.Pulse(near, near * 0.7f, 0.4f);
        }
    }
}
