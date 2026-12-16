using System.Collections.Generic;
using DeadSpace.Gameplay.Enemies;
using DeadSpace.Gameplay.Weapons;
using UnityEngine;

namespace DeadSpace.Gameplay.Effects
{
    /// <summary>Impact effects for the plasma cutter's bolts: blood on enemy hitboxes (the boss's too), sparks on everything else.</summary>
    public sealed class WeaponImpacts : MonoBehaviour
    {
        private ParticleEffects _effects;
        private readonly List<Weapon> _weapons = new();

        public void Initialize(ParticleEffects effects, IReadOnlyList<Weapon> weapons)
        {
            _effects = effects;
            foreach (var weapon in weapons)
            {
                if (weapon == null) continue;
                weapon.BoltHit += OnBoltHit;
                _weapons.Add(weapon);
            }
        }

        private void OnDestroy()
        {
            foreach (var weapon in _weapons)
                if (weapon != null) weapon.BoltHit -= OnBoltHit;
        }

        private void OnBoltHit(RaycastHit hit)
        {
            if (_effects == null) return;
            _effects.Play(WeaponContext.IsFlesh(hit.collider) ? ParticleEffects.BloodSpatter : ParticleEffects.ImpactSparks, hit.point, hit.normal);
        }
    }
}
