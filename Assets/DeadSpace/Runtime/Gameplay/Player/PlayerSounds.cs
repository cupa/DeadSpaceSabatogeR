using System;
using System.Collections.Generic;
using DeadSpace.Animation;
using DeadSpace.Audio;
using DeadSpace.Gameplay.Weapons;
using UnityEngine;

namespace DeadSpace.Gameplay.Player
{
    /// <summary>
    /// The player's sounds: footsteps and stomp from the animation triggers, weapon fire / reload / alt-mode,
    /// and hurt sounds. The reload's closing sound is timed by the weapon model's own "reload" trigger.
    /// </summary>
    public sealed class PlayerSounds : MonoBehaviour
    {
        private const string Footstep = "deadspace/player/movement/footstep";
        private const string FootstepRun = "deadspace/player/movement/footstep_run";
        // GameObjectPlayable::onAnimTrigger: the floor's collision material (GameObject::snapToFloor) picks the step.
        private const string FootstepMetal = "deadspace/player/movement/footstep_metal";
        private const string FootstepMetalRun = "deadspace/player/movement/footstep_metal_run";
        private const string FootstepRock = "deadspace/player/movement/footstep_rock";
        private const string FootstepRockRun = "deadspace/player/movement/footstep_rock_run";
        private const string MetalFloor = "mat_col_floor_metal_02";
        private const string RockFloor = "mat_col_floor_rock_01";
        private const float FloorProbe = 1.5f;
        private const string Stomp = "deadspace/player/movement/stomp";
        private const string StompFoot = "Rankle";
        private Transform _ankle;

        private Transform FindAnkle()
        {
            foreach (var t in GetComponentsInChildren<Transform>(includeInactive: true))
                if (t.name == StompFoot) return t;
            return null;
        }
        // Vandal's effort grunt as the stomp starts (GameObjectPlayable::startStomp).
        private const string StompGrunt = "deadspace/player/attack/attack";
        private const string PlasmaSaw = "deadspace/plasma_saw/plasma_saw";
        // The saw biting into an enemy (GameObjectPlayable::doSlash).
        private const string SawHitFlesh = "deadspace/ripper_blade/hit_flesh";
        private const string DamageNormal = "deadspace/player/damage/normal";
        private const string DamageHeavy = "deadspace/player/damage/heavy";
        // GameObjectPlayable::changeWeapon.
        private const string WeaponSwitch = "deadspace/ui/weapon_switch";

        // GameObjectPlayable::setHealth: the suit warns as health falls through half and through a quarter.
        private const string HealthLowVoice = "deadspace/suit/status/health_low";
        private const string HealthCriticalVoice = "deadspace/suit/status/health_critical";
        private const float HealthLowFraction = 0.5f, HealthCriticalFraction = 0.25f;
        private float _lastHealthFraction = 1f;

        /// <summary>Hits at least this strong use the heavy hurt sound.</summary>
        private const float HeavyDamage = 25f;

        private SoundPlayer _sounds;
        private CharacterAnimator _animator;
        private PlayerArsenal _arsenal;
        private PlayerHealth _health;
        private Func<Weapon, float> _reloadEndFraction;
        private readonly List<(Weapon Weapon, Action Fired, Action<float> Reload, Action Alt)> _hooks = new();
        private Weapon _reloading;
        private float _reloadEndAt = -1f;
        private SoundHandle _reload;

        /// <param name="reloadEndFraction">Point in each weapon's reload (0..1) where the closing sound plays.</param>
        public void Initialize(SoundPlayer sounds, CharacterAnimator animator, PlayerArsenal arsenal, PlayerHealth health,
            Func<Weapon, float> reloadEndFraction)
        {
            _sounds = sounds;
            _animator = animator;
            _arsenal = arsenal;
            _health = health;
            _reloadEndFraction = reloadEndFraction;

            _animator.Triggered += OnTriggered;
            foreach (var weapon in arsenal.Weapons)
            {
                if (weapon == null) continue;
                var w = weapon;
                Action fired = () => OnFired(w);
                Action<float> reload = d => OnReloadStarted(w, d);
                Action alt = () => OnAltModeChanged(w);
                w.Fired += fired;
                w.ReloadStarted += reload;
                w.AltModeChanged += alt;
                _hooks.Add((w, fired, reload, alt));
            }
            _health.Damaged += OnDamaged;
            _health.Died += OnDied;
        }

        private void OnDestroy()
        {
            if (_animator != null) _animator.Triggered -= OnTriggered;
            foreach (var (weapon, fired, reload, alt) in _hooks)
            {
                if (weapon == null) continue;
                weapon.Fired -= fired;
                weapon.ReloadStarted -= reload;
                weapon.AltModeChanged -= alt;
            }
            if (_health != null)
            {
                _health.Damaged -= OnDamaged;
                _health.Died -= OnDied;
            }
        }

