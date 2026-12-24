using System;
using System.Collections.Generic;
using DeadSpace.Gameplay.Combat;
using DeadSpace.Gameplay.Effects;
using DeadSpace.Import;
using UnityEngine;

namespace DeadSpace.Gameplay.Weapons
{
    /// <summary>
    /// A weapon held by the player: ammo, fire rate, reloading and alternate fire. The plasma cutter's bolts
    /// travel from each laser-sight origin towards the aim point, so the three bolts land on the three sight dots
    /// (each damageable target is hit at most once per shot); the other weapons make their shots through a
    /// <see cref="WeaponAction"/>. Alt mode turns the cutter's head; for the others it switches what Fire does.
    /// </summary>
    public sealed class Weapon : MonoBehaviour
    {
        private const float AltRotationDegrees = 90f;
        private const float AltRotationSpeed = 6f; // full turns of the blend per second

        private readonly HashSet<IDamageable> _hitThisShot = new();

        private Transform[] _sights;
        private Transform _rotateJoint;
        private Quaternion _rotateRest;
        private float _altBlend;
        private BoltTracers _tracers;
        private int _hitMask;
        private float _cooldown;
        private float _reloadRemaining;
        private WeaponAction _action;

        public WeaponDefinition Definition { get; private set; }

        /// <summary>What its hits count as.</summary>
        public DamageSource Source => Definition == null ? DamageSource.None : Definition.Kind switch
        {
            WeaponKind.PlasmaCutter => DamageSource.PlasmaCutter,
            WeaponKind.Ripper => DamageSource.Ripper,
            WeaponKind.LineGun => DamageSource.LineGun,
            WeaponKind.Corer => DamageSource.Corer,
            WeaponKind.BurstRifle => DamageSource.PulseRifle,
            _ => DamageSource.None,
        };
        public WeaponStats Stats { get; private set; }
        public int AmmoInClip { get; private set; }
        public int ReserveAmmo { get; set; }
        public bool AltMode { get; private set; }
        public bool IsReloading => _reloadRemaining > 0;
        public bool CanFire => !IsReloading && _cooldown <= 0 && (AmmoInClip > 0 || InfiniteAmmo) && !IsBusy;
        public bool NeedsReload => !InfiniteAmmo && AmmoInClip < Stats.ClipSize && ReserveAmmo > 0 && !IsBusy;

        /// <summary>A weapon that never needs ammo (the Heavy Pulse Rifle, GetAmmoPerClip 0).</summary>
        public bool InfiniteAmmo => Definition != null && Definition.InfiniteAmmo;

        /// <summary>Fire is being held this frame (an automatic weapon keeps firing while it is).</summary>
        public bool TriggerHeld { get; set; }

        /// <summary>The pulse rifle's heat and venting, or null for other weapons.</summary>
        internal BurstRifleAction PulseRifle => _action as BurstRifleAction;

        /// <summary>A held blade or beam is still out.</summary>
        public bool IsBusy => _action != null && _action.Busy;

        /// <summary>The ripper's blade is out in front of the gun (WeaponRipper::isHolding), not thrown.</summary>
        public bool HoldsBlade => _action is RipperAction && _action.Busy;

        /// <summary>The corer's beam is running (WeaponCorer::isHolding), its alt fire.</summary>
        public bool HoldsBeam => _action is CorerAction && _action.Busy;

        /// <summary>The weapon's laser sight.</summary>
        public LaserSight Sight { get; private set; }

        /// <summary>Where the sights converge this frame (set by the player from the camera).</summary>
        public Vector3 AimPoint { get; set; }

        /// <summary>The way the view looks along its aim (the laser sight keeps to it when the aim point is close).</summary>
        public Vector3 AimDirection { get; set; } = Vector3.forward;

        /// <summary>Start of the barrel (see <see cref="WeaponDefinition.BarrelStart"/>).</summary>
        public Transform BarrelStart { get; private set; }

        /// <summary>Replaces the barrel's start (a weapon whose model has no node along its barrel).</summary>
        public void SetBarrelStart(Transform start) => BarrelStart = start;

        /// <summary>Tip of the barrel: the centre laser sight.</summary>
        public Transform BarrelEnd => _sights[_sights.Length / 2];

        /// <summary>
        /// Where the aim takes the barrel's tip to be: the centre sight as the gun rests in the hand, kept still while
        /// the gun's own clips swing its parts (the ripper's blade housing carries its sight).
        /// </summary>
        public Transform AimEnd => _aimEnd != null ? _aimEnd : BarrelEnd;

        public void SetAimEnd(Transform end) => _aimEnd = end;

        private Transform _aimEnd;

        /// <summary>The laser sight origins (for the sight renderer).</summary>
        public IReadOnlyList<Transform> Sights => _sights;

        /// <summary>Raised after a shot is fired.</summary>
        public event Action Fired;

        /// <summary>Raised when a reload starts, with its duration in seconds.</summary>
        public event Action<float> ReloadStarted;

        /// <summary>Raised when alternate fire mode is switched.</summary>
        public event Action AltModeChanged;

        /// <summary>Raised for each bolt that hits something (world or enemy), for impact effects.</summary>
        public event Action<RaycastHit> BoltHit;

