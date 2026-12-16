using DeadSpace.Formats.M3g;
using DeadSpace.Gameplay.Combat;
using DeadSpace.Gameplay.Effects;
using DeadSpace.Gameplay.Enemies;
using DeadSpace.Gameplay.Player;
using DeadSpace.Import;
using UnityEngine;

namespace DeadSpace.Gameplay.Weapons
{
    /// <summary>
    /// The line gun's mine (GameObjectProjectileLineGunMine): fx_linegun_mine_dormant playing DISARMED_IDLE, lobbed at
    /// 16 m/s (Tweaks 0xb1c) under gravity (0xb20). Landing on the world arms it (arm: the charge sound, its timer
    /// 750 ms, 0x1220); armed, it goes off when its 4 s fuse runs out (0xb28) or a live enemy comes within 0.5 m
    /// of it (0xb38, updateAction); striking an enemy sets it off at once (onImpact). Going off (detonate) swaps in
    /// fx_linegun_mine_detonate playing DETONATE, which it lasts out, with the explode sound and a 4 m blast
    /// (0xb2c) of 60 (+10 an upgrade, 0xb30 / 0xb34) that hurts Isaac too (0xb3c, x1.0 0xb40).
    /// </summary>
    public sealed class LineGunMine : MonoBehaviour
    {
        private const string DormantFile = "models/fx_linegun_mine_dormant.m3g";
        private const string DetonateFile = "models/fx_linegun_mine_detonate.m3g";
        private const string DormantClip = "AC_DISARMED_IDLE";
        private const string DetonateClip = "AC_DETONATE";
        private const string ChargeSound = "deadspace/line_gun/line_gun_mine_charge";
        private const string ExplodeSound = "deadspace/line_gun/line_gun_mine_explode";
        private const float LaunchSpeed = 16f;
        private const float Gravity = 9.8f;
        private const float Radius = 0.25f;
        private const float FuseSeconds = 4f;
        private const float TriggerRadius = 0.5f;
        private const float BlastRadius = 4f;
        private const float FlightSeconds = 5f;

        private WeaponContext _context;
        private float _damage;
        private Vector3 _velocity;
        private bool _armed, _detonated;
        private float _fuse = FuseSeconds;
        private float _flight;
        private readonly Collider[] _near = new Collider[64];
        private Transform _model;
        private string _clipFile, _clip;
        private float _clipSeconds;

        internal static void Launch(WeaponContext context, Weapon weapon, Vector3 origin, Vector3 direction)
        {
            var mine = new GameObject("LineGunMine").AddComponent<LineGunMine>();
            mine.transform.position = origin;
            mine._context = context;
            mine._damage = weapon.Stats.AltDamage;
            mine._velocity = direction * LaunchSpeed;
            mine.Show(DormantFile, DormantClip);
        }

        /// <summary>Every mine out in the level.</summary>
        public static readonly System.Collections.Generic.List<LineGunMine> All = new();

        /// <summary>
        /// Not stuck to anything: in flight, or gone off in the air or against an enemy. A moving gondola carries it
        /// (and its blast) along while it is over the car.
        /// </summary>
        public bool Unanchored => _anchor == null;

        // What it landed on and where on it: it stays stuck there as that moves (a gondola's floor).
        private Transform _anchor;
        private Vector3 _anchorPoint;
        private Quaternion _anchorRotation;

        private void OnEnable() => All.Add(this);
        private void OnDisable() => All.Remove(this);

        private void Update()
        {
            var dt = Time.deltaTime;
            _clipSeconds += dt;
            if (_anchor != null)
                transform.SetPositionAndRotation(_anchor.TransformPoint(_anchorPoint), _anchor.rotation * _anchorRotation);
            if (_detonated)
            {
                if (ClipOver) Destroy(gameObject);
                return;
            }
            if (!_armed)
            {
                Fly(dt);
                return;
            }
            _fuse -= dt;
            if (_fuse <= 0f || EnemyNear())
            {
                Detonate();
                return;
            }
        }

