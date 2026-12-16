using System;
using System.Collections.Generic;

namespace DeadSpace.Formats.Binx
{
    /// <summary>A keyframe over the particle's life; <see cref="Time"/> is 0..1 (stored as 0..10000).</summary>
    public readonly struct ParticleKey
    {
        public readonly float Time;
        public readonly float A, B, C, D;

        public ParticleKey(float time, float a, float b = 0, float c = 0, float d = 0)
        {
            Time = time;
            A = a;
            B = b;
            C = c;
            D = d;
        }
    }

    public sealed class ParticleDefinition
    {
        public float MeanLifetime { get; internal set; }
        public float LifetimeDeviation { get; internal set; }
        public bool Sorted { get; internal set; }
        public int VelocityScalingFactor { get; internal set; }
        public float VelocityScalingCutoff { get; internal set; }
        public bool UseNormalizedLife { get; internal set; }
        public float InitialRotation { get; internal set; }
        public float InitialRotationDeviation { get; internal set; }
        public float RotationSpeedDeviation { get; internal set; }
        public bool DepthWrite { get; internal set; }
        public bool DepthTest { get; internal set; }
        public float DepthOffset { get; internal set; }
        public int Layer { get; internal set; }

        /// <summary>64 = alpha blend, 65 = additive (as used by smoke vs sparks).</summary>
        public int BlendMode { get; internal set; }

        /// <summary>Texture file in ParticleBaseTextures/, e.g. "texture_cyl_streak_3.m3g".</summary>
        public string TextureFile { get; internal set; }
        public string MaskFile { get; internal set; }

        /// <summary>RGBA over life (A..D = R, G, B, A).</summary>
        public IReadOnlyList<ParticleKey> Colours { get; internal set; }

        /// <summary>Size over life (A = X, B = Y; uniform keys have A = B).</summary>
        public IReadOnlyList<ParticleKey> Scales { get; internal set; }

        /// <summary>Spin speed over life (A).</summary>
        public IReadOnlyList<ParticleKey> Rotations { get; internal set; }

        public bool ColourInterpolated { get; internal set; } = true;
        public bool ScaleInterpolated { get; internal set; } = true;
    }

    public sealed class EmissionDefinition
    {
        /// <summary>Degrees between the emission plane and the direction particles leave in (90 = along the normal).</summary>
        public float Angle { get; internal set; }
        public float AngleDeviation { get; internal set; }
        public float Rate { get; internal set; }
        public float Radius { get; internal set; }
        public float InitialSpeed { get; internal set; }
        public float InitialSpeedDeviation { get; internal set; }
        public bool Burst { get; internal set; }
        public float BurstDelay { get; internal set; }

        /// <summary>Constant acceleration (x, y, z), e.g. gravity (0, -10, 0).</summary>
        public float[] Acceleration { get; internal set; }
    }

    public sealed class EmitterDefinition
    {
        public int ParticleCount { get; internal set; }

        /// <summary>1 = billboard sprite, 2 = streak (stretched along velocity).</summary>
        public int ParticleType { get; internal set; }
        public ParticleDefinition Particle { get; internal set; }
        public EmissionDefinition Emission { get; internal set; }
    }

    /// <summary>
    /// A particle effect (particles/*.bin, BINX): root → Effect → Emitter* {ParticleCount, ParticleType} →
    /// ParticleDefinition (lifetime, blending, texture, colour / scale / rotation keyframe sequences) and
    /// EmissionDefinition (angle, rate, speed, burst, acceleration).
    /// </summary>
    public sealed class ParticleEffectDefinition
    {
        private const float KeyTimeScale = 1f / 10000f;

        public IReadOnlyList<EmitterDefinition> Emitters { get; }

        public ParticleEffectDefinition(BinxDocument document)
        {
            var effect = document.Root().Child(0);
            if (effect.TypeName != "Effect") throw new FormatException($"Expected an 'Effect' record, found '{effect.TypeName}'.");

            var emitters = new List<EmitterDefinition>();
            for (var i = 0; i < effect.ChildCount; i++)
            {
                var e = effect.Child(i);
                if (e.TypeName != "Emitter") continue;
                var emitter = new EmitterDefinition
                {
                    ParticleCount = e.GetInt("ParticleCount"),
                    ParticleType = e.GetInt("ParticleType", 1),
                };
                for (var c = 0; c < e.ChildCount; c++)
                {
                    var child = e.Child(c);
                    if (child.TypeName == "ParticleDefinition") emitter.Particle = ReadParticle(child);
                    else if (child.TypeName == "EmissionDefinition") emitter.Emission = ReadEmission(child);
                }
                if (emitter.Particle != null && emitter.Emission != null) emitters.Add(emitter);
            }
            Emitters = emitters;
        }

