using System;
using System.Linq;
using DeadSpace.Formats.Audio;
using NUnit.Framework;

namespace DeadSpace.Tests
{
    public class AudioTests
    {
        [Test]
        public void SoundBank_ParsesEveryEntry_AndAllFilesExist()
        {
            var bank = new SoundBank(TestGameData.Files.ReadAllBytes(SoundBank.Path));

            Assert.That(bank.Sounds.Count, Is.GreaterThan(300));
            Assert.That(bank.TryGet("deadspace/corer/beam_loop", out var beam), Is.True);
            Assert.That(beam.Files, Is.EqualTo(new[] { "sounds/sfx/weapons/corer/ARC_BETA_DRONE_LP.sps" }));
            Assert.That(beam.MinRange, Is.EqualTo(5f));
            Assert.That(beam.MaxRange, Is.EqualTo(30f));

            Assert.That(bank.TryGet("deadspace/corer/reload_1", out var reload), Is.True);
            Assert.That(reload.NextSound, Is.EqualTo("deadspace/corer/reload_2"));

            var missing = bank.Sounds.SelectMany(s => s.Files).Where(f => !TestGameData.Files.Exists(f)).ToList();
            Assert.That(missing, Is.Empty, string.Join(", ", missing.Take(10)));
            var unknownNext = bank.Sounds.Where(s => s.NextSound.Length > 0 && !bank.TryGet(s.NextSound, out _)).ToList();
            Assert.That(unknownNext, Is.Empty, string.Join(", ", unknownNext.Take(10)));
        }

        [Test]
        public void AllStreams_HaveXasHeaders_AndIndexToTheirSampleCount()
        {
            var files = TestGameData.Files;
            var count = 0;
            foreach (var path in files.Enumerate("sounds/").Where(p => p.EndsWith(".sps")))
            {
                var header = SnrHeader.Parse(files.ReadAllBytes(path.Substring(0, path.Length - 4) + ".sph"));
                Assert.That(header.Codec, Is.EqualTo(SnrHeader.CodecXas1), path);
                Assert.That(header.SampleRate, Is.EqualTo(22050), path);
                Assert.That(header.Channels, Is.InRange(1, 2), path);

                var stream = new SnsStream(files.ReadAllBytes(path));
                Assert.That(stream.Header.SampleCount, Is.EqualTo(header.SampleCount), path);
                Assert.That(stream.SampleCount, Is.EqualTo(header.SampleCount), path);
                if (header.Loops) Assert.That(header.LoopStartSample, Is.LessThan(header.SampleCount), path);
                count++;
            }
            Assert.That(count, Is.EqualTo(686));
        }

        [TestCase("sounds/sfx/vo/cut_limbs/Andrew_Walla_34.sps")]
        [TestCase("sounds/sfx/ai/boss/ds_leviathan_tentacle_whoosh01.sps")]
        [TestCase("sounds/sfx/weapons/corer/ARC_ALPHA_ALT_DETONATE01.sps")]
        public void Decode_IsContinuousAcrossGroups(string path)
        {
            // Every 32-sample group starts from stored (exact) samples. A correct decode arrives at each group
            // start as smoothly as it moves within groups; wrong nibble order or coefficients show up as jumps.
            var pcm = new SnsStream(TestGameData.Files.ReadAllBytes(path)).DecodeAll()[0];
            double jumps = 0, steps = 0;
            int jumpCount = 0, stepCount = 0;
            for (var i = 2; i < pcm.Length; i++)
            {
                var delta = Math.Abs(pcm[i] - pcm[i - 1]);
                if (i % 32 == 0) { jumps += delta; jumpCount++; }
                else if (i % 32 != 1) { steps += delta; stepCount++; }
            }
            var ratio = jumps / jumpCount / (steps / stepCount);
            Assert.That(ratio, Is.LessThan(1.06), $"boundary/step ratio {ratio:F3}");
            Assert.That(pcm.Max(v => Math.Abs((int)v)), Is.GreaterThan(1000), "decoded audio is near-silent");
        }

        [Test]
        public void Read_AtAnyPosition_MatchesFullDecode()
        {
            var stream = new SnsStream(TestGameData.Files.ReadAllBytes("sounds/sfx/ai/boss/ds_leviathan_tentacle_whoosh01.sps"));
            var full = stream.DecodeAll();
            Assert.That(stream.Channels, Is.EqualTo(2));

            // Unaligned starts that cross frame and block boundaries, and a read that runs past the end.
            foreach (var start in new[] { 0, 77, 4600, 9215, stream.SampleCount - 50 })
            {
                var buffer = new float[300 * 2];
                var read = stream.Read(start, buffer);
                Assert.That(read, Is.EqualTo(Math.Min(300, stream.SampleCount - start)));
                for (var i = 0; i < read; i++)
                for (var c = 0; c < 2; c++)
                    Assert.That(buffer[i * 2 + c], Is.EqualTo(full[c][start + i] / 32768f), $"start {start}, sample {i}, ch {c}");
                for (var i = read * 2; i < buffer.Length; i++) Assert.That(buffer[i], Is.Zero);
            }
        }

        [Test]
        public void AudioLibrary_DecodesShortSounds_AndStreamsLongOnes()
        {
            using var library = new DeadSpace.Import.AudioLibrary(TestGameData.Files);

            const string shortPath = "sounds/sfx/ai/boss/ds_leviathan_tentacle_whoosh01.sps";
            var clip = library.Get(shortPath);
            Assert.That(clip.channels, Is.EqualTo(2));
            Assert.That(clip.frequency, Is.EqualTo(22050));
            Assert.That(clip.samples, Is.EqualTo(64010));
            Assert.That(library.Get(shortPath), Is.SameAs(clip), "clips are cached");

            var expected = new float[100 * 2];
            new SnsStream(TestGameData.Files.ReadAllBytes(shortPath)).Read(1000, expected);
            var actual = new float[100 * 2];
            Assert.That(clip.GetData(actual, 1000), Is.True);
            Assert.That(actual, Is.EqualTo(expected).Within(1e-4f));

            // Long sounds are streamed through callbacks (Unity still reports procedural clips as DecompressOnLoad).
            var music = library.Get("sounds/music/01_Dead_Space_Theme.sps");
            Assert.That(music.channels, Is.EqualTo(2));
            Assert.That(music.length, Is.EqualTo(4701299 / 22050f).Within(0.01f));

            Assert.That(library.GetEvent("deadspace/corer/beam_loop"), Is.Not.Null);
            Assert.That(library.GetEvent("no/such/event"), Is.Null);
        }

        [Test]
        public void LoopingHeader_CarriesLoopPoint()
        {
            var header = SnrHeader.Parse(TestGameData.Files.ReadAllBytes("sounds/music/amb_dementia_01.sph"));
            Assert.That(header.Loops, Is.True);
            Assert.That(header.LoopStartSample, Is.EqualTo(230));
            Assert.That(header.LoopStartOffset, Is.EqualTo(0x14C));
        }
    }
}
