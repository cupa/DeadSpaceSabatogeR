using System;
using System.Linq;
using System.Reflection;
using DeadSpace.Formats.Binx;
using DeadSpace.Formats.M3g;
using DeadSpace.Gameplay.Effects;
using DeadSpace.Import;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeadSpace.Tests
{
    /// <summary>
    /// What the game builds in code (the reload icon, laser sights, meters) is drawn after the levels' own blended
    /// surfaces. The reload icon once was not, and a tram platform's grime was laid over it.
    /// </summary>
    public sealed class EffectLayerTests
    {
        [Test]
        public void Effects_AreDrawnOverEveryModelsGrime()
        {
            var files = TestGameData.Files;
            using var assets = new GameAssets(files, Shader.Find("DeadSpace/Unlit"));
            var icon = assets.Materials.GetEffect(null, M3gBlending.AlphaAdd).renderQueue;
            var models = 0;
            var grime = 0;
            foreach (var path in files.Enumerate("models/").Where(f => f.EndsWith(".m3g", StringComparison.OrdinalIgnoreCase)).ToList())
            {
                models++;
                foreach (var a in M3gFile.Parse(files.ReadAllBytes(path)).OfType<M3gAppearance>())
                {
                    if (a.Compositing?.Blending != M3gBlending.Alpha) continue;
                    grime++;
                    Assert.That((int)RenderQueue.Transparent + a.Layer, Is.LessThanOrEqualTo(icon), $"{path}: {a.Name}");
                }
            }
            Assert.That(models, Is.GreaterThan(40));
            Assert.That(grime, Is.GreaterThan(10));
        }

        [Test]
        public void Particles_AreDrawnOnTheirOwnLayer()
        {
            var files = TestGameData.Files;
            using var assets = new GameAssets(files, Shader.Find("DeadSpace/Unlit"));
            var effects = new GameObject("Particles").AddComponent<ParticleEffects>();
            var checkedCount = 0;
            try
            {
                effects.Initialize(assets);
                var build = typeof(ParticleEffects).GetMethod("GetPool", BindingFlags.NonPublic | BindingFlags.Instance);
                foreach (var path in files.Enumerate("particles/").Where(f => f.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)).ToList())
                {
                    build.Invoke(effects, new object[] { path });
                    var emitters = new ParticleEffectDefinition(new BinxDocument(files.ReadAllBytes(path))).Emitters;
                    var built = effects.transform.GetChild(effects.transform.childCount - 1);
                    for (var i = 0; i < emitters.Count; i++, checkedCount++)
                        Assert.That(built.GetChild(i).GetComponent<ParticleSystemRenderer>().sharedMaterial.renderQueue,
                            Is.EqualTo((int)RenderQueue.Transparent + emitters[i].Particle.Layer), path);
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(effects.gameObject); }
            Assert.That(checkedCount, Is.GreaterThan(10));
        }
    }
}
