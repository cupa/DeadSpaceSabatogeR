using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DeadSpace.DataSource;
using DeadSpace.Gameplay;
using DeadSpace.Gameplay.Camera;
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
    /// The original's camera through every doorway of every level, walked both ways and at a slant: nothing solid may
    /// come between it and Isaac, and it is at its full distance whenever there is room.
    /// </summary>
    public sealed class DoorwayCameraTests
    {
        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
        private const string ControlsPath = "Assets/DeadSpace/Settings/Input/DeadSpaceControls.inputactions";

        private readonly List<GameObject> _made = new();

        [Test]
        public void Camera_KeepsSightOfHim([NUnit.Framework.Range(0, 16)] int number)
        {
            var files = TestGameData.Files;
            Sweep(files, new LevelIndex(files.ReadAllBytes(LevelIndex.Path)).Levels[number]);
        }

        [Test]
        public void Camera_KeepsSightOfHimInSurvival([NUnit.Framework.Range(0, 3)] int number)
        {
            var path = Environment.GetEnvironmentVariable("DEADSPACE_IPA");
            if (string.IsNullOrEmpty(path)) path = new GameDataLocator().SavedIpaPath;
            if (!IpaValidator.Validate(path).IsValid) Assert.Ignore("No valid IPA configured (set DEADSPACE_IPA).");
            using var files = new LayeredFileSystem(null, new IpaFileSystem(path));
            Sweep(files, new LevelIndex(files.ReadAllBytes(LevelIndex.Path)).Survival[number]);
        }

        private void Sweep(IGameFileSystem files, LevelEntry entry)
        {
            using var assets = new GameAssets(files, Shader.Find("DeadSpace/Unlit"));
            using var input = new GameInput(Object.Instantiate(AssetDatabase.LoadAssetAtPath<InputActionAsset>(ControlsPath)));
            var level = new LevelLoader(files, assets.Models, assets.Meshes, assets.Materials).Load(entry.SceneFile);
            _made.Add(level.Root);
            var frames = new List<Transform>();
            foreach (var part in level.Root.GetComponentsInChildren<Transform>())
            {
                // The blocker's collider is on the mesh below it. Taken away, the doorway stands open.
                if (!part.name.StartsWith("collision_door", StringComparison.OrdinalIgnoreCase)) continue;
                var blockers = part.GetComponentsInChildren<Collider>();
                if (blockers.Length > 0) frames.Add(part.parent);
                foreach (var blocker in blockers) blocker.enabled = false;
            }
            Physics.SyncTransforms();

            var isaac = new GameObject("Isaac");
            var eye = new GameObject("Camera", typeof(Camera));
            _made.Add(isaac);
            _made.Add(eye);
            var camera = eye.AddComponent<ThirdPersonCamera>();
            var mask = GameLayers.CameraMask;
            camera.Initialize(input, isaac.transform, mask);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            camera.LockedBehind = true;
            var follow = typeof(ThirdPersonCamera).GetMethod("Follow", Private);
            var full = new Vector2(0.67f, 1.49f).magnitude;

            var wrong = new List<string>();
            var tried = 0;
            var backfaces = Physics.queriesHitBackfaces;
            foreach (var frame in frames.Distinct())
            foreach (var turn in new[] { 0f, 25f, -25f, 60f, -60f, 90f, 180f, 155f, 205f })
            for (var step = -2f; step <= 2f; step += 0.2f)
            {
                var spot = frame.position + frame.forward * step + Vector3.up;
                if (!Physics.Raycast(spot, Vector3.down, out var floor, 2.5f, mask, QueryTriggerInteraction.Ignore)) continue;
                isaac.transform.SetPositionAndRotation(floor.point, Quaternion.Euler(0f, frame.eulerAngles.y + turn, 0f));
                camera.SnapBehindTarget();
                typeof(ThirdPersonCamera).GetField("_pitch", Private).SetValue(camera, 0f);
                follow.Invoke(camera, null);
                tried++;
                var pivot = floor.point + Vector3.up * 1.55f;
                var reach = eye.transform.position - pivot;
                var way = isaac.transform.rotation * new Vector3(0.67f, 0f, -1.49f);
                Physics.queriesHitBackfaces = true;
                // As near as it may come (a quarter of the way) is always allowed.
                var blocked = Physics.Raycast(pivot, way.normalized, out var wall, reach.magnitude - 0.01f, mask, QueryTriggerInteraction.Ignore);
                var room = !Physics.SphereCast(pivot, 0.06f, way.normalized, out _, full, mask, QueryTriggerInteraction.Ignore) &&
                           !Physics.CheckSphere(pivot, 0.06f, mask, QueryTriggerInteraction.Ignore) &&
                           !Physics.Raycast(pivot, way.normalized, full, mask, QueryTriggerInteraction.Ignore);
                Physics.queriesHitBackfaces = backfaces;
                var at = $"{frame.name} {frame.position:F1} turned {turn}, {step:0.0} m";
                if (Vector3.Angle(reach, way) > 1f) wrong.Add($"{at}: pushed aside {Vector3.Angle(reach, way):0} degrees");
                else if (blocked && reach.magnitude > full * 0.25f + 0.02f) wrong.Add($"{at}: {wall.collider.name} in between");
                else if (room && reach.magnitude < full - 0.05f) wrong.Add($"{at}: {reach.magnitude:0.00} m away with room for {full:0.00}");
            }
            var doorways = frames.Distinct().Count();
            if (doorways == 0) Assert.Ignore(entry.Id + " has no doorways");
            Assert.That(tried, Is.GreaterThan(doorways * 50), $"{entry.Id}: views tried at {doorways} doorways");
            Assert.That(wrong, Is.Empty, $"{entry.Id}: {wrong.Count} of {tried}: " + string.Join("; ", wrong.Take(8)));
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var made in _made) if (made != null) Object.DestroyImmediate(made);
            _made.Clear();
        }
    }
}
