using System.Collections;
using System.Collections.Generic;
using System.Text;
using DeadSpace.Gameplay.Camera;
using DeadSpace.Gameplay.Effects;
using DeadSpace.Input;
using DeadSpace.UI.Layouts;
using DeadSpace.UI.Screens;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.App
{
    /// <summary>
    /// The front end: the start-up splashes (the EA logo, then the headphones advice), then either straight into a
    /// new game when no profile has one (PreGameFromStartupSplash) or the main menu (PreMenuFromStartupSplash,
    /// LayerMainMenu) over its 3D store room: Play (the three profiles), Options, Extras and Info. Quitting from
    /// the RIG menu comes back here.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        private const string MenuMusic = "main_menu";
        private const float MenuRoomFadeSeconds = 0.5f;
        // Splash::update: a second's fade in and out around the hold (EASplash: the EA logo; HeadphoneSplash).
        private const float SplashFade = 1f;
        private const float SplashHold = 2f;
        private static readonly (string Layout, float Hold)[] StartupSplashes = { ("SPLASH_EA", SplashHold), ("UI_HEADPHONES", SplashHold) };

        private GameSettings _settings;
        private DisplayOptions _display;

        /// <summary>The display options (made on first use: the in-game options screen is built before the front end).</summary>
        private DisplayOptions Display => _display ??= new DisplayOptions(() => _settings ??= GameSettings.Load(), ApplySettings);
        private MenuBackdrop _backdrop;
        private MainMenuScreen _mainMenu;
        private ProfileScreen _profileScreen;
        private DifficultyScreen _difficultyScreen;
        private GameUnlocks _unlocks;
        // The profile being played, and its save; none when a level was started some other way (development).
        private int _profile = -1;
        private ProfileSave _save;
        private OptionsScreen _optionsScreen;
        private ExtrasScreen _extrasScreen;
        private AchievementsScreen _achievementsScreen;
        private WallpapersScreen _wallpapersScreen;
        private InfoScreen _infoScreen;
        private TextScreen _helpScreen, _aboutScreen;
        private FrontEndScreen _frontScreen;
        private System.Action _nextFrontScreen;
        private bool _waitForCamera;
        // The camera move of the screen showing, played back to leave it.
        private string _frontMove;
        private bool _startingGame;

        private bool InFrontEnd { get; set; }

        /// <summary>
        /// Tests: start straight in this level (0-based) on the next boot, with no splashes, menus or profile (so no
        /// save is read or written). Cleared once used.
        /// </summary>
        public static int? BootLevel { get; set; }

        /// <summary>Development: a texture upscale factor in place of the saved option (the frame probe's -textureupscale).</summary>
        public static int? TextureUpscaleOverride { get; set; }

        private void BuildFrontEnd(LayoutContext layouts)
        {
            _settings = GameSettings.Load();
            _unlocks = new GameUnlocks();
            ApplySettings();
            FrontEndScreen.Sound = e => _sounds?.PlayUI(e);
            FrontEndScreen.HasSound = e => _sounds != null && _sounds.HasEvent(e);
            var root = _document.rootVisualElement;

            _mainMenu = new MainMenuScreen(layouts, root);
            _mainMenu.PlayChosen += () =>
            {
                _profileScreen.SetProfiles(ProfileCards());
                ShowFront(_profileScreen, "SELECT_PROFILE");
            };
            _mainMenu.OptionsChosen += () => ShowFront(_optionsScreen, "OPTIONS");
            _mainMenu.InfoChosen += () => ShowFront(_infoScreen, "INFO");
            _mainMenu.ExtrasChosen += () => ShowFront(_extrasScreen, "EXTRAS");
            _mainMenu.ExitRequested += QuitApplication;
            _mainMenu.NextNotice = () => _unlocks.TakeNotice();

            _profileScreen = new ProfileScreen(layouts, root);
            _profileScreen.BackChosen += BackToMainMenu;
            _profileScreen.ProfileChosen += ChooseProfile;
            _profileScreen.ProfileDeleted += profile =>
            {
                ProfileSaves.Delete(profile);
                _profileScreen.SetProfiles(ProfileCards());
            };

            _optionsScreen = new OptionsScreen(layouts, root, new OptionsModel(this, inLevel: false));
            _optionsScreen.Left += BackToMainMenu;

            _extrasScreen = new ExtrasScreen(layouts, root);
            _extrasScreen.BackChosen += BackToMainMenu;
            _achievementsScreen = new AchievementsScreen(layouts, root);
            _achievementsScreen.BackChosen += () => ShowFront(_extrasScreen, null);
            _wallpapersScreen = new WallpapersScreen(layouts, root) { SaveWallpaper = SaveWallpaper };
            _wallpapersScreen.BackChosen += () => ShowFront(_extrasScreen, null);
            _extrasScreen.AchievementsChosen += () =>
            {
                var lines = new List<AchievementLine>();
                foreach (var entry in _achievements.All)
                    lines.Add(new AchievementLine(entry.TitleKey, entry.DescriptionKey, entry.LargeIcon, _achievements.IsCompleted(entry)));
                ShowFront(_achievementsScreen, null);
                _achievementsScreen.SetAchievements(lines);
            };
            _extrasScreen.WallpapersChosen += () =>
            {
                var tiles = new List<WallpaperTile>();
                foreach (var wallpaper in _achievements.Wallpapers)
                    tiles.Add(new WallpaperTile(wallpaper.Thumbnail, wallpaper.Image, _achievements.IsUnlocked(wallpaper), wallpaper.AchievementCount));
                ShowFront(_wallpapersScreen, null);
                _wallpapersScreen.SetWallpapers(tiles);
            };

            _infoScreen = new InfoScreen(layouts, root);
            _infoScreen.BackChosen += BackToMainMenu;
            _helpScreen = TextPage(layouts, "UI_HELP", "UI_HELP");
            _aboutScreen = TextPage(layouts, "UI_ABOUT", "UI_ABOUT");
            _infoScreen.HelpChosen += () => ShowText(_helpScreen, HelpText());
            _infoScreen.AboutChosen += () => ShowText(_aboutScreen, Localize("about_text"));
        }

        private TextScreen TextPage(LayoutContext layouts, string layout, string title)
        {
            var screen = new TextScreen(layouts, _document.rootVisualElement, layout, title);
            screen.BackChosen += () => ShowFront(_infoScreen, null);
            return screen;
        }

        private void ShowText(TextScreen screen, string text)
        {
            ShowFront(screen, null);
            screen.SetText(text);
        }

        /// <summary>
        /// The splashes, then the main menu with its camera revealing the room; or, the first time (no profile has
        /// a game), straight into a new game in the first profile with the opening cinematic.
        /// </summary>
        private IEnumerator Startup()
        {
            // Back from reloading the data in the middle of play: the level goes on.
            if (_resumeAfterReload is { } resume)
            {
                _resumeAfterReload = null;
                yield return resume();
                yield break;
            }
            EnterFrontEnd();
            if (BootLevel is { } bootLevel)
            {
                BootLevel = null;
                yield return StartGame(bootLevel, null, intro: false);
                yield break;
            }
            // The splashes come and go over black; the menu fades in from it after them (not after a reload).
            yield return FadeTo(1f, 0f);
            var reloaded = _skipSplashes;
            _skipSplashes = false;
            if (reloaded)
            {
                _sounds.SetLevelMusic(MenuMusic);
                ShowFront(_mainMenu, null);
                yield return FadeTo(0f, SplashFade);
                yield break;
            }
            // Application::startMainMenu puts the menu layer under the splashes at once, and its insertion starts
            // the menu music (LayerMainMenu::onLayerInsertEvent): the theme plays from the first splash.
            var toMenu = ProfileSaves.AnyUsed();
            if (toMenu) _sounds.SetLevelMusic(MenuMusic);
            foreach (var (layout, hold) in StartupSplashes) yield return Splash(layout, hold);
            if (!toMenu)
            {
                // PreGameFromStartupSplash: the difficulty (LayerDifficulty, over black), then the new game.
                ShowDifficulty(0, fromProfiles: false);
                yield return FadeTo(0f, SplashFade);
                yield break;
            }
            ShowFront(_mainMenu, "MAIN_REVEAL");
            yield return FadeTo(0f, MenuRoomFadeSeconds);
        }

        /// <summary>A splash screen over black: in, held, out (Splash::update states 0, 1, 3).</summary>
        private IEnumerator Splash(string layout, float hold)
        {
            var splash = new LayoutOverlay(_layouts, _document.rootVisualElement, layout, Color.clear);
            splash.Show(true);
            for (var t = 0f; t < SplashFade; t += Time.unscaledDeltaTime) { splash.SetAlpha(t / SplashFade); yield return null; }
            splash.SetAlpha(1f);
            for (var t = 0f; t < hold && !SkipPressed(); t += Time.unscaledDeltaTime) yield return null;
            for (var t = 0f; t < SplashFade; t += Time.unscaledDeltaTime) { splash.SetAlpha(1f - t / SplashFade); yield return null; }
            _document.rootVisualElement.Remove(splash.Root);
        }

        private bool SkipPressed() => _input.MenuSubmitPressed || _input.MenuBackPressed ||
                                      (UnityEngine.InputSystem.Mouse.current?.leftButton.wasPressedThisFrame ?? false);

        /// <summary>Front-end mode: the menu controls and pointer, the room behind, no HUD.</summary>
        private void EnterFrontEnd()
        {
            InFrontEnd = true;
            _testMap = null;
            _input.SetMenuMode(true);
            UnityEngine.Cursor.lockState = CursorLockMode.None;
            UnityEngine.Cursor.visible = true;
            _hud.Root.style.display = DisplayStyle.None;
            var camera = Camera.main;
            camera.farClipPlane = 2000f;
            if (camera.GetComponent<AudioListener>() == null) camera.gameObject.AddComponent<AudioListener>();
            _backdrop = MenuBackdrop.Build(_assets, camera);
            _backdrop?.Hold("MAIN_LOOP");
        }

        private void LeaveFrontEnd()
        {
            InFrontEnd = false;
            _nextFrontScreen = null;
            _frontScreen?.Close();
            _frontScreen = null;
            _frontMove = null;
            if (_backdrop != null) Destroy(_backdrop.gameObject);
            _backdrop = null;
            _hud.Root.style.display = DisplayStyle.Flex;
            _input.SetMenuMode(false);
            UnityEngine.Cursor.lockState = CursorLockMode.Locked;
            UnityEngine.Cursor.visible = false;
        }

        /// <summary>Options > Game Files opens once Options has closed (what was changed there is kept).</summary>
        private void ShowGameFiles()
        {
            _settings?.Save();
            QueueFrontScreen(null, OpenGameFiles);
        }

        private void OpenGameFiles()
        {
            VisualElement page = null;
            var setup = new DeadSpace.UI.Screens.GameFilesScreen(_locator,
                DeadSpace.DataSource.FilePicking.FilePicker.CreateForPlatform(), OnGameFilesChanged, () =>
                {
                    page?.RemoveFromHierarchy();
                    ShowFront(_optionsScreen, null);
                }, _fonts?.Get("RussellSquare.ttf"));
            page = setup.Root;
            page.style.position = Position.Absolute;
            page.style.left = page.style.right = page.style.top = page.style.bottom = 0;
            _document.rootVisualElement.Add(page);
        }

        private void ShowFront(FrontEndScreen screen, string move)
        {
            if (_frontScreen == screen || _startingGame || _reloading) return;
            if (screen == _mainMenu && move == null && _frontMove != null)
            {
                _backdrop?.Reverse(_frontMove, "MAIN_LOOP");
                _frontMove = null;
            }
            else if (move != null)
            {
                _backdrop?.Play(move);
                if (screen != _mainMenu) _frontMove = move;
            }
            // LayerMainMenu state 1 -> 7: after the reveal the main menu comes up when the camera arrives
            // (onCameraAnimFinished). Every other screen opens as soon as the one before has closed, the camera
            // still on its way (stateTransitionLayout 3 -> 0).
            _waitForCamera = move == "MAIN_REVEAL";
            QueueFrontScreen(screen, screen.Open);
        }

        private void QueueFrontScreen(FrontEndScreen screen, System.Action show)
        {
            if (_frontScreen != null && _frontScreen.IsOpen)
            {
                // The next screen opens as this one hides, before the frame is drawn: a frame between them would
                // show neither (the vignette both draw blinks off).
                var leaving = _frontScreen;
                void Hidden()
                {
                    leaving.Hidden -= Hidden;
                    AdvanceFrontScreen();
                }
                leaving.Hidden += Hidden;
            }
            _frontScreen?.Close();
            _nextFrontScreen = () =>
            {
                _frontScreen = screen;
                show();
            };
            AdvanceFrontScreen();
        }

        // LayerMainMenu keeps the outgoing layout until it closes. The incoming animator
        // starts once the camera is also in place.
        private void AdvanceFrontScreen()
        {
            if (_nextFrontScreen == null || _reloading || _frontScreen?.IsVisible == true ||
                (_waitForCamera && _backdrop?.IsSettled == false)) return;
            _waitForCamera = false;
            var show = _nextFrontScreen;
            _nextFrontScreen = null;
            show();
        }

        private void BackToMainMenu()
        {
            // New textures settings (upscaling, iPad HD art) take effect here, with the data loaded again.
            if (ReloadIfTexturesChanged()) return;
            ShowFront(_mainMenu, null);
        }

        /// <summary>An empty profile asks for the difficulty first (LayerMainMenu state 10); a used one plays on.</summary>
        private void ChooseProfile(int profile)
        {
            // With the iOS release's Survival, a used profile first picks Story or a Survival mode (UI_PLAY).
            if (ProfileSaves.Load(profile).Used && SurvivalAvailable) ShowPlayModes(profile);
            else if (ProfileSaves.Load(profile).Used) StartCoroutine(PlayProfile(profile));
            else ShowDifficulty(profile, fromProfiles: true);
        }

        /// <summary>
        /// Select Difficulty for a new game in <paramref name="profile"/>: with Hard and Nightmare once the game has
        /// been finished. From the profiles, Back returns to them.
        /// </summary>
        private void ShowDifficulty(int profile, bool fromProfiles)
        {
            _difficultyScreen?.Root.RemoveFromHierarchy();
            _difficultyScreen = new DifficultyScreen(_layouts, _document.rootVisualElement, _unlocks.AllDifficulties, fromProfiles,
                _unlocks.UnlockButtonKey);
            _difficultyScreen.DifficultyChosen += difficulty => StartCoroutine(PlayProfile(profile, difficulty));
            // Unlock All / Reset Unlock: the screen comes back with the difficulties it now has.
            _difficultyScreen.UnlockToggled += () =>
            {
                _unlocks.ToggleButtonUnlock();
                ShowDifficulty(profile, fromProfiles);
            };
            if (fromProfiles) _difficultyScreen.BackChosen += () => ShowFront(_profileScreen, null);
            ShowFront(_difficultyScreen, null);
        }

        /// <summary>
        /// A profile is taken. Empty, it starts a new game on <paramref name="difficulty"/> with the opening;
        /// finished, a New Game+ from the start with everything Isaac carried at the end, on the same difficulty;
        /// otherwise its game carries on from where it was saved.
        /// </summary>
        private IEnumerator PlayProfile(int profile, int difficulty = (int)Gameplay.Difficulty.Normal)
        {
            var save = ProfileSaves.Load(profile);
            var fresh = !save.Used || save.Finished;
            if (!save.Used) save = new ProfileSave { Used = true, Difficulty = difficulty };
            else if (save.Finished)
                save = new ProfileSave { Used = true, Completed = true, Plus = true, Difficulty = save.Difficulty, HasPlayer = save.HasPlayer, Player = save.Player };
            _profile = profile;
            _save = save;
            Gameplay.GameDifficulty.Current = (Gameplay.Difficulty)save.Difficulty;
            // Continue: from the last checkpoint if the save has one for its level.
            var carried = save.PlayerState;
            if (!fresh && save.Checkpoint != null && save.Checkpoint.IsFor(save.Level))
                _pendingCheckpoint = save.Checkpoint;
            yield return StartGame(save.Level, carried, intro: fresh);
        }

        /// <summary>Into the game: the camera's AC_STORY move, black, then the level.</summary>
        private IEnumerator StartGame(int levelNumber, PlayerState carried, bool intro)
        {
            if (_startingGame) yield break;
            _startingGame = true;
            _nextFrontScreen = null;
            _frontScreen?.Close();
            var fade = FadeSeconds;
            if (_frontScreen != null && _backdrop != null)
            {
                _backdrop.Play("STORY");
                // The authored camera move goes dark over its last 400 ms.
                while (_backdrop.MoveRemaining > 0.4f) yield return null;
                if (_backdrop.MoveRemaining > 0f) fade = _backdrop.MoveRemaining;
            }
            yield return FadeTo(1f, fade);
            _sounds.StopAll();
            LeaveFrontEnd();
            yield return null;
            _levelNumber = levelNumber;
            _carried = carried;
            _playIntro = intro;
            yield return LoadBehindLoadingScreen(StartLevel);
            _startingGame = false;
            yield return FadeTo(0f, FadeSeconds);
        }

        /// <summary>A level has begun: the profile is saved there (SaveGame::markLevelEnd), with what Isaac carries in.</summary>
        private void SaveProgress()
        {
            if (_profile < 0 || _save == null) return;
            // Coming back to a checkpoint keeps the save as it is.
            if (PendingCheckpointFor(_levelNumber) != null) return;
            _save.Checkpoint = new SavedCheckpoint();
            _save.Used = true;
            _save.Level = _levelNumber;
            _save.HasPlayer = _carried != null;
            _save.Player = _carried != null ? _carried.ToData() : new PlayerStateData();
            ProfileSaves.Save(_profile, _save);
        }

        /// <summary>Time played goes into the save as it stands (leaving a level keeps its place, not its progress).</summary>
        private void SavePlayTime()
        {
            if (_profile < 0 || _save == null) return;
            var kept = ProfileSaves.Load(_profile);
            if (!kept.Used) return;
            kept.PlaySeconds = _save.PlaySeconds;
            ProfileSaves.Save(_profile, kept);
        }

        /// <summary>Counts the time played in a profile's game (not in menus, nor while a level changes).</summary>
        private void CountPlayTime()
        {
            if (_save != null && _level != null && _menu == null && !_changingLevel) _save.PlaySeconds += Time.unscaledDeltaTime;
        }

        /// <summary>
        /// The last level is done: the profile's game is finished, and offers New Game+ from now on. The ending has
        /// rolled the closing credits already; the game goes back to the main menu.
        /// </summary>
        private IEnumerator FinishGame()
        {
            _unlocks.GameFinished(_save != null && _save.Plus, (int)Gameplay.GameDifficulty.Current);
            if (_profile >= 0 && _save != null && _player != null)
            {
                _save.Completed = true;
                _save.Finished = true;
                _save.HasPlayer = true;
                _save.Player = PlayerState.Capture(_player).ToData();
                ProfileSaves.Save(_profile, _save);
            }
            yield return QuitToMainMenu(save: false);
        }

        private List<ProfileCard> ProfileCards()
        {
            var cards = new List<ProfileCard>();
            for (var i = 0; i < ProfileSaves.Count; i++)
            {
                var save = ProfileSaves.Load(i);
                if (!save.Used)
                {
                    cards.Add(default);
                    continue;
                }
                var level = _levelIndex.Levels[Mathf.Clamp(save.Level, 0, _levelIndex.Levels.Count - 1)];
                var time = System.TimeSpan.FromSeconds(save.PlaySeconds);
                // ProfileButton uses the level's short name, which can be a chapter number or a tram name.
                if (!_assets.Strings.TryGet(level.ShortNameStringId, out var name) &&
                    !_assets.Strings.TryGet(level.NameStringId, out name))
                    name = string.Format(Localize("PROFILE_LEVEL"), level.Chapter);
                cards.Add(new ProfileCard(true, save.Completed, Localize(Gameplay.GameDifficulty.TextKey((Gameplay.Difficulty)save.Difficulty)),
                    name,
                    $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}", $"checkpoints/{level.Id}.tif"));
            }
            return cards;
        }

        /// <summary>The RIG menu's Quit: the chapter is left for the main menu.</summary>
        private IEnumerator QuitToMainMenu(bool save = true)
        {
            if (save) SavePlayTime();
            _profile = -1;
            _save = null;
            _changingLevel = true;
            yield return FadeTo(1f, FadeSeconds);
            TearDownLevel();
            EndSurvival();
            _carried = null;
            EnterFrontEnd();
            yield return null;
            _changingLevel = false;
            _sounds.SetLevelMusic(MenuMusic);
            ShowFront(_mainMenu, "MAIN_REVEAL");
            yield return FadeTo(0f, MenuRoomFadeSeconds);
            ReloadIfTexturesChanged();
        }

        /// <summary>The wallpaper screen's Save: the picture as a PNG in the Pictures folder (the phone saved it to Photos).</summary>
        private string SaveWallpaper(string image)
        {
            try
            {
                var sprite = _uiSprites.Get(image);
                if (sprite == null) return "WALLPAPER_NOT_SAVED";
                var rect = sprite.rect;
                var picture = new Texture2D((int)rect.width, (int)rect.height, TextureFormat.RGBA32, false);
                picture.SetPixels(sprite.texture.GetPixels((int)rect.x, (int)rect.y, (int)rect.width, (int)rect.height));
                picture.Apply();
                if (Application.isMobilePlatform)
                {
                    var saved = DeadSpace.Core.PhoneGallery.Save(System.IO.Path.GetFileNameWithoutExtension(image) + ".png", picture.EncodeToPNG());
                    Destroy(picture);
                    return saved ? "WALLPAPER_SAVED" : "WALLPAPER_NOT_SAVED";
                }
                var folder = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyPictures), "Dead Space");
                System.IO.Directory.CreateDirectory(folder);
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, System.IO.Path.GetFileName(image)), picture.EncodeToPNG());
                Destroy(picture);
                return "WALLPAPER_SAVED";
            }
            catch (System.Exception e)
            {
                UnityEngine.Debug.LogWarning($"[GameBootstrap] Wallpaper not saved: {e.Message}");
                return "WALLPAPER_NOT_SAVED";
            }
        }

        private void QuitApplication()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.ExitPlaymode();
