using System;
using DeadSpace.Audio;
using DeadSpace.Gameplay.Combat;
using DeadSpace.Gameplay.Effects;
using DeadSpace.Formats.M3g;
using UnityEngine;

namespace DeadSpace.Gameplay.Weapons
{
    /// <summary>
    /// The Heavy Pulse Rifle (WeaponBurstRifle, iOS release only). It never runs out: holding Fire sends a round
    /// every 40 ms (Tweaks "Fire Rate" 0xb48) along the aim with a scatter of ±0.1 across it ("Scatter" 0xb4c), each
    /// a ray out to 50 m ("Range" 0xb64) doing 5 ("Damage" 0xb44), with a tracer (texture_fx_projectile_burst_rifle)
    /// and a little camera shake (CameraEffectRecoil, "Recoil Scale" 0xb6c). Firing heats the gun: heat is the time
    /// spent firing, 5 s at most ("Hold Time" 0xb50); past 3 s a warning beeps (0xb54). At 5 s it overheats: the
    /// gun vents (FLAME_VENT, Isaac's AC_FLAME_VENT_BURST_RIFLE) and can't fire until the heat, set to 3 s, has run out
    /// ("Cooldown Time" 0xb5c), then plays FLAME_COOL_DOWN and is left at 0.4 s of heat (0xb60). Letting go early
    /// keeps 3/5 of the heat, which bleeds away at a quarter of real time (0xb78), with a "charged" chime once cool.
    /// The heat gauge on the gun goes teal to yellow by 35 % heat, then to red (SetHeatFactor); while venting it
    /// flashes red.
    /// </summary>
    internal sealed class BurstRifleAction : WeaponAction
    {
        // WeaponBurstRifle puts its two strips on this appearance layer.
        private const int StripLayer = 75;
        private const float ShotInterval = 0.04f;
        private const float Scatter = 0.1f;
        private const float MaxHeat = 5f;
        private const float WarningHeat = 3f;
        private const float OverheatHeat = 3f;
        private const float CooledHeat = 0.4f;
        private const float IdleCoolRate = 0.25f;
        private const float ReleaseKeep = 3f / 5f;
        private const float WarmBand = 0.35f;
        private const float VentFlashSeconds = 0.3f;

        private const string FireLoopSound = "deadspace/burst_rifle/fire_loop";
        private const string ShotEndSound = "deadspace/burst_rifle/shot_end";
        private const string WarningSound = "deadspace/burst_rifle/warning";
        private const string OverheatSound = "deadspace/burst_rifle/overheat";
        private const string ChargedSound = "deadspace/burst_rifle/charged";
        private const string TracerTexture = "textures/texture_fx_projectile_burst_rifle.m3g";

        private static readonly Color Cool = new Color32(0x20, 0xA0, 0xA0, 0xFF);
        private static readonly Color Warm = new Color32(0xFF, 0xFF, 0x00, 0xFF);
        private static readonly Color Hot = new Color32(0xFF, 0x00, 0x00, 0xFF);
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        private enum State { Idle, Firing, Overheated }

        private State _state;
        private float _heat, _heatSpan = MaxHeat;
        private float _shotIn;
        private float _ventClock;
        private SoundHandle _loop, _warning;
        private BoltTracers _tracers;
        private Renderer[] _gauge = Array.Empty<Renderer>();
        private Renderer[] _flare;
        private MaterialPropertyBlock _block;

        /// <summary>The gun overheated and vents (Isaac's vent clip), or it has cooled down from that.</summary>
        public event Action Vented, CooledDown;

        /// <summary>A round left the barrel (for the camera's shake and the muzzle flash).</summary>
        public event Action RoundFired;

        public BurstRifleAction(Weapon weapon, WeaponContext context) : base(weapon, context) { }

        /// <summary>Venting: no firing and nothing else to do with the gun until it has cooled.</summary>
        public override bool Busy => _state == State.Overheated;

        public bool IsFiring => _state == State.Firing;

        /// <summary>0 cold .. 1 about to overheat.</summary>
        public float HeatFactor => _state == State.Firing ? Mathf.Clamp01(_heat / MaxHeat) : _heatSpan > 0 ? Mathf.Clamp01(_heat / _heatSpan) : 0f;

        public void SetGauge(Renderer[] gauge)
        {
            _gauge = gauge ?? Array.Empty<Renderer>();
            _block = new MaterialPropertyBlock();
            Paint(Cool);
        }

        /// <summary>The Heavy Pulse Rifle has one way of firing: switching mode does nothing (and makes no sound).</summary>
        public override bool HasAltMode => false;

        /// <summary>Pressing Fire starts the stream (WeaponBurstRifle::onTryFire, state 1).</summary>
        public override void Fire(bool alt, Transform muzzle, Vector3 aimPoint)
        {
            if (_state != State.Idle) return;
            _state = State.Firing;
            _shotIn = 0f;
            StopWarning();
            if (!Context.Sounds.IsPlaying(_loop)) _loop = Context.Sounds.PlayAttached(FireLoopSound, Weapon.transform, priority: true);
        }

