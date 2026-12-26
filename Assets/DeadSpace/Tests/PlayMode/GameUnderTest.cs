using System.Collections;
using System.Reflection;
using DeadSpace.App;
using DeadSpace.Gameplay.Player;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DeadSpace.Tests
{
    /// <summary>
    /// The whole game started for a test, straight into a level. It outlives scene changes, so the tests share one: the
    /// first boots it and the others change its level.
    /// </summary>
    internal static class GameUnderTest
    {
        private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;

        /// <summary>Boots into <paramref name="level"/> (its place in the level list) and goes on past the loading screen.</summary>
        public static IEnumerator Start(int level)
        {
            var game = Object.FindAnyObjectByType<GameBootstrap>();
            var last = Object.FindAnyObjectByType<PlayerController>();
            if (game != null)
            {
                Time.timeScale = 1f;
                var change = typeof(GameBootstrap).GetMethod("ChangeLevel", Hidden);
                game.StartCoroutine((IEnumerator)change.Invoke(game, new object[] { level, 0f }));
            }
            else
            {
                GameBootstrap.BootLevel = level;
                yield return SceneManager.LoadSceneAsync("Boot");
            }
            // Real time, not frames: batch mode runs frames far faster than the fade and the level build take. The
            // player comes once the level, built a slice a frame, is whole.
            PlayerController player = null;
            for (var from = Time.realtimeSinceStartup; player == null && Time.realtimeSinceStartup - from < 60f;)
            {
                yield return null;
                player = Object.FindAnyObjectByType<PlayerController>();
                if (player == last) player = null;
            }
            Assert.That(player, Is.Not.Null, "Player was not spawned.");
            yield return null;
            game = Object.FindAnyObjectByType<GameBootstrap>();
            var loading = typeof(GameBootstrap).GetField("_loading", Hidden).GetValue(game);
            loading?.GetType().GetMethod("Continue", Hidden).Invoke(loading, null);
            for (var from = Time.realtimeSinceStartup; Time.timeScale == 0f && Time.realtimeSinceStartup - from < 10f;) yield return null;
            Assert.That(Time.timeScale, Is.GreaterThan(0f), "The loading screen never let the game go on.");
        }
    }
}
