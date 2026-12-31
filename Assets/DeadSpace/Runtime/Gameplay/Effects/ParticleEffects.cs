using System.Collections.Generic;
using DeadSpace.Formats.Binx;
using DeadSpace.Formats.M3g;
using DeadSpace.Import;
using UnityEngine;

namespace DeadSpace.Gameplay.Effects
{
    /// <summary>
    /// The game's particle effects (particles/*.bin) rebuilt as Unity particle systems: one system per emitter,
    /// with the original's lifetime, speed, burst, acceleration, colour / size / spin over life, texture and
    /// blending. Instances are pooled per effect; <see cref="Play"/> reuses a finished one (or the oldest).
    /// <para>Sizes (particles::QuadParticles / CylinderParticles): a key is the particle's half-size, so it is
    /// twice the key across (a streak twice X long and twice Y wide), after the key is multiplied by the scale
    /// the effect was loaded with (LoadTaskCache: blood 0.3, sparks 0.2, both explosions 0.5), which also scales
    /// its speeds and acceleration (ParticleLoader::deserializeEmissionMode). An emitter gives out its particles
    /// at its rate, one each 1/rate s (particles::Particles::update), all of them once for a burst.</para>
    /// </summary>
    public sealed class ParticleEffects : MonoBehaviour
    {
        public const string ImpactSparks = "particles/impact_sparks_08.bin";
        public const string BloodSpatter = "particles/blood_spatter_02.bin";
        public const string Explosion = "particles/explosion_41.bin";
        public const string ExploderExplosion = "particles/exploder_explosion_24.bin";

        private const string TextureDirectory = "ParticleBaseTextures/";
        private const int AdditiveBlend = 65;

        // The scale each effect is cached with (LoadTaskCache), applied to its sizes, speeds and acceleration.
        private static readonly Dictionary<string, float> EffectScales = new()
        {
            { BloodSpatter, 0.3f }, { ImpactSparks, 0.2f }, { Explosion, 0.5f }, { ExploderExplosion, 0.5f },
        };

        [SerializeField] private int poolPerEffect = 6;

        private GameAssets _assets;
        private readonly Dictionary<string, Pool> _pools = new();

        public void Initialize(GameAssets assets) => _assets = assets;

        /// <summary>Plays an effect at <paramref name="position"/>, its emission axis along <paramref name="direction"/>.</summary>
        public void Play(string effect, Vector3 position, Vector3 direction)
        {
            var pool = GetPool(effect);
            if (pool == null) return;

            var instance = pool.Next();
            var up = direction.sqrMagnitude > 1e-6f ? direction.normalized : Vector3.up;
            instance.transform.SetPositionAndRotation(position, Quaternion.FromToRotation(Vector3.up, up));
            instance.Play();
        }

        private Pool GetPool(string effect)
        {
            if (_pools.TryGetValue(effect, out var pool)) return pool;
            pool = null;
            if (_assets != null && _assets.Files.Exists(effect))
            {
                var definition = new ParticleEffectDefinition(new BinxDocument(_assets.Files.ReadAllBytes(effect)));
                var instances = new Instance[poolPerEffect];
                var scale = EffectScales.TryGetValue(effect, out var s) ? s : 1f;
                for (var i = 0; i < instances.Length; i++) instances[i] = Build(effect, definition, scale);
                pool = new Pool(instances);
            }
            return _pools[effect] = pool;
        }

        private Instance Build(string name, ParticleEffectDefinition definition, float scale)
        {
            var root = new GameObject(System.IO.Path.GetFileNameWithoutExtension(name));
            root.transform.SetParent(transform, false);
            var systems = new ParticleSystem[definition.Emitters.Count];
            for (var i = 0; i < systems.Length; i++)
            {
                var emitterObject = new GameObject("Emitter " + i);
                emitterObject.transform.SetParent(root.transform, false);
                // Unity cones emit along +Z; the effect's axis is +Y.
                emitterObject.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
                systems[i] = emitterObject.AddComponent<ParticleSystem>();
                Configure(systems[i], definition.Emitters[i], scale);
            }
            return new Instance(root.transform, systems);
        }

