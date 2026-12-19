using DeadSpace.Audio;
using DeadSpace.Gameplay.Combat;
using UnityEngine;

namespace DeadSpace.Gameplay.Weapons
{
    /// <summary>
    /// The ripper (WeaponRipper). Fire sends a spinning blade out along the aim line: it rides to the first thing
    /// the line meets, stopping 0.2 m short (updateBlade's sweep, Tweaks 0xa40), up to 12 m out (0xa44), and grinds
    /// whatever it touches every 200 ms (0xa50) until its time is up. Alt mode throws the blade instead
    /// (GameObjectProjectileRipperBlade): it flies on, cutting through what it meets, until it hits a wall.
    /// </summary>
    internal sealed class RipperAction : WeaponAction
    {
        private const string BladeFile = "models/projectile_ripper_blade.m3g";
        private const string GunBlade = "MESH_blade";
        private const string SpinSound = "deadspace/ripper_blade/spinning";
        private const string StopSound = "deadspace/ripper/stop";
        private const string HitFleshSound = "deadspace/ripper_blade/hit_flesh";
        private const string HitOtherSound = "deadspace/ripper_blade/hit_other";
        private const float Standoff = 0.2f;
        private const float BladeRadius = 0.2f;

        private readonly Renderer _gunBlade;
        private GameObject _blade;
        private float _remaining;
        // How far out the blade has come: it leaves the gun and travels out at 12 m a second (updateBlade: elapsed
        // time times Tweaks 0xa44), not appearing at the end of its reach.
        private const float BladeOutSpeed = 12f;
        private float _reach;
        private float _biteIn;
        private SoundHandle _spin;
        private readonly RaycastHit[] _hits = new RaycastHit[16];

        public RipperAction(Weapon weapon, WeaponContext context) : base(weapon, context)
        {
            var node = FindDeep(weapon.transform, GunBlade);
            _gunBlade = node != null ? node.GetComponent<Renderer>() : null;
        }

        public override bool Busy => _blade != null;

        public override void Fire(bool alt, Transform muzzle, Vector3 aimPoint)
        {
            if (alt) Throw(muzzle, aimPoint);
            else Hold(muzzle);
        }

        private void Hold(Transform muzzle)
        {
            _blade = MakeBlade("RipperBlade", muzzle.position);
            _reach = 0f;
            _remaining = Weapon.Stats.Duration;
            _biteIn = 0f;
            if (_gunBlade != null) _gunBlade.enabled = false;
            if (Context.Sounds != null) _spin = Context.Sounds.PlayAttached(SpinSound, _blade.transform, priority: true);
        }

        private void Throw(Transform muzzle, Vector3 aimPoint)
        {
            var direction = AimDirection(muzzle, aimPoint);
            var blade = MakeBlade("ThrownRipperBlade", muzzle.position);
            blade.transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
            var shot = blade.AddComponent<WeaponShot>();
            shot.HalfExtents = new Vector3(BladeRadius * 1.5f, 0.05f, BladeRadius * 1.5f);
            var definition = Weapon.Definition;
            shot.Launch(Context, direction * definition.ProjectileSpeed, definition.ProjectileLife, Weapon.Stats.AltDamage,
                definition.TickInterval, cuts: false, (s, hit) =>
                {
                    Context.Sounds?.Play(HitOtherSound, hit.point);
            shot.Source = DamageSource.Ripper;
                    Object.Destroy(s.gameObject);
                });
            shot.Bit += point => Context.Sounds?.Play(HitFleshSound, point);
            if (Context.Sounds != null) Context.Sounds.PlayAttached(SpinSound, blade.transform);
        }

        /// <summary>The blade model lying flat and spinning, at <paramref name="position"/>.</summary>
        private GameObject MakeBlade(string name, Vector3 position)
        {
            var blade = new GameObject(name);
            blade.transform.position = position;
            var spin = new GameObject("Spin");
            spin.transform.SetParent(blade.transform, false);
            spin.AddComponent<Spinner>();
            var model = Context.Build(BladeFile, spin.transform);
            if (model != null)
            {
                var bounds = WeaponContext.LocalBounds(model.Root.transform);
                model.Root.transform.localRotation = FlatAxisUp(bounds);
                model.Root.transform.localPosition = -(model.Root.transform.localRotation * bounds.center);
            }
            return blade;
        }

        public override void Tick(float dt, Transform muzzle, Vector3 aimPoint)
        {
            if (_blade == null) return;
            _remaining -= dt;
            if (_remaining <= 0f)
            {
                Stop();
                return;
            }

            // Out along the aim line to the first thing it meets, held a little short of it.
            var origin = muzzle.position;
            var direction = AimDirection(muzzle, aimPoint);
            var range = Weapon.Definition.Range;
            Collider touched = null;
            var hitPoint = Vector3.zero;
            var hitNormal = -direction;
            var distance = range;
            var count = Physics.SphereCastNonAlloc(origin, BladeRadius, direction, _hits, range, Context.HitMask,
                QueryTriggerInteraction.Ignore);
            for (var i = 0; i < count; i++)
            {
                if (_hits[i].distance >= distance || _hits[i].distance <= 0f) continue;
                distance = _hits[i].distance;
                touched = _hits[i].collider;
                hitPoint = _hits[i].point;
                hitNormal = _hits[i].normal;
            }
            var place = touched != null ? Mathf.Max(0f, distance - Standoff) : range;
            _reach = Mathf.Min(_reach + BladeOutSpeed * dt, range);
            var reached = _reach >= place;
            place = Mathf.Min(place, _reach);
            _blade.transform.SetPositionAndRotation(origin + direction * place, Quaternion.LookRotation(direction, Vector3.up));

            // It cuts only once it has come out as far as what it meets.
            _biteIn -= dt;
            if (touched == null || !reached || _biteIn > 0f) return;
            _biteIn = Weapon.Definition.TickInterval;
            var target = WeaponContext.Target(touched);
            if (target != null)
            {
                target.TakeHit(new HitInfo(Weapon.Stats.Damage, hitPoint, hitNormal, direction, touched, Vector3.zero, DamageSource.Ripper));
                Context.Sounds?.Play(HitFleshSound, hitPoint);
            }
            else Context.Sounds?.Play(HitOtherSound, hitPoint);
            Context.Impact(touched, hitPoint, hitNormal);
        }

        public override void Stop()
        {
            if (_blade == null) return;
            Context.Sounds?.Stop(_spin);
            Context.Sounds?.Play(StopSound, _blade.transform.position);
            Object.Destroy(_blade);
            _blade = null;
            if (_gunBlade != null) _gunBlade.enabled = true;
        }

        private static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform child in root)
            {
                var found = FindDeep(child, name);
                if (found != null) return found;
            }
            return null;
        }
    }
}