#else
            Application.Quit();
#endif
        }

        /// <summary>
        /// The controls, as this port binds them (the phone's help describes its touch screen), for what was used
        /// last: keyboard and mouse, or the pad with its own button names (Xbox or PlayStation).
        /// </summary>
        private string HelpText()
        {
            var device = _input.CurrentDevice == ControlDevice.Gamepad ? ControlDevice.Gamepad : ControlDevice.KeyboardMouse;
            var text = new StringBuilder();
            text.Append(device == ControlDevice.KeyboardMouse ? "Keyboard and mouse"
                : _input.PadStyle == GamepadStyle.PlayStation ? "PlayStation controller" : "Xbox controller").Append("\n\n");
            void Line(string what, params string[] actions)
            {
                var keys = new List<string>();
                foreach (var action in actions)
                {
                    var key = action == "Look" ? (device == ControlDevice.KeyboardMouse ? "Mouse" : _input.BindingText("LookRate", device))
                        : _input.AllBindingTexts(action, device);
                    if (!string.IsNullOrEmpty(key) && !keys.Contains(key)) keys.Add(key);
                }
                if (keys.Count > 0) text.Append(what).Append(": ").Append(string.Join(" / ", keys)).Append('\n');
            }
            Line("Move", "Move");
            Line("Look", "Look");
            Line(device == ControlDevice.Gamepad ? "Run (hold, or click the stick to keep running)" : "Run (hold)", "Run");
            Line("Aim", "Aim");
            Line("Fire (while aiming)", "Fire");
            Line("Alternate fire (while aiming)", "AltFire");
            Line("Reload", "Reload");
            Line("Stasis (while aiming)", "Stasis");
            Line("Kinesis: grab / let go", "Kinesis");
            Line("Kinesis: throw", "Fire");
            Line(device == ControlDevice.Gamepad ? "Stomp (weapon down)" : "Stomp", "Stomp");
            Line("Use / Plasma Saw", "Interact");
            Line("Zero-G jump", "Jump");
            Line("Locator", "Locator");
            Line("Next weapon", "NextWeapon");
            Line("Previous weapon", "PreviousWeapon");
            Line("Pause / RIG", "Pause");
            return text.ToString();
        }

        /// <summary>An open help page follows the controls just picked up.</summary>
        private void RefreshHelp()
        {
            if (_helpScreen != null && _helpScreen.IsVisible) _helpScreen.SetText(HelpText());
            if (_gameHelp != null && _gameHelp.IsVisible) _gameHelp.SetText(HelpText());
        }

        /// <summary>Puts the options into effect on the sound, the camera and Isaac.</summary>
        private void ApplySettings()
        {
            if (_settings == null) return;
            if (_sounds != null)
            {
                _sounds.MusicLevel = _settings.MusicLevel;
                _sounds.EffectsLevel = _settings.EffectsLevel;
                _sounds.VoiceLevel = _settings.VoiceLevel;
            }
            if (_hud != null)
            {
                _hud.SubtitleScale = GameSettings.SubtitleScales[Mathf.Clamp(_settings.SubtitleSize, 0, GameSettings.SubtitleScales.Length - 1)];
                _hud.SubtitleBackground = GameSettings.SubtitleBackgrounds[Mathf.Clamp(_settings.SubtitleBackground, 0, GameSettings.SubtitleBackgrounds.Length - 1)];
                _hud.LimitTo16By9 = _settings.HudLimited;
            }
            var view = Camera.main != null ? Camera.main.GetComponent<ThirdPersonCamera>() : null;
            if (view != null)
            {
                view.Sensitivity = _settings.SensitivityScale;
                view.InvertY = _settings.InvertY;
            }
            if (_player != null)
            {
                _player.AutoReload = _settings.AutoReload;
                _player.OriginalCamera = _settings.OriginalCamera;
            }
            if (_input != null) _input.TouchEnabled = _settings.TouchControls;
            GyroAim.Scale = Mathf.Clamp(_settings.GyroAiming, 0, 3);
            Rumble.Enabled = _settings.Vibration;
            // Accessibility: the camera's shoulder, the pad's layout and the menus' sides, each on its own.
            ThirdPersonCamera.ShoulderMode = Mathf.Clamp(_settings.ShoulderMode, 0, 2);
            ThirdPersonCamera.RunZoomOut = _settings.RunZoomOut;
            ThirdPersonCamera.GunKick = _settings.AimKick;
            ThirdPersonCamera.RipperView = _settings.RipperCloseUp;
            ThirdPersonCamera.CorerView = _settings.CorerCloseUp;
            Gameplay.Enemies.EnemyFactory.SuperTextures = _settings.SuperEnemySkins;
            _input?.SetPadLayout(_settings.StickLayout, _settings.SwapTriggers);
            if (_hud != null) _hud.MirrorMenus = _settings.MirrorMenus;
            if (_rigScreen != null) _rigScreen.MirrorMenus = _settings.MirrorMenus;
            if (_touch != null) _touch.Mirrored = _settings.TouchSwapped;
            if (_hud != null) _hud.TouchMirrored = _settings.TouchSwapped;
            _hud?.SetTutorialsEnabled(_settings.Tutorials);
            if (_subtitles != null) _subtitles.Enabled = _settings.Subtitles;
            BrightnessOverlay.Level = _settings.Brightness;
            Display.Apply();
            RetextureInPlay();
        }

        /// <summary>The options screen's view of the settings; changes show at once.</summary>
        private static string LanguageName(string locale) => locale switch
        {
            "de-de" => "Deutsch",
            "es-es" => "Español",
            "fr-fr" => "Français",
            "it-it" => "Italiano",
            "ja-jp" => "日本語",
            "ko-kr" => "한국어",
            "zh-cn" => "简体中文",
            _ => "English",
        };

        private sealed class OptionsModel : IOptionsModel
        {
            private readonly GameBootstrap _game;
            private readonly bool _inLevel;

            public OptionsModel(GameBootstrap game, bool inLevel = true)
            {
                _game = game;
                _inLevel = inLevel;
            }

            private static readonly string[] SubtitleSizeNames = { "Small", "Normal", "Large", "Largest" };
            // Camera shoulder: the swap button (D-pad up / V) chooses, or a side is kept whatever it is pressed.
            private static readonly string[] ShoulderNames = { "Swap button", "Always right", "Always left" };
            private static readonly string[] SubtitleBackgroundNames = { "None", "Light", "Dark", "Solid" };

            private static int Wrap(int i, int count) => ((i % count) + count) % count;

            private GameSettings Settings => _game._settings;

            public float Music { get => Settings.MusicLevel; set { Settings.MusicLevel = value; _game.ApplySettings(); } }
            public float Effects { get => Settings.EffectsLevel; set { Settings.EffectsLevel = value; _game.ApplySettings(); } }
            public float Voice { get => Settings.VoiceLevel; set { Settings.VoiceLevel = value; _game.ApplySettings(); } }
            public float Sensitivity { get => Settings.Sensitivity; set { Settings.Sensitivity = value; _game.ApplySettings(); } }
            public bool InvertY { get => Settings.InvertY; set { Settings.InvertY = value; _game.ApplySettings(); } }
            public bool Tutorials { get => Settings.Tutorials; set { Settings.Tutorials = value; _game.ApplySettings(); } }
            public bool AutoReload { get => Settings.AutoReload; set { Settings.AutoReload = value; _game.ApplySettings(); } }
            public bool Subtitles { get => Settings.Subtitles; set { Settings.Subtitles = value; _game.ApplySettings(); } }
            public float Brightness { get => Settings.Brightness; set { Settings.Brightness = value; _game.ApplySettings(); } }
            private List<OptionChoice> _choices;

            /// <summary>
            /// Graphics: the display options; Gameplay: the subtitles' look, the camera, the game files (from the
            /// main menu); Controls: the rebinding rows (<see cref="ControlChoices"/>).
            /// </summary>
            public IReadOnlyList<OptionChoice> MoreChoices
            {
                get
                {
                    if (_choices != null) return _choices;
                    _choices = new List<OptionChoice>(_game.Display.Choices)
                    {
                        new("Subtitle size", () => SubtitleSizeNames[Mathf.Clamp(Settings.SubtitleSize, 0, 3)], d =>
                        {
                            Settings.SubtitleSize = Wrap(Settings.SubtitleSize + d, SubtitleSizeNames.Length);
                            _game.ApplySettings();
                        }) { Category = OptionCategory.Accessibility },
                        new("Subtitle box", () => SubtitleBackgroundNames[Mathf.Clamp(Settings.SubtitleBackground, 0, 3)], d =>
                        {
                            Settings.SubtitleBackground = Wrap(Settings.SubtitleBackground + d, SubtitleBackgroundNames.Length);
                            _game.ApplySettings();
                        }) { Category = OptionCategory.Accessibility },
                        new("Camera", () => Settings.OriginalCamera ? "Original" : "Free look", _ =>
                        {
                            Settings.OriginalCamera = !Settings.OriginalCamera;
                            _game.ApplySettings();
                        }) { Category = OptionCategory.Gameplay, Leading = true },
                        new("Crosshair", () => Settings.OriginalCrosshair ? "Original" : "When needed", _ =>
                        {
                            Settings.OriginalCrosshair = !Settings.OriginalCrosshair;
                            _game.ApplySettings();
                        }) { Category = OptionCategory.Gameplay, Leading = true },
                    };
                    // The languages the game data has text for, each named in its own language.
                    _choices.Add(new OptionChoice("Language", () => LanguageName(Settings.Language != null && _game._assets != null && _game._assets.HasLocale(Settings.Language) ? Settings.Language : "en-us"), d =>
                    {
                        var shipped = new List<string>();
                        foreach (var locale in DeadSpace.Formats.Text.StringTable.Locales)
                            if (_game._assets != null && _game._assets.HasLocale(locale)) shipped.Add(locale);
                        if (shipped.Count == 0) return;
                        // Step from the language picked, not the one loaded: a new pick only loads on leaving Options
                        // (or at the next load in a level), so stepping from the loaded one kept landing on the same.
                        var at = shipped.IndexOf(Settings.Language);
                        if (at < 0) at = Mathf.Max(0, shipped.IndexOf(_game._assets.Locale));
                        Settings.Language = shipped[Wrap(at + d, shipped.Count)];
                        _game.ApplySettings();
                    })
                    {
                        Category = OptionCategory.Gameplay,
                        Leading = true,
                        LabelText = () => "Language" + (Settings.Language != _game._loadedLanguage
                            ? DisplayOptions.InLevel() ? " (next load)" : " (on leaving)" : string.Empty),
                    });
                    _choices.Add(new OptionChoice("Touch controls", () => Settings.TouchControls ? "On" : "Off", _ =>
                    {
                        Settings.TouchControls = !Settings.TouchControls;
                        _game.ApplySettings();
                    }) { Category = OptionCategory.Controls, Leading = true });
                    _choices.Add(new OptionChoice("Gyro aiming", () => !GyroAim.Available ? "-" : Settings.GyroAiming <= 0 ? "Off" : $"{Settings.GyroAiming}x", d =>
                    {
                        Settings.GyroAiming = Wrap(Settings.GyroAiming + d, 4);
                        _game.ApplySettings();
                    }) { Category = OptionCategory.Controls, Leading = true, Enabled = () => GyroAim.Available });
                    _choices.Add(new OptionChoice("Vibration", () => Settings.Vibration ? "On" : "Off", _ =>
                    {
                        Settings.Vibration = !Settings.Vibration;
                        _game.ApplySettings();
                    }) { Category = OptionCategory.Controls, Leading = true });
                    // Accessibility: for left-handed players, each change on its own.
                    _choices.Add(new OptionChoice("Camera shoulder", () => ShoulderNames[Mathf.Clamp(Settings.ShoulderMode, 0, 2)], d =>
                    {
                        Settings.ShoulderMode = Wrap(Settings.ShoulderMode + d, ShoulderNames.Length);
                        _game.ApplySettings();
                    }) { Category = OptionCategory.Accessibility, Leading = true });
                    _choices.Add(new OptionChoice("Run zoom-out", () => Settings.RunZoomOut ? "On" : "Off", _ =>
                    {
                        Settings.RunZoomOut = !Settings.RunZoomOut;
                        _game.ApplySettings();
                    }) { Category = OptionCategory.Accessibility, Leading = true });
                    _choices.Add(new OptionChoice("Aim kick", () => Settings.AimKick ? "On" : "Off", _ =>
                    {
                        Settings.AimKick = !Settings.AimKick;
                        _game.ApplySettings();
                    }) { Category = OptionCategory.Accessibility, Leading = true });
                    _choices.Add(new OptionChoice("Ripper first person", () => Settings.RipperCloseUp ? "On" : "Off", _ =>
                    {
                        Settings.RipperCloseUp = !Settings.RipperCloseUp;
                        _game.ApplySettings();
                    }) { Category = OptionCategory.Accessibility, Leading = true });
                    _choices.Add(new OptionChoice("Corer first person", () => Settings.CorerCloseUp ? "On" : "Off", _ =>
                    {
                        Settings.CorerCloseUp = !Settings.CorerCloseUp;
                        _game.ApplySettings();
                    }) { Category = OptionCategory.Accessibility, Leading = true });
                    _choices.Add(new OptionChoice("Stick layout", () => DeadSpace.Input.PadLayout.Names[Mathf.Clamp(Settings.StickLayout, 0, 3)], d =>
                    {
                        Settings.StickLayout = Wrap(Settings.StickLayout + d, DeadSpace.Input.PadLayout.Names.Length);
                        _game.ApplySettings();
                    }) { Category = OptionCategory.Accessibility, Leading = true });
                    _choices.Add(new OptionChoice("Swap triggers and bumpers", () => Settings.SwapTriggers ? "On" : "Off", _ =>
                    {
                        Settings.SwapTriggers = !Settings.SwapTriggers;
                        _game.ApplySettings();
                    }) { Category = OptionCategory.Accessibility, Leading = true });
                    _choices.Add(new OptionChoice("Touch layout", () => Settings.TouchSwapped ? "Move on right" : "Move on left", _ =>
                    {
                        Settings.TouchSwapped = !Settings.TouchSwapped;
                        _game.ApplySettings();
                    }) { Category = OptionCategory.Accessibility, Leading = true });
                    _choices.Add(new OptionChoice("Mirror menus", () => Settings.MirrorMenus ? "On" : "Off", _ =>
                    {
                        Settings.MirrorMenus = !Settings.MirrorMenus;
                        _game.ApplySettings();
                    }) { Category = OptionCategory.Accessibility, Leading = true });
                    // Changing the game files reloads everything, so only from the main menu.
                    if (!_inLevel)
                        _choices.Add(new OptionChoice("Game Files", () => _game.Localize("BTN_GAME_FILES"), _ => _game.ShowGameFiles())
                        {
                            Category = OptionCategory.Gameplay,
                            IsButton = true,
                            ButtonIcon = "DOWNLOAD",
                        });
                    _choices.AddRange(ControlChoices.Build(_game._input));
                    return _choices;
                }
            }

            public int ChoicesVersion => ControlChoices.Version;

            public void Save() => Settings.Save();

            public void Revert()
            {
                _game._settings = GameSettings.Load();
                _game.ApplySettings();
            }

            public void Reset()
            {
                var defaults = new GameSettings();
                _game._settings = defaults;
                _game.ApplySettings();
            }
        }
    }
}
