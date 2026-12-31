using System;
using System.Reflection;
using System.Text;
using DeadSpace.DataSource;
using DeadSpace.Formats.Audio;
using DeadSpace.Formats.Text;
using DeadSpace.Gameplay;
using DeadSpace.Gameplay.Survival;
using DeadSpace.World;
using NUnit.Framework;
using UnityEngine;

namespace DeadSpace.Tests
{
    /// <summary>
    /// The iOS release's content: Survival's rules (no data needed), and the iOS file readers against the developer's
    /// own .ipa (set DEADSPACE_IPA, or add it once in the game's Extras; ignored otherwise).
    /// </summary>
    public sealed class IosContentTests
    {
        private static IpaFileSystem Ipa()
        {
            var path = Environment.GetEnvironmentVariable("DEADSPACE_IPA");
            if (string.IsNullOrEmpty(path)) path = new GameDataLocator().SavedIpaPath;
            if (!IpaValidator.Validate(path).IsValid) Assert.Ignore("No valid IPA configured (set DEADSPACE_IPA).");
            return new IpaFileSystem(path);
        }

        /// <summary>
        /// The iPad's models in the scenes laid out for the normal ones: every piece drawn stays about where the normal
        /// one is (the mines' black slabs hung over the walkways, hiding their ceilings).
        /// </summary>
        [Test]
        public void HdPieces_StandWhereTheNormalOnesDo([NUnit.Framework.Range(0, 20)] int number)
        {
            using var files = new LayeredFileSystem(null, Ipa());
            if (!files.HasHd) Assert.Ignore("Not the iPad release.");
            var index = new LevelIndex(files.ReadAllBytes(LevelIndex.Path));
            var entry = number < index.Levels.Count ? index.Levels[number] : index.Survival[number - index.Levels.Count];
            var normal = Drawn(files, entry, hd: false);
            var hd = Drawn(files, entry, hd: true);
            var wrong = new System.Collections.Generic.List<string>();
            foreach (var (path, box) in hd)
                if (normal.TryGetValue(path, out var was) && (box.center - was.center).magnitude > 1f)
                    wrong.Add($"{path} by {box.center - was.center:F1}");
            Assert.That(hd.Count, Is.GreaterThan(5)); // a tram ride is little more than the tram
            Assert.That(wrong, Is.Empty, entry.Id + ": " + string.Join("; ", wrong));
        }

        private static System.Collections.Generic.Dictionary<string, Bounds> Drawn(LayeredFileSystem files, LevelEntry entry, bool hd)
        {
            files.UseHd = hd;
            using var assets = new DeadSpace.Import.GameAssets(files, Shader.Find("DeadSpace/Unlit"));
            var level = new LevelLoader(files, assets.Models, assets.Meshes, assets.Materials).Load(entry.SceneFile);
            try
            {
                var drawn = new System.Collections.Generic.Dictionary<string, Bounds>();
                foreach (var piece in level.Root.GetComponentsInChildren<MeshRenderer>())
                {
                    if (!piece.enabled) continue;
                    var path = "";
                    for (var t = piece.transform; t != level.Root.transform; t = t.parent) path = $"/{t.name}#{t.GetSiblingIndex()}{path}";
                    drawn[path] = piece.bounds;
                }
                return drawn;
            }
            finally { UnityEngine.Object.DestroyImmediate(level.Root); }
        }

        private static SurvivalSession NewSession(SurvivalMode mode)
        {
            var session = new GameObject("SurvivalTest").AddComponent<SurvivalSession>();
            session.Initialize(mode, "survival_01", null, null);
            return session;
        }

        private static readonly FieldInfo LastFrameHit =
            typeof(SurvivalSession).GetField("_lastFrameHit", BindingFlags.NonPublic | BindingFlags.Instance);

        private static void Hits(SurvivalSession session, int count)
        {
            for (var i = 0; i < count; i++)
            {
                LastFrameHit.SetValue(session, -1);
                session.RegisterHit();
            }
        }

        [Test]
        public void ComboMilestonesPayCreditsAndTime()
        {
            var session = NewSession(SurvivalMode.Timed);
            try
            {
                var added = 0f;
                session.TimeAdded += s => added += s;
                Hits(session, 50);
                Assert.AreEqual(50, session.Combo);
                Assert.AreEqual(50, session.Results.BestCombo);
                Assert.AreEqual(50 + 100 + 500 + 1000 + 5000, session.Results.ComboCredits);
                Assert.AreEqual(1f + 2f + 5f + 10f + 20f, added, 1e-4f);
                Assert.AreEqual(SurvivalSession.TimedSeconds + added, session.Clock, 1e-3f);
            }
            finally { UnityEngine.Object.DestroyImmediate(session.gameObject); }
        }

