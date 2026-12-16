using DeadSpace.Audio;
using DeadSpace.Formats.M3g;
using DeadSpace.Gameplay.Combat;
using UnityEngine;

namespace DeadSpace.Gameplay.Weapons
{
    /// <summary>
    /// The corer (WeaponCorer). Fire sends out a slow core of energy (GameObjectProjectileCorerBeam, see
    /// <see cref="CorerCore"/>) that widens as it goes and grinds through every body part it covers until its
    /// middle meets a wall. Alt mode holds a beam on the aim line
    /// (fx_corer_secondary_fire_beam, onSetWorldTransform): it shoots out to 50 m over its first second
    /// (Tweaks 0xab0 / 0xab4), stops at the first thing it meets, and bites that every 200 ms until its time is
    /// up. The beam model is a tube one unit long down its -Z, stretched along its length only, its texture
    /// scrolling (m3g::Object3D::animate on the world clock).
    /// </summary>
    internal sealed class CorerAction : WeaponAction
    {
        private const string CoreFile = "models/fx_corer_beam.m3g";
        private const string BeamFile = "models/fx_corer_secondary_fire_beam.m3g";
        private const string BeamLoopSound = "deadspace/corer/beam_loop";
        private const string BeamOutSound = "deadspace/corer/beam_out";
        private const float BeamGrowSeconds = 1f;
        // WeaponCorer::init: Model::applyLayer(beam, 55), after the level's own blended layers (the tram's grime).
        private const int BeamLayer = 55;
        // What of the core stops at a wall: its middle, so the widening square passes walls it only brushes.
        private const float CoreWorldHalfSize = 0.1f;

        private GameObject _beam;
        private Transform _beamModel;
        private float _beamLength = 1f;
        private float _remaining, _beamAge;
        private float _biteIn;
        private SoundHandle _loop;

        public CorerAction(Weapon weapon, WeaponContext context) : base(weapon, context) { }

        public override bool Busy => _beam != null;

        public override void Fire(bool alt, Transform muzzle, Vector3 aimPoint)
        {
            if (alt) StartBeam(muzzle);
            else FireCore(muzzle, aimPoint);
        }

        private void FireCore(Transform muzzle, Vector3 aimPoint)
        {
            var direction = AimDirection(muzzle, aimPoint);
            var core = new GameObject("CorerShot");
            // WeaponCorer::onFire makes the core with the barrel locator's own transform: it keeps the gun's roll, so the
            // square leaves as the diamond the barrels make, not squared to the world.
            var up = Vector3.ProjectOnPlane(muzzle.up, direction);
            if (up.sqrMagnitude < 1e-4f) up = Vector3.up;
            core.transform.SetPositionAndRotation(muzzle.position, Quaternion.LookRotation(direction, up));
            // The square lies across its flight, facing the way it goes.
            var model = Context.Build(CoreFile, core.transform);
            var shot = core.AddComponent<WeaponShot>();
            shot.WorldHalfExtents = Vector3.one * CoreWorldHalfSize;
            var definition = Weapon.Definition;
            // Every body part inside the square takes its bite (onImpactWithRagdoll per segment), not just the nearest.
            shot.Launch(Context, direction * definition.ProjectileSpeed, definition.ProjectileLife, Weapon.Stats.Damage,
                definition.TickInterval, cuts: true);
            shot.Source = DamageSource.Corer;
            core.AddComponent<CorerCore>().Initialize(shot, model, Context.Assets?.Models.Get(CoreFile), Context.Assets, CoreFile,
                definition.ProjectileLife);
        }

        private void StartBeam(Transform muzzle)
        {
            _beam = new GameObject("CorerBeam");
            _beam.transform.position = muzzle.position;
            var holder = new GameObject("Stretch").transform;
            holder.SetParent(_beam.transform, false);
            var model = Context.Build(BeamFile, holder);
            if (model != null)
            {
                // The tube runs down the model's -Z; turned round it runs forward from the beam's origin.
                var root = model.Root.transform;
                var bounds = WeaponContext.LocalBounds(root);
                root.localRotation = Quaternion.Euler(0f, 180f, 0f);
                _beamLength = Mathf.Max(0.01f, bounds.size.z);
                root.localPosition = Vector3.forward * -bounds.max.z;
                AddScroll(root);
                foreach (var r in root.GetComponentsInChildren<Renderer>(includeInactive: true))
                    if (r.sharedMaterial != null && r.sharedMaterial.renderQueue >= (int)UnityEngine.Rendering.RenderQueue.Transparent)
                        r.sharedMaterial.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent + BeamLayer;
            }
            _beamModel = holder;
            _remaining = Weapon.Stats.Duration;
            _beamAge = 0f;
            _biteIn = 0f;
            if (Context.Sounds != null) _loop = Context.Sounds.PlayAttached(BeamLoopSound, _beam.transform, priority: true);
        }

        public override void Tick(float dt, Transform muzzle, Vector3 aimPoint)
        {
            if (_beam == null) return;
            _remaining -= dt;
            _beamAge += dt;
            if (_remaining <= 0f)
            {
                Stop();
                return;
            }

            var origin = muzzle.position;
            var direction = AimDirection(muzzle, aimPoint);
            var range = Weapon.Definition.Range * Mathf.Min(1f, _beamAge / BeamGrowSeconds);
            var hasHit = Physics.Raycast(origin, direction, out var hit, range, Context.HitMask, QueryTriggerInteraction.Ignore);
            var length = hasHit ? hit.distance : range;
            _beam.transform.SetPositionAndRotation(origin, Quaternion.LookRotation(direction, Vector3.up));
            if (_beamModel != null) _beamModel.localScale = new Vector3(1f, 1f, Mathf.Max(0.001f, length / _beamLength));

            _biteIn -= dt;
            if (!hasHit || _biteIn > 0f) return;
            _biteIn = Weapon.Definition.TickInterval;
            var target = WeaponContext.Target(hit.collider);
            target?.TakeHit(new HitInfo(Weapon.Stats.AltDamage, hit.point, hit.normal, direction, hit.collider, Vector3.zero, DamageSource.Corer));
            Context.Impact(hit.collider, hit.point, hit.normal);
        }

        /// <summary>The tube's texture scroll, looped on the beam's own clock.</summary>
        private void AddScroll(Transform root)
        {
            var file = Context.Assets?.Models.Get(BeamFile);
            if (file == null) return;
            var tracks = root.gameObject.AddComponent<DeadSpace.Gameplay.Player.ModelTimelineTracks>();
            var length = 0f;
            foreach (var appearance in file.OfType<M3gAppearance>())
            {
                if (appearance.AnimationTracks.Count == 0) continue;
                tracks.AddMaterial(appearance, Context.Assets.Materials.Get(appearance, BeamFile));
                foreach (var track in appearance.AnimationTracks)
                    if (track?.Sequence != null) length = Mathf.Max(length, track.Sequence.Duration);
            }
            tracks.Initialize(() => length > 0f ? _beamAge * 1000f % length : 0f);
        }

        public override void Stop()
        {
            if (_beam == null) return;
            Context.Sounds?.Stop(_loop);
            Context.Sounds?.Play(BeamOutSound, _beam.transform.position);
            Object.Destroy(_beam);
            _beam = null;
            _beamModel = null;
        }
    }
}
