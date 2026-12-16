using System.Collections;
using DeadSpace.DataSource;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace DeadSpace.Tests
{
    /// <summary>
    /// End-to-end: Boot scene → saved APK → first level built (straight in, past the front end and without touching
    /// the profiles) with its flares and sector culling → player standing at the start.
    /// </summary>
    public class BootFlowTests
    {
        private const string LevelRootName = "01_gov_01";

        [UnityTest]
        public IEnumerator Boot_LoadsFirstLevel_AndSpawnsPlayer()
        {
            if (!new GameDataLocator().ValidateSaved().IsValid)
                Assert.Ignore("No saved APK path; pick the APK in the game once.");

            App.GameBootstrap.BootLevel = 0;
            yield return SceneManager.LoadSceneAsync("Boot");

            var document = Object.FindAnyObjectByType<UnityEngine.UIElements.UIDocument>();
            Assert.That(document.panelSettings, Is.Not.Null, "Boot UI has no Panel Settings; nothing would be drawn.");

            GameObject level = null;
            // Real time, not frames: batch mode runs frames far faster than the fade and the level build take.
            for (var waitFrom = Time.realtimeSinceStartup; level == null && Time.realtimeSinceStartup - waitFrom < 60f;)
            {
                level = GameObject.Find(LevelRootName);
                yield return null;
            }
            Assert.That(level, Is.Not.Null, "Level root never appeared.");
            Assert.That(level.GetComponentsInChildren<MeshRenderer>().Length, Is.GreaterThan(500));
            yield return null;
            yield return null;
            var culling = level.GetComponent<Gameplay.Level.SectorCulling>();
            Assert.That(culling, Is.Not.Null, "No sector culling on the level.");
            Assert.That(culling.SectorCount, Is.GreaterThan(10), "Too few sectors were built.");
            Assert.That(level.GetComponent<Gameplay.Effects.LensFlares>(), Is.Not.Null, "No lens flares on the level.");

            var player = GameObject.Find("Player");
            Assert.That(player, Is.Not.Null, "Player was not spawned.");

            // The character settles onto the floor over the first few moves; allow up to two seconds.
            var body = player.GetComponent<CharacterController>();
            var start = Time.time;
            while (!body.isGrounded && Time.time - start < 2f) yield return null;
            Assert.That(body.isGrounded, Is.True, "Player is not standing on the floor.");
            Assert.That(player.transform.position.y, Is.GreaterThan(-1f), "Player fell through the floor.");
        }
    }
}