        private void Update()
        {
            WarnHealth();
            if (_reloadEndAt < 0f || Time.time < _reloadEndAt) return;
            _reloadEndAt = -1f;
            // Not if the weapon was put away before its clip went home.
            if (_reloading != null && _reloading == _arsenal.Current && _reloading.Definition.ReloadEndSound != null)
                _sounds.PlayAttached(_reloading.Definition.ReloadEndSound, _reloading.transform, priority: true);
        }

        /// <summary>Critical as health drops to a quarter or below, otherwise low as it drops to half or below.</summary>
        private void WarnHealth()
        {
            if (_health == null || _health.MaxHealth <= 0f) return;
            var fraction = _health.Health / _health.MaxHealth;
            var was = _lastHealthFraction;
            _lastHealthFraction = fraction;
            if (_health.IsDead || fraction >= was) return;
            if (was > HealthCriticalFraction && fraction <= HealthCriticalFraction)
                _sounds.Play(HealthCriticalVoice, transform.position);
            else if (was > HealthLowFraction && fraction <= HealthLowFraction)
                _sounds.Play(HealthLowVoice, transform.position);
        }

        /// <summary>
        /// The collision material under Isaac's feet (snapToFloor's ray). Floors named after metal grating
        /// ("mat_col_floor_metal_02") ring, rock ("mat_col_floor_rock_01") crunches; the rest (including the plain
        /// "_metal_01" decks) take the ordinary step.
        /// </summary>
        private string Floor()
        {
            var from = transform.position + transform.up * 0.5f;
            if (!Physics.Raycast(from, -transform.up, out var hit, FloorProbe, GameLayers.EnemyObstacleMask, QueryTriggerInteraction.Ignore))
                return null;
            return hit.collider.TryGetComponent<DeadSpace.World.CollisionSurfaces>(out var surfaces) ? surfaces.NameOf(hit.triangleIndex) : null;
        }

        private static string FootstepFor(string floor, bool running)
        {
            if (floor != null && floor.StartsWith(MetalFloor, StringComparison.Ordinal)) return running ? FootstepMetalRun : FootstepMetal;
            if (floor != null && floor.StartsWith(RockFloor, StringComparison.Ordinal)) return running ? FootstepRockRun : FootstepRock;
            return running ? FootstepRun : Footstep;
        }

        private void OnTriggered(string id)
        {
            switch (id)
            {
                case "footstep":
                case "footstep_run":
                    _sounds.Play(FootstepFor(Floor(), id == "footstep_run"), transform.position);
                    break;
                case "sfx_plasmasaw":
                    _sounds.PlayAttached(PlasmaSaw, transform, priority: true);
                    break;
                // Both the clip's sound cue and the blow itself sound at the right ankle (onAnimTrigger).
                case "sfx_stomp":
                case "stomp":
                    _ankle ??= FindAnkle();
                    _sounds.Play(Stomp, _ankle != null ? _ankle.position : transform.position, priority: true);
                    break;
            }
        }

        /// <summary>The saw cut into an enemy at <paramref name="point"/>.</summary>
        public void PlaySawHit(Vector3 point) => _sounds.Play(SawHitFlesh, point, priority: true);

        /// <summary>The grunt as a stomp starts.</summary>
        public void PlayStompGrunt() => _sounds.PlayAttached(StompGrunt, transform, priority: true);

        /// <summary>The weapon in hand changed.</summary>
        public void PlayWeaponSwitch()
        {
            _sounds.Stop(_reload);
            _reloadEndAt = -1f;
            _sounds.Play2D(WeaponSwitch);
        }

        private void OnFired(Weapon weapon)
        {
            var definition = weapon.Definition;
            var sound = weapon.AltMode && definition.AltFireSound != null ? definition.AltFireSound : definition.FireSound;
            if (sound != null) _sounds.Play(sound, weapon.BarrelEnd.position, priority: true);
        }

        private void OnReloadStarted(Weapon weapon, float duration)
        {
            _reloading = weapon;
            _reload = _sounds.PlayAttached(weapon.Definition.ReloadSound, weapon.transform, priority: true);
            _reloadEndAt = Time.time + duration * _reloadEndFraction(weapon);
        }

        // GameObjectPlayable::onEvent 7: switching fire mode plays the plasma cutter's rotate sound whatever the
        // weapon (the corer, line gun and ripper have none of their own), then the weapon's own onTilt runs.
        private const string ModeSwitch = "deadspace/plasma_cutter/rotate";

        private void OnAltModeChanged(Weapon weapon) => _sounds.PlayAttached(ModeSwitch, weapon.transform, priority: true);

        private void OnDamaged(float amount)
        {
            if (_health.IsDead) return;
            _sounds.PlayAttached(amount >= HeavyDamage ? DamageHeavy : DamageNormal, transform);
        }

        private void OnDied()
        {
            _sounds.Stop(_reload);
            _reloadEndAt = -1f;
            if (TryGetComponent<PlayerController>(out var player) && player.DeathAlreadyShown) return;
            _sounds.PlayAttached(DamageHeavy, transform);
        }
    }
}
