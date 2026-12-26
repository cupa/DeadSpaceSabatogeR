using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using DeadSpace.Animation;
using DeadSpace.App;
using DeadSpace.Gameplay;
using DeadSpace.Gameplay.Combat;
using DeadSpace.Gameplay.Enemies;
using DeadSpace.Gameplay.Player;
using DeadSpace.Gameplay.Weapons;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace DeadSpace.Tests
{
    /// <summary>
    /// However Isaac dies he falls, and what killed him doesn't stop dead with him. A shot that burst an exploder's sac
    /// beside him killed him in the middle of his own frame, the rest of which stood him up again over his death clip.
    /// </summary>
    public class DeathTests
    {
        private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
        private const int Level = 15;

        private Gamepad _pad;
        private bool _background;
        private PlayerController _player;
        private PlayerHealth _health;
        private CharacterAnimator _animator;
        private EnemySpawner _enemies;

        [TearDown]
        public void TearDown()
        {
            if (_pad != null) InputSystem.RemoveDevice(_pad);
            _pad = null;
            Application.runInBackground = _background;
        }

        private IEnumerator Begin()
        {
            _background = Application.runInBackground;
            Application.runInBackground = true;
            yield return GameUnderTest.Start(Level);
            _player = Object.FindAnyObjectByType<PlayerController>();
            _health = _player.Health;
            _animator = (CharacterAnimator)typeof(PlayerController).GetField("_animator", Hidden).GetValue(_player);
            _enemies = Object.FindAnyObjectByType<EnemySpawner>();
            // The death screen and restart are the game's own business: here he dies many times over.
            var game = Object.FindAnyObjectByType<GameBootstrap>();
            _health.Died -= (Action)Delegate.CreateDelegate(typeof(Action), game, typeof(GameBootstrap).GetMethod("OnPlayerDied", Hidden));
            _pad = InputSystem.AddDevice<Gamepad>();
            yield return Seconds(0.5f);
        }

        private static IEnumerator Seconds(float seconds)
        {
            for (var until = Time.time + seconds; Time.time < until;) yield return null;
        }

        private void Pad(float aim, float fire, Vector2 move = default)
        {
            if (!_pad.enabled) InputSystem.EnableDevice(_pad);
            InputSystem.QueueStateEvent(_pad, new GamepadState { leftTrigger = aim, rightTrigger = fire, leftStick = move });
        }

        private void Blast() => _health.TakeHit(new HitInfo(1e6f, _player.transform.position + Vector3.up, Vector3.up, Vector3.down,
            null, Vector3.zero, DamageSource.Explosion));

        private IEnumerator Revive()
        {
            Pad(0f, 0f);
            typeof(PlayerHealth).GetProperty("Health").SetValue(_health, _health.MaxHealth);
            Assert.That(_health.IsDead, Is.False);
            _player.EndFullBody();
            _player.CutToIdle();
            _player.ViewCamera.BlendTo(null, 0f);
            yield return Seconds(0.4f);
        }

        private IEnumerator Falls(string how, List<string> wrong)
        {
            if (!_health.IsDead)
            {
                wrong.Add($"{how}: he never died");
                yield break;
            }
            yield return Seconds(0.5f);
            var clip = _animator.CurrentClip;
            if (clip == null || !clip.Contains("DEATH") || _animator.CurrentUpperClip != null)
                wrong.Add($"{how}: playing {clip} (upper body {_animator.CurrentUpperClip ?? "none"})");
        }

        [UnityTest]
        public IEnumerator HoweverHeDies_HeFalls()
        {
            yield return Begin();
            var wrong = new List<string>();
            var arsenal = _player.GetComponent<PlayerArsenal>();

            foreach (var definition in WeaponCatalog.All)
            foreach (var walking in new[] { false, true })
            {
                arsenal.Give(definition, equip: true);
                yield return Seconds(0.3f);
                var weapon = arsenal.Current;
                weapon.SetAmmo(weapon.Stats.ClipSize, 100);
                Pad(1f, 0f);
                yield return Seconds(0.6f);
                // The shot before may still be out (the ripper's blade).
                for (var until = Time.time + 8f; !weapon.CanFire && Time.time < until;) yield return null;
                var how = $"{definition.Id}, {(walking ? "walking" : "standing")}";
                Assert.That(_player.IsAiming, Is.True, $"{how}: he isn't aiming");
                Assert.That(weapon.AmmoInClip, Is.GreaterThan(0), $"{how}: nothing to fire");
                // Fired is raised inside the shot, as a burst sac's blast is.
                void Die() { if (!_health.IsDead) Blast(); }
                weapon.Fired += Die;
                // Walking, his legs have a clip of their own.
                Pad(1f, 1f, walking ? Vector2.up : Vector2.zero);
                for (var until = Time.time + 1.5f; !_health.IsDead && Time.time < until;) yield return null;
                weapon.Fired -= Die;
                yield return Falls(how, wrong);
                yield return Revive();
            }

            Blast();
            yield return Falls("standing", wrong);
            yield return Revive();

            _health.Drain(1e6f);
            yield return Falls("drained", wrong);
            yield return Revive();

            Assert.That(_player.GetComponent<PlayerKnockdown>().KnockDown(_player.transform.position + _player.transform.forward), Is.True);
            yield return Seconds(0.3f);
            Blast();
            yield return Falls("knocked down", wrong);
            // Whatever ends a scene after he is dead leaves him as he fell.
            _player.EndFullBody();
            _player.CutToIdle();
            _player.PlayFullBody(IsaacRig.Clips.Slash);
            yield return Falls("a scene ending over his body", wrong);
            yield return Revive();

            _player.PlayFullBody(IsaacRig.Clips.Slash);
            yield return Seconds(0.1f);
            Blast();
            yield return Falls("mid-slash", wrong);
            yield return Revive();

            Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
        }

        [UnityTest]
        public IEnumerator OnceHeIsDead_TheyDoNotStopWhereTheyStand()
        {
            yield return Begin();
            var wrong = new List<string>();
            var factory = _enemies.Factory;
            var kinds = new (string Name, Func<Vector3, Quaternion, MonoBehaviour> Spawn)[]
            {
                ("slasher", (at, facing) => factory.SpawnSlasher(at, facing)),
                ("pregnant", (at, facing) => factory.SpawnPregnant(at, facing)),
                ("exploder", (at, facing) => factory.SpawnExploder(at, facing)),
                ("brute", (at, facing) => factory.SpawnBrute(at, facing)),
                ("lurker", (at, facing) => factory.SpawnLurker(at, Vector3.up, facing * Vector3.forward)),
                ("swarm", (at, facing) => factory.SpawnSwarm(at, facing)),
            };
            foreach (var (name, spawn) in kinds)
            {
                var ahead = Farthest(out var distance);
                var spot = _player.transform.position + ahead * Mathf.Min(distance - 0.8f, 7f);
                var enemy = spawn(spot, Quaternion.LookRotation(-ahead));
                var state = enemy.GetType().GetField("_state", Hidden);
                _health.Invulnerable = true;
                // On its way to him, then he dies.
                for (var until = Time.time + 6f; IsIdle(state.GetValue(enemy)) && Time.time < until;) yield return null;
                _health.Invulnerable = false;
                var before = state.GetValue(enemy);
                Blast();
                yield return null;
                yield return null;
                var seen = new HashSet<string>();
                for (var until = Time.time + 2.5f; enemy != null && Time.time < until;)
                {
                    seen.Add(state.GetValue(enemy).ToString());
                    yield return null;
                }
                seen.RemoveWhere(s => IsIdle(s));
                if (seen.Count == 0) wrong.Add($"{name}: stopped dead (was {before}, {distance:0.0} m of room)");
                if (enemy != null) Object.Destroy(enemy.gameObject);
                yield return Revive();
            }
            Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
        }

        private static bool IsIdle(object state) => state.ToString() is "Idle" or "Rest" or "Spawn";

        /// <summary>The way with the most open floor from him.</summary>
        private Vector3 Farthest(out float distance)
        {
            var best = Vector3.forward;
            distance = 0f;
            for (var i = 0; i < 24; i++)
            {
                var way = Quaternion.Euler(0f, i * 15f, 0f) * Vector3.forward;
                var from = _player.transform.position + Vector3.up * 0.9f;
                var open = Physics.SphereCast(from + way * 0.6f, 0.4f, way, out var wall, 9f, GameLayers.EnemyObstacleMask, QueryTriggerInteraction.Ignore)
                    ? wall.distance + 0.6f : 9f;
                if (open <= distance) continue;
                distance = open;
                best = way;
            }
            return best;
        }
    }
}