        public override void Tick(float dt, Transform muzzle, Vector3 aimPoint)
        {
            // The muzzle flare is drawn only while the stream is going; at rest, or after letting go, it is off.
            _flare ??= FindFlare();
            // The gauge on the gun's side (MESH_heat_gauge, WeaponBurstRifle::CacheLocators) is tinted by its heat
            // from the start; untinted it shows the body texture's bare patch, a brown smear.
            if (_block == null) SetGauge(WithStrips(FindParts("MESH_heat_gauge")));
            SetFill(HeatFactor);
            foreach (var r in _flare)
                if (r != null && r.enabled != (_state == State.Firing)) r.enabled = _state == State.Firing;
            switch (_state)
            {
                case State.Firing:
                    if (!Weapon.TriggerHeld || !Weapon.gameObject.activeInHierarchy)
                    {
                        Release();
                        break;
                    }
                    UpdateFiring(dt, muzzle, aimPoint);
                    break;
                case State.Overheated:
                    _ventClock += dt;
                    Paint(Color.Lerp(Hot, Color.black, Mathf.PingPong(_ventClock / VentFlashSeconds, 1f)));
                    _heat = Mathf.Max(0f, _heat - dt);
                    if (_heat <= 0f)
                    {
                        _state = State.Idle;
                        _heat = _heatSpan = CooledHeat;
                        CooledDown?.Invoke();
                    }
                    break;
                default:
                    if (_heat > 0f)
                    {
                        _heat = Mathf.Max(0f, _heat - dt * IdleCoolRate);
                        if (_heat <= 0f) Context.Sounds.PlayAttached(ChargedSound, Weapon.transform);
                    }
                    PaintHeat(HeatFactor);
                    break;
            }
        }

        public override void Stop()
        {
            if (_flare != null) foreach (var r in _flare) if (r != null) r.enabled = false;
            if (_state == State.Firing) Release();
            StopWarning();
            Context.Sounds.Stop(_loop);
        }

        private void UpdateFiring(float dt, Transform muzzle, Vector3 aimPoint)
        {
            if (!Context.Sounds.IsPlaying(_loop)) _loop = Context.Sounds.PlayAttached(FireLoopSound, Weapon.transform, priority: true);
            _heat += dt;
            PaintHeat(Mathf.Clamp01(_heat / MaxHeat));
            if (_heat > WarningHeat) StartWarning();
            if (_heat > MaxHeat)
            {
                Overheat();
                return;
            }
            _shotIn -= dt;
            while (_shotIn <= 0f && _state == State.Firing)
            {
                _shotIn += ShotInterval;
                Shoot(muzzle, aimPoint);
            }
        }

        private void Shoot(Transform muzzle, Vector3 aimPoint)
        {
            var forward = AimDirection(muzzle, aimPoint);
            var right = Vector3.Cross(Vector3.up, forward);
            if (right.sqrMagnitude < 1e-6f) right = muzzle.right;
            right.Normalize();
            var up = Vector3.Cross(forward, right);
            var direction = (forward + right * (UnityEngine.Random.Range(-1f, 1f) * Scatter) + up * (UnityEngine.Random.Range(-1f, 1f) * Scatter)).normalized;

            var origin = muzzle.position;
            var range = Weapon.Definition.Range;
            var end = origin + direction * range;
            if (Physics.Raycast(origin, direction, out var hit, range, Context.HitMask, QueryTriggerInteraction.Ignore))
            {
                end = hit.point;
                Context.Impact(hit.collider, hit.point, hit.normal);
                WeaponContext.Target(hit.collider)?.TakeHit(new HitInfo(Weapon.Stats.Damage, hit.point, hit.normal, direction,
                    hit.collider, Vector3.Cross(direction, Vector3.up).normalized, DamageSource.PulseRifle));
            }
            Tracers().Show(origin, end);
            RoundFired?.Invoke();
        }

        /// <summary>Fire let go (state 0 from 1): the shot's tail, and 3/5 of the heat stays to bleed away.</summary>
        private void Release()
        {
            _state = State.Idle;
            Context.Sounds.Stop(_loop);
            StopWarning();
            if (_heat > 0f) Context.Sounds.PlayAttached(ShotEndSound, Weapon.transform);
            _heat *= ReleaseKeep;
            _heatSpan = OverheatHeat;
        }

        private void Overheat()
        {
            _state = State.Overheated;
            Context.Sounds.Stop(_loop);
            StopWarning();
            Context.Sounds.PlayAttached(OverheatSound, Weapon.transform, priority: true);
            _heat = _heatSpan = OverheatHeat;
            _ventClock = 0f;
            Vented?.Invoke();
        }

        private Renderer[] FindFlare() => FindParts("MESH_muzzleflare");