        private void Configure(ParticleSystem system, EmitterDefinition emitter, float scale)
        {
            system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var particle = emitter.Particle;
            var emission = emitter.Emission;

            var main = system.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = Mathf.Max(1, emitter.ParticleCount);
            var minLife = Mathf.Max(0.02f, particle.MeanLifetime - particle.LifetimeDeviation);
            var maxLife = Mathf.Max(minLife, particle.MeanLifetime + particle.LifetimeDeviation);
            main.startLifetime = new ParticleSystem.MinMaxCurve(minLife, maxLife);
            main.duration = Mathf.Max(0.05f, maxLife);
            main.startSpeed = new ParticleSystem.MinMaxCurve(
                Mathf.Max(0f, emission.InitialSpeed - emission.InitialSpeedDeviation) * scale,
                (emission.InitialSpeed + emission.InitialSpeedDeviation) * scale);
            // Twice the half-size the keys give; with no keys a particle is one unit across (half-size 0.5).
            main.startSize = particle.Scales.Count > 0 ? 2f * scale : 1f;
            main.startRotation = new ParticleSystem.MinMaxCurve(
                (particle.InitialRotation - particle.InitialRotationDeviation) * Mathf.Deg2Rad,
                (particle.InitialRotation + particle.InitialRotationDeviation) * Mathf.Deg2Rad);
            main.startColor = Color.white;
            main.gravityModifier = 0f;

            // Each particle in turn, one per 1/rate s (the burst delay does nothing: Particles::update compares
            // against it through an absolute value).
            var rate = system.emission;
            rate.rateOverTime = 0f;
            var interval = emission.Rate > 0f ? 1f / emission.Rate : 0f;
            rate.SetBursts(interval * main.maxParticles < 0.01f
                ? new[] { new ParticleSystem.Burst(0f, (short)main.maxParticles) }
                : new[] { new ParticleSystem.Burst(0f, (short)1, main.maxParticles, interval) });
            main.duration = Mathf.Max(main.duration, interval * main.maxParticles + 0.05f);

            // Emission angle reads as the cone's spread from the effect axis (sparks 90±90 = all around,
            // explosion smoke 6±4 = a narrow column).
            var shape = system.shape;
            var spread = emission.Angle + emission.AngleDeviation;
            if (spread >= 180f) shape.shapeType = ParticleSystemShapeType.Sphere;
            else if (spread > 89f) shape.shapeType = ParticleSystemShapeType.Hemisphere;
            else
            {
                shape.shapeType = ParticleSystemShapeType.Cone;
                shape.angle = Mathf.Clamp(spread, 0f, 89f);
            }
            shape.radius = Mathf.Max(0.001f, emission.Radius);

            var force = system.forceOverLifetime;
            var a = emission.Acceleration;
            force.enabled = a[0] != 0 || a[1] != 0 || a[2] != 0;
            force.space = ParticleSystemSimulationSpace.World;
            force.x = a[0] * scale;
            force.y = a[1] * scale;
            force.z = a[2] * scale;

            ConfigureColour(system, particle);
            ConfigureSize(system, particle);
            ConfigureSpin(system, particle);
            ConfigureRenderer(system, emitter);
        }

        private static void ConfigureColour(ParticleSystem system, ParticleDefinition particle)
        {
            if (particle.Colours.Count == 0) return;
            var colourKeys = new List<GradientColorKey>();
            var alphaKeys = new List<GradientAlphaKey>();
            foreach (var k in particle.Colours)
            {
                if (colourKeys.Count >= 8) break; // Unity gradients hold at most 8 keys
                colourKeys.Add(new GradientColorKey(new Color(k.A, k.B, k.C), k.Time));
                alphaKeys.Add(new GradientAlphaKey(k.D, k.Time));
            }
            var gradient = new Gradient { mode = particle.ColourInterpolated ? GradientMode.Blend : GradientMode.Fixed };
            gradient.SetKeys(colourKeys.ToArray(), alphaKeys.ToArray());
            var colour = system.colorOverLifetime;
            colour.enabled = true;
            colour.color = gradient;
        }

