using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DeadSpace.Animation;
using DeadSpace.DataSource;
using DeadSpace.Gameplay.Level;
using DeadSpace.Gameplay.Navigation;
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
    /// The levels' floor collision has holes (the connectors at 02_mines_02's tunnel doors). In every story level and Survival map Isaac
    /// is walked and thrown (a brute's charge, a blast) at each hole in reach of the paths, the doors open: he must not
    /// drop through one.
    /// </summary>
    public sealed class FloorTests
    {
        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
        private const string ControlsPath = "Assets/DeadSpace/Settings/Input/DeadSpaceControls.inputactions";
        private const float Step = 1f / 30f, Reach = 2.8f, Drop = 1f;

        private readonly List<GameObject> _made = new();

        [Test]
        public void Isaac_NeverDropsThroughAHoleInTheFloor([NUnit.Framework.Range(0, 16)] int number)
        {
            var files = TestGameData.Files;
            var levels = new LevelIndex(files.ReadAllBytes(LevelIndex.Path)).Levels;
            Assert.That(levels.Count, Is.EqualTo(17));
            Sweep(files, levels[number]);
        }

        [Test]
        public void Isaac_NeverDropsThroughASurvivalMap([NUnit.Framework.Range(0, 3)] int number)
        {
            var path = Environment.GetEnvironmentVariable("DEADSPACE_IPA");
            if (string.IsNullOrEmpty(path)) path = new GameDataLocator().SavedIpaPath;
            if (!IpaValidator.Validate(path).IsValid) Assert.Ignore("No valid IPA configured (set DEADSPACE_IPA).");
            using var files = new LayeredFileSystem(null, new IpaFileSystem(path));
            var maps = new LevelIndex(files.ReadAllBytes(LevelIndex.Path)).Survival;
            Assert.That(maps.Count, Is.EqualTo(4));
            Sweep(files, maps[number]);
        }

        private void Sweep(IGameFileSystem files, LevelEntry entry)
        {
            using var assets = new GameAssets(files, Shader.Find("DeadSpace/Unlit"));
            using var input = new GameInput(Object.Instantiate(AssetDatabase.LoadAssetAtPath<InputActionAsset>(ControlsPath)));
            var camera = new GameObject("Camera");
            _made.Add(camera);
            var player = PlayerFactory.Spawn(assets, input, camera.AddComponent<Camera>(), null, null, Vector3.zero, Quaternion.identity);
            _made.Add(player.gameObject);
            typeof(PlayerHealth).GetMethod("Awake", Private).Invoke(player.Health, null);
            var level = new LevelLoader(files, assets.Models, assets.Meshes, assets.Materials).Load(entry.SceneFile);
            _made.Add(level.Root);
            foreach (var solid in level.Root.GetComponentsInChildren<Collider>())
                if (solid.name.StartsWith("door", StringComparison.OrdinalIgnoreCase)) solid.enabled = false;
            Physics.SyncTransforms();

            // Zero-G rooms are left out: his boots walk him there, on any surface.
            var zeroGType = (string)typeof(LevelScripting).GetField("ZeroGType", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            var zeroG = new List<Bounds>();
            foreach (var room in level.FindByObjectType(zeroGType))
                if (SceneShapes.TryGetBox(room, out var box)) zeroG.Add(box);

            var type = typeof(PlayerController);
            var move = type.GetMethod("Move", Private);
            var velocity = type.GetField("_velocity", Private);
            var fall = type.GetField("_verticalSpeed", Private);
            var mask = (int)type.GetField("_floorMask", Private).GetValue(player);
            var held = type.GetField("_supported", Private);
            var args = new object[] { Step };
            var body = player.GetComponent<CharacterController>();
            var toStick = Quaternion.Inverse(player.ViewCamera.YawRotation);
            // How far the throw has carried him, frame by frame.
            var knockdown = player.GetComponent<PlayerKnockdown>();
            var travel = (RootMotion)typeof(PlayerKnockdown).GetField("_rootMotion", Private).GetValue(knockdown);
            Assert.That(assets.Animations.Get(PlayerFactoryModel(assets)).TryGet(PlayerKnockdown.Headbutt, out var clip), Is.True);
            Assert.That(Mathf.Abs(travel.Forward(clip, clip.Duration)), Is.InRange(2f, Reach));

            void Place(Vector3 at, Vector3 facing)
            {
                body.enabled = false;
                player.transform.SetPositionAndRotation(at + Vector3.up * 0.05f, Quaternion.LookRotation(facing));
                body.enabled = true;
                fall.SetValue(player, 0f);
                velocity.SetValue(player, Vector3.zero);
                GameInput.MoveOverride = Vector2.zero;
                move.Invoke(player, args);
            }

            // One frame of Move; how far he has dropped since something last held him up.
            var standing = 0f;
            float Fallen()
            {
                move.Invoke(player, args);
                if ((bool)held.GetValue(player)) standing = player.transform.position.y;
                return standing - player.transform.position.y;
            }

            var tried = 0;
            var falls = new List<string>();
            foreach (var start in Starts(PathGraph.Build(level), mask).Where(s => !zeroG.Any(box => box.Contains(s + Vector3.up))))
                for (var turn = 0; turn < 12; turn++)
                {
                    var direction = Quaternion.Euler(0, turn * 30f, 0) * Vector3.forward;
                    if (!HoleAhead(start, direction, mask)) continue;
                    tried++;
                    // Thrown: over backwards, so he faces the other way.
                    Place(start, -direction);
                    standing = start.y;
                    var dropped = 0f;
                    var carried = 0f;
                    for (var t = Step; t < clip.Duration + 0.5f; t += Step)
                    {
                        var now = travel.Forward(clip, t);
                        player.Carry(player.transform.forward * (now - carried));
                        carried = now;
                        dropped = Mathf.Max(dropped, Fallen());
                    }
                    if (dropped > Drop) falls.Add($"thrown from {start:F1} at {turn * 30} to {player.transform.position:F1}{(Floor(player.transform.position, 0.4f, mask, out _) ? " (floor)" : "")}");

                    Place(start, direction);
                    var stick = toStick * direction;
                    GameInput.MoveOverride = new Vector2(stick.x, stick.z);
                    standing = start.y;
                    dropped = 0f;
                    for (var i = 0; i < 45; i++) dropped = Mathf.Max(dropped, Fallen());
                    if (dropped > Drop)
                        falls.Add($"walked from {start:F1} at {turn * 30} to {player.transform.position:F1}{(Floor(player.transform.position, 0.4f, mask, out _) ? " (floor)" : "")}");
                }
            TestContext.WriteLine($"{entry.Id}: {tried} tried");
            Assert.That(falls, Is.Empty, entry.Id + ": " + string.Join("; ", falls.Take(12)));
        }

        private static string PlayerFactoryModel(GameAssets assets) =>
            (string)typeof(PlayerFactory).GetMethod("ModelFileFor", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { assets });

        /// <summary>Spots on the floor every 0.8 m along the paths.</summary>
        private static List<Vector3> Starts(PathGraph paths, int mask)
        {
            var starts = new List<Vector3>();
            var seen = new HashSet<Vector3Int>();
            for (var a = 0; a < paths.NodeCount; a++)
                foreach (var b in paths.NeighboursOf(a))
                {
                    if (b < a) continue;
                    var count = Mathf.Max(1, Mathf.CeilToInt((paths[b] - paths[a]).magnitude / 0.8f));
                    for (var i = 0; i <= count; i++)
                        if (Floor(Vector3.Lerp(paths[a], paths[b], i / (float)count), 1.4f, mask, out var hit) &&
                            seen.Add(Vector3Int.RoundToInt(hit.point / 0.8f))) starts.Add(hit.point);
                }
            return starts;
        }

        private static bool HoleAhead(Vector3 start, Vector3 direction, int mask)
        {
            if (Physics.Raycast(start + Vector3.up * 0.9f, direction, out var wall, Reach, mask, QueryTriggerInteraction.Ignore)) return Hole(wall.distance);
            return Hole(Reach);

            bool Hole(float reach)
            {
                for (var d = 0.2f; d < reach; d += 0.2f)
                    if (!Floor(start + direction * d, 0.8f, mask, out _)) return true;
                return false;
            }
        }

        private static bool Floor(Vector3 at, float below, int mask, out RaycastHit hit) =>
            Physics.Raycast(at + Vector3.up * 0.6f, Vector3.down, out hit, 0.6f + below, mask, QueryTriggerInteraction.Ignore) && hit.normal.y > 0.7f;

        [TearDown]
        public void TearDown()
        {
            GameInput.MoveOverride = null;
            // OnDestroy doesn't run outside play: his stasis effects would go on answering other tests' stasis.
            foreach (var made in _made)
                foreach (var effects in made.GetComponentsInChildren<DeadSpace.Gameplay.Effects.StasisEffects>(true))
                    typeof(DeadSpace.Gameplay.Effects.StasisEffects).GetMethod("OnDestroy", Private).Invoke(effects, null);
            foreach (var made in _made) if (made != null) Object.DestroyImmediate(made);
            _made.Clear();
        }
    }
}