        // WeaponBurstRifle::CacheLocators adds two strips on locator_ammo_burst_rifle, both added on (blending
        // ALPHA_ADD, layer 75, no culling) and tinted with the gauge: a backing (texture_burst_rifle_heat_gauge_bg)
        // and over it, 5 mm out, the fill (_fg), whose length and the share of its texture it shows grow with the
        // heat (SetHeatFactor: scale 0.05 x heat, UVs 0..heat). Each is Model::CreateQuadMesh's unit quad turned
        // to run up the locator's Y from its origin: the backing 6.7 cm long and 4 cm wide, the fill 3 cm wide.
        private const string GaugeLocator = "locator_ammo_burst_rifle";
        private const string GaugeBackTexture = "textures_uncompressed/texture_burst_rifle_heat_gauge_bg.m3g";
        private const string GaugeFillTexture = "textures_uncompressed/texture_burst_rifle_heat_gauge_fg.m3g";
        private const float BackLength = 0.0667f, BackWidth = 0.04f;
        private const float FillLength = 0.050217f, FillWidth = 0.03f, FillOut = 0.005f;
        private Transform _fill;
        private Mesh _fillMesh;
        private Renderer _fillRenderer;
        private float _fillShown = -1f;

        private Renderer[] WithStrips(Renderer[] gauge)
        {
            Transform locator = null;
            foreach (var t in Weapon.GetComponentsInChildren<Transform>(includeInactive: true))
                if (t.name == GaugeLocator) locator = t;
            var textures = Context.Assets?.Textures;
            if (locator == null || textures == null) return gauge;
            var back = Strip(locator, "HeatGaugeBack", textures.GetFile(GaugeBackTexture), 0f, BackLength, BackWidth, 1f);
            var fill = Strip(locator, "HeatGaugeFill", textures.GetFile(GaugeFillTexture), FillOut, FillLength, FillWidth, 0f);
            if (fill != null)
            {
                _fill = fill.transform;
                _fillRenderer = fill;
                _fillMesh = fill.GetComponent<MeshFilter>().sharedMesh;
            }
            var all = new System.Collections.Generic.List<Renderer>(gauge);
            if (back != null) all.Add(back);
            if (fill != null) all.Add(fill);
            return all.ToArray();
        }

        private Renderer Strip(Transform locator, string name, Texture texture, float outward, float length, float width, float shown)
        {
            if (texture == null) return null;
            var go = new GameObject(name);
            go.transform.SetParent(locator, worldPositionStays: false);
            var mesh = new Mesh { name = name };
            // Along the strip (s) and across it (t), in the locator's M3G frame (x out, y along, z across).
            var vertices = new Vector3[4];
            for (var i = 0; i < 4; i++)
            {
                var s = i is 0 or 3 ? 1f : 0f;
                var t = i is 0 or 1 ? 1f : 0f;
                vertices[i] = DeadSpace.Import.CoordinateSystem.Position(outward, length * s, width * (t - 0.5f));
            }
            mesh.vertices = vertices;
            mesh.uv = StripUVs(shown);
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateBounds();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = Context.Assets.Materials.GetEffect(texture, M3gBlending.AlphaAdd, StripLayer);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return renderer;
        }

        // Model::setQuadMeshUVs(mesh, 0, 1, shown, 0): u runs 0..shown along the strip, v 0..1 across it.
        private static Vector2[] StripUVs(float shown) =>
            new[] { new Vector2(shown, 1f), new Vector2(0f, 1f), new Vector2(0f, 0f), new Vector2(shown, 0f) };

        private void SetFill(float factor)
        {
            if (_fill == null || Mathf.Approximately(factor, _fillShown)) return;
            _fillShown = factor;
            _fillRenderer.enabled = factor > 0.001f;
            _fill.localScale = new Vector3(1f, Mathf.Max(factor, 0.001f), 1f);
            _fillMesh.uv = StripUVs(factor);
        }

        private Renderer[] FindParts(string node)
        {
            foreach (var t in Weapon.GetComponentsInChildren<Transform>(includeInactive: true))
                if (t.name == node) return t.GetComponentsInChildren<Renderer>(includeInactive: true);
            return Array.Empty<Renderer>();
        }

        private void StartWarning()
        {
            if (!Context.Sounds.IsPlaying(_warning)) _warning = Context.Sounds.PlayAttached(WarningSound, Weapon.transform);
        }

        private void StopWarning() => Context.Sounds.Stop(_warning);

        private void PaintHeat(float factor) =>
            Paint(factor < WarmBand ? Color.Lerp(Cool, Warm, factor / WarmBand) : Color.Lerp(Warm, Hot, (factor - WarmBand) / (1f - WarmBand)));

        private void Paint(Color color)
        {
            if (_block == null) return;
            foreach (var r in _gauge)
            {
                if (r == null) continue;
                r.GetPropertyBlock(_block);
                _block.SetColor(BaseColor, color);
                r.SetPropertyBlock(_block);
            }
        }

        private BoltTracers Tracers()
        {
            if (_tracers != null) return _tracers;
            _tracers = new GameObject("PulseRifleTracers").AddComponent<BoltTracers>();
            var texture = Context.Assets?.Textures.GetFile(TracerTexture);
            var material = texture != null ? Context.Assets.Materials.GetEffect(texture, M3gBlending.AlphaAdd) : null;
            _tracers.Initialize(material, poolSize: 24);
            return _tracers;
        }
    }
}