        private static void ConfigureSize(ParticleSystem system, ParticleDefinition particle)
        {
            if (particle.Scales.Count == 0) return;
            var size = system.sizeOverLifetime;
            size.enabled = true;
            var x = new AnimationCurve();
            var y = new AnimationCurve();
            var separate = false;
            foreach (var k in particle.Scales)
            {
                x.AddKey(new Keyframe(k.Time, k.A));
                y.AddKey(new Keyframe(k.Time, k.B));
                if (!Mathf.Approximately(k.A, k.B)) separate = true;
            }
            for (var i = 0; i < x.length; i++)
            {
                x.SmoothTangents(i, 0f);
                y.SmoothTangents(i, 0f);
            }
            if (separate)
            {
                size.separateAxes = true;
                size.x = new ParticleSystem.MinMaxCurve(1f, x);
                size.y = new ParticleSystem.MinMaxCurve(1f, y);
            }
            else
            {
                size.size = new ParticleSystem.MinMaxCurve(1f, x);
            }
        }

        private static void ConfigureSpin(ParticleSystem system, ParticleDefinition particle)
        {
            if (particle.Rotations.Count == 0) return;
            var spin = system.rotationOverLifetime;
            var speed = particle.Rotations[0].A;
            spin.enabled = speed != 0 || particle.RotationSpeedDeviation != 0;
            spin.z = new ParticleSystem.MinMaxCurve(speed - particle.RotationSpeedDeviation, speed + particle.RotationSpeedDeviation);
        }

        private void ConfigureRenderer(ParticleSystem system, EmitterDefinition emitter)
        {
            var renderer = system.GetComponent<ParticleSystemRenderer>();
            var particle = emitter.Particle;
            renderer.renderMode = emitter.ParticleType == 2 ? ParticleSystemRenderMode.Stretch : ParticleSystemRenderMode.Billboard;
            if (emitter.ParticleType == 2)
            {
                // CylinderParticles: twice X along its flight and twice Y across, not lengthened by its speed.
                renderer.velocityScale = 0f;
                var first = particle.Scales.Count > 0 ? particle.Scales[0] : new ParticleKey(0f, 1f, 1f);
                renderer.lengthScale = first.B > 1e-4f ? first.A / first.B : 1f;
            }
            renderer.sortMode = particle.Sorted ? ParticleSystemSortMode.Distance : ParticleSystemSortMode.None;

            var texture = particle.TextureFile.Length > 0 ? _assets.Textures.GetFile(TextureDirectory + particle.TextureFile) : null;
            var blending = particle.BlendMode == AdditiveBlend ? M3gBlending.AlphaAdd : M3gBlending.Alpha;
            renderer.sharedMaterial = _assets.Materials.GetEffect(texture, blending, particle.Layer);
        }

        private sealed class Instance
        {
            public readonly Transform transform;
            private readonly ParticleSystem[] _systems;
            public float StartedAt = float.MinValue;

            public Instance(Transform root, ParticleSystem[] systems)
            {
                transform = root;
                _systems = systems;
            }

            public bool IsAlive
            {
                get
                {
                    foreach (var s in _systems)
                        if (s.IsAlive(false)) return true;
                    return false;
                }
            }

            public void Play()
            {
                StartedAt = Time.time;
                foreach (var s in _systems)
                {
                    s.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
                    s.Play(false);
                }
            }
        }

        private sealed class Pool
        {
            private readonly Instance[] _instances;

            public Pool(Instance[] instances) => _instances = instances;

            public Instance Next()
            {
                Instance oldest = null;
                foreach (var instance in _instances)
                {
                    if (!instance.IsAlive) return instance;
                    if (oldest == null || instance.StartedAt < oldest.StartedAt) oldest = instance;
                }
                return oldest;
            }
        }
    }
}