        private void Fly(float dt)
        {
            _flight += dt;
            _velocity.y -= Gravity * dt;
            var step = _velocity * dt;
            var distance = step.magnitude;
            if (distance > 1e-5f && Physics.SphereCast(transform.position, Radius, step / distance, out var hit, distance,
                    _context.HitMask, QueryTriggerInteraction.Collide))
            {
                transform.position = hit.point + hit.normal * Radius;
                // Striking an enemy sets it off; the world takes it and it arms.
                if (hit.collider.GetComponentInParent<NecromorphBody>() is { IsDead: false })
                {
                    Detonate();
                    return;
                }
                if (hit.collider.gameObject.layer == GameLayers.EnemyHitbox) return;
                transform.rotation = Quaternion.FromToRotation(Vector3.up, hit.normal);
                _anchor = hit.collider.transform;
                _anchorPoint = _anchor.InverseTransformPoint(transform.position);
                _anchorRotation = Quaternion.Inverse(_anchor.rotation) * transform.rotation;
                _armed = true;
                if (_context.Sounds != null) _charge = _context.Sounds.Play(ChargeSound, transform.position);
                return;
            }
            transform.position += step;
            if (_flight > FlightSeconds) Destroy(gameObject);
        }

        /// <summary>A live enemy within 0.5 m of it, measured along the surface it sits on.</summary>
        private bool EnemyNear()
        {
            var count = Physics.OverlapSphereNonAlloc(transform.position, TriggerRadius + 2f, _near, 1 << GameLayers.EnemyHitbox,
                QueryTriggerInteraction.Collide);
            var up = transform.up;
            for (var i = 0; i < count; i++)
            {
                var body = _near[i].GetComponentInParent<NecromorphBody>();
                if (body == null || body.IsDead) continue;
                var offset = body.transform.position - transform.position;
                if ((offset - up * Vector3.Dot(offset, up)).sqrMagnitude <= TriggerRadius * TriggerRadius) return true;
            }
            return false;
        }

        // The arming charge (Sound at 0x1dc), held so the detonation can cut it off.
        private DeadSpace.Audio.SoundHandle _charge;

        private void Detonate()
        {
            if (_detonated) return;
            _detonated = true;
            // GameObjectProjectileLineGunMine::detonate: the charge sound stops as the explosion starts.
            _context.Sounds?.Stop(_charge);
            var centre = transform.position;
            _context.Sounds?.Play(ExplodeSound, centre, priority: true);
            Show(DetonateFile, DetonateClip);
            RangeHit.Explode(centre, BlastRadius, _damage, DamageSource.LineGun, _context.WorldMask,
                partHit: p => _context.Effects?.Play(ParticleEffects.BloodSpatter, p, Vector3.up));
        }

        // ---- the model and its clip ----

        private void Show(string file, string clip)
        {
            if (_model != null) Destroy(_model.gameObject);
            _model = null;
            var model = _context.Build(file, transform);
            if (model == null) return;
            _model = model.Root.transform;
            _clipFile = file;
            _clip = clip;
            _clipSeconds = 0f;
            var tracks = model.Root.AddComponent<ModelTimelineTracks>();
            var m3g = _context.Assets?.Models.Get(file);
            if (m3g != null)
            {
                foreach (var node in m3g.OfType<M3gNode>())
                    if (node.AnimationTracks.Count > 0) tracks.AddNode(node, model[node]);
                foreach (var appearance in m3g.OfType<M3gAppearance>())
                    if (appearance.AnimationTracks.Count > 0) tracks.AddMaterial(appearance, _context.Assets.Materials.Get(appearance, file));
            }
            var definitions = _context.Assets?.Animations.Get(file);
            tracks.Initialize(() => ModelTimelineTracks.TimelineMs(definitions, _clip, _clipSeconds));
        }

        /// <summary>The detonation has played out (or has nothing to play).</summary>
        private bool ClipOver
        {
            get
            {
                var definitions = _context.Assets?.Animations.Get(_clipFile);
                if (definitions == null || !definitions.TryGet(_clip, out var clip)) return _clipSeconds > 1f;
                return _clipSeconds >= clip.Duration;
            }
        }
    }
}
