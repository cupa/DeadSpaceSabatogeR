using DeadSpace.App.Debug;
using DeadSpace.Gameplay.Player;
using DeadSpace.Gameplay.Weapons;
using UnityEngine;

namespace DeadSpace.App
{
    /// <summary>
    /// Development cheats (editor and development builds): F10 opens a panel to give credits, nodes, health,
    /// ammo and every item, to jump to any level, and to load the developers' test maps that no menu reaches.
    /// Play pauses while it is open.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        /// <summary>The iPad's survival prototype: its map is in the IPA but in no level index.</summary>
        private const string RespawnTestMap = "maps/00_test_respawn.scene.sb";

        /// <summary>The test map being played (debug panel), or null: nothing of it is saved.</summary>
        private World.LevelEntry? _testMap;
        private bool InTestMap => _testMap != null;

        private DebugPanel _debugPanel;
        private bool _debugGod;
        private bool _debugPausedGame;

        /// <summary>Handles the panel's key; true while the panel is open (the game takes no other input then).</summary>
        private bool UpdateDebugPanel()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (_debugGod && _player != null) _player.Health.Invulnerable = true;
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            if (keyboard != null && keyboard.f10Key.wasPressedThisFrame) ShowDebugPanel(_debugPanel == null || !_debugPanel.IsOpen);
            if (_debugPanel == null || !_debugPanel.IsOpen) return false;
            _debugPanel.SetStatus(DebugStatus());
            return true;
#else
            return false;
#endif
        }

        private void ShowDebugPanel(bool show)
        {
            if (show && _debugPanel == null) BuildDebugPanel();
            if (_debugPanel == null) return;
            _debugPanel.Show(show);
            if (show)
            {
                // Over the game it pauses play like a menu does; over a menu or the front end it just sits on top.
                _debugPausedGame = _menu == null && !InFrontEnd && _level != null;
                if (_debugPausedGame)
                {
                    Time.timeScale = 0f;
                    _input.SetMenuMode(true);
                }
                UnityEngine.Cursor.lockState = CursorLockMode.None;
                UnityEngine.Cursor.visible = true;
                return;
            }
            if (!_debugPausedGame) return;
            _debugPausedGame = false;
            Time.timeScale = 1f;
            _input.SetMenuMode(false);
            UnityEngine.Cursor.lockState = CursorLockMode.Locked;
            UnityEngine.Cursor.visible = false;
        }

        private string DebugStatus()
        {
            if (_player == null) return InFrontEnd ? "Front end" : "No level";
            var entry = _testMap ?? _levelIndex.Levels[_levelNumber];
            var health = _player.Health;
            return $"{entry.Id} ({(InTestMap ? "test map" : $"chapter {entry.Chapter}")})   HP {health.Health:0}/{health.MaxHealth:0}{(_debugGod ? "  GOD" : "")}\n" +
                   $"Credits {_player.Inventory.Credits:N0}   Nodes {_player.Inventory.Nodes}   Suit {(_player.Outfit != null ? _player.Outfit.Suit : 1)}" +
                   SuperTexturesStatus();
        }

        private void BuildDebugPanel()
        {
            _debugPanel = new DebugPanel(_document.rootVisualElement);
            var p = _debugPanel;
            p.Section("Credits");
            p.Row(("+1,000", () => Cheat(pl => pl.Inventory.AddCredits(1000))),
                ("+10,000", () => Cheat(pl => pl.Inventory.AddCredits(10000))),
                ("+100,000", () => Cheat(pl => pl.Inventory.AddCredits(100000))));
            p.Section("Power nodes");
            p.Row(("+1", () => Cheat(pl => pl.Inventory.AddNodes(1))),
                ("+5", () => Cheat(pl => pl.Inventory.AddNodes(5))),
                ("+20", () => Cheat(pl => pl.Inventory.AddNodes(20))));
            p.Section("Isaac");
            p.Row(("Full health", () => Cheat(pl => pl.Health.Heal(pl.Health.MaxHealth))),
                ("Hurt 50", () => Cheat(pl => pl.Health.Drain(50f))),
                ("God mode", ToggleGod));
            p.Row(("Refill ammo", () => Cheat(RefillAmmo)),
                ("All weapons + modules", () => Cheat(GiveEverything)),
                ("Next suit", () => Cheat(pl => pl.Outfit?.WearNext())));
            p.Section("Level");
            p.Row(("Restart", () => DebugJump(_levelNumber)),
                ("Next level", () => DebugJump(_levelNumber + 1)),
                ("Save checkpoint", () => Cheat(_ => SaveCheckpoint())));
            p.Row(("Sector culling on/off", () =>
            {
                Gameplay.Level.SectorCulling.Enabled = !Gameplay.Level.SectorCulling.Enabled;
                p.SetStatus($"Sector culling {(Gameplay.Level.SectorCulling.Enabled ? "on" : "off")}");
            }), ("Super textures on/off", ToggleSuperTextures));
            p.Section("Jump to level");
            var levels = _levelIndex.Levels;
            for (var i = 0; i < levels.Count; i += 3)
            {
                var row = new System.Collections.Generic.List<(string, System.Action)>();
                for (var j = i; j < Mathf.Min(i + 3, levels.Count); j++)
                {
                    var number = j;
                    row.Add((levels[j].Id, () => DebugJump(number)));
                }
                p.Row(row.ToArray());
            }

            p.Section("Spawn enemy (4 m ahead)");
            p.Row(("Slasher", () => DebugSpawn(f => f.SpawnSlasher(SpawnPoint(), FacingPlayer()))),
                ("Slasher uber", () => DebugSpawn(f => f.SpawnSlasher(SpawnPoint(), FacingPlayer(), uber: true))),
                ("Swarm", () => DebugSpawn(f => f.SpawnSwarm(SpawnPoint(), FacingPlayer()))));
            p.Row(("Lurker", () => DebugSpawn(f => f.SpawnLurker(SpawnPoint(), Vector3.up, FacingPlayer() * Vector3.forward))),
                ("Lurker uber", () => DebugSpawn(f => f.SpawnLurker(SpawnPoint(), Vector3.up, FacingPlayer() * Vector3.forward, uber: true))),
                ("Pregnant", () => DebugSpawn(f => f.SpawnPregnant(SpawnPoint(), FacingPlayer()))));
            p.Row(("Pregnant uber", () => DebugSpawn(f => f.SpawnPregnant(SpawnPoint(), FacingPlayer(), uber: true))),
                ("Exploder", () => DebugSpawn(f => f.SpawnExploder(SpawnPoint(), FacingPlayer()))),
                ("Exploder uber", () => DebugSpawn(f => f.SpawnExploder(SpawnPoint(), FacingPlayer(), uber: true))));
            p.Row(("Brute", () => DebugSpawn(f => f.SpawnBrute(SpawnPoint(), FacingPlayer()))),
                ("Brute uber", () => DebugSpawn(f => f.SpawnBrute(SpawnPoint(), FacingPlayer(), uber: true))));

            var tests = TestMapsAvailable();
            if (tests.Count == 0) return;
            p.Section("Test maps (not saved)");
            for (var i = 0; i < tests.Count; i += 3)
            {
                var row = new System.Collections.Generic.List<(string, System.Action)>();
                for (var j = i; j < Mathf.Min(i + 3, tests.Count); j++)
                {
                    var entry = tests[j];
                    row.Add((entry.Id, () => DebugTestMap(entry)));
                }
                p.Row(row.ToArray());
            }
        }

        /// <summary>The index's test maps whose files are there, and the iPad's respawn test when the IPA is given.</summary>
        private System.Collections.Generic.List<World.LevelEntry> TestMapsAvailable()
        {
            var list = new System.Collections.Generic.List<World.LevelEntry>();
            foreach (var entry in _levelIndex.TestMaps)
                if (_gameFiles == null || _gameFiles.Exists(entry.SceneFile)) list.Add(entry);
            if (_gameFiles != null && _gameFiles.Exists(RespawnTestMap) && !list.Exists(e => e.SceneFile == RespawnTestMap))
                list.Add(new World.LevelEntry("test_respawn", RespawnTestMap, 0, environmentModel: "env_gov.m3g"));
            return list;
        }

        /// <summary>Builds a test map now, keeping what Vandal carries. Dying restarts it; its exit does nothing.</summary>
        private void DebugTestMap(World.LevelEntry entry)
        {
            if (_changingLevel || InSurvival) return;
            _testMap = entry;
            DebugJump(_levelNumber, keepTestMap: true);
        }

        /// <summary>
        /// The iPad's unused super brute and super lurker skins on the brutes and lurkers made from now on
        /// (restart the level to see them on those already there).
        /// </summary>
        private void ToggleSuperTextures()
        {
            _settings.SuperEnemySkins = !_settings.SuperEnemySkins;
            _settings.Save();
            Gameplay.Enemies.EnemyFactory.SuperTextures = _settings.SuperEnemySkins;
        }

        private string SuperTexturesStatus()
        {
            if (!Gameplay.Enemies.EnemyFactory.SuperTextures) return string.Empty;
            var there = _gameFiles != null && _gameFiles.Exists(Gameplay.Enemies.BruteRig.SuperTexture)
                && _gameFiles.Exists(Gameplay.Enemies.LurkerRig.SuperTexture);
            return there
                ? "\nSuper textures ON: brutes and lurkers spawned from now on (restart the level)"
                : "\nSuper textures ON, but not in this game data: needs the iPad release with iPad HD art on";
        }

        /// <summary>Makes an enemy in the running level with its factory (it hunts Vandal as one from a spawn zone would).</summary>
        private void DebugSpawn(System.Action<Gameplay.Enemies.EnemyFactory> spawn)
        {
            if (_player == null || _enemies == null || _enemies.Factory == null || _changingLevel) return;
            try
            {
                spawn(_enemies.Factory);
            }
            catch (System.Exception e)
            {
                UnityEngine.Debug.LogWarning($"[Debug] Spawn failed: {e.Message}");
            }
        }

        /// <summary>The floor 4 m ahead of Vandal (or short of a wall in the way).</summary>
        private Vector3 SpawnPoint()
        {
            var t = _player.transform;
            var eye = t.position + Vector3.up * 1.2f;
            var ahead = Vector3.ProjectOnPlane(t.forward, Vector3.up).normalized;
            var distance = Physics.Raycast(eye, ahead, out var wall, 4f, ~0, QueryTriggerInteraction.Ignore) ? Mathf.Max(1f, wall.distance - 0.7f) : 4f;
            var above = eye + ahead * distance;
            return Physics.Raycast(above, Vector3.down, out var floor, 5f, ~0, QueryTriggerInteraction.Ignore) ? floor.point : t.position + ahead * distance;
        }

        private Quaternion FacingPlayer()
        {
            var back = -Vector3.ProjectOnPlane(_player.transform.forward, Vector3.up);
            return back.sqrMagnitude > 0.001f ? Quaternion.LookRotation(back.normalized, Vector3.up) : Quaternion.identity;
        }

        private void Cheat(System.Action<PlayerController> action)
        {
            if (_player == null) return;
            action(_player);
        }

        private void ToggleGod()
        {
            _debugGod = !_debugGod;
            if (_player != null) _player.Health.Invulnerable = _debugGod;
        }

        private static void RefillAmmo(PlayerController player)
        {
            var arsenal = player.Arsenal;
            foreach (var definition in WeaponCatalog.All)
            {
                if (!arsenal.Owns(definition)) continue;
                var weapon = arsenal.Get(definition);
                weapon.SetAmmo(weapon.Stats.ClipSize, arsenal.MaxReserve(definition));
            }
        }

        private void GiveEverything(PlayerController player)
        {
            var inventory = player.Inventory;
            inventory.AddItem(PlasmaCutterItem);
            inventory.AddItem(PlasmaSawItem);
            foreach (var definition in WeaponCatalog.All) inventory.AddItem(definition.ItemType);
            // As items, so the modules carry on into the next level with the rest of what he holds.
            if (!inventory.Has(PlayerKinesis.Item)) inventory.AddItem(PlayerKinesis.Item);
            if (!inventory.Has(PlayerStasis.Item)) inventory.AddItem(PlayerStasis.Item);
            player.SetArmed(true);
            player.SetHasSaw(true);
            player.GetComponent<PlayerKinesis>()?.Unlock();
            player.GetComponent<PlayerStasis>()?.Unlock();
            RefillAmmo(player);
        }

        /// <summary>Builds another level now, keeping what Isaac carries.</summary>
        private void DebugJump(int number, bool keepTestMap = false)
        {
            if (_changingLevel || number < 0 || number >= _levelIndex.Levels.Count) return;
            if (!keepTestMap) _testMap = null;
            ShowDebugPanel(false);
            if (InFrontEnd)
            {
                StartCoroutine(StartGame(number, null, intro: false));
                return;
            }
            _menu?.Close();
            if (_player != null) _carried = PlayerState.Capture(_player);
            StartCoroutine(ChangeLevel(number, 0f));
        }
    }
}
