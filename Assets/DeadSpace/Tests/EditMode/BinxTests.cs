using System.Linq;
using DeadSpace.Formats.Binx;
using DeadSpace.Formats.M3g;
using NUnit.Framework;

namespace DeadSpace.Tests
{
    public class BinxTests
    {
        [Test]
        public void AllBinxFiles_Parse_AndEveryRecordLayoutAddsUp()
        {
            var files = TestGameData.Files;
            var count = 0;
            foreach (var path in files.Enumerate("").Where(p => p.EndsWith(".bin")))
            {
                var bytes = files.ReadAllBytes(path);
                if (!BinxDocument.IsBinx(bytes)) continue;
                var doc = new BinxDocument(bytes);
                Assert.That(doc.Root().IsValid, Is.True, path);
                for (var i = 1; i <= doc.RecordCount; i++)
                {
                    var record = doc.Record(i);
                    Assert.That(record.ComputedSize(), Is.EqualTo(record.Size), $"{path} record {i} ({record.TypeName})");
                    for (var c = 0; c < record.ChildCount; c++)
                        Assert.That(record.Child(c).IsValid, Is.True, $"{path} record {i} child {c}");
                }
                count++;
            }
            Assert.That(count, Is.EqualTo(43));
        }

        [Test]
        public void SlasherAttacks_DealDamageInAWindow()
        {
            var defs = Load("models/slasher.bin");
            Assert.That(defs.Fps, Is.EqualTo(25f));

            Assert.That(defs.TryGet("AC_ATTACK_STANDING_RIGHT", out var attack), Is.True);
            Assert.That(attack.StartFrame, Is.EqualTo(20));
            Assert.That(attack.EndFrame, Is.EqualTo(55));
            Assert.That(attack.Loops, Is.False);
            Assert.That(attack.BlendTime, Is.EqualTo(0.1f).Within(1e-6f));
            Assert.That(attack.TryGetWindow("deal_damage", out var window), Is.True);
            Assert.That(window.Start, Is.EqualTo((37 - 20) / 25f).Within(1e-5f));
            Assert.That(window.End, Is.EqualTo((44 - 20) / 25f).Within(1e-5f));

            Assert.That(defs.TryGet("AC_STANDING_IDLE", out var idle), Is.True);
            Assert.That(idle.Loops, Is.True);
        }

        [Test]
        public void PlayerClips_CarryFootstepAndActionTriggers()
        {
            var defs = Load("models/isaac.bin");

            Assert.That(defs.TryGet("AC_WALK_PLASMACUTTER", out var walk), Is.True);
            Assert.That(walk.Triggers.Select(t => t.Id), Is.EqualTo(new[] { "footstep", "footstep" }));
            Assert.That(walk.Triggers.Select(t => t.Time), Is.EqualTo(new[] { 15 / 25f, 29 / 25f }).Within(1e-5f));

            Assert.That(defs.TryGet("AC_RUN_PLASMACUTTER", out var run), Is.True);
            Assert.That(run.Triggers.Count(t => t.Id == "footstep_run"), Is.EqualTo(2));

            Assert.That(defs.TryGet("AC_STOMP_PLASMACUTTER", out var stomp), Is.True);
            Assert.That(stomp.Triggers.Single(t => t.Id == "stomp").Time, Is.EqualTo((2156 - 2140) / 25f).Within(1e-5f));
        }

        // Characters only: weapon models (e.g. plasmacutter.m3g) have no named clip group; their .bin frame
        // ranges index the weapon's own keyframe timeline instead.
        [TestCase("slasher")]
        [TestCase("isaac")]
        public void ClipNames_MatchTheModelsAnimations(string model)
        {
            var defs = Load($"models/{model}.bin");
            var file = M3gFile.Parse(TestGameData.Files.ReadAllBytes($"models/{model}.m3g"));
            var clips = file.OfType<M3gNode>()
                .Select(n => n.AnimationGroup)
                .Where(g => g != null)
                .SelectMany(g => g.Animations.Select(a => a.Name))
                .ToHashSet();
            Assert.That(clips, Is.Not.Empty);

            var defined = defs.Clips.Select(c => c.Name).ToList();
            var matched = defined.Count(clips.Contains);
            Assert.That(matched, Is.GreaterThanOrEqualTo(defined.Count * 0.9),
                "unmatched: " + string.Join(", ", defined.Where(n => !clips.Contains(n)).Take(10)));
        }

        [Test]
        public void ParticleEffects_Parse_WithEmittersKeyframesAndTextures()
        {
            var files = TestGameData.Files;
            foreach (var path in files.Enumerate("particles/").Where(p => p.EndsWith(".bin")))
            {
                var effect = new ParticleEffectDefinition(new BinxDocument(files.ReadAllBytes(path)));
                Assert.That(effect.Emitters, Is.Not.Empty, path);
                foreach (var emitter in effect.Emitters)
                {
                    Assert.That(emitter.ParticleCount, Is.GreaterThan(0), path);
                    Assert.That(emitter.Particle.Colours, Is.Not.Empty, path);
                    Assert.That(emitter.Particle.Colours.All(k => k.Time >= 0 && k.Time <= 1), Is.True, path);
                    Assert.That(files.Exists("ParticleBaseTextures/" + emitter.Particle.TextureFile), Is.True,
                        $"{path}: {emitter.Particle.TextureFile}");
                }
            }

            var sparks = new ParticleEffectDefinition(new BinxDocument(files.ReadAllBytes("particles/impact_sparks_08.bin"))).Emitters.Single();
            Assert.That(sparks.ParticleCount, Is.EqualTo(8));
            Assert.That(sparks.ParticleType, Is.EqualTo(2));
            Assert.That(sparks.Particle.MeanLifetime, Is.EqualTo(0.3f).Within(1e-5f));
            Assert.That(sparks.Particle.Scales.Select(k => k.A), Is.EqualTo(new[] { 8f, 3f, 1f }));
            Assert.That(sparks.Emission.InitialSpeed, Is.EqualTo(16f));
            Assert.That(sparks.Emission.Acceleration, Is.EqualTo(new[] { 0f, -40f, 0f }));
        }

        private static AnimationDefinitions Load(string path) =>
            new(new BinxDocument(TestGameData.Files.ReadAllBytes(path)));
    }
}