        [Test]
        public void KillsBuyTimeAndScore()
        {
            var session = NewSession(SurvivalMode.Timed);
            try
            {
                session.RegisterKill(EnemyKind.Slasher, false);
                session.RegisterKill(EnemyKind.Brute, true);
                session.RegisterLimb();
                Assert.AreEqual(SurvivalSession.TimedSeconds + 1f + 120f, session.Clock, 1e-3f);
                var r = session.Results;
                r.Seconds = 60f;
                // 150 + 10000 kills, 10 limb, 0 combo, 60 s x 10.
                Assert.AreEqual(150 + 10000 + 10 + 600, r.Total);
                Assert.AreEqual(Mathf.RoundToInt(r.Total * 0.1f), r.Credits);
            }
            finally { UnityEngine.Object.DestroyImmediate(session.gameObject); }
        }

        [Test]
        public void IpaHasSurvivalMapsAndRifle()
        {
            using var ipa = Ipa();
            var index = new LevelIndex(ipa.ReadAllBytes(LevelIndex.Path));
            Assert.AreEqual(17, index.Levels.Count);
            Assert.AreEqual(4, index.Survival.Count);
            foreach (var map in index.Survival) Assert.IsTrue(ipa.Exists(map.SceneFile), map.SceneFile);
            Assert.IsTrue(ipa.Exists("models/burst_rifle.m3g"));
            var strings = new StringTable(ipa.ReadAllBytes(StringTable.IosPathFor("en-us")));
            Assert.AreEqual("Heavy Pulse Rifle", strings.Get("ITM_BURST_RIFLE"));
        }

        [Test]
        public void FmodEventsReadAsSoundTable()
        {
            using var ipa = Ipa();
            var fmod = new FmodEventProject(ipa.ReadAllBytes(FmodEventProject.EventFilePath),
                Encoding.UTF8.GetString(ipa.ReadAllBytes(FmodEventProject.ListingPath)));
            Assert.Greater(fmod.Events.Count, 300);
            Assert.AreEqual(14, fmod.MusicCues.Count);
            var bank = SoundBank.WithFmodEvents(null, fmod);
            Assert.IsTrue(bank.TryGet("deadspace/burst_rifle/fire_loop", out var loop));
            Assert.IsTrue(loop.Files[0].StartsWith(SoundBank.FsbScheme));
            // A conversation becomes a chain of its lines.
            Assert.IsTrue(bank.TryGet("deadspace/vandal/1-1_07", out var line));
            Assert.AreEqual("deadspace/vandal/1-1_07#2", line.NextSound);
            var weapons = new FsbBank(ipa.ReadAllBytes("sounds/weapons.fsb"));
            Assert.AreEqual("fire_loop", weapons.Samples[2].Name);
            Assert.Greater(weapons.Samples[2].SampleCount, 0);
        }

        [Test]
        public void IpadHdReplacesModelsAndTexturesWhenChosen()
        {
            var ipa = Ipa();
            if (!ipa.HasHdData)
            {
                ipa.Dispose();
                Assert.Ignore("The configured IPA is not the iPad release.");
            }
            using var files = new LayeredFileSystem(null, ipa);
            const string texture = "textures/texture_slasher.m3g";
            var normal = files.ReadAllBytes(texture).Length;
            files.UseHd = true;
            Assert.AreEqual(ipa.ReadAllBytes(IpaFileSystem.HdPrefix + texture).Length, files.ReadAllBytes(texture).Length);
            Assert.AreNotEqual(normal, files.ReadAllBytes(texture).Length);
            // Files the iPad 2 has no copy of come from the normal folders; other folders are never swapped.
            Assert.IsTrue(files.Exists("textures/texture_isaac_suit_01_spec.m3g"));
            Assert.AreEqual(ipa.ReadAllBytes("data/level_index.sb").Length, files.ReadAllBytes("data/level_index.sb").Length);
        }

        [Test]
        public void ApkOnlyHasNoIosContent()
        {
            // Not disposed: the APK underneath is shared by the other tests.
            var apk = new LayeredFileSystem(TestGameData.Files, null);
            Assert.IsFalse(LayeredFileSystem.HasIosRelease(apk));
            Assert.IsFalse(apk.Exists("models/burst_rifle.m3g"));
            Assert.AreEqual(0, new LevelIndex(apk.ReadAllBytes(LevelIndex.Path)).Survival.Count);
        }
    }
}
