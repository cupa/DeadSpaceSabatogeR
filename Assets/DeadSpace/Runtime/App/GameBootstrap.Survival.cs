using System.Collections;
using System.Collections.Generic;
using DeadSpace.DataSource;
using DeadSpace.Gameplay;
using DeadSpace.Gameplay.Player;
using DeadSpace.Gameplay.Survival;
using DeadSpace.Gameplay.Weapons;
using DeadSpace.UI.Hud;
using DeadSpace.UI.Screens;
using DeadSpace.World;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.App
{
    /// <summary>
    /// Survival and Chapter Select (iOS release only): Play then offers Story, Chapter Select, 5 Minutes to Kill and Endless (UI_PLAY) once a profile is
    /// picked; a mode leads to Map Select, a map to the game. Isaac comes in with what he carries in that profile's
    /// story (and at least the plasma cutter, kinesis and stasis). The game ends at death, or when the clock runs out
    /// in 5 Minutes to Kill; the results screen banks the credits into the profile for the Story
    /// (SaveGame::addSurvivalCredits) and keeps each map's bests. Nothing of the game itself is saved.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        private const float SurvivalResultsDelay = 2.5f;
        private const string BestKey = "DeadSpace.Survival.";

        private IReadOnlyList<LevelEntry> _survivalMaps = new List<LevelEntry>();
        private LevelEntry? _survivalEntry;
        private int _survivalMapIndex;
        private SurvivalMode _survivalMode;
        private SurvivalSession _survivalSession;
        private SurvivalHud _survivalHud;
        private PlayModeScreen _playModeScreen;
        private SurvivalSelectScreen _survivalSelect;
        private SurvivalResultsScreen _survivalResults;
        private int _survivalProfile = -1;

        private bool InSurvival => _survivalEntry != null;

        /// <summary>The Survival maps the player's data has: the iOS release's level index, only when it was given.</summary>
        private void LoadSurvivalMaps(IGameFileSystem files)
        {
            var maps = new List<LevelEntry>();
            if (LayeredFileSystem.HasIosRelease(files))
            {
                var path = LayeredFileSystem.IosPrefix + LevelIndex.Path;
                if (files.Exists(path))
                    foreach (var entry in new LevelIndex(files.ReadAllBytes(path)).Survival)
                        if (files.Exists(entry.SceneFile)) maps.Add(entry);
            }
            _survivalMaps = maps;
            if (maps.Count > 0) UnityEngine.Debug.Log($"[Survival] {maps.Count} maps from the iOS release");
        }

        private bool SurvivalAvailable => _survivalMaps.Count > 0;

        /// <summary>Play for a used profile (UI_PLAY): Story carries on, the Survival modes go to Map Select.</summary>
        private void ShowPlayModes(int profile)
        {
            _playModeScreen?.Root.RemoveFromHierarchy();
            _playModeScreen = new PlayModeScreen(_layouts, _document.rootVisualElement, chapterSelect: true);
            _playModeScreen.BackChosen += () => ShowFront(_profileScreen, null);
            _playModeScreen.Chosen += choice =>
            {
                switch (choice)
                {
                    case PlayModeScreen.Choice.Timed:
                        ShowSurvivalSelect(profile, SurvivalMode.Timed);
                        break;
                    case PlayModeScreen.Choice.Endless:
                        ShowSurvivalSelect(profile, SurvivalMode.Endless);
                        break;
                    case PlayModeScreen.Choice.Chapter:
                        ShowChapterSelect(profile);
                        break;
                    default:
                        StartCoroutine(PlayProfile(profile));
                        break;
                }
            };
            ShowFront(_playModeScreen, null);
        }

        private void ShowSurvivalSelect(int profile, SurvivalMode mode)
        {
            _survivalSelect?.Root.RemoveFromHierarchy();
            var cards = new List<SurvivalMapCard>();
            foreach (var map in _survivalMaps)
            {
                var time = DeadSpace.Core.Prefs.GetFloat(Best(map.Id, mode, "Time"), 0f);
                var total = DeadSpace.Core.Prefs.GetInt(Best(map.Id, mode, "Total"), 0);
                cards.Add(new SurvivalMapCard(Localize(map.ShortNameStringId), map.Thumb, FormatTime(time), total.ToString()));
            }
            _survivalSelect = new SurvivalSelectScreen(_layouts, _document.rootVisualElement, mode == SurvivalMode.Timed, cards);
            _survivalSelect.BackChosen += () => ShowPlayModes(profile);
            _survivalSelect.MapChosen += index => StartCoroutine(StartSurvival(profile, index, mode));
            ShowFront(_survivalSelect, null);
        }

        /// <summary>
        /// Chapter Select (ChapterSelectWindow / ChapterSelectPanel): every level up to the one the profile's game has
        /// reached (MapIndexData::getLevelsUpTo the current level), or all of them once the game is finished; later
        /// ones show the lock.
        /// </summary>
        private void ShowChapterSelect(int profile)
        {
            _survivalSelect?.Root.RemoveFromHierarchy();
            var save = ProfileSaves.Load(profile);
            var reached = save.Finished ? _levelIndex.Levels.Count - 1 : Mathf.Clamp(save.Level, 0, _levelIndex.Levels.Count - 1);
            var cards = new List<SurvivalMapCard>();
            for (var i = 0; i < _levelIndex.Levels.Count; i++)
            {
                var level = _levelIndex.Levels[i];
                var name = string.IsNullOrEmpty(level.NameStringId) ? level.Id : Localize(level.NameStringId);
                cards.Add(new SurvivalMapCard(name, level.Thumb, string.Empty, string.Empty, locked: i > reached));
            }
            _survivalSelect = SurvivalSelectScreen.ChapterSelect(_layouts, _document.rootVisualElement, cards, reached);
            _survivalSelect.BackChosen += () => ShowPlayModes(profile);
            _survivalSelect.MapChosen += index => StartCoroutine(StartChapter(profile, index));
            ShowFront(_survivalSelect, null);
        }

        /// <summary>
        /// Application::startChapter: the level with what Isaac carries in the profile's game, played on from there
        /// as the story would, but "any actions in this mode will not be saved" (CHAP_DESC / help): no profile is in
        /// play, so no level start, checkpoint or play time reaches the save.
        /// </summary>
        private IEnumerator StartChapter(int profile, int levelNumber)
        {
            var save = ProfileSaves.Load(profile);
            _survivalEntry = null;
            _profile = -1;
            _save = null;
            Gameplay.GameDifficulty.Current = (Gameplay.Difficulty)save.Difficulty;
            yield return StartGame(levelNumber, save.PlayerState, intro: false);
        }

        private IEnumerator StartSurvival(int profile, int mapIndex, SurvivalMode mode)
        {
            var save = ProfileSaves.Load(profile);
            _survivalProfile = profile;
            _survivalMapIndex = mapIndex;
            _survivalMode = mode;
            _survivalEntry = _survivalMaps[mapIndex];
            // Survival doesn't touch the profile's game: no profile is "in play" while it runs.
            _profile = -1;
            _save = null;
            // Application::startSurvival: Isaac as the profile's last checkpoint has him (SaveGame::loadCheckpointSave),
            // and the game is played on Normal whatever the profile's difficulty (SetDifficulty(0) for the run).
            Gameplay.GameDifficulty.Current = Gameplay.Difficulty.Normal;
            var carried = save.Checkpoint != null && save.Checkpoint.IsFor(save.Level)
                ? PlayerState.FromData(save.Checkpoint.Player)
                : save.PlayerState;
            yield return StartGame(0, carried, intro: false);
        }

        /// <summary>After the level is built: the session, the map's spawners and the HUD.</summary>
        private void SetUpSurvival()
        {
            if (!InSurvival) return;
            var entry = _survivalEntry.Value;
            _survivalSession = _enemies.gameObject.AddComponent<SurvivalSession>();
            _survivalSession.Initialize(_survivalMode, entry.Id, _player.Health, _sounds, _grapple);
            _enemies.gameObject.AddComponent<SurvivalSpawners>().Initialize(_level, _enemies, _survivalSession);
            _survivalHud?.Remove();
            _survivalHud = new SurvivalHud(_layouts, _hud.Root);
            _survivalHud.Show(true);
            _survivalSession.TimeAdded += _survivalHud.TimeAdded;
            _survivalSession.CreditsAdded += _survivalHud.CreditsAdded;
            // HudTime::TimeAdded and HudComboCredits::CreditsAdded play these as they show.
            _survivalSession.TimeAdded += _ => _sounds.PlayUI("deadspace/ui/time_bonus");
            _survivalSession.CreditsAdded += (_, _) => _sounds.PlayUI("deadspace/ui/credit_bonus");
            _survivalSession.Ended += OnSurvivalEnded;

            // At least the cutter, kinesis and stasis, whatever the profile's story has reached.
            var arsenal = _player.Arsenal;
            if (!_player.Inventory.Has(PlasmaCutterItem)) _player.Inventory.AddItem(PlasmaCutterItem);
            arsenal.Give(WeaponCatalog.PlasmaCutter, equip: arsenal.Current == null || !arsenal.Owns(arsenal.Current.Definition));
            _player.SetArmed(true);
            // The saw too: Interact cuts at necromorphs in reach (it is also what a grab's struggle uses).
            if (!_player.Inventory.Has(PlasmaSawItem)) _player.Inventory.AddItem(PlasmaSawItem);
            _player.SetHasSaw(true);
            _player.GetComponent<PlayerKinesis>()?.Unlock();
            _player.GetComponent<PlayerStasis>()?.Unlock();
        }

        private void UpdateSurvivalHud()
        {
            if (_survivalHud == null || _survivalSession == null) return;
            _survivalHud.Update(_survivalSession.Clock, _survivalSession.Mode == SurvivalMode.Timed, _survivalSession.Combo, _survivalSession.ComboFill, _survivalSession.ComboPulse);
        }

        private void OnSurvivalEnded(SurvivalResults results) => StartCoroutine(ShowSurvivalResults(results));

        private IEnumerator ShowSurvivalResults(SurvivalResults results)
        {
            yield return new WaitForSeconds(SurvivalResultsDelay);
            if (!InSurvival) yield break;
            _sounds.PlayUI("deadspace/ui/survival_results");
            var id = results.LevelId;
            var mode = results.Mode;
            var total = results.Total;
            var bestCombo = Mathf.Max(results.BestCombo, DeadSpace.Core.Prefs.GetInt(Best(id, mode, "Combo"), 0));
            var bestTotal = Mathf.Max(total, DeadSpace.Core.Prefs.GetInt(Best(id, mode, "Total"), 0));
            var bestTime = Mathf.Max(results.Seconds, DeadSpace.Core.Prefs.GetFloat(Best(id, mode, "Time"), 0f));
            DeadSpace.Core.Prefs.SetInt(Best(id, mode, "Combo"), bestCombo);
            DeadSpace.Core.Prefs.SetInt(Best(id, mode, "Total"), bestTotal);
            if (mode == SurvivalMode.Endless) DeadSpace.Core.Prefs.SetFloat(Best(id, mode, "Time"), bestTime);
            DeadSpace.Core.Prefs.Save();
            BankSurvivalCredits(results.Credits);

            var view = new SurvivalResultsView
            {
                Timed = mode == SurvivalMode.Timed,
                Combo = results.BestCombo.ToString(),
                BestCombo = bestCombo.ToString(),
                Time = FormatTime(results.Seconds),
                BestTime = FormatTime(bestTime),
                Total = total.ToString(),
                BestTotal = bestTotal.ToString(),
                Credits = results.Credits.ToString(),
                LimbBonus = (results.Limbs * 10).ToString(),
            };
            var kinds = new[] { EnemyKind.Slasher, EnemyKind.Lurker, EnemyKind.Exploder, EnemyKind.Pregnant, EnemyKind.Swarm, EnemyKind.Brute };
            for (var i = 0; i < kinds.Length; i++)
                view.Kills[i] = (results.KillsOf(kinds[i], false).ToString(), results.KillsOf(kinds[i], true).ToString());

            _survivalResults?.Root.RemoveFromHierarchy();
            _survivalResults = new SurvivalResultsScreen(_layouts, _document.rootVisualElement, view);
            var profile = _survivalProfile;
            _survivalResults.ReplayChosen += () => LeaveSurvivalResults(() => StartCoroutine(StartSurvival(profile, _survivalMapIndex, mode)));
            _survivalResults.LevelsChosen += () => LeaveSurvivalResults(() => ShowSurvivalSelect(profile, mode));
            _survivalResults.HomeChosen += () => LeaveSurvivalResults(null);
            _survivalResults.BackChosen += () => LeaveSurvivalResults(null);
            _survivalResults.Closed += OnMenuClosed;
            OpenMenu(_survivalResults);
        }

        /// <summary>Out of the finished game to the front end, then on to <paramref name="then"/> (or the main menu).</summary>
        private void LeaveSurvivalResults(System.Action then)
        {
            _survivalResults?.Close();
            StartCoroutine(LeaveSurvival(then));
        }

        private IEnumerator LeaveSurvival(System.Action then)
        {
            yield return QuitToMainMenu(save: false);
            if (then != null) then();
        }

        /// <summary>SaveGame::addSurvivalCredits: the credits go to the profile's Isaac for the Story.</summary>
        private void BankSurvivalCredits(int credits)
        {
            if (_survivalProfile < 0 || credits <= 0) return;
            var save = ProfileSaves.Load(_survivalProfile);
            if (!save.Used) return;
            save.HasPlayer = true;
            save.Player.Credits += credits;
            ProfileSaves.Save(_survivalProfile, save);
        }

        /// <summary>Leaving Survival (quitting from the RIG menu, or after the results).</summary>
        private void EndSurvival()
        {
            _survivalEntry = null;
            _survivalSession = null;
            _survivalHud?.Remove();
            _survivalHud = null;
        }

        private static string Best(string levelId, SurvivalMode mode, string what) => BestKey + levelId + "." + mode + "." + what;

        private static string FormatTime(float seconds)
        {
            var s = Mathf.Max(0, Mathf.FloorToInt(seconds));
            return $"{s / 60}:{s % 60:00}";
        }
    }
}