        public void Initialize(WeaponDefinition definition, WeaponStats stats, ModelInstance model, BoltTracers tracers,
            int hitMask, int reserveAmmo, WeaponContext context = null)
        {
            Definition = definition;
            Stats = stats;
            _tracers = tracers;
            _hitMask = hitMask;
            AmmoInClip = stats.ClipSize;
            ReserveAmmo = reserveAmmo;

            _sights = new Transform[definition.SightLocators.Length];
            for (var i = 0; i < _sights.Length; i++)
                _sights[i] = model.Find(definition.SightLocators[i]) ?? transform;

            BarrelStart = (definition.BarrelStart != null ? model.Find(definition.BarrelStart) : null) ?? transform;
            _rotateJoint = definition.AltRotateJoint != null ? model.Find(definition.AltRotateJoint) : null;
            if (_rotateJoint != null) _rotateRest = _rotateJoint.localRotation;
            Sight = GetComponent<LaserSight>();
            if (context != null)
                _action = definition.Kind switch
                {
                    WeaponKind.Ripper => new RipperAction(this, context),
                    WeaponKind.LineGun => new LineGunAction(this, context),
                    WeaponKind.Corer => new CorerAction(this, context),
                    WeaponKind.BurstRifle => new BurstRifleAction(this, context),
                    _ => null,
                };
        }

        /// <summary>New stats after an upgrade (the clip keeps what it holds, up to the new size).</summary>
        public void SetStats(WeaponStats stats)
        {
            Stats = stats;
            AmmoInClip = Mathf.Min(AmmoInClip, stats.ClipSize);
        }

        public void SetSight(LaserSight sight) => Sight = sight;

        /// <summary>Put away: anything held out ends and a reload in progress is dropped (GameObjectPlayable::changeWeapon).</summary>
        public void Lower()
        {
            _action?.Stop();
            _reloadRemaining = 0f;
        }

        /// <summary>Ends anything the gun is holding out (the corer's beam), leaving a reload alone.</summary>
        public void StopAction() => _action?.Stop();

        /// <summary>
        /// Hidden (a grab's clip puts the gun out of sight, setHideWeapon): it stops updating, so whatever it was doing
        /// ends now. A pulse rifle stream held into a lurker's grab otherwise went on sounding for the whole grab.
        /// </summary>
        private void OnDisable()
        {
            TriggerHeld = false;
            _action?.Stop();
        }

        /// <summary>Restores ammo (carried over between levels or from a save).</summary>
        public void SetAmmo(int inClip, int reserve)
        {
            AmmoInClip = Mathf.Clamp(inClip, 0, Stats.ClipSize);
            ReserveAmmo = Mathf.Max(0, reserve);
        }

        public bool TryFire()
        {
            if (!CanFire) return false;

            if (_action != null) _action.Fire(AltMode, BarrelEnd, AimPoint);
            else FireBolts();

            if (!InfiniteAmmo) AmmoInClip--;
            _cooldown = Stats.FireInterval;
            Fired?.Invoke();
            return true;
        }

        private void FireBolts()
        {
            _hitThisShot.Clear();
            var center = _sights[_sights.Length / 2].position;
            var direction = (AimPoint - center).normalized;
            var cutAxis = Vector3.Cross(direction, AltMode ? transform.right : Vector3.up).normalized;

            foreach (var sight in _sights)
            {
                var origin = sight.position;
                var end = origin + direction * Definition.Range;
                if (Physics.Raycast(origin, direction, out var hit, Definition.Range, _hitMask, QueryTriggerInteraction.Ignore))
                {
                    end = hit.point;
                    BoltHit?.Invoke(hit);
                    var target = hit.collider.GetComponentInParent<IDamageable>();
                    if (target != null && _hitThisShot.Add(target))
                        target.TakeHit(new HitInfo(Stats.Damage, hit.point, hit.normal, direction, hit.collider, cutAxis, Source));
                }
                _tracers.Show(origin, end);
            }
        }

        /// <summary>Starts a reload lasting <paramref name="animationSeconds"/> at normal reload speed.</summary>
        public bool BeginReload(float animationSeconds)
        {
            if (IsReloading || !NeedsReload) return false;
            _reloadRemaining = Mathf.Max(0.05f, animationSeconds / Mathf.Max(0.1f, Stats.ReloadSpeed));
            ReloadStarted?.Invoke(_reloadRemaining);
            return true;
        }

        /// <summary>Switches modes, when the gun is at rest (Weapon::onTilt answers only in its idle state).</summary>
        public void ToggleAltMode()
        {
            if (_rotateJoint == null && (_action == null || !_action.HasAltMode)) return;
            if (IsReloading || IsBusy) return;
            AltMode = !AltMode;
            AltModeChanged?.Invoke();
        }

        private void Update()
        {
            var dt = Time.deltaTime;
            if (_cooldown > 0) _cooldown -= dt;
            _action?.Tick(dt, BarrelEnd, AimPoint);

            if (_reloadRemaining > 0)
            {
                _reloadRemaining -= dt;
                if (_reloadRemaining <= 0) FinishReload();
            }

            if (_rotateJoint != null)
            {
                _altBlend = Mathf.MoveTowards(_altBlend, AltMode ? 1f : 0f, AltRotationSpeed * dt);
                _rotateJoint.localRotation = _rotateRest * Quaternion.AngleAxis(AltRotationDegrees * Mathf.SmoothStep(0, 1, _altBlend), Vector3.forward);
            }
        }

        private void FinishReload()
        {
            _reloadRemaining = 0;
            var take = Mathf.Min(Stats.ClipSize - AmmoInClip, ReserveAmmo);
            AmmoInClip += take;
            ReserveAmmo -= take;
        }
    }
}
