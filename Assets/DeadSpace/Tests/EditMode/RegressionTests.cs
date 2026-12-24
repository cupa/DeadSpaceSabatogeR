using System.Linq;
using DeadSpace.App;
using DeadSpace.Import;
using DeadSpace.Input;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DeadSpace.Tests
{
    /// <summary>Guards for bugs found in play (Steam Deck rounds), so they stay fixed.</summary>
    public class RegressionTests
    {
        private const string ControlsPath = "Assets/DeadSpace/Settings/Input/DeadSpaceControls.inputactions";

        // ---- achievements ----

        /// <summary>
        /// A kill while held in stasis is reported as one, though every brain ends the stasis as its necromorph dies
        /// (the stasis-then-saw achievement never unlocked).
        /// </summary>
        [Test]
        public void Kill_InStasis_IsReportedAsInStasis()
        {
            var enemy = new GameObject("Necromorph");
            var inStasis = false;
            void OnKilled(DeadSpace.Gameplay.EnemyKind kind, DeadSpace.Gameplay.Combat.DamageSource source, bool held, bool other) => inStasis = held;
            DeadSpace.Gameplay.GameStats.Killed += OnKilled;
            try
            {
                var stasis = enemy.AddComponent<DeadSpace.Gameplay.Combat.Stasis>();
                var body = enemy.AddComponent<DeadSpace.Gameplay.Enemies.NecromorphBody>();
                body.Died += stasis.End;
                Assert.That(stasis.Apply(5f), Is.True);
                body.Kill();
                Assert.That(stasis.IsActive, Is.False);
                Assert.That(inStasis, Is.True);
            }
            finally
            {
                DeadSpace.Gameplay.GameStats.Killed -= OnKilled;
                Object.DestroyImmediate(enemy);
            }
        }

        /// <summary>"Brutal": a brute hit by no weapon but the plasma saw, as GameObjectBrute::preDamageReceived has it.</summary>
        [TestCase(true, DeadSpace.Gameplay.Combat.DamageSource.Saw, DeadSpace.Gameplay.Combat.DamageSource.Saw)]
        [TestCase(false, DeadSpace.Gameplay.Combat.DamageSource.PlasmaCutter, DeadSpace.Gameplay.Combat.DamageSource.Saw)]
        [TestCase(true, DeadSpace.Gameplay.Combat.DamageSource.Saw, DeadSpace.Gameplay.Combat.DamageSource.Stomp)]
        [TestCase(false, DeadSpace.Gameplay.Combat.DamageSource.Ripper, DeadSpace.Gameplay.Combat.DamageSource.Saw)]
        [TestCase(false, DeadSpace.Gameplay.Combat.DamageSource.ExplosiveCan, DeadSpace.Gameplay.Combat.DamageSource.Saw)]
        public void Brutal_NeedsABruteHitByNoWeaponButTheSaw(bool unlocks, DeadSpace.Gameplay.Combat.DamageSource first,
            DeadSpace.Gameplay.Combat.DamageSource last)
        {
            var files = TestGameData.Files;
            var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ds-brutal-" + System.Guid.NewGuid().ToString("N"));
            // An empty record of our own: the player's achievements are neither read nor written.
            System.IO.Directory.CreateDirectory(System.IO.Path.Combine(folder, "saves"));
            System.IO.File.WriteAllText(System.IO.Path.Combine(folder, "saves", "achievements.json"), "{}");
            DeadSpace.Core.DataFolder.UseForTesting(folder);
            Achievements achievements = null;
            var brute = new GameObject("Brute");
            try
            {
                achievements = new Achievements(files.ReadAllBytes(Achievements.ListPath), files.ReadAllBytes(Achievements.WallpaperPath));
                Assert.That(achievements.CompletedCount, Is.Zero);
                var body = brute.AddComponent<DeadSpace.Gameplay.Enemies.NecromorphBody>();
                body.Kind = DeadSpace.Gameplay.EnemyKind.Brute;
                body.Initialize(null, null, new string[0], new[]
                {
                    new DeadSpace.Gameplay.Enemies.ZoneDefinition(DeadSpace.Gameplay.Enemies.BodyZone.Torso, new string[0], null, 100f, 0.5f),
                }, 0);
                void Hit(float damage, DeadSpace.Gameplay.Combat.DamageSource source) => body.TakeHit(new DeadSpace.Gameplay.Combat.HitInfo(
                    damage, Vector3.zero, Vector3.up, Vector3.forward, null, Vector3.zero, source));
                Hit(10f, first);
                Assert.That(body.IsDead, Is.False);
                Hit(10000f, last);
                Assert.That(body.IsDead, Is.True);
                var brutal = achievements.All.First(a => a.Name == "PLASMA_SAW_BRUTE");
                Assert.That(achievements.IsCompleted(brutal), Is.EqualTo(unlocks));
            }
            finally
            {
                achievements?.Detach();
                Object.DestroyImmediate(brute);
                DeadSpace.Core.DataFolder.UseForTesting(null);
                System.IO.Directory.Delete(folder, true);
            }
        }

        // ---- the left-handed pad layouts ----

        [Test]
        public void PadLayout_Southpaw_SwapsTheSticksAndTheirClicks()
        {
            Assert.That(PadLayout.Map("<Gamepad>/leftStick", PadLayout.Southpaw, false), Is.EqualTo("<Gamepad>/rightStick"));
            Assert.That(PadLayout.Map("<Gamepad>/rightStick/up", PadLayout.Southpaw, false), Is.EqualTo("<Gamepad>/leftStick/up"));
            Assert.That(PadLayout.Map("<Gamepad>/leftStickPress", PadLayout.Southpaw, false), Is.EqualTo("<Gamepad>/rightStickPress"));
            Assert.That(PadLayout.Map("<Gamepad>/buttonSouth", PadLayout.Southpaw, true), Is.EqualTo("<Gamepad>/buttonSouth"));
        }

        [Test]
        public void PadLayout_Legacy_KeepsTheSticks_AndTriggerSwapUndoesItself()
        {
            Assert.That(PadLayout.Map("<Gamepad>/leftStick", PadLayout.Legacy, false), Is.EqualTo("<Gamepad>/leftStick"));
            Assert.That(PadLayout.Map("<Gamepad>/leftStick", PadLayout.LegacySouthpaw, false), Is.EqualTo("<Gamepad>/leftStick"));
            Assert.That(PadLayout.Map("<Gamepad>/rightStickPress", PadLayout.LegacySouthpaw, false), Is.EqualTo("<Gamepad>/leftStickPress"));
            foreach (var path in new[] { "<Gamepad>/leftTrigger", "<Gamepad>/rightShoulder", "<Gamepad>/leftStickPress" })
            for (var layout = 0; layout < 4; layout++)
                Assert.That(PadLayout.Map(PadLayout.Map(path, layout, true), layout, true), Is.EqualTo(path), $"{path} under layout {layout}");
            Assert.That(PadLayout.Map("<Gamepad>/leftTrigger", PadLayout.Default, true), Is.EqualTo("<Gamepad>/rightTrigger"));
        }

        [Test]
        public void PadLayout_IsLaidOverTheBindings_AndNeverSavedAsThePlayersOwn()
        {
            var asset = Object.Instantiate(AssetDatabase.LoadAssetAtPath<InputActionAsset>(ControlsPath));
            asset.RemoveAllBindingOverrides();
            var input = new GameInput(asset) { UsePadIcons = false };
            try
            {
                asset.RemoveAllBindingOverrides();
                input.SetPadLayout(PadLayout.Default, swapTriggers: true);
                var aim = asset.FindAction("Gameplay/Aim");
                var padAim = aim.bindings.First(b => b.path.StartsWith("<Gamepad>"));
                Assert.That(padAim.effectivePath, Is.EqualTo("<Gamepad>/rightTrigger"), "aim on the right trigger when swapped");
                input.SetPadLayout(PadLayout.Default, swapTriggers: false);
                padAim = aim.bindings.First(b => b.path.StartsWith("<Gamepad>"));
                Assert.That(padAim.effectivePath, Is.EqualTo("<Gamepad>/leftTrigger"), "back on the left once unswapped");
            }
            finally
            {
                input.Dispose();
                Object.DestroyImmediate(asset);
            }
        }

        [Test]
        public void ShoulderSwap_IsOnDpadUpAndV_AndTheLocatorKeepsR3()
        {
            var asset = AssetDatabase.LoadAssetAtPath<InputActionAsset>(ControlsPath);
            var swap = asset.FindAction("Gameplay/ShoulderSwap");
            Assert.That(swap, Is.Not.Null);
            Assert.That(swap.bindings.Select(b => b.path), Is.EquivalentTo(new[] { "<Keyboard>/v", "<Gamepad>/dpad/up" }));
            var locator = asset.FindAction("Gameplay/Locator").bindings.Select(b => b.path).ToArray();
            Assert.That(locator, Does.Contain("<Gamepad>/rightStickPress"));
            Assert.That(locator, Does.Not.Contain("<Gamepad>/dpad/up"));
        }

        // ---- zero-G: A is Use and Jump ----

        [Test]
        public void ZeroG_UseAndJump_AreBothOnA()
        {
            // The zero-G rule (GameInput.UseInReach) settles which one A is; it needs both on the same button.
            var asset = AssetDatabase.LoadAssetAtPath<InputActionAsset>(ControlsPath);
            var use = asset.FindAction("Gameplay/Interact").bindings.Select(b => b.path);
            var jump = asset.FindAction("Gameplay/Jump").bindings.Select(b => b.path);
            Assert.That(use.Intersect(jump), Does.Contain("<Gamepad>/buttonSouth"));
        }

        // ---- frame cap ----

        [Test]
        public void FrameCap_HoldsWithVSyncOn()
        {
            // Unity ignores a frame rate target while VSync is on: the cap used to do nothing then.
            Assert.That(DisplayOptions.FramePacing(true, 45, 90), Is.EqualTo((2, -1)), "45 on a 90 Hz Deck OLED: every other refresh");
            Assert.That(DisplayOptions.FramePacing(true, 30, 60), Is.EqualTo((2, -1)));
            Assert.That(DisplayOptions.FramePacing(true, 45, 60), Is.EqualTo((0, 45)), "45 can't be held by VSync at 60 Hz");
            Assert.That(DisplayOptions.FramePacing(true, 0, 60), Is.EqualTo((1, -1)));
            Assert.That(DisplayOptions.FramePacing(false, 45, 60), Is.EqualTo((0, 45)));
            Assert.That(DisplayOptions.FramePacing(true, 120, 60), Is.EqualTo((1, -1)), "a cap over the refresh rate is VSync's");
        }

        // ---- the Brute's blue mouth ----

        [Test]
        public void CutOutTexture_FillsCutAwayColourFromTheKeptTexels()
        {
            // A 4 x 4 card: kept brown on the left, cut-away blue on the right (the Brute's teeth card).
            var brown = new Color32(90, 50, 40, 255);
            var blue = new Color32(20, 40, 220, 0);
            var pixels = new Color32[16];
            for (var y = 0; y < 4; y++)
            for (var x = 0; x < 4; x++)
                pixels[y * 4 + x] = x < 2 ? brown : blue;
            Assert.That(CutOutTextures.PushPull(pixels, 4, 4), Is.True);
            for (var i = 0; i < 16; i++)
            {
                Assert.That(pixels[i].b, Is.LessThan(100), $"texel {i} still blue");
                Assert.That(pixels[i].a, Is.EqualTo(i % 4 < 2 ? 255 : 0), "alpha untouched");
            }
            // The card's soft edge: kept by the cut-out (alpha over half) but already mixed with the blue behind.
            var edge = new Color32[16];
            for (var i = 0; i < 16; i++) edge[i] = i % 4 < 2 ? brown : new Color32(60, 40, 160, 180);
            Assert.That(CutOutTextures.PushPull(edge, 4, 4), Is.True);
            for (var i = 0; i < 16; i++)
            {
                Assert.That(edge[i].b, Is.LessThan(100), $"edge texel {i} still purple");
                Assert.That(edge[i].a, Is.EqualTo(i % 4 < 2 ? 255 : 180), "edge alpha untouched");
            }
            // The uber skin's backdrop: blue and purple texels that its alpha leaves fully solid are cut away too;
            // teeth (pale), gums (dark red) and the brute's brown stay.
            var card = new[] { new Color32(40, 50, 200, 255), new Color32(120, 40, 130, 255), new Color32(220, 210, 190, 255),
                new Color32(110, 30, 35, 255), brown };
            Assert.That(CutOutTextures.KeyOutBackdrop(card), Is.EqualTo(2));
            Assert.That(card.Select(c => c.a), Is.EqualTo(new byte[] { 0, 0, 255, 255, 255 }));
            var opaque = Enumerable.Repeat(brown, 16).ToArray();
            Assert.That(CutOutTextures.PushPull(opaque, 4, 4), Is.False, "nothing to fill");
        }

        [Test]
        public void LauncherGameFile_ReadsTheGameArgument_InBothForms()
        {
            Assert.That(GameBootstrap.LauncherGameFile(new[] { "game.x86_64", "--game", "/home/deck/My Games/ds.apk" }),
                Is.EqualTo("/home/deck/My Games/ds.apk"));
            Assert.That(GameBootstrap.LauncherGameFile(new[] { "--game=C:/ds.ipa" }), Is.EqualTo("C:/ds.ipa"));
            Assert.That(GameBootstrap.LauncherGameFile(new[] { "-screen-fullscreen", "1" }), Is.Null);
            Assert.That(GameBootstrap.LauncherGameFile(new[] { "--game" }), Is.Null, "no path after it");
        }

        [Test]
        public void RecompLauncherManifest_StartsTheGameWithThePlayersFile()
        {
            var json = System.IO.File.ReadAllText("recomplauncher.json");
            StringAssert.Contains("\"format\": 1", json);
            // The setup step gets the copy as one argument (the launcher drops any argument naming a copy that's gone);
            // the game then starts from the copy it kept.
            StringAssert.Contains("\"--game={input:game}\"", json);
            StringAssert.Contains("\"--prepare\"", json);
            StringAssert.Contains("\"{install}/game/ready\"", json);
            StringAssert.Contains("DeadSpaceSabatogeR.x86_64", json);
            StringAssert.Contains("Dead Space SabatogeR.exe", json);
        }
    }
}
