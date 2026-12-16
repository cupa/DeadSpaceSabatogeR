using DeadSpace.App.Debug;
using DeadSpace.Gameplay.Player;
using DeadSpace.Gameplay.Weapons;
using UnityEngine;

namespace DeadSpace.App
{
    /// <summary>
    /// Development cheats (editor and development builds): F10 opens a panel to give credits, nodes, health,
    /// ammo and every item, and to jump to any level. Play pauses while it is open.
    /// </summary>
    public sealed partial class GameBootstrap
    {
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
            var entry = _levelIndex.Levels[_levelNumber];
            var health = _player.Health;
            return $"{entry.Id} (chapter {entry.Chapter})   HP {health.Health:0}/{health.MaxHealth:0}{(_debugGod ? "  GOD" : "")}\n" +
                   $"Credits {_player.Inventory.Credits:N0}   Nodes {_player.Inventory.Nodes}   Suit {(_player.Outfit != null ? _player.Outfit.Suit : 1)}";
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
            }));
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
        private void DebugJump(int number)
        {
            if (_changingLevel || number < 0 || number >= _levelIndex.Levels.Count) return;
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
