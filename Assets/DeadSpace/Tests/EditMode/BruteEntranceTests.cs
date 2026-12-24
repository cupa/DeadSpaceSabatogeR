using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using DeadSpace.DataSource;
using DeadSpace.Gameplay;
using DeadSpace.Gameplay.Camera;
using DeadSpace.Gameplay.Enemies;
using DeadSpace.Gameplay.Level;
using DeadSpace.Gameplay.Player;
using DeadSpace.Import;
using DeadSpace.Input;
using DeadSpace.World;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace DeadSpace.Tests
{
    /// <summary>
    /// Isaac is held only while a brute's entrance is a cutscene (the story's two), can do nothing meanwhile, and is
    /// free after it. In Survival the entrance froze him in the middle of the fight, with only the saw working.
    /// Every map of the APK's and the .ipa's level index is swept; the ones without a brute need no loading.
    /// </summary>
    public sealed class BruteEntranceTests
    {
        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        private const string ControlsPath = "Assets/DeadSpace/Settings/Input/DeadSpaceControls.inputactions";

        private readonly List<GameObject> _made = new();

        [Test]
        public void Story_HoldsIsaacOnlyForItsTwoCutscenes()
        {
            var files = TestGameData.Files;
            var maps = new LevelIndex(files.ReadAllBytes(LevelIndex.Path)).Levels.Select(l => l.SceneFile);
            Assert.That(Sweep(files, maps, survival: false), Is.EquivalentTo(new[] { "03_water_01", "04_food_02" }));
        }

        [Test]
        public void Survival_NeverHoldsIsaac()
        {
            var path = Environment.GetEnvironmentVariable("DEADSPACE_IPA");
            if (string.IsNullOrEmpty(path)) path = new GameDataLocator().SavedIpaPath;
            if (!IpaValidator.Validate(path).IsValid) Assert.Ignore("No valid IPA configured (set DEADSPACE_IPA).");
            using var files = new LayeredFileSystem(null, new IpaFileSystem(path));
            var maps = new LevelIndex(files.ReadAllBytes(LevelIndex.Path)).Survival.Select(l => l.SceneFile).ToArray();
            Assert.That(maps, Is.Not.Empty);
            Assert.That(Sweep(files, maps, survival: true), Is.Empty);
        }

        /// <summary>Spawns every zone's brute in every map; the names of the maps where one held Isaac.</summary>
        private List<string> Sweep(IGameFileSystem files, IEnumerable<string> maps, bool survival)
        {
            var held = new List<string>();
            var entrances = 0;
            using var assets = new GameAssets(files, Shader.Find("DeadSpace/Unlit"));
            using var input = new GameInput(Object.Instantiate(AssetDatabase.LoadAssetAtPath<InputActionAsset>(ControlsPath)));
            var camera = Make("Camera").AddComponent<UnityEngine.Camera>();
            var player = PlayerFactory.Spawn(assets, input, camera, null, null, Vector3.zero, Quaternion.identity);
            _made.Add(player.gameObject);
            // No Awake outside play: he would count as dead.
            Call(player.Health, "Awake");
            player.SetHasSaw(true);
            Assert.That(player.CanSlash, Is.True, "free to begin with");
            var loader = new LevelLoader(files, assets.Models, assets.Meshes, assets.Materials);
            var factory = new EnemyFactory(assets, null, player.Health, null);
            foreach (var map in maps)
            {
                if (!Encoding.ASCII.GetString(files.ReadAllBytes(map)).Contains("brute")) continue;
                var level = loader.Load(map);
                _made.Add(level.Root);
                foreach (var actor in level.Root.GetComponentsInChildren<ActorDefinition>(true))
                    if (actor.name.StartsWith("intobj_bruteBlocker", StringComparison.OrdinalIgnoreCase))
                        typeof(LevelScripting).GetMethod("BuildBruteBlocker", Private).Invoke(null, new object[] { actor, assets, null });
                foreach (var blocker in level.Root.GetComponentsInChildren<BruteBlocker>(true)) Call(blocker, "OnEnable");
                var spawner = Make("Enemies").AddComponent<EnemySpawner>();
                spawner.Initialize(level, factory, player.transform);
                spawner.Survival = survival;
                foreach (var zone in spawner.Zones.Where(z => z.SpawnType is "brute" or "brute_uber"))
                {
                    var name = LevelLoader.LevelName(map) + " " + zone.SpawnMode;
                    var brute = spawner.SpawnBrute(zone, player.transform.position);
                    if (zone.SpawnMode is "brute_intro" or "brute" or "brute_apparition") entrances++;
                    Assert.That(player.CanSlash, Is.EqualTo(!player.Frozen), name + ": saw");
                    Assert.That(player.CanUseLocator, Is.EqualTo(!player.Frozen), name + ": locator");
                    Assert.That(player.CanEnterRig, Is.EqualTo(!player.Frozen), name + ": RIG menu");
                    if (player.Frozen)
                    {
                        held.Add(LevelLoader.LevelName(map));
                        // However it leaves its entrance, he is let go.
                        var state = typeof(BruteBrain).GetField("_state", Private);
                        state.SetValue(brute, Enum.Parse(state.FieldType, "Chase"));
                        Call(brute, "LateUpdate");
                        Assert.That(player.Frozen, Is.False, name + ": let go");
                        Assert.That(player.CanSlash, Is.True, name + ": saw after");
                    }
                    Object.DestroyImmediate(brute.gameObject);
                }
                foreach (var blocker in level.Root.GetComponentsInChildren<BruteBlocker>(true)) Call(blocker, "OnDisable");
                Object.DestroyImmediate(level.Root);
            }
            Assert.That(entrances, Is.GreaterThan(0));
            return held.Distinct().ToList();
        }

        private static void Call(object target, string method) => target.GetType().GetMethod(method, Private).Invoke(target, null);

        private GameObject Make(string name)
        {
            var made = new GameObject(name);
            _made.Add(made);
            return made;
        }

        [TearDown]
        public void TearDown()
        {
            // Nor does OnDestroy run outside play: his stasis effects would go on answering other tests' stasis.
            foreach (var made in _made)
                if (made != null)
                    foreach (var effects in made.GetComponentsInChildren<DeadSpace.Gameplay.Effects.StasisEffects>(true)) Call(effects, "OnDestroy");
            foreach (var made in _made) if (made != null) Object.DestroyImmediate(made);
            _made.Clear();
        }
    }
}
