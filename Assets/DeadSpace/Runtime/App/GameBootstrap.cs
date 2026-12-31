using System.Collections;
using DeadSpace.App.Debug;
using DeadSpace.Audio;
using DeadSpace.Core;
using DeadSpace.DataSource;
using DeadSpace.DataSource.FilePicking;
using DeadSpace.Gameplay.Camera;
using DeadSpace.Gameplay.Effects;
using DeadSpace.Gameplay.Encounters;
using DeadSpace.Gameplay.Enemies;
using DeadSpace.Gameplay.Level;
using DeadSpace.Gameplay.Navigation;
using DeadSpace.Gameplay.Player;
using DeadSpace.Gameplay.Weapons;
using DeadSpace.Import;
using DeadSpace.Input;
using DeadSpace.Formats.Ui;
using DeadSpace.UI;
using DeadSpace.UI.Hud;
using DeadSpace.UI.Layouts;
using DeadSpace.UI.Screens;
using DeadSpace.World;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace DeadSpace.App
{
    /// <summary>
    /// Composition root. Lives in the Boot scene: wires up services, makes sure game data is available
    /// (prompting for the APK if needed), then hands over to the game.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public sealed partial class GameBootstrap : MonoBehaviour
    {
        private const float RestartDelay = 4f;
        private const float LevelChangeDelay = 1f;
        private const string LocatorTexture = "textures/texture_fx_aiming_beams.m3g";
        // The pickup card's scanlines (GameObjectPickup::setItem).
        private const string PickupCardScanlines = "textures_uncompressed/texture_hud_pickup_scanlines.m3g";
        // How far from Isaac the marker he is put on for a weapon pickup scene can be.
        private const float CollectSpotRange = 5f;
        private const string BruteDeadEvent = "brute_dead";
        // The screen goes to black over this long before a level change and comes back over it after.
        private const float FadeSeconds = 1f;
        private static readonly string[] ArrivalLiftLevels = { "01_gov_02", "01_gov_03" };
        private const string PlasmaCutterItem = "WEAPON_PLASMA_CUTTER";
        private const string PlasmaSawItem = "WEAPON_PLASMA_SAW";
        // The pickup card's size in the world and its largest size on screen (tuning 0xd7c, 0xd80 at 320 high).
        private const float PickupCardWorldHeight = 0.45f;
        private const float PickupCardMaxScreenFraction = 200f / 320f;
        // An item's card is up while the player is this close to it, whether or not it is what Interact would use
        // (GameObjectPickup::onUpdatePostCamera, aiInRange with tuning 0xd84).
        private const float PickupCardRange = 2f;
        // GameObjectInteractive raises the kinesis marker from its interaction point (Tweaks 0xebc).
        private const float KinesisMarkerLift = 0.5f;
        // Master volume, kept between sessions. The original played at the phone's own volume; full scale on a
        // PC is loud, so it starts at half.
        private const string VolumeKey = "DeadSpace.Volume";
        private const float DefaultVolume = 0.5f;

        [SerializeField] private InputActionAsset controls;
        [SerializeField] private Shader unlitShader;

        private UIDocument _document;
        private GameDataLocator _locator;
        private GameInput _input;
        private GameAssets _assets;
        private SpecularMaps _specular;
        private LevelLoader _levels;
        private LevelIndex _levelIndex;
        private int _levelNumber;
        private PlayerState _carried;
        private SoundPlayer _sounds;
        private ParticleEffects _effects;

        // The running level session, rebuilt on restart.
        private LoadedLevel _level;
        private PlayerController _player;
        private EnemySpawner _enemies;
        private LevelScripting _scripting;
        private EncounterDirector _encounters;
        private bool _changingLevel;
        private HudView _hud;
        private GameFonts _fonts;
        private UiSpriteLibrary _uiSprites;
        private DynamicTextTextures _dynamicText;
        private string _interactKey;
        private IInteractable _focus;
        private bool _inScene;
        private readonly System.Collections.Generic.List<KinesisObject> _kinesisProps = new();
        private readonly System.Collections.Generic.List<Vector2> _kinesisMarkers = new();

        private void Awake()
        {
            // Started only for RecompLauncher's setup step: it has already done its work and Unity is quitting.
            if (LauncherPrepare.Active)
            {
                enabled = false;
                return;
            }
            DontDestroyOnLoad(gameObject);
            // Played with a controller, a phone's screen isn't touched for a long time: keep it on.
            if (Application.isMobilePlatform) Screen.sleepTimeout = SleepTimeout.NeverSleep;
            _document = GetComponent<UIDocument>();
            // Controller button icons for every prompt (<sprite> tags in the UI's text).
            if (!PadIcons.Install(_document.panelSettings)) UnityEngine.Debug.LogWarning("Controller icons unavailable; prompts name the buttons instead.");

            _locator = new GameDataLocator();
            ServiceRegistry.Register(_locator);

            _input = new GameInput(controls);
            ServiceRegistry.Register(_input);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            FrameBudgetProbe.FromCommandLine(gameObject);
#endif
            ZeroGFlashProbe.AttachIfRequested(gameObject);
        }

        private void Start()
        {
            if (LauncherPrepare.Active) return;
            UseLauncherGameFile();
            if (_locator.ValidateSaved().IsValid)
                OnGameDataReady();
            else
                ShowApkSetup();
        }

        /// <summary>
        /// A launcher (RecompLauncher's recomplauncher.json) starts the game with --game and the player's .apk or .ipa:
        /// that file is used, and remembered, as if picked in Game Files. One it can't use leaves the saved choice.
        /// </summary>
        private void UseLauncherGameFile()
        {
            var path = LauncherGameFile(System.Environment.GetCommandLineArgs());
            if (path == null) return;
            // A folder: the copy RecompLauncher's setup step kept there (LauncherPrepare).
            if (System.IO.Directory.Exists(path)) path = LauncherPrepare.KeptCopy(path) ?? path;
            var result = _locator.TryUseGameFile(path);
            if (!result.IsValid) UnityEngine.Debug.LogWarning($"[Launcher] --game {path}: {result.Message}");
        }

        /// <summary>The path after --game (or --game=path), or null.</summary>
        public static string LauncherGameFile(string[] args)
        {
            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                if ((arg == "--game" || arg == "-game") && i + 1 < args.Length) return args[i + 1];
                if (arg.StartsWith("--game=", System.StringComparison.Ordinal)) return arg.Substring("--game=".Length);
            }
            return null;
        }

        private void OnPickupRefused(Pickup item) => _hud?.PulsePickupCard();

        private TouchControls _touch;

        private void OnInputDeviceChanged(ControlDevice device)
        {
            _hud?.OnDeviceChanged();
            OnFocusChanged(_focus);
            RefreshHelp();
        }

        private void OnDestroy()
        {
            // Release the generated audio before the scripting domain goes away: streamed clips call back into
            // managed code, and the audio engine must not keep them past the end of play mode.
            if (_sounds != null) _sounds.StopAll();
            Pickup.AnyRefused -= OnPickupRefused;
            DeadSpace.Gameplay.DlcModules.Changed -= OnDlcChanged;
            _achievements?.Detach();
            _uiSprites?.Dispose();
            _dynamicText?.Dispose();
            _fonts?.Dispose();
            _assets?.Dispose();
            _specular?.Dispose();
            ServiceRegistry.Clear();
        }

        /// <summary>
        /// Options > Graphics > Overrides folder: makes the folder beside the game, writes its README (every texture
        /// with the name its replacement takes) and opens it.
        /// </summary>
        private void OpenOverridesFolder()
        {
            var folder = TextureOverrides.DefaultFolder;
            try
            {
                TextureOverrideGuide.Write(folder, _assets);
            }
            catch (System.Exception e)
            {
                UnityEngine.Debug.LogWarning($"[TextureOverrides] README not written: {e.Message}");
            }
            Application.OpenURL(new System.Uri(folder).AbsoluteUri);
        }

        private System.Collections.IEnumerator ExportOriginalTextures(IGameFileSystem files)
        {
            var folder = TextureOverrides.DefaultFolder;
            yield return OriginalTextureExport.Run(files, folder);
            if (_assets == null || _gameFiles != files) yield break;
            try
            {
                if (!System.IO.File.Exists(System.IO.Path.Combine(folder, TextureOverrideGuide.ReadmeName)))
                    TextureOverrideGuide.Write(folder, _assets);
            }
            catch (System.Exception e)
            {
                UnityEngine.Debug.LogWarning($"[TextureOverrides] README not written: {e.Message}");
            }
        }

        private void ShowApkSetup()
        {
            var screen = new GameFilesScreen(_locator, FilePicker.CreateForPlatform(), OnGameDataReady);
            SetScreen(screen.Root);
        }

        private void OnGameDataReady()
        {
            _document.rootVisualElement.Clear();

            var files = _locator.Open();
            _gameFiles = files;
            // The window shows the given release's own icon from here on (the exe keeps the port's).
            WindowIcon.Apply(files);
            ServiceRegistry.Register(files);
            // The iPad's HD art, when it was given and chosen (Textures: iPad HD).
            DisplayOptions.IpadHdAvailable = () => files is LayeredFileSystem { HasHd: true };
            if (files is LayeredFileSystem layered) layered.UseHd = layered.HasHd && GameSettings.Load().IpadHd;
            NoteLoadedTextures(GameSettings.Load(), files is LayeredFileSystem { UseHd: true });
            // Content only the iOS release has is there only when the player gave it.
            StoreModel.RifleAvailable = () => files.Exists(WeaponCatalog.PulseRifle.ModelFile);
            DeadSpace.Gameplay.DlcModules.Changed += OnDlcChanged;

            _assets = new GameAssets(files, unlitShader);
            _assets.SetLocale(GameSettings.Load().Language);
            _loadedLanguage = _assets.Locale;
            DeadSpace.UI.PortText.Locale = _assets.Locale;
            if (files is LayeredFileSystem { UseHd: true })
            {
                _specular = new SpecularMaps(files, _assets.Textures);
                _assets.Materials.Specular = _specular;
            }
            // The Textures option, read before anything is loaded (it holds for the session).
            _assets.Textures.UpscaleFactor = TextureUpscaleOverride ?? GameSettings.Load().TextureUpscale;
            if (_assets.Textures.UpscaleFactor > 1)
            {
                var upscale = Resources.Load<Shader>("DeadSpaceUpscale");
                if (upscale != null) _assets.Textures.UpscaleMaterial = new Material(upscale) { name = "texture upscale" };
                else UnityEngine.Debug.LogWarning("[GameBootstrap] Upscale shader missing; textures stay at their own size.");
            }
            // Texture overrides: the TextureOverrides folder's images over the game's own (read once a load).
            var overrides = GameSettings.Load().TextureOverrides ? new TextureOverrides(TextureOverrides.DefaultFolder) : null;
            _assets.Textures.Overrides = overrides;
            DisplayOptions.OpenOverridesFolder = OpenOverridesFolder;
            // Every texture of this data as a named PNG to copy from (TextureOverrides/Original Textures), with the
            // folder's README: in the background, once per set of game data.
            // Not on a phone, whose storage and battery it would use for files few would copy from there.
            if (!Application.isMobilePlatform) StartCoroutine(ExportOriginalTextures(files));
            ServiceRegistry.Register(_assets);

            _levels = new LevelLoader(files, _assets.Models, _assets.Meshes, _assets.Materials);
            _levelIndex = new LevelIndex(files.ReadAllBytes(LevelIndex.Path));
            LoadSurvivalMaps(files);

            _sounds = new GameObject("Sounds").AddComponent<SoundPlayer>();
            _sounds.transform.SetParent(transform, worldPositionStays: false);
            _sounds.Initialize(_assets.Audio);
            AudioListener.volume = DeadSpace.Core.Prefs.GetFloat(VolumeKey, DefaultVolume);
            ServiceRegistry.Register(_sounds);

            _effects = new GameObject("Effects").AddComponent<ParticleEffects>();
            _effects.transform.SetParent(transform, worldPositionStays: false);
            _effects.Initialize(_assets);

            // The HUD is drawn with the game's own layouts, UI art and fonts.
            _fonts = new GameFonts(files) { WideText = _assets.WideText };
            _uiSprites = new UiSpriteLibrary(files, _assets.Models) { Upscale = _assets.Textures.UpscaleUi, Overrides = overrides };
            _dynamicText = new DynamicTextTextures(files, _fonts, Localize, _document.panelSettings.themeStyleSheet);
            var layouts = new LayoutContext(new LayoutDocument(files.ReadAllBytes(LayoutDocument.Path)), _uiSprites, _fonts, Localize);
            _hud = new HudView(layouts, new TutorialPrompts(_input.BindingText), () => _input.CurrentDevice, _document.panelSettings.themeStyleSheet,
                _assets.Textures.GetFile(PickupCardScanlines));
            _document.rootVisualElement.Add(_hud.Root);
            _document.rootVisualElement.Add(_hud.SubtitleRoot);
            Pickup.AnyRefused += OnPickupRefused;
            // Spoken lines (SubtitleData, Hud::startSubtitle): any sound event with a track starts it.
            _subtitles = new Subtitles(files.Exists(Subtitles.Path) ? files.ReadAllBytes(Subtitles.Path) : null, Localize,
                _hud.WrapSubtitle, _hud.ShowSubtitle, _hud.HideSubtitle) { Enabled = _settings == null || _settings.Subtitles };
            _sounds.Started += (name, seconds, handle) =>
            {
                if (_subtitles.HasTrack(name)) _subtitles.OnSound(name, seconds);
            };
            _layouts = layouts;
            _titles = new LayoutOverlay(layouts, _document.rootVisualElement, IntroCinematic.TitlesLayout, Color.clear);
            _achievements = new Achievements(files.ReadAllBytes(Achievements.ListPath), files.ReadAllBytes(Achievements.WallpaperPath))
            {
                PlayerGrappled = () => _grapple != null && _grapple.IsActive,
            };
            _achievements.Completed += entry => _hud.ShowAchievement(entry.TitleKey, entry.SmallIcon);
            var store = new StoreModel(() => _player)
            {
                Spent = credits =>
                {
                    _achievements.CreditsSpent(credits);
                    _boughtAtTerminal = true;
                },
                SuitBought = OnSuitBought,
            };
            _storeScreen = new StoreScreen(layouts, _document.rootVisualElement, store);
            var bench = new BenchModel(() => _player);
            _benchScreen = new BenchScreen(layouts, _document.rootVisualElement, bench);
            bench.Bought = () =>
            {
                _boughtAtTerminal = true;
                if (_benchScreen.AllBought(bench.EveryGrid())) _achievements?.EverythingUpgraded();
            };
            var rigModel = new RigModel(() => _player,
                () => !InSurvival && _checkpoint != null && _checkpoint.IsFor(_levelNumber),
                RestartFromMenu, () => SwitchMenu(_gameOptions), ShowGameHelp, QuitFromMenu);
            _rigScreen = new RigScreen(layouts, _document.rootVisualElement, rigModel);
            _touchRig = _hud.CreateTouchRig(rigModel);
            _touchRig.CanUseLocator = () => _player != null && _player.CanUseLocator;
            _touchRig.Sound += id => _sounds?.Play2D(id);
            _touchRig.MarkerTapped += () => _input.Touch.LocatorPressed = true;
            _touchRig.PauseTapped += () =>
            {
                if (_menu != null || _player == null || !_player.CanEnterRig) return;
                _touchRig.Close();
                _rigScreen.WeaponsShown = false;
                OpenMenu(_rigScreen);
            };
            _touchRig.ResumeTapped += () => _menu?.Close();
            _touchRig.RigFromPauseTapped += () => _menu?.Close();
            // The list's own RIG button does the same: with the touch pause list up, back to play with the RIG open.
            _rigScreen.RigChosen += () =>
            {
                var paused = !_rigScreen.WeaponsShown;
                _rigScreen.Close();
                if (paused && _input.CurrentDevice == ControlDevice.Touch) _touchRig?.Open();
            };
            // The RIG menu's Help: the front end's help page over the paused game, back to the RIG menu.
            _gameHelp = new TextScreen(layouts, _document.rootVisualElement, "UI_HELP_PAUSE", "UI_HELP");
            _gameHelp.Root.style.backgroundColor = new Color(0f, 0f, 0f, 0.6f);
            _gameHelp.BackChosen += () => SwitchMenu(_rigScreen);
            _gameHelp.Closed += OnMenuClosed;
            // The RIG menu's Options, with the brightness slider; OK or Back goes back to the RIG menu.
            _gameOptions = new OptionsScreen(layouts, _document.rootVisualElement, new OptionsModel(this), OptionsScreen.InGameLayout);
            _gameOptions.Left += () => SwitchMenu(_rigScreen);
            _gameOptions.Closed += OnMenuClosed;
            _storeScreen.Closed += OnMenuClosed;
            _benchScreen.Closed += OnMenuClosed;
            _rigScreen.Closed += OnMenuClosed;
            _deathScreen = new DeathScreen(layouts, _document.rootVisualElement);
            _deathScreen.ContinueChosen += () =>
            {
                _deathScreen.Close();
                RestartFromCheckpoint(0f);
            };
            _deathScreen.QuitChosen += () =>
            {
                _deathScreen.Close();
                if (!_changingLevel) StartCoroutine(QuitToMainMenu());
            };
            _deathScreen.Closed += OnMenuClosed;
            _promptScreen = new PromptScreen(layouts, _document.rootVisualElement);
            _promptScreen.Closed += OnMenuClosed;
            var tips = new LoadingTips(new TutorialPrompts(_input.BindingText), Localize);
            _loading = new LoadingScreen(layouts, _document.rootVisualElement, tips.Text, tips.Next, () => _input.CurrentDevice,
                LoaderBrowseHint, LoaderContinueHint, () => _touch != null ? _touch.Gesture : default);
            _input.DeviceChanged += OnInputDeviceChanged;
            MenuScreen.ConfirmKeys = yes => _input == null ? null
                : _input.CurrentDevice == ControlDevice.Touch ? string.Empty
                : _input.CurrentDevice != ControlDevice.Gamepad ? null
                : _input.PadLabel(yes ? "<Gamepad>/buttonSouth" : "<Gamepad>/buttonEast");
            MenuScreen.TouchGesture = () => _touch != null ? _touch.Gesture : default;
            ServiceRegistry.Register(_effects);
            _touch = gameObject.AddComponent<TouchControls>();
            _touch.Initialize(_input);
            gameObject.AddComponent<Rumble>().Initialize(_input);
            _touch.CanRaise = () => _player != null && _player.CanRaiseWeapon;
            _touch.HoldsFire = () => _player != null && _player.HoldsFire;
            _touch.HoldingKinesis = () => _player != null && _player.HoldingKinesis;
            _touch.Grappled = () => _player != null && _player.IsGrappled;
            _touch.GrappleSwipeDegrees = () =>
                _grapple != null && _grapple.IsActive && _grapple.Prompt == GrapplePrompt.Swipe && _grapple.Enemy != null
                    ? _grapple.Enemy.SwipeAngle * Mathf.Rad2Deg
                    : (float?)null;
            _touch.Struggling = IsStruggling;
            _touch.StruggleTouch = OnStruggleTouch;
            _touch.CanStomp = () => StompInReach(out _);
            _touch.CanSlash = () => CutInReach(out _);
            _input.KinesisHolding = () => _player != null && _player.HoldingKinesis;
            // The RIG buttons first: a tap on one is never also a tap on what lies under it.
            if (_touchRig != null) _touch.AddSource(_touchRig);
            _touch.AddSource(this);

            BuildFrontEnd(layouts);
            StartCoroutine(Startup());
        }

        private void StartLevel()
        {
            _hud.Root.style.display = DisplayStyle.Flex;
            _setupLaps.Restart(); _setupLog.Clear();
            var entry = _survivalEntry ?? _testMap ?? _levelIndex.Levels[_levelNumber];
            UnityEngine.Debug.Log(InSurvival
                ? $"[GameBootstrap] Survival ({_survivalMode}): {entry.Id}"
                : InTestMap ? $"[GameBootstrap] Test map: {entry.Id}"
                : $"[GameBootstrap] Level {_levelNumber + 1}/{_levelIndex.Levels.Count}: {entry.Id} (chapter {entry.Chapter})");
            _level = _builtLevel ?? _levels.Load(entry.SceneFile);
            _builtLevel = null;
            // MusicManager::startLevel: the level's own music (level_index DefaultMusicCue) until a zone or script
            // plays something else.
            _sounds.SetLevelMusic(entry.MusicCue);
            ApplyDynamicText(_level);
            _level.Root.AddComponent<Gameplay.Effects.LensFlares>()
                .Initialize(_level.Root.transform, _uiSprites.Get, unlitShader, Gameplay.GameLayers.EnemyObstacleMask);
            _level.Root.AddComponent<Gameplay.Level.SectorCulling>().Initialize(_level.Root.transform);
            SetupLap("level");
            _player = SpawnPlayer(_level);
            _player.Health.Died += OnPlayerDied;
            var checkpoint = PendingCheckpointFor(_levelNumber);
            var startingState = checkpoint != null ? PlayerState.FromData(checkpoint.Player) : _carried;
            startingState?.ApplyTo(_player);
            ArmPlayer(developmentStart: _levelNumber > 0 && startingState == null);
            SetupLap("player");
            WatchForAchievements(_player);
            WatchForTutorials(_player);

            ApplySettings();
            if (!InSurvival && !InTestMap) SaveProgress();
            SetupLap("settings+save");

            _scripting = new GameObject("Level Scripting").AddComponent<LevelScripting>();
            var restoring = PendingCheckpointFor(_levelNumber) != null;
            if (restoring) _playIntro = false;
            PrepareCheckpoint(_scripting);
            _scripting.Effects = _effects;
            _scripting.ObjectsTexture = entry.ObjectsTexture;
            _scripting.Initialize(_level, _assets, _sounds, _input, _player, _player.Inventory);
            SetupLap("scripting");
            // A new game opens with the flight past the Sprawl.
            _scripting.PlayIntro = _levelNumber == 0 && _playIntro;
            _playIntro = false; // a restart after dying doesn't play it again
            _scripting.IntroStarted += OnIntroStarted;
            _scripting.LevelCompleted += OnLevelCompleted;
            _scripting.TutorialTriggered += OnTutorialTriggered;
            _scripting.Interaction.FocusChanged += OnFocusChanged;
            // A is both Use and the zero-G jump on a pad: Use wins while there is something to use.
            var interaction = _scripting.Interaction;
            var swarmHold = _player.GetComponent<PlayerSwarm>();
            var weightless = _player.GetComponent<PlayerZeroG>();
            _input.UseInReach = () => (interaction != null && interaction.WantsUse) || (swarmHold != null && swarmHold.AttachedCount > 0);
            _input.InZeroG = () => weightless != null && weightless.Active;
            _scripting.Objectives.Changed += OnObjectiveChanged;
            _scripting.ItemCollected += OnItemCollected;
            _scripting.TerminalUsed += OnTerminalUsed;
            _scripting.NodeLockRequested += OnNodeLockRequested;
            _inScene = false;
            _player.SequenceStarted += clip => { if (IsaacRig.Clips.IsWeaponCollect(clip)) _inScene = true; };
            _player.SequenceEnded += clip => { if (IsaacRig.Clips.IsWeaponCollect(clip)) _inScene = false; };

            var paths = PathGraph.Build(_level);
            foreach (var lift in DeadSpace.Gameplay.Level.Lift.All) lift.CarryPathNodes(paths);
            SetupLap("paths");
            var objectives = _scripting.Objectives;
            var locator = _player.gameObject.AddComponent<PlayerLocator>();
            locator.Initialize(_input, _player, paths, _sounds,
                () => objectives.CurrentTarget,
                _assets.Materials.GetEffect(_assets.Textures.GetFile(LocatorTexture), DeadSpace.Formats.M3g.M3gBlending.AlphaAdd));
            locator.Used += () => _tutorialDone |= TutorialActions.LocatorUsed;
            var factory = new EnemyFactory(_assets, paths, _player.Health, _sounds)
            {
                // GameObjectSlasher::canGrapple: no grabs in the first level.
                SlasherGrapples = entry.Id != "01_gov_01",
                Effects = _effects,
                ObjectsTexture = entry.ObjectsTexture,
            };
            // What enemies leave behind as they die (GameObjectNecromorph::onDeath).
            factory.EnemyDied += (source, position) =>
            {
                if (_scripting == null) return;
                _scripting.DropLoot(source, position);
                // The brute levels' music zones (03_water_01, 06_titan_01 locator_audio_cue "brute") stop on
                // "brute_dead", which nothing in the original sends, so its fight music came back every time Isaac
                // walked into the room again. The brute's death sends it.
                if (source == LootSource.Brute || source == LootSource.BruteUber) _scripting.Events.Send(BruteDeadEvent);
            };
            _enemies = new GameObject("Enemies").AddComponent<EnemySpawner>();
            _enemies.Initialize(_level, factory, _player.transform, _scripting.Events);
            SetupLap("locator+enemies");
            // The swarm creature Isaac throws down and stomps when he tears the last off.
            var swarmGrip = _player.GetComponent<PlayerSwarm>();
            if (swarmGrip != null) swarmGrip.MakeGrabProp = factory.SpawnSwarmProp;
            _enemies.gameObject.AddComponent<DimLighting>();
            // The brightness setting over the level (made with the world, GameWorld::setBrightness).
            var brightness = new GameObject("Brightness").AddComponent<BrightnessOverlay>();
            brightness.transform.SetParent(_enemies.transform, false);
            brightness.Initialize(unlitShader);

            _encounters = new GameObject("Encounters").AddComponent<EncounterDirector>();
            _encounters.Initialize(_level, _scripting, _enemies, _sounds, _player);
            SetupLap("encounters");
            SetUpBoss(_level, factory);
            SetupLap("boss");
            _scripting.Fog.Initialize(_player.transform, TramRide.IsTramLevel(_level.Root.transform), boss: _boss != null);
            var view = Camera.main != null ? Camera.main.GetComponent<ThirdPersonCamera>() : null;
            if (view != null) view.DefaultFieldOfView = _boss != null ? 60f : 50f;
            // The tram rides between sectors: the tunnel runs by while the waves come aboard.
            if (TramRide.IsTramLevel(_level.Root.transform))
            {
                var ride = new GameObject("Tram Ride").AddComponent<TramRide>();
                ride.transform.SetParent(_encounters.transform, worldPositionStays: false);
                var enemies = _enemies;
                ride.Initialize(_assets, _encounters, () => enemies != null && enemies.AnyAlive);
                ride.Finished += OnLevelCompleted;
            }
            _player.WeaponChanged += () =>
            {
                var weapon = _player.Arsenal.Current;
                if (weapon != null) _hud.ShowWeapon(_player.Arsenal.CurrentSlot, weapon.AmmoInClip + weapon.ReserveAmmo);
            };
            // WeaponPlasmaCutter::onPostHitEvent: a shot turned the wrong way for a power box.
            PowerBox.CutterRefused = () =>
            {
                _hud.FlashCrosshair();
                // On touch, the original's own words: tilt the device (TUTORIAL_ALT_FIRE_*).
                if (_input.CurrentDevice == ControlDevice.Touch)
                    _hud.ShowTutorial("TUTORIAL_ROTATE", "TUTORIAL_ALT_FIRE_TITLE", "TUTORIAL_ALT_FIRE_TEXT", 0f);
                else _hud.ShowTutorial("TUTORIAL_ROTATE", "TUTORIAL_ALT_FIRE_PC_TITLE", "TUTORIAL_ALT_FIRE_PC_TEXT", 0f);
            };
            _grapple = _player.GetComponent<PlayerGrapple>();
            _swarm = _player.GetComponent<PlayerSwarm>();
            _zeroG = _player.GetComponent<PlayerZeroG>();
            if (_zeroG != null)
            {
                _zeroG.JumpFailed += _hud.FlashCrosshair;
                _zeroG.Jumped += () => _tutorialDone |= TutorialActions.Jumped;
                // MusicManager::enterZeroG / exitZeroG.
                _zeroG.ActiveChanged += weightless =>
                {
                    if (weightless) _sounds.StartOverrideMusic(ZeroGMusic);
                    else _sounds.EndOverrideMusic();
                };
            }
            _stompBoxes = FindObjectsByType<StompBox>(FindObjectsInactive.Exclude);
            SetupLap("misc");

            // These levels open with the player riding up in the lift that ended the last one
            // (GameObjectLift::initPostLevel); it is out of service once it arrives. Back at a checkpoint it has
            // long arrived.
            if (System.Array.IndexOf(ArrivalLiftLevels, entry.Id) >= 0)
                foreach (var lift in _scripting.Lifts)
                    if (lift.Carries(_player.transform))
                    {
                        if (restoring) lift.SettleAtNextStop();
                        else lift.ArriveAtNextStop();
                    }
            ApplyCheckpoint();
            SetupLap("checkpoint");

            SetUpSurvival();
            SetupLap("survival");
            UnityEngine.Debug.Log("[GameBootstrap] Setup: " + _setupLog);
        }

        private readonly System.Diagnostics.Stopwatch _setupLaps = new();
        private readonly System.Text.StringBuilder _setupLog = new();
        private void SetupLap(string part)
        {
            _setupLog.Append(part).Append(' ').Append(_setupLaps.ElapsedMilliseconds).Append(" ms, ");
            _setupLaps.Restart();
        }

        private LayoutContext _layouts;
        private LayoutOverlay _titles;
        private bool _playIntro;

        /// <summary>The opening plays with the HUD away and its titles over the picture; Pause skips it.</summary>
        private void OnIntroStarted(IntroCinematic intro)
        {
            _inScene = true;
            _sounds.HoldMusic(true);
            _hud.Root.style.display = DisplayStyle.None;
            if (_titles.View != null)
                foreach (var entity in _titles.View.Layout.Entities)
                    if (!string.IsNullOrEmpty(entity.Name)) _titles.SetEntityAlpha(entity.Name, 0f);
            _titles.Show(true);
            intro.TitleChanged += _titles.SetEntityAlpha;
            intro.Finished += () =>
            {
                _titles.Show(false);
                _sounds.HoldMusic(false);
                _hud.Root.style.display = DisplayStyle.Flex;
                _inScene = false;
                // The first objective came up under the opening: announce it now it can be seen.
                if (_scripting != null) _hud.SetObjective(_scripting.Objectives.CurrentTitle);
            };
        }

        private Achievements _achievements;

        /// <summary>What the player did since the last frame, for the touch tutorials that wait for it.</summary>
        private TutorialActions _tutorialDone;

        /// <summary>The actions the touch tutorials wait for (GameObjectPlayable's tutorial flags).</summary>
        private void WatchForTutorials(PlayerController player)
        {
            foreach (var weapon in player.Arsenal.Weapons)
            {
                if (weapon == null) continue;
                weapon.Fired += () => _tutorialDone |= TutorialActions.Fired;
                weapon.AltModeChanged += () => _tutorialDone |= TutorialActions.AltFired;
            }
            player.QuickTurned += () => _tutorialDone |= TutorialActions.QuickTurned;
            var stasis = player.GetComponent<PlayerStasis>();
            if (stasis != null) stasis.Fired += () => _tutorialDone |= TutorialActions.Stasis;
            var kinesis = player.GetComponent<PlayerKinesis>();
            if (kinesis != null) kinesis.Released += (_, _) =>
            {
                _tutorialDone |= TutorialActions.Kinesis;
                // Tutorial flag 4 stays set (it is saved with the player): a kinesis tutorial reached later closes at once.
                if (_save != null) _save.KinesisUsed = true;
                else _kinesisUsed = true;
                _hud.RememberedTutorialActions |= TutorialActions.Kinesis;
            };
            _hud.RememberedTutorialActions = (_save != null ? _save.KinesisUsed : _kinesisUsed)
                ? TutorialActions.Kinesis
                : TutorialActions.None;
        }

        // Without a profile (Chapter Select, a boot straight into a level) the flags last the session.
        private bool _kinesisUsed, _nodeTutorialSeen;

        /// <summary>
        /// GameObjectPlayable::pickup: the first power node picked up (not in Survival) brings up its tutorial for 5 s,
        /// once (tutorial flag 0x8000).
        /// </summary>
        private void ShowNodeTutorial()
        {
            if (InSurvival || (_save != null ? _save.NodeTutorialSeen : _nodeTutorialSeen)) return;
            if (_save != null) _save.NodeTutorialSeen = true;
            else _nodeTutorialSeen = true;
            _hud.ShowTutorial("TUTORIAL_NODE", "TUTORIAL_NODE_TITLE", "TUTORIAL_NODE_TEXT", 5f, "HUD_TUTORIAL_SLIDE_TEXT_MAIN");
        }

        /// <summary>What Isaac carries and wears counts towards achievements (finding the Peng and every weapon, the best suit).</summary>
        private void WatchForAchievements(PlayerController player)
        {
            if (_achievements == null) return;
            var inventory = player.Inventory;
            void Items()
            {
                var everyWeapon = true;
                // The story's four guns; the iOS add-on rifle isn't one of them.
                foreach (var definition in WeaponCatalog.All) everyWeapon &= definition.IosOnly || inventory.Has(definition.ItemType);
                _achievements.ItemsChanged(inventory.Has("PENG"), everyWeapon);
            }
            inventory.Changed += Items;
            Items();
            if (player.Outfit != null) player.Outfit.SuitChanged += suit => _achievements.SuitWorn(suit, PlayerOutfit.SuitCount);
            // SaveGame::setNonPlasmaCutterUsed: firing the ripper, line gun or corer anywhere in the game rules out
            // KILL_BOSS_PLASMA_CUTTER (the saw, stomp, stasis and kinesis don't count).
            // One slot per weapon kind: the iOS release's pulse rifle has none without its data.
            foreach (var weapon in player.Arsenal.Weapons)
                if (weapon != null && weapon.Definition.Kind != WeaponKind.PlasmaCutter)
                    weapon.Fired += () => { if (_save != null) _save.NonPlasmaCutterUsed = true; };
        }

        private StoreScreen _storeScreen;
        private BenchScreen _benchScreen;
        private RigScreen _rigScreen;
        private PromptScreen _promptScreen;
        private LoadingScreen _loading;
        private LoadedLevel _builtLevel;
        // Work done per frame while a level's scene is built under the loading screen.
        private const float LoadSliceSeconds = 0.02f;

        /// <summary>The loading screen's line for paging through hints ("Swipe left or right for more hints").</summary>
        private string LoaderBrowseHint(ControlDevice device) => device switch
        {
            ControlDevice.Gamepad => $"Press {_input.PadLabel("<Gamepad>/dpad/left")} or {_input.PadLabel("<Gamepad>/dpad/right")} for more hints",
            ControlDevice.KeyboardMouse => "Press <b>A</b> or <b>D</b>, or click the arrows, for more hints",
            _ => Localize(LoadingTips.SwipeHintId),
        };

        /// <summary>The loading screen's "Tap to continue", for the device in use.</summary>
        private string LoaderContinueHint(ControlDevice device) => device switch
        {
            ControlDevice.Gamepad => $"Press {_input.PadLabel("<Gamepad>/buttonSouth")} to continue",
            ControlDevice.KeyboardMouse => "Press <b>Enter</b> or click to continue",
            _ => Localize(LoadingTips.TapToContinueId),
        };

        /// <summary>
        /// On the loading screen the pointer is free while the keyboard and mouse are in use, so its arrows can be
        /// clicked, and hidden away otherwise. Setting up the level's camera captures it, so this runs each frame
        /// the screen waits; play captures it again when the screen closes.
        /// </summary>
        private void LoaderCursor()
        {
            var free = _input.CurrentDevice == ControlDevice.KeyboardMouse;
            var mode = free ? CursorLockMode.None : CursorLockMode.Locked;
            if (UnityEngine.Cursor.lockState != mode) UnityEngine.Cursor.lockState = mode;
            UnityEngine.Cursor.visible = free;
        }

        /// <summary>
        /// Application::loadLevel with LayerLoadingWait: the loading screen comes up (and is drawn) before the level is
        /// built, then waits, the game held still, until the player goes on.
        /// </summary>
        private IEnumerator LoadBehindLoadingScreen(System.Action load)
        {
            if (_loading == null)
            {
                load();
                yield break;
            }
            var timer = System.Diagnostics.Stopwatch.StartNew();
            _input.SetMenuMode(true);
            LoaderCursor();
            _loading.Show();
            _loading.Tick(_input);
            yield return null;
            // Isaac's files first (read once a session), a file a frame.
            foreach (var _ in PlayerFactory.Prewarm(_assets))
            {
                _loading.Tick(_input);
                yield return null;
            }
            // The level's scene is built a slice a frame under the turning loader, then set up in one go.
            var entry = _survivalEntry ?? _testMap ?? _levelIndex.Levels[_levelNumber];
            var building = _levels.LoadGradually(entry.SceneFile, LoadSliceSeconds, level => _builtLevel = level);
            while (building.MoveNext())
            {
                _loading.Tick(_input);
                yield return building.Current;
            }
            // The enemies this level can bring in, so the first of each kind doesn't stall the game as it appears.
            if (_builtLevel != null)
            {
                var (models, textures) = DeadSpace.Gameplay.Enemies.EnemyPrewarm.FilesFor(_builtLevel, entry.ObjectsTexture);
                foreach (var _ in DeadSpace.Gameplay.Enemies.EnemyPrewarm.Prewarm(_assets, models, textures))
                {
                    _loading.Tick(_input);
                    yield return null;
                }
            }
            var built = timer.ElapsedMilliseconds;
            load();
            UnityEngine.Debug.Log($"[GameBootstrap] {entry.Id}: scene built over {built} ms, set up in {timer.ElapsedMilliseconds - built} ms");
            Time.timeScale = 0f;
            AudioListener.pause = true;
            _input.SetMenuMode(true);
            _loading.Root.BringToFront();
            _loading.MarkLoaded();
            while (_loading.IsOpen)
            {
                LoaderCursor();
                _loading.Tick(_input);
                yield return null;
            }
            Time.timeScale = 1f;
            AudioListener.pause = false;
            _input.SetMenuMode(false);
            UnityEngine.Cursor.lockState = CursorLockMode.Locked;
            UnityEngine.Cursor.visible = false;
        }
        private MenuScreen _menu;
        private ShopTerminal _terminal;
        // A terminal that finished opening while another menu was up.
        private ShopTerminal _pendingTerminal;

        /// <summary>
        /// A store or bench screen opens over the game (GameObjectPlayable::enterStore / enterBench): play pauses,
        /// the controls drive the menu and the pointer is free until it closes.
        /// </summary>
        private void OnTerminalUsed(ShopTerminal terminal)
        {
            if (_player == null || _player.Health.IsDead)
            {
                terminal.Leave();
                return;
            }
            // Paused (the RIG menu) as the terminal opened: its screen opens once that menu is closed, rather than
            // never, leaving him frozen at it.
            if (_menu != null)
            {
                _pendingTerminal = terminal;
                return;
            }
            _terminal = terminal;
            OpenMenu(terminal.Type == ShopTerminal.Kind.Store ? _storeScreen : _benchScreen);
        }

        /// <summary>
        /// A power node room's sign (GameObjectPowerNodeLock::onOpen): with a node to spend, it asks whether to;
        /// without, it says one is needed.
        /// </summary>
        private void OnNodeLockRequested(PowerNodeLock nodeLock)
        {
            if (_menu != null || _player == null || _player.Health.IsDead) return;
            OpenMenu(_promptScreen);
            if (nodeLock.CanAfford) _promptScreen.Ask("NODE_SPEND", () => nodeLock.Unlock());
            else _promptScreen.Tell("NODE_NONE");
        }

        private void OpenMenu(MenuScreen menu, bool pauseWorld = true)
        {
            _menu = menu;
            _input.SetMenuMode(true);
            Time.timeScale = pauseWorld ? 0f : 1f;
            AudioListener.pause = pauseWorld;
            UnityEngine.Cursor.lockState = CursorLockMode.None;
            UnityEngine.Cursor.visible = true;
            _hud.HidePrompts();
            menu.Open();
        }

        /// <summary>The RIG menu's restart choices use separate chapter and checkpoint snapshots.</summary>
        private void RestartFromMenu(bool checkpoint)
        {
            if (_changingLevel) return;
            _menu?.Close();
            if (checkpoint) RestartFromCheckpoint(0f);
            else
            {
                _pendingCheckpoint = null;
                StartCoroutine(ChangeLevel(_levelNumber, 0f));
            }
        }

        private void QuitFromMenu()
        {
            _menu?.Close();
            if (!_changingLevel) StartCoroutine(QuitToMainMenu());
        }

        /// <summary>
        /// A new suit from the store: its screen goes, Isaac walks into the store and out in the suit, and the
        /// screen comes back (Store states 7-10).
        /// </summary>
        private void OnSuitBought(int level)
        {
            var terminal = _terminal;
            var player = _player;
            if (terminal == null || player == null)
            {
                player?.Outfit?.Wear(level);
                return;
            }
            _suitScene = true;
            _menu?.Close();
            // GameObjectPlayable state 0x18 (exitRigUpgrade): the new suit, and health topped up to the most.
            terminal.PlaySuitScene(() =>
            {
                player.Outfit?.Wear(level);
                player.Health.SetHealth(player.Health.MaxHealth);
            }, () =>
            {
                _suitScene = false;
                if (_player != player || _menu != null) return;
                _terminal = terminal;
                OpenMenu(_storeScreen);
            });
        }

        private bool _suitScene;

        /// <summary>Closes the open menu and opens another in its place, play staying paused.</summary>
        private void SwitchMenu(MenuScreen next)
        {
            if (_menu == null || _menu == next || _switchingMenu) return;
            StartCoroutine(SwitchMenuAfterClose(_menu, next));
        }

        private IEnumerator SwitchMenuAfterClose(MenuScreen outgoing, MenuScreen next)
        {
            _switchingMenu = true;
            outgoing.Close();
            while (_menu == outgoing && outgoing.IsVisible) yield return null;
            _switchingMenu = false;
            if (_menu == outgoing) OpenMenu(next);
        }

        private bool _switchingMenu;
        private OptionsScreen _gameOptions;
        private TextScreen _gameHelp;

        private void ShowGameHelp()
        {
            SwitchMenu(_gameHelp);
            _gameHelp.SetText(HelpText());
        }

        private void OnMenuClosed()
        {
            if (_switchingMenu) return;
            _menu = null;
            if (!_suitScene)
            {
                _terminal?.Leave();
                // Store::stateTransition 6 / Bench 9: leaving after spending there is a checkpoint.
                if (_terminal != null && _boughtAtTerminal) _checkpointDue = true;
                _boughtAtTerminal = false;
            }
            _terminal = null;
            Time.timeScale = 1f;
            AudioListener.pause = false;
            _input.SetMenuMode(false);
            UnityEngine.Cursor.lockState = CursorLockMode.Locked;
            UnityEngine.Cursor.visible = false;
            var pending = _pendingTerminal;
            _pendingTerminal = null;
            if (pending != null && pending.IsInUse) OnTerminalUsed(pending);
        }

        /// <summary>
        /// During play the mouse stays captured. Closing a menu locks it, but the lock can be lost after that (the
        /// editor lets it go on Escape, a click still held as the menu closes keeps it free): take it back once the
        /// window has focus and no mouse button is down.
        /// </summary>
        private void KeepCursorLocked()
        {
            if (UnityEngine.Cursor.lockState == CursorLockMode.Locked || !Application.isFocused || _input.CurrentDevice == ControlDevice.Touch) return;
            var mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse != null && (mouse.leftButton.isPressed || mouse.rightButton.isPressed)) return;
            UnityEngine.Cursor.lockState = CursorLockMode.Locked;
            UnityEngine.Cursor.visible = false;
        }

        private Subtitles _subtitles;

        private void Update()
        {
            UpdateRetexture();
            _subtitles?.Update(Time.deltaTime);
            if (UpdateDebugPanel()) return;
            // The loading screen runs from its own coroutine; nothing else reads the controls meanwhile.
            if (_loading != null && _loading.IsOpen) return;
            UpdateCheckpoints();
            if (InFrontEnd)
            {
                AdvanceFrontScreen();
                _frontScreen?.Tick(_input);
                return;
            }
            // Choosing the game files: nothing is loaded yet (no HUD, no level); that screen runs itself.
            if (_hud == null) return;
            CountPlayTime();
            UpdateSurvivalHud();
            UpdateTouchRig();
            if ((_input.TouchLookDegrees + _input.LookDelta + _input.LookRate).sqrMagnitude > 0f)
                _tutorialDone |= TutorialActions.Looked;
            _hud.UpdateTutorialGesture(Time.deltaTime, new TutorialProgress
            {
                Moving = _player != null && _player.IsMoving,
                Aiming = _player != null && _player.IsAiming,
                RigOpen = _touchRig != null && _touchRig.IsOpen,
                Done = _tutorialDone,
            });
            _tutorialDone = TutorialActions.None;
            if (_menu != null)
            {
                _menu.Tick(_input);
                return;
            }
            KeepCursorLocked();
            if (_scripting != null && _scripting.Intro != null && _scripting.Intro.IsPlaying && _input.PausePressed)
            {
                _scripting.Intro.Skip();
                return;
            }
            // The RIG menu (Isaac's in-game menu) on Inventory or Pause, unless he is busy dying or in a scene.
            if (_player != null && _player.CanEnterRig && !_inScene && !_player.IsGrappled && !_changingLevel &&
                !DementiaBatteryScript.Stopped &&
                (_input.InventoryPressed || _input.PausePressed))
            {
                // Touch's (Android's Back) is the pause button's list: the RIG buttons beside it have the weapons.
                _rigScreen.WeaponsShown = _input.CurrentDevice != ControlDevice.Touch;
                OpenMenu(_rigScreen);
            }
            UpdateInteractIcon();
            UpdateScreenOverlay();
            UpdateScreenEffects();
            UpdateZeroGHud();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            // Development: F9 skips to the next level.
            if (_player != null && UnityEngine.InputSystem.Keyboard.current?.f9Key.wasPressedThisFrame == true)
            {
                GrantSkippedItems();
                OnLevelCompleted();
            }
            // Development: - and = turn the master volume down and up.
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            if (keyboard != null && (keyboard.minusKey.wasPressedThisFrame || keyboard.equalsKey.wasPressedThisFrame))
            {
                AudioListener.volume = Mathf.Clamp01(Mathf.Round((AudioListener.volume + (keyboard.equalsKey.wasPressedThisFrame ? 0.1f : -0.1f)) * 10f) / 10f);
                DeadSpace.Core.Prefs.SetFloat(VolumeKey, AudioListener.volume);
                UnityEngine.Debug.Log($"[GameBootstrap] Volume {AudioListener.volume:P0}");
            }
            // Development: F7 switches to the next of Isaac's four suits.
            if (_player != null && UnityEngine.InputSystem.Keyboard.current?.f7Key.wasPressedThisFrame == true)
            {
                var outfit = _player.Outfit;
                if (outfit != null) outfit.WearNext();
            }
#endif
        }

        /// <summary>
        /// Development: skipping a level hands over the weapons, modules and other keepable items its pickups
        /// would have given, so later levels start equipped. Consumables (ammo, credits, nodes, health) are left.
        /// </summary>
        private void GrantSkippedItems()
        {
            var inventory = _player.Inventory;
            foreach (var pickup in FindObjectsByType<Pickup>(FindObjectsInactive.Include))
            {
                var item = pickup.ItemType;
                if (pickup.IsCollected || string.IsNullOrEmpty(item) || IsConsumable(item) || inventory.Has(item)) continue;
                inventory.AddItem(item);
                UnityEngine.Debug.Log($"[GameBootstrap] Level skip: gave {item}");
            }
        }

        private static bool IsConsumable(string item) =>
            item.StartsWith("AMMO_") || item.StartsWith("CREDITS_") || item == "NODE" || item.StartsWith("HEALTH")
            || item.StartsWith("MED") || item.StartsWith("STASIS_PACK") || item.StartsWith("AIR");

        private void OnLevelCompleted()
        {
            if (_changingLevel || InSurvival || InTestMap) return;
            _checkpoint = null;
            _achievements?.LevelCompleted(_levelNumber, _save != null ? _save.PlaySeconds : 0f, _levelNumber + 1 >= _levelIndex.Levels.Count,
                (int)Gameplay.GameDifficulty.Current);
            if (_levelNumber + 1 >= _levelIndex.Levels.Count)
            {
                _achievements?.GameFinished(_save != null && !_save.NonPlasmaCutterUsed);
                StartCoroutine(FinishGame());
                return;
            }
            _carried = PlayerState.Capture(_player);
            StartCoroutine(ChangeLevel(_levelNumber + 1, LevelChangeDelay));
        }

        /// <summary>
        /// Materials drawn from a model's text texture (mat_dynamic_text: door holograms' OPEN/LOCKED, panel
        /// labels) get the texture generated for that model file.
        /// </summary>
        private void ApplyDynamicText(LoadedLevel level)
        {
            if (_dynamicText == null) return;
            foreach (var renderer in level.Root.GetComponentsInChildren<Renderer>(includeInactive: true))
            {
                Texture texture = null;
                foreach (var material in renderer.sharedMaterials)
                {
                    if (material == null || !material.name.Contains("dynamic_text")) continue;
                    texture ??= _dynamicText.Get(ModelName(renderer.transform));
                    if (texture != null) material.SetTexture("_BaseMap", texture);
                }
            }
        }

        /// <summary>The model file a scene object comes from: "/prototype_env_generic.m3g/door/..." → "prototype_env_generic".</summary>
        private static string ModelName(Transform node)
        {
            for (; node != null; node = node.parent)
            {
                var actor = node.GetComponent<DeadSpace.World.ActorDefinition>();
                var prefab = actor != null ? actor.Prefab : null;
                if (string.IsNullOrEmpty(prefab)) continue;
                var end = prefab.IndexOf(".m3g", System.StringComparison.OrdinalIgnoreCase);
                if (end < 0) continue;
                var start = prefab.LastIndexOf('/', end) + 1;
                return prefab.Substring(start, end - start);
            }
            return null;
        }

        private PlayerController SpawnPlayer(LoadedLevel level)
        {
            var camera = Camera.main;
            camera.farClipPlane = 2000f;
            if (camera.GetComponent<AudioListener>() == null) camera.gameObject.AddComponent<AudioListener>();

            var starts = level.FindByObjectType("player_start");
            var start = starts.Count > 0 ? starts[0].transform : level.Root.transform;
            var player = PlayerFactory.Spawn(_assets, _input, camera, _sounds, _effects, start.position, SceneFacing.Of(start));

            // Development: F8 swaps between the player camera and a free-fly camera.
            camera.gameObject.AddComponent<DebugCameraToggle>().Initialize(_input, player);
            return player;
        }

        /// <summary>
        /// A new game starts unarmed: the plasma cutter is found in the first level. Later levels keep it with
        /// the carried items; jumping straight into a later level (development) arms the player. Each weapon is
        /// usable once its item is in the inventory (found on a rack or bought); a new one is put in his hands.
        /// </summary>
        /// <summary>
        /// The Heavy Pulse Rifle add-on (iOS "burst_rifle" module): once installed it is in Isaac's hands at the start
        /// of every level (GameObjectPlayable::init: slot 4 made available and current). Only when the player's data
        /// has the rifle (the iOS release); the store's DLC tab offers it then too.
        /// </summary>
        private bool GiveAddOnRifle()
        {
            var arsenal = _player.Arsenal;
            if (!DeadSpace.Gameplay.DlcModules.IsUnlocked(DeadSpace.Gameplay.DlcModule.BurstRifle) ||
                arsenal.Get(WeaponCatalog.PulseRifle) == null) return false;
            arsenal.Give(WeaponCatalog.PulseRifle, equip: false);
            arsenal.Equip(WeaponCatalog.PulseRifle.Slot, quiet: true);
            return true;
        }

        private void OnDlcChanged(DeadSpace.Gameplay.DlcModule module)
        {
            if (module != DeadSpace.Gameplay.DlcModule.BurstRifle || _player == null) return;
            if (GiveAddOnRifle()) _player.SetArmed(true);
        }

        private void ArmPlayer(bool developmentStart)
        {
            var inventory = _player.Inventory;
            var arsenal = _player.Arsenal;
            if (developmentStart)
            {
                // Starting part-way through: he has the cutter and saw, as items too so they carry on.
                arsenal.Give(WeaponCatalog.PlasmaCutter, equip: false);
                inventory.AddItem(PlasmaCutterItem);
                inventory.AddItem(PlasmaSawItem);
            }
            foreach (var definition in WeaponCatalog.All)
                if (inventory.Has(definition.ItemType)) arsenal.Give(definition, equip: false);
            inventory.Changed += () =>
            {
                foreach (var definition in WeaponCatalog.All)
                    if (inventory.Has(definition.ItemType) && !arsenal.Owns(definition)) arsenal.Give(definition, equip: true);
            };
            var rifle = GiveAddOnRifle();
            _player.SetArmed(inventory.Has(PlasmaCutterItem) || developmentStart || rifle);
            _player.SetHasSaw(inventory.Has(PlasmaSawItem) || developmentStart);
            var kinesis = _player.GetComponent<PlayerKinesis>();
            if (developmentStart && kinesis != null) kinesis.Unlock();
            // The stasis module is found in the second level.
            var stasis = _player.GetComponent<PlayerStasis>();
            if (developmentStart && _levelNumber > 1 && stasis != null) stasis.Unlock();
            if (_player.IsArmed && _player.HasSaw) return;

            var player = _player;
            void OnInventoryChanged()
            {
                if (player == null) return;
                if (!player.IsArmed && inventory.Has(PlasmaCutterItem)) player.SetArmed(true);
                if (!player.HasSaw && inventory.Has(PlasmaSawItem)) player.SetHasSaw(true);
                if (player.IsArmed && player.HasSaw) inventory.Changed -= OnInventoryChanged;
            }
            inventory.Changed += OnInventoryChanged;
        }

        /// <summary>
        /// A new weapon plays Isaac's pickup scene with its music sting (GameObjectPlayable::doWeaponCollect);
        /// the stasis and kinesis modules don't have one.
        /// </summary>
        private void OnItemCollected(Pickup item)
        {
            if (item.ItemType == "NODE") ShowNodeTutorial();
            var (weapon, sting) = item.ItemType switch
            {
                PlasmaCutterItem => ("PLASMACUTTER", "plasmacutter_intro"),
                PlasmaSawItem => ("PLASMASAW", "plasmasaw_intro"),
                "WEAPON_RIPPER" => ("RIPPER", "ripper_intro"),
                "WEAPON_LINE_GUN" => ("LINEGUN", "linegun_intro"),
                "WEAPON_CORER" => ("CORER", "corer_intro"),
                _ => (null, null),
            };
            // GameObjectPlayable::pickup: the weapon picked up goes in his hands before the scene (setCurrentWeapon),
            // whether it is new or one he had already (Chapter Select, a replay); the saw has no slot of its own.
            var definition = WeaponCatalog.ForItem(item.ItemType);
            if (definition != null && _player.Arsenal.Owns(definition)) _player.Arsenal.Equip(definition.Slot);
            if (weapon != null && _player.PlayWeaponCollect(weapon, NearestMarker(_player.transform.position, CollectSpotRange)))
                _sounds.Play2D("deadspace/cinematics/" + sting);
        }

        /// <summary>The level's locator_marker nearest <paramref name="point"/> within <paramref name="range"/>, or null.</summary>
        private Transform NearestMarker(Vector3 point, float range)
        {
            Transform best = null;
            var bestDistance = range;
            foreach (var actor in _level.Root.GetComponentsInChildren<ActorDefinition>())
            {
                if (actor.Prefab == null || !actor.Prefab.EndsWith("/locator_marker", System.StringComparison.OrdinalIgnoreCase)) continue;
                var distance = Vector3.Distance(actor.transform.position, point);
                if (distance >= bestDistance) continue;
                best = actor.transform;
                bestDistance = distance;
            }
            return best;
        }

        private void OnTutorialTriggered(TutorialInfo info)
        {
            if (info.IsTitleCard) _hud.ShowTitleCard(info.TitleKey, info.TextKey, info.Timeout);
            else _hud.ShowTutorial(info.Id, info.TitleKey, info.TextKey, info.Timeout, info.GestureAnim);
        }

        private void OnFocusChanged(IInteractable focus)
        {
            _focus = focus;
            _interactKey = null;
        }

        /// <summary>
        /// Keeps the prompt over the object Interact would use: the item's card for a pickup, otherwise the
        /// spinning interaction icon. Hidden during a weapon's pickup scene.
        /// </summary>
        private void UpdateInteractIcon()
        {
            if (_hud == null) return;
            var camera = Camera.main;
            _cardPickup = null;
            if (camera == null || _inScene)
            {
                _hud.HidePrompts();
                return;
            }
            // For the device in use now (none on touch: the icon itself is tapped).
            _interactKey = _focus == null ? null : _input.BindingText("Interact", _input.CurrentDevice);
            UpdateKinesisMarkers(camera);
            if (UpdateGrappleCue(camera))
            {
                _hud.SetInteractIcon(null, null);
                _hud.SetPickupCard(default, null, 0f, null);
                return;
            }
            // Over a box about to be cut the arrow stands in for the interaction ring.
            if (UpdateStompSlashCue(camera))
            {
                _hud.SetInteractIcon(null, null);
                _hud.SetPickupCard(default, null, 0f, null);
                return;
            }
            // The item Interact would take shows its card with the key; otherwise the nearest item in range shows
            // its card on its own.
            var shown = _focus as Pickup;
            if (shown == null || !PickupCards.For(shown).IsValid) shown = NearbyPickup();
            _cardPickup = shown;
            if (shown != null)
            {
                var point = shown.InteractPosition;
                var screen = camera.WorldToScreenPoint(point);
                var top = camera.WorldToScreenPoint(point + camera.transform.up * PickupCardWorldHeight);
                var height = Mathf.Min(Mathf.Abs(top.y - screen.y), Screen.height * PickupCardMaxScreenFraction);
                _hud.SetPickupCard(PickupCards.For(shown), screen.z > 0f ? new Vector2(screen.x, screen.y) : null, height,
                    ReferenceEquals(shown, _focus) ? _interactKey : null);
            }
            else _hud.SetPickupCard(default, null, 0f, null);

            if (_focus == null || ReferenceEquals(_focus, shown))
            {
                _hud.SetInteractIcon(null, null);
                return;
            }
            var focusScreen = camera.WorldToScreenPoint(_focus.InteractPosition);
            _hud.SetInteractIcon(focusScreen.z > 0f ? new Vector2(focusScreen.x, focusScreen.y) : null, _interactKey,
                oxygen: _focus is DeadSpace.Gameplay.Level.OxygenStation);
        }

        /// <summary>The nearest item still to be taken within <see cref="PickupCardRange"/> of the player, or null.</summary>
        private Pickup NearbyPickup()
        {
            if (_player == null) return null;
            var from = _player.transform.position;
            Pickup best = null;
            var bestDistance = PickupCardRange;
            // Indexed, not foreach: enumerating the read-only list would box its enumerator every frame.
            var all = Pickup.All;
            for (var i = 0; i < all.Count; i++)
            {
                var item = all[i];
                if (!item.CanInteract || !PickupCards.For(item).IsValid) continue;
                var distance = Vector3.Distance(item.InteractPosition, from);
                if (distance >= bestDistance) continue;
                best = item;
                bestDistance = distance;
            }
            return best;
        }

        private PlayerGrapple _grapple;
        private PlayerSwarm _swarm;
        private PlayerZeroG _zeroG;
        private const string ZeroGMusic = "enter_zero_g";

        /// <summary>
        /// The crosshair (Hud::renderHUDCrosshair): green while a zero-G jump can be made, a red flash when one
        /// (or a shot) can't. With the original crosshair it also shows whenever Isaac stands ready with his weapon
        /// lowered (GameObjectPlayable::showCrosshair hides it while aiming: the laser sight takes over). The O2
        /// count is a hologram on Isaac's back (OxygenDisplay), not part of the HUD.
        /// </summary>
        private void UpdateZeroGHud()
        {
            if (_player == null) return;
            var alive = !_player.Health.IsDead;
            // With Jump and Stomp on one key, the key only jumps while aiming: green only then.
            var jumpReady = alive && _zeroG != null && _zeroG.CanJump && !_zeroG.InFlight &&
                (_player.IsAiming || !_input.JumpSharesStomp);
            var original = _settings != null && _settings.OriginalCrosshair && _player.ShowsOriginalCrosshair;
            _hud.SetCrosshair(jumpReady || original, jumpReady);
        }
        private StompBox[] _stompBoxes = System.Array.Empty<StompBox>();
        // The stomp / saw arrow stands upright (renderHUDStompSlashSwipe): the cue's angle turns the sprite as
        // renderHUDSwipe does, so 0 leaves it pointing down (stomp) and a half turn points it up (the saw).
        private const float SwipeDown = 0f, SwipeUp = Mathf.PI;
        // The word renderHUDSwipe writes along the arrow on touch.
        private const string SwipeWordId = "SWIPE";
        // With both a stomp and a cut in reach, the arrow alternates between them (Hud::updateHUD, 500 ms).
        private const float CueAlternateSeconds = 0.5f;

        /// <summary>
        /// While an enemy has hold of Isaac, the struggle's cue (GameObjectPlayable::renderGrapple): the swipe arrow
        /// over the enemy, or the tap prompt. True while grappling.
        /// </summary>
        private bool UpdateGrappleCue(Camera camera)
        {
            // Swarm creatures clinging on: the tap prompt with the key that tears one off.
            if (_player != null && _swarm != null && _swarm.AttachedCount > 0 && (_grapple == null || !_grapple.IsActive))
            {
                // Over the one the next press tears off (renderGrapple: its SwarmLocator on screen).
                Vector2? over = null;
                var prompt = _swarm.PromptPoint;
                if (prompt != null && camera != null)
                {
                    var screen = camera.WorldToScreenPoint(prompt.position);
                    if (screen.z > 0f) over = new Vector2(screen.x, screen.y);
                }
                _hud.SetTapCue(_input.BindingText("Interact", _input.CurrentDevice), over);
                return true;
            }
            if (_grapple == null || !_grapple.IsActive || _player == null) return false;
            var key = _input.BindingText("Interact", _input.CurrentDevice);
            var enemy = _grapple.Enemy;
            switch (_grapple.Prompt)
            {
                case GrapplePrompt.Swipe when enemy != null:
                    var screen = camera.WorldToScreenPoint(enemy.SwipePoint);
                    var point = screen.z > 0f ? new Vector2(screen.x, screen.y) : new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
                    if (_input.CurrentDevice == ControlDevice.Touch)
                        _hud.SetTouchSwipeCue(point, default, enemy.SwipeAngle, Localize(SwipeWordId));
                    else _hud.SetSwipeCue(point, enemy.SwipeAngle, key);
                    break;
                case GrapplePrompt.Tap:
                    _hud.SetTapCue(key);
                    break;
                default:
                    _hud.HideGestureCues();
                    break;
            }
            return true;
        }

        /// <summary>
        /// Hud::renderHUDStompSlashSwipe: the arrow pointing down at something a stomp would hurt or break, or up at a
        /// box the saw would cut, with the key that does it. True when the arrow is on a box to cut.
        /// </summary>
        private bool UpdateStompSlashCue(Camera camera)
        {
            // The level is being torn down.
            if (_player == null)
            {
                _hud.HideGestureCues();
                return false;
            }
            var stomp = StompInReach(out var stompPoint);
            var cut = CutInReach(out var cutPoint);
            if (stomp && cut) stomp = Mathf.FloorToInt(Time.time / CueAlternateSeconds) % 2 == 0;
            if (!stomp && !cut)
            {
                _hud.HideGestureCues();
                return false;
            }
            // On touch the arrow stands in the box the swipe must start in (InputRegionBox centre), whatever the target.
            if (_input.CurrentDevice == ControlDevice.Touch)
            {
                _hud.SetTouchSwipeCue(null, TouchControls.StompSlashBox.center, stomp ? SwipeDown : SwipeUp, Localize(SwipeWordId));
                return !stomp;
            }
            var world = stomp ? stompPoint : cutPoint;
            var screen = camera.WorldToScreenPoint(world);
            if (screen.z <= 0f)
            {
                _hud.HideGestureCues();
                return false;
            }
            var key = _input.BindingText(stomp ? "Stomp" : "Interact", _input.CurrentDevice);
            _hud.SetSwipeCue(new Vector2(screen.x, screen.y), stomp ? SwipeDown : SwipeUp, key);
            return !stomp;
        }

        /// <summary>Something a stomp would hurt or break is in reach (env flag 0xc), and where.</summary>
        private bool StompInReach(out Vector3 point)
        {
            point = default;
            if (_player == null) return false;
            if (_player.TryGetStompTarget(out point)) return true;
            foreach (var box in _stompBoxes)
            {
                if (box == null || !box.InStompReach) continue;
                point = box.transform.position;
                return true;
            }
            return false;
        }

        /// <summary>
        /// The saw has something to cut (env flag 0x10): an enemy in its reach
        /// (GameObjectNecromorph::updateSlashEnvironmentFlag) or a power box. And where.
        /// </summary>
        private bool CutInReach(out Vector3 point)
        {
            point = default;
            if (_player == null) return false;
            if (_player.TryGetSlashTarget(out point)) return true;
            if (_focus is PowerBox powerBox && powerBox.WillCut)
            {
                point = powerBox.InteractPosition;
                return true;
            }
            return false;
        }

        /// <summary>Marks the props kinesis could lift from here.</summary>
        private void UpdateKinesisMarkers(Camera camera)
        {
            _kinesisMarkers.Clear();
            var kinesis = _player != null ? _player.GetComponent<PlayerKinesis>() : null;
            if (kinesis != null)
            {
                kinesis.FindInReach(_kinesisProps);
                var offset = _player.transform.up * KinesisMarkerLift;
                foreach (var prop in _kinesisProps)
                {
                    var screen = camera.WorldToScreenPoint(prop.MarkerAnchor + offset);
                    if (screen.z > 0f) _kinesisMarkers.Add(new Vector2(screen.x, screen.y));
                }
            }
            _hud.SetKinesisMarkers(_kinesisMarkers);
        }

        /// <summary>Text by string id: the port's own strings first, then the game's.</summary>
        private string Localize(string id) =>
            PortStrings.TryGet(id, out var own) ? own
            : _assets.Strings.TryGet(id, out var text) && (!string.IsNullOrEmpty(text) || !_assets.EnglishStrings.TryGet(id, out _)) ? text
            : _assets.EnglishStrings.TryGet(id, out text) ? text
            : PortStrings.TryGetMissing(id, out var missing) ? missing : id;

        private void OnObjectiveChanged()
        {
            _hud.SetObjective(_scripting.Objectives.CurrentTitle);
            WatchObjectivesForCheckpoints();
        }

        // Survival's own game ends at death (its results screen), there is no going back to a checkpoint.
        private void OnPlayerDied()
        {
            if (!InSurvival) StartCoroutine(ShowDeathScreen());
        }

        /// <summary>
        /// After a pause (death animation, or a beat at the exit), tear the level down and build level
        /// <paramref name="number"/>. A restart uses the player state carried into the level.
        /// </summary>
        private IEnumerator ChangeLevel(int number, float delay)
        {
            _changingLevel = true;
            var fade = Mathf.Min(FadeSeconds, delay);
            yield return new WaitForSeconds(delay - fade);
            yield return FadeTo(1f, fade);

            if (InFrontEnd) LeaveFrontEnd();
            else TearDownLevel();

            // Destruction completes at the end of the frame; rebuild once the old objects are gone.
            yield return null;
            // Textures settings changed in play take effect here, the data loaded again first.
            if (ReloadBeforeLevel(number)) yield break;
            _levelNumber = number;
            yield return LoadBehindLoadingScreen(StartLevel);
            // Give the new camera and culling a frame to settle under the opaque fade.
            yield return null;
            yield return FadeTo(0f, FadeSeconds);
            _changingLevel = false;
        }

        /// <summary>Takes the running level down (before another is built, or for the main menu).</summary>
        private void TearDownLevel()
        {
            if (_level == null) return;
            // Textures a change in play replaced: nothing of the level holds them any more.
            _assets?.Textures.ReleaseRetired();
            _subtitles?.Clear();
            _player.Health.Died -= OnPlayerDied;
            _scripting.LevelCompleted -= OnLevelCompleted;
            _scripting.TutorialTriggered -= OnTutorialTriggered;
            _scripting.Interaction.FocusChanged -= OnFocusChanged;
            _focus = null;
            _scripting.Objectives.Changed -= OnObjectiveChanged;
            _hud.Clear();
            _sounds.HoldMusic(false);
            _sounds.StopAll();
            var camera = Camera.main.gameObject;
            Destroy(camera.GetComponent<DebugCameraToggle>());
            Destroy(camera.GetComponent<DebugFlyCamera>());
            Destroy(camera.GetComponent<ThirdPersonCamera>());
            Destroy(_encounters.gameObject);
            Destroy(_enemies.gameObject);
            Destroy(_scripting.gameObject);
            Destroy(_player.gameObject);
            Destroy(_level.Root);
            _level = null;
            _player = null;
            _scripting = null;
        }

        private VisualElement _overlay;

        /// <summary>Draws gameplay's screen colour (<see cref="DeadSpace.Gameplay.ScreenOverlay"/>, e.g. a white flash) over the game.</summary>
        private void UpdateScreenOverlay()
        {
            var color = DeadSpace.Gameplay.ScreenOverlay.Color;
            if (_overlay == null || _overlay.panel == null)
            {
                if (color.a <= 0f || _document == null) return;
                _overlay = new VisualElement { name = "ScreenOverlay", pickingMode = PickingMode.Ignore };
                var s = _overlay.style;
                s.position = Position.Absolute;
                s.left = s.top = s.right = s.bottom = 0;
                _document.rootVisualElement.Add(_overlay);
                // The black level-change fade stays on top.
                _fade?.BringToFront();
            }
            _overlay.style.backgroundColor = color;
            _overlay.style.display = color.a > 0f ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private VisualElement _fade;

        /// <summary>Brings the black screen over everything to <paramref name="opacity"/>.</summary>
        private IEnumerator FadeTo(float opacity, float seconds)
        {
            if (_fade == null || _fade.panel == null)
            {
                _fade = new VisualElement { name = "Fade", pickingMode = PickingMode.Ignore };
                var s = _fade.style;
                s.position = Position.Absolute;
                s.left = s.top = s.right = s.bottom = 0;
                s.backgroundColor = Color.black;
                s.opacity = 0f;
                _document.rootVisualElement.Add(_fade);
            }
            _fade.BringToFront();
            var from = _fade.resolvedStyle.opacity;
            // Steps are capped so a long loading frame does not skip the fade.
            for (var t = 0f; t < seconds; t += Mathf.Min(Time.unscaledDeltaTime, 1f / 30f))
            {
                _fade.style.opacity = Mathf.Lerp(from, opacity, t / seconds);
                yield return null;
            }
            _fade.style.opacity = opacity;
        }

        private void SetScreen(VisualElement screen)
        {
            var root = _document.rootVisualElement;
            root.Clear();
            screen.style.flexGrow = 1;
            root.Add(screen);
        }
    }
}