        private static ParticleDefinition ReadParticle(BinxRecord p)
        {
            var particle = new ParticleDefinition
            {
                MeanLifetime = p.GetFloat("MeanLifetime"),
                LifetimeDeviation = p.GetFloat("LifetimeDeviation"),
                Sorted = p.GetBool("Sorted"),
                VelocityScalingFactor = p.GetInt("VelocityScalingFactor"),
                VelocityScalingCutoff = p.GetFloat("VelocityScalingCutoff"),
                UseNormalizedLife = p.GetBool("UseNormalizedParticleLife", true),
                InitialRotation = p.GetFloat("InitialRotation"),
                InitialRotationDeviation = p.GetFloat("InitialRotationDeviation"),
                RotationSpeedDeviation = p.GetFloat("RotationSpeedDeviation"),
                DepthWrite = p.GetBool("DepthWrite"),
                DepthTest = p.GetBool("DepthTest", true),
                DepthOffset = p.GetFloat("DepthOffset"),
                Layer = p.GetInt("Layer"),
                BlendMode = p.GetInt("BlendMode"),
                TextureFile = p.GetString("TextureFile"),
                MaskFile = p.GetString("MaskFile"),
                Colours = Array.Empty<ParticleKey>(),
                Scales = Array.Empty<ParticleKey>(),
                Rotations = Array.Empty<ParticleKey>(),
            };

            for (var i = 0; i < p.ChildCount; i++)
            {
                var sequence = p.Child(i);
                var keys = new List<ParticleKey>();
                for (var k = 0; k < sequence.ChildCount; k++)
                {
                    var key = sequence.Child(k);
                    var time = key.GetInt("Time") * KeyTimeScale;
                    switch (key.TypeName)
                    {
                        case "ColourKeyframe":
                            keys.Add(new ParticleKey(time, key.GetFloat("R"), key.GetFloat("G"), key.GetFloat("B"), key.GetFloat("A")));
                            break;
                        case "UniformScaleKeyframe":
                            var amount = key.GetFloat("Amount");
                            keys.Add(new ParticleKey(time, amount, amount));
                            break;
                        case "ScaleKeyframe":
                            keys.Add(new ParticleKey(time, key.GetFloat("X"), key.GetFloat("Y")));
                            break;
                        case "RotationKeyframe":
                            keys.Add(new ParticleKey(time, key.GetFloat("Speed")));
                            break;
                    }
                }
                keys.Sort((a, b) => a.Time.CompareTo(b.Time));
                var linear = sequence.GetBool("LinearInterpolate", true);
                switch (sequence.TypeName)
                {
                    case "ColourKeyframeSequence":
                        particle.Colours = keys;
                        particle.ColourInterpolated = linear;
                        break;
                    case "UniformScaleKeyframeSequence":
                    case "ScaleKeyframeSequence":
                        particle.Scales = keys;
                        particle.ScaleInterpolated = linear;
                        break;
                    case "RotationKeyframeSequence":
                        particle.Rotations = keys;
                        break;
                }
            }
            return particle;
        }

        private static EmissionDefinition ReadEmission(BinxRecord e)
        {
            var acceleration = e.GetFloats("Acceleration");
            return new EmissionDefinition
            {
                Angle = e.GetFloat("EmissionAngle"),
                AngleDeviation = e.GetFloat("EmissionAngleDeviation"),
                Rate = e.GetFloat("EmissionRate"),
                Radius = e.GetFloat("EmissionRadius"),
                InitialSpeed = e.GetFloat("InitialSpeed"),
                InitialSpeedDeviation = e.GetFloat("InitialSpeedDeviation"),
                Burst = e.GetBool("Burst"),
                BurstDelay = e.GetFloat("BurstDelay"),
                Acceleration = acceleration.Length == 3 ? acceleration : new float[3],
            };
        }
    }
}
