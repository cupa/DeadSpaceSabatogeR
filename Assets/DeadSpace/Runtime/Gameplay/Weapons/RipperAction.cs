using DeadSpace.Audio;
using DeadSpace.Gameplay.Combat;
using UnityEngine;

namespace DeadSpace.Gameplay.Weapons
{
    /// <summary>
    /// The ripper (WeaponRipper). Fire sends a spinning blade out, tethered to the gun: it makes for the point 5 m down
    /// the aim line, or the first thing on it (onSetWorldTransform), but has a place of its own in the world and only
    /// 12 m/s to get there (updateBlade, Tweaks 0xa44), so it drags behind as the aim swings, stops at what it runs
    /// into on the way, slides along it and grinds it every 200 ms (0xa50) until its time is up. Alt mode throws the
    /// blade instead (GameObjectProjectileRipperBlade): it flies on, cutting through what it meets, until it hits a wall.
    /// </summary>
    internal sealed class RipperAction : WeaponAction
    {
        private const string BladeFile = "models/projectile_ripper_blade.m3g";
        private const string GunBlade = "MESH_blade";
        private const string SpinSound = "deadspace/ripper_blade/spinning";
        private const string StopSound = "deadspace/ripper/stop";
        private const string HitFleshSound = "deadspace/ripper_blade/hit_flesh";
        private const string HitOtherSound = "deadspace/ripper_blade/hit_other";
        // onSetWorldTransform: how far out the gun holds it.
        private const float Tether = 5f;
        private const float BladeRadius = 0.2f; // Tweaks 0xa40
        private const float BladeSpeed = 12f; // 0xa44, m/s
        // Nearer its goal than this (squared) it eases in: its step is then a share of what is left, not a length.
        private const float EaseWithinSq = 0.1f;
        // It bounces this many radii off what it runs into, or one if that would put it behind something.
        private const float Bounce = 1.5f;
        // updateBlade steps with the original's frames and, bouncing off by a set distance each time, only grinds
        // steadily at a phone's rate (at more it loses touch between bites and bites at every return). So it is stepped
        // at that rate here and drawn in between.
        private const float Step = 1f / 30f;

        private readonly Renderer _gunBlade;
        private GameObject _blade;
        private float _remaining;
        private Vector3 _at, _from;
        private float _stepTime;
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
            _at = _from = muzzle.position;
            _stepTime = 0f;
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
                    Object.Destroy(s.gameObject);
                });
            shot.Source = DamageSource.Ripper;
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

            var origin = muzzle.position;
            var direction = AimDirection(muzzle, aimPoint);
            var goal = Physics.Raycast(origin, direction, out var ahead, Tether, Context.HitMask, QueryTriggerInteraction.Ignore)
                ? ahead.point
                : origin + direction * Tether;
            for (_stepTime += dt; _stepTime >= Step; _stepTime -= Step)
            {
                _from = _at;
                MoveBlade(goal);
            }
            _blade.transform.SetPositionAndRotation(Vector3.Lerp(_from, _at, _stepTime / Step), Quaternion.LookRotation(direction, Vector3.up));
        }

        /// <summary>WeaponRipper::updateBlade: one step straight towards <paramref name="goal"/>, or up to what is in the way.</summary>
        private void MoveBlade(Vector3 goal)
        {
            var toGoal = goal - _at;
            if (toGoal.sqrMagnitude > EaseWithinSq) toGoal.Normalize();
            var step = toGoal * (BladeSpeed * Step);
            var next = _at + step;
            if (!Sweep(step, out var touched, out var point, out var normal))
            {
                // Clear of everything it bites the moment it touches something again.
                _biteIn = 0f;
                _at = next;
                return;
            }

            var bounced = point + normal * (BladeRadius * Bounce);
            _at = Physics.Linecast(_at, bounced, Context.HitMask, QueryTriggerInteraction.Ignore) ? point + normal * BladeRadius : bounced;
            _biteIn -= Step;
            if (_biteIn > 1e-4f) return;
            _biteIn = Weapon.Definition.TickInterval;
            var into = next - _at;
            into = into.sqrMagnitude > 1e-6f ? into.normalized : -normal;
            var target = WeaponContext.Target(touched);
            if (target != null)
            {
                target.TakeHit(new HitInfo(Weapon.Stats.Damage, point, normal, into, touched, Vector3.zero, DamageSource.Ripper));
                Context.Sounds?.Play(HitFleshSound, point);
            }
            else Context.Sounds?.Play(HitOtherSound, point);
            Context.Impact(touched, point, normal);
        }

        /// <summary>The first thing the blade's sphere meets over a step.</summary>
        private bool Sweep(Vector3 step, out Collider touched, out Vector3 point, out Vector3 normal)
        {
            touched = null;
            point = normal = Vector3.zero;
            var length = step.magnitude;
            if (length < 1e-5f) return false;
            var along = step / length;
            var nearest = float.MaxValue;
            var count = Physics.SphereCastNonAlloc(_at, BladeRadius, along, _hits, length, Context.HitMask, QueryTriggerInteraction.Ignore);
            for (var i = 0; i < count; i++)
            {
                var hit = _hits[i];
                if (hit.distance <= 0f && !Touching(hit.collider, along, length, ref hit)) continue;
                if (hit.distance >= nearest) continue;
                nearest = hit.distance;
                touched = hit.collider;
                point = hit.point;
                normal = hit.normal;
            }
            return touched != null;
        }

        /// <summary>
        /// The cast says nothing of what the blade already overlaps (something that walked into it): there it touches the
        /// nearest point of it, or what lies straight ahead on it if that can't be asked for or the middle is inside.
        /// </summary>
        private bool Touching(Collider collider, Vector3 along, float length, ref RaycastHit hit)
        {
            if (collider is not MeshCollider { convex: false })
            {
                var closest = collider.ClosestPoint(_at);
                var away = _at - closest;
                hit.point = closest;
                hit.normal = away.sqrMagnitude > 1e-8f ? away.normalized : -along;
                hit.distance = 0f;
                return true;
            }
            if (!collider.Raycast(new Ray(_at, along), out var ahead, length + BladeRadius)) return false;
            hit = ahead;
            hit.distance = 0f;
            return true;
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
