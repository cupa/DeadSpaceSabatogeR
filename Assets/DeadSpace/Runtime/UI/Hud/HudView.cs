using System;
using System.Collections.Generic;
using DeadSpace.Formats.Ui;
using DeadSpace.Input;
using DeadSpace.UI.Layouts;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Hud
{
    /// <summary>
    /// The in-game overlay, built from the original HUD layouts: the chapter card (HUD_NOTIFICATION_CHAPTER),
    /// the objective notification (HUD_NOTIFICATION_OBJECTIVES), the tutorial panel (HUD_TUTORIAL_TEXT) and the
    /// interaction icon (hud/gui_interact) over whatever Interact would use, with the key to press under it, and
    /// the pickup card (HUD_PICKUPS1-3) over an item in reach.
    /// Everything sits on a stage measured in the layouts' reference pixels (320 high), scaled to the screen.
    /// </summary>
    public sealed class HudView
    {
        private const float ReferenceHeight = LayoutDocument.ReferenceHeight;
        private const float DefaultHintSeconds = 9f;
        private const float ObjectiveSeconds = 5f;
        private const float FadeSeconds = 0.4f;
        private const string InteractSprite = "hud/gui_interact.tif";
        private const float InteractIconSize = 40f;
        private const float InteractSpinSeconds = 2f;
        private static readonly Color InteractTint = new Color32(0x6E, 0xE1, 0xE1, 0xFF);
        private const string KinesisSprite = "hud/hud_telekinesis_on.tif";
        private const float KinesisMarkerSize = 32f;
        // The pickup layouts' frame is 137 reference pixels high.
        private const float PickupCardHeight = 137f;

        private readonly LayoutContext _layouts;
        private readonly TutorialPrompts _prompts;
        private readonly Func<ControlDevice> _device;
        private readonly VisualElement _stage;
        private readonly List<LayoutView> _views = new();
        private readonly LayoutView _chapter;
        private readonly LayoutView _objective;
        private readonly LayoutView _tutorial;
        private readonly LayoutView _achievement;
        private readonly VisualElement _achievementIcon;
        private IVisualElementScheduledItem _achievementTimer;
        private readonly Queue<(string Title, string Icon)> _achievementQueue = new();
        // The banner's slide (AchievementNotificationLayer: 50 reference pixels at 0.07 a
        // millisecond each way) and stay (3000 ms).
        private const float AchievementSlide = 50f;
        private const float AchievementSlidePerMs = 0.07f;
        private const float AchievementHoldMs = 3000f;
        private float _achievementStart;
        private readonly VisualElement _interact;
        private readonly VisualElement _ring;
        private readonly VisualElement _o2Icon;
        private const string O2Sprite = "hud/hud_O2_on.tif";
        private readonly Label _interactKey;
        private readonly VisualElement _cards;
        private readonly PickupCardView _card;
        private readonly Label _cardKey;
        private readonly List<VisualElement> _kinesisMarkers = new();
        private readonly Sprite _kinesisSprite;
        private readonly GestureCueView _cues;

        private string _hintId, _hintTextKey;
        private string _iconKey;
        private float _scale = 1f;
        private IVisualElementScheduledItem _hintTimer, _titleTimer, _objectiveTimer;

        public VisualElement Root { get; }

        private readonly VisualElement _crosshair;
        // hud/crosshair.tif drawn additively at half its texel size (Hud::renderHUDCrosshair), in Tweaks 0x3f0/0x3f4,
        // red over 500 ms on a warning (0x3f8/0x3fc, crosshairWarningFlash).
        private const string CrosshairSprite = "hud/crosshair.tif";
        private const float CrosshairSize = 32f;
        private const float CrosshairFlashSeconds = 0.5f;
        private float _crosshairFlashUntil;
        private static readonly Color CrosshairTint = new Color32(0x5A, 0x78, 0xAD, 0x7F);
        private static readonly Color CrosshairWarning = new Color32(255, 0, 0, 255);
        // Somewhere to jump to in zero gravity (Hud 0x1f0): Tweaks 0x400/0x404.
        private static readonly Color CrosshairJump = new Color32(0x00, 0xFF, 0x00, 0x9F);

        /// <summary>
        /// The crosshair in the middle of the screen (in zero gravity while there is somewhere to jump to: then
        /// green; with the original crosshair also while Isaac stands ready with his weapon lowered).
        /// </summary>
        public void SetCrosshair(bool shown, bool jumpReady = false)
        {
            var flash = (_crosshairFlashUntil - Time.unscaledTime) / CrosshairFlashSeconds;
            SetVisible(_crosshair, shown || flash > 0f, instant: true);
            var warning = CrosshairWarning;
            warning.a = Mathf.Clamp01(flash);
            _crosshair.style.unityBackgroundImageTintColor = flash > 0f ? warning : jumpReady ? CrosshairJump : CrosshairTint;
        }

        /// <summary>
        /// A jump couldn't be made there, or a plasma cutter shot was turned the wrong way (Hud::crosshairWarningFlash):
        /// red, fading over half a second.
        /// </summary>
        public void FlashCrosshair() => _crosshairFlashUntil = Time.unscaledTime + CrosshairFlashSeconds;

        // HUD_RIG with only the chosen weapon's button showing (Hud::selectWeapon flashes the RIG weapon buttons).
        private readonly LayoutView _rigWeapons;
        private IVisualElementScheduledItem _hideWeapon;
        private static readonly string[] RigWeaponButtons = { "BTN_PLASMA", "BTN_RIPPER", "BTN_LINEGUN", "BTN_CORER", "BTN_BURST" };
        private const long WeaponShownMs = 1500;

        /// <summary>
        /// A weapon was changed: its RIG button (icon and ammo), lit, shows where the RIG menu has it in the top right
        /// for a moment.
        /// </summary>
        public void ShowWeapon(int slot, int ammo)
        {
            if (_rigWeapons == null || slot < 0 || slot >= RigWeaponButtons.Length) return;
            var button = _rigWeapons.Child(RigWeaponButtons[slot]);
            if (button == null) return;
            foreach (var part in _rigWeapons.Root.Children()) part.style.display = part == button.Root ? DisplayStyle.Flex : DisplayStyle.None;
            button.ShowOnly("BTN_", "BTN_ON", "BTN_REGION");
            button.SetText("AMMO_AMOUNT", ammo.ToString());
            // The add-on rifle's button moves up the column into an empty place, as the RIG menu has it.
            if (_rig != null) TouchRigView.PlaceBurstButton(_rigWeapons, _rig);
            LayoutMirror.Set(_rigWeapons, MirrorMenus);
            SetVisible(_rigWeapons.Root, true, instant: true);
            _hideWeapon?.Pause();
            _hideWeapon = _rigWeapons.Root.schedule.Execute(() => SetVisible(_rigWeapons.Root, false)).StartingIn(WeaponShownMs);
        }

        // The save icon (HUD_CHECKPOINT, Hud::updateCheckpoint): fades in, shows the disk for a second, then the
        // tick for a second, and fades out, its rings turning all the while. It sits in the top right corner.
        private readonly LayoutView _checkpoint;
        private IVisualElementScheduledItem _checkpointTimer;
        private float _checkpointStart;
        private const float CheckpointInset = 44f;
        private const float CheckpointFadeSeconds = 0.25f;
        private const float CheckpointStepSeconds = 1f;
        private const float CheckpointRingDegreesPerSecond = 90f;

        /// <summary>The game was saved at a checkpoint.</summary>
        public void ShowCheckpoint()
        {
            if (_checkpoint == null) return;
            _checkpointStart = Time.unscaledTime;
            _checkpointTimer?.Pause();
            _checkpointTimer = _checkpoint.Root.schedule.Execute(UpdateCheckpoint).Every(16);
            UpdateCheckpoint();
        }

        private void UpdateCheckpoint()
        {
            var t = Time.unscaledTime - _checkpointStart;
            var end = CheckpointFadeSeconds * 2f + CheckpointStepSeconds * 2f;
            if (t >= end)
            {
                _checkpointTimer?.Pause();
                _checkpointTimer = null;
                _checkpoint.Root.style.opacity = 0f;
                return;
            }
            var alpha = Mathf.Clamp01(Mathf.Min(t, end - t) / CheckpointFadeSeconds);
            _checkpoint.Root.style.transitionDuration = Instant;
            _checkpoint.Root.style.opacity = alpha;
            var saving = t < CheckpointFadeSeconds + CheckpointStepSeconds;
            _checkpoint.SetVisible("ICON_SAVE", saving);
            _checkpoint.SetVisible("ICON_OK", !saving);
            var angle = t * CheckpointRingDegreesPerSecond;
            Spin(_checkpoint.Find("ICON_INNER_RING"), angle);
            Spin(_checkpoint.Find("ICON_OUTER_RING"), -angle);
        }

        private static void Spin(VisualElement element, float degrees)
        {
            if (element == null) return;
            element.style.transformOrigin = new TransformOrigin(Length.Percent(50), Length.Percent(50), 0);
            element.style.rotate = new Rotate(new Angle(degrees % 360f, AngleUnit.Degree));
        }

        /// <summary>In-game questions and notices (power node boxes...).</summary>
        public PopupView Popup { get; }

        // The subtitle box (HUD_NOTIFICATION_SUBTITLES, SubtitlePopup): on a layer of its own, so it stays up while a
        // cutscene has the rest of the HUD away. Its text is wrapped to 338 reference pixels (Hud::renderSubtitle).
        private const string SubtitleText = "TEXT_SUBTITLES";
        private const float SubtitleWidth = 338f;
        private readonly VisualElement _subtitleStage;
        private readonly LayoutView _subtitle;

        /// <summary>The subtitle layer, added over everything else.</summary>
        public VisualElement SubtitleRoot { get; }

        private float _subtitleScale = 1f, _subtitleBackground;
        private bool _limited;
        private readonly HashSet<LayoutView> _fullWidth = new();

        /// <summary>Subtitle size: the box grows from its bottom centre (1 is the original's).</summary>
        public float SubtitleScale
        {
            get => _subtitleScale;
            set { if (!Mathf.Approximately(_subtitleScale, value)) { _subtitleScale = value; Arrange(); } }
        }

        /// <summary>How dark a box goes behind the subtitle text (0: none, as the original).</summary>
        public float SubtitleBackground
        {
            get => _subtitleBackground;
            set { if (!Mathf.Approximately(_subtitleBackground, value)) { _subtitleBackground = value; Arrange(); } }
        }

        /// <summary>
        /// On screens wider than 16:9, keeps the HUD's corner pieces (objectives, chapter, checkpoint, RIG,
        /// tutorials, subtitles, popups) within a centred 16:9 area; what follows things in the world doesn't move.
        /// </summary>
        public bool LimitTo16By9
        {
            get => _limited;
            set { if (_limited != value) { _limited = value; Arrange(); } }
        }

        private const float WidestAspect = 16f / 9f;

        /// <summary>Shows the subtitle box with <paramref name="text"/> (empty: the box with nothing in it).</summary>
        public void ShowSubtitle(string text)
        {
            if (_subtitle == null) return;
            _subtitle.SetText(SubtitleText, text);
            if (_subtitle.Find(SubtitleText) is Label label) FitSubtitleBox(label);
            SetVisible(_subtitle.Root, true);
        }

        public void HideSubtitle()
        {
            if (_subtitle != null) SetVisible(_subtitle.Root, false);
        }

        /// <summary>Breaks <paramref name="text"/> into the lines it takes in the subtitle box.</summary>
        private static readonly char[] WordBreaks = { ' ', '\n', '\r' };

        public IReadOnlyList<string> WrapSubtitle(string text)
        {
            var lines = new List<string>();
            var label = _subtitle?.Find(SubtitleText) as Label;
            if (label == null)
            {
                lines.Add(text);
                return lines;
            }
            var line = string.Empty;
            // The original's width, or less when a larger subtitle size leaves the box narrower.
            var boxWidth = label.style.width.value.value;
            var wrapWidth = boxWidth > 0f ? Mathf.Min(SubtitleWidth, boxWidth - 20f) : SubtitleWidth;
            foreach (var word in text.Split(WordBreaks, StringSplitOptions.RemoveEmptyEntries))
            {
                var next = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && PickupCardView.TextWidth(label, next) > wrapWidth)
                {
                    lines.Add(line);
                    next = word;
                }
                line = next;
            }
            if (line.Length > 0) lines.Add(line);
            return lines;
        }

        public HudView(LayoutContext layouts, TutorialPrompts prompts, Func<ControlDevice> device, ThemeStyleSheet theme = null,
            Texture cardScanlines = null)
        {
            _layouts = layouts;
            _prompts = prompts;
            _device = device;

            Root = new VisualElement { name = "hud", pickingMode = PickingMode.Ignore };
            Root.style.position = Position.Absolute;
            Root.style.left = Root.style.right = Root.style.top = Root.style.bottom = 0;

            _stage = new VisualElement { name = "hud-stage", pickingMode = PickingMode.Ignore };
            _stage.style.position = Position.Absolute;
            _stage.style.left = _stage.style.top = 0;
            _stage.style.transformOrigin = new TransformOrigin(0, 0, 0);
            Root.Add(_stage);

            _chapter = AddLayout("HUD_NOTIFICATION_CHAPTER");
            _objective = AddLayout("HUD_NOTIFICATION_OBJECTIVES");
            _tutorial = AddLayout("HUD_TUTORIAL_TEXT");
            _achievement = AddLayout("HUD_NOTIFICATION_ACHIEVEMENTS");
            _checkpoint = AddLayout("HUD_CHECKPOINT");
            _rigWeapons = AddLayout("HUD_RIG");
            if (_rigWeapons != null)
            {
                foreach (var part in _rigWeapons.Root.Children()) part.style.display = DisplayStyle.None;
                _rigWeapons.Root.style.opacity = 0f;
            }
            _achievementIcon = new VisualElement { name = "achievement-icon", pickingMode = PickingMode.Ignore };
            _achievementIcon.style.position = Position.Absolute;
            _achievementIcon.style.left = _achievementIcon.style.top = 0;
            // It fills its region (30 x 30, centred in the icon's backing box): at a fixed 40 from the region's
            // corner it hung off the box's bottom right.
            _achievementIcon.style.width = _achievementIcon.style.height = Length.Percent(100);
            _achievementIcon.SetBackgroundScale(ScaleMode.ScaleToFit);
            _achievement?.Find("ICON_REGION")?.Add(_achievementIcon);

            _interact = new VisualElement { name = "interact-icon", pickingMode = PickingMode.Ignore };
            _interact.style.position = Position.Absolute;
            _interact.style.width = _interact.style.height = InteractIconSize;
            var sprite = AdditiveSprite.FromAdditive(layouts.Sprites.Get(InteractSprite));
            // The ring spins and is tinted like the original (Hud::renderHUDInteract; tint = tuning 0xc9c).
            _ring = new VisualElement { name = "interact-ring", pickingMode = PickingMode.Ignore };
            _ring.style.position = Position.Absolute;
            _ring.style.left = _ring.style.top = 0;
            _ring.style.width = _ring.style.height = InteractIconSize;
            _ring.style.transformOrigin = new TransformOrigin(Length.Percent(50), Length.Percent(50), 0);
            if (sprite != null) _ring.style.backgroundImage = new StyleBackground(sprite);
            _ring.style.unityBackgroundImageTintColor = InteractTint;
            _interact.Add(_ring);
            // An O2 station shows its own icon in place of the ring (GameObjectInteractive::renderHUDInteractions:
            // type 0x13 -> Hud::renderHUDInteractO2, hud/hud_O2_on.tif centred on the station).
            _o2Icon = new VisualElement { name = "interact-o2", pickingMode = PickingMode.Ignore };
            _o2Icon.style.position = Position.Absolute;
            var o2 = AdditiveSprite.FromAdditive(layouts.Sprites.Get(O2Sprite));
            var o2Size = o2 != null ? DeadSpace.Import.UiSpriteLibrary.SizeOf(o2) : new Vector2(InteractIconSize, InteractIconSize);
            _o2Icon.style.width = o2Size.x;
            _o2Icon.style.height = o2Size.y;
            _o2Icon.style.left = (InteractIconSize - o2Size.x) * 0.5f;
            _o2Icon.style.top = (InteractIconSize - o2Size.y) * 0.5f;
            if (o2 != null) _o2Icon.style.backgroundImage = new StyleBackground(o2);
            _o2Icon.style.display = DisplayStyle.None;
            _interact.Add(_o2Icon);
            var keyStyle = layouts.Text("FONT_LARGE_WHITE");
            _interactKey = new Label { name = "interact-key", pickingMode = PickingMode.Ignore };
            _interactKey.style.position = Position.Absolute;
            _interactKey.style.top = InteractIconSize;
            _interactKey.style.left = -InteractIconSize;
            _interactKey.style.width = InteractIconSize * 3f;
            _interactKey.style.unityTextAlign = TextAnchor.UpperCenter;
            _interactKey.style.unityFontDefinition = keyStyle.Font;
            _interactKey.style.fontSize = keyStyle.Size;
            _interactKey.style.color = keyStyle.Color;
            _interact.Add(_interactKey);
            _stage.Add(_interact);

            _cards = new VisualElement { name = "pickup-cards", pickingMode = PickingMode.Ignore };
            _cards.style.position = Position.Absolute;
            _cards.style.left = _cards.style.top = 0;
            _stage.Add(_cards);
            _card = new PickupCardView(layouts, _cards, theme, cardScanlines);
            _cardKey = new Label { name = "pickup-key", pickingMode = PickingMode.Ignore };
            _cardKey.style.position = Position.Absolute;
            _cardKey.style.width = InteractIconSize * 3f;
            _cardKey.style.unityTextAlign = TextAnchor.UpperCenter;
            _cardKey.style.unityFontDefinition = keyStyle.Font;
            _cardKey.style.fontSize = keyStyle.Size;
            _cardKey.style.color = keyStyle.Color;
            _cards.Add(_cardKey);

            _kinesisSprite = AdditiveSprite.FromAdditive(layouts.Sprites.Get(KinesisSprite));

            var tap = AddLayout("HUD_MINIGAME_TAP");
            if (tap != null) _fullWidth.Add(tap); // its cues are put where things are on screen
            _cues = new GestureCueView(layouts, _stage, tap);

            Popup = new PopupView(layouts, _stage);

            SubtitleRoot = new VisualElement { name = "subtitles", pickingMode = PickingMode.Ignore };
            SubtitleRoot.style.position = Position.Absolute;
            SubtitleRoot.style.left = SubtitleRoot.style.right = SubtitleRoot.style.top = SubtitleRoot.style.bottom = 0;
            _subtitleStage = new VisualElement { name = "subtitle-stage", pickingMode = PickingMode.Ignore };
            _subtitleStage.style.position = Position.Absolute;
            _subtitleStage.style.left = _subtitleStage.style.top = 0;
            _subtitleStage.style.transformOrigin = new TransformOrigin(0, 0, 0);
            SubtitleRoot.Add(_subtitleStage);
            if (_layouts.Document.TryGetLayout("HUD_NOTIFICATION_SUBTITLES", out var subtitleLayout))
            {
                _subtitle = new LayoutView(subtitleLayout, _layouts);
                _subtitleStage.Add(_subtitle.Root);
                SetVisible(_subtitle.Root, false, instant: true);
            }
            SubtitleRoot.RegisterCallback<GeometryChangedEvent>(_ => Arrange());

            // The crosshair (GameObjectPlayable::showCrosshair), flashing red when a zero-G jump can't be made.
            _crosshair = new VisualElement { name = "crosshair", pickingMode = PickingMode.Ignore };
            _crosshair.style.position = Position.Absolute;
            _crosshair.style.width = _crosshair.style.height = CrosshairSize;
            var crosshair = AdditiveSprite.FromAdditive(layouts.Sprites.Get(CrosshairSprite));
            if (crosshair != null) _crosshair.style.backgroundImage = new StyleBackground(crosshair);
            _crosshair.style.unityBackgroundImageTintColor = CrosshairTint;
            _stage.Add(_crosshair);

            foreach (var view in _views) SetVisible(view.Root, false, instant: true);
            SetVisible(_crosshair, false, instant: true);
            SetVisible(_interact, false, instant: true);
            SetVisible(_cards, false, instant: true);
            PickupCardOnScreen = null;
            Root.RegisterCallback<GeometryChangedEvent>(_ => Arrange());
        }

        /// <summary>Announces a new objective (it stays in the RIG, not on screen).</summary>
        public void SetObjective(string titleKey)
        {
            if (string.IsNullOrEmpty(titleKey)) return;
            ShowObjective(titleKey);
        }

        // Both notifications are laid out on the middle of the screen. While the chapter card is up, the objective
        // sits under it instead of on top of it.
        private const float ObjectiveBelowChapter = 62f;
        private bool _chapterShown;

        private void PlaceObjective() =>
            _objective.Root.style.translate = new Translate(0f, _chapterShown ? ObjectiveBelowChapter : 0f);

        /// <summary>Shows a tutorial hint for a while. Hints with nothing to say on this device are skipped.</summary>
        private bool _tutorialsEnabled = true;

        /// <summary>The options' Tutorials: off, the tutorial hints aren't shown.</summary>
        public void SetTutorialsEnabled(bool enabled) => _tutorialsEnabled = enabled;

        public void ShowTutorial(string tutorialId, string titleKey, string textKey, float seconds, string gestureId = null)
        {
            if (!_tutorialsEnabled) return;
            if (ShowGesture(gestureId, tutorialId, titleKey, textKey)) return;
            if (_tutorial == null) return;
            _hintId = tutorialId;
            _hintTextKey = textKey;
            _tutorial.SetText("TEXT_TITLE", _layouts.Localize(titleKey));
            if (!RenderHint()) return;
            SetVisible(_tutorial.Root, true);
            _hintTimer?.Pause();
            _hintTimer = _tutorial.Root.schedule.Execute(() => SetVisible(_tutorial.Root, false))
                .StartingIn((long)((seconds > 0f ? seconds : DefaultHintSeconds) * 1000f));
        }

        /// <summary>The chapter card at the start of a level ("Chapter 1" / "Honorable Intentions").</summary>
        public void ShowTitleCard(string titleKey, string subtitleKey, float seconds)
        {
            if (_chapter == null) return;
            _chapter.SetText("TEXT_CHAPTER_NAME", _layouts.Localize(titleKey));
            _chapter.SetText("TEXT_CHAPTER_DETAILS", _layouts.Localize(subtitleKey));
            SetVisible(_chapter.Root, true);
            _chapterShown = true;
            if (_objective != null) PlaceObjective();
            _titleTimer?.Pause();
            _titleTimer = _chapter.Root.schedule.Execute(() =>
            {
                SetVisible(_chapter.Root, false);
                _chapterShown = false;
            }).StartingIn((long)((seconds > 0f ? seconds : 5f) * 1000f));
        }

        /// <summary>
        /// An achievement was completed: the banner along the top (HUD_NOTIFICATION_ACHIEVEMENTS) with its icon and
        /// name, one after another if several come together.
        /// </summary>
        public void ShowAchievement(string titleKey, string icon)
        {
            if (_achievement == null) return;
            _achievementQueue.Enqueue((titleKey, icon));
            if (_achievementTimer == null) NextAchievement();
        }

        private void NextAchievement()
        {
            if (_achievementQueue.Count == 0)
            {
                _achievementTimer = null;
                return;
            }
            var (title, icon) = _achievementQueue.Dequeue();
            _achievement.SetText("TEXT_NAME", _layouts.Localize(title));
            var sprite = _layouts.Sprites.Get(icon);
            _achievementIcon.style.backgroundImage = sprite != null ? new StyleBackground(sprite) : StyleKeyword.None;
            _achievementStart = Time.unscaledTime;
            SlideAchievement(AchievementSlide);
            SetVisible(_achievement.Root, true, instant: true);
            _achievementTimer = _achievement.Root.schedule.Execute(UpdateAchievement).Every(16);
        }

        /// <summary>
        /// AchievementNotificationLayer: the banner slides down from 50 reference pixels above its place at 0.07 a
        /// millisecond (state 1), stays 3 s (state 2), slides back up the same way (state 3), then the next one comes.
        /// </summary>
        private void UpdateAchievement()
        {
            var ms = (Time.unscaledTime - _achievementStart) * 1000f;
            var slideMs = AchievementSlide / AchievementSlidePerMs;
            if (ms < slideMs) SlideAchievement(AchievementSlide - ms * AchievementSlidePerMs);
            else if (ms < slideMs + AchievementHoldMs) SlideAchievement(0f);
            else if (ms < slideMs * 2f + AchievementHoldMs) SlideAchievement((ms - slideMs - AchievementHoldMs) * AchievementSlidePerMs);
            else
            {
                _achievementTimer?.Pause();
                SetVisible(_achievement.Root, false, instant: true);
                SlideAchievement(AchievementSlide);
                NextAchievement();
            }
        }

        private void SlideAchievement(float up) => _achievement.Root.style.translate = new Translate(0f, -up);

        /// <summary>
        /// The interaction icon over a usable object. <paramref name="screenPosition"/> is in screen pixels
        /// (bottom-left origin, as Camera.WorldToScreenPoint gives); null hides it. <paramref name="key"/> is the
        /// Interact binding on the current device (empty on touch, where tapping the icon is the action).
        /// </summary>
        public void SetInteractIcon(Vector2? screenPosition, string key, bool oxygen = false)
        {
            _ring.style.display = oxygen ? DisplayStyle.None : DisplayStyle.Flex;
            _o2Icon.style.display = oxygen ? DisplayStyle.Flex : DisplayStyle.None;
            if (screenPosition == null || Root.panel == null)
            {
                SetVisible(_interact, false);
                return;
            }
            var panel = RuntimePanelUtils.ScreenToPanel(Root.panel, new Vector2(screenPosition.Value.x, Screen.height - screenPosition.Value.y));
            _interact.style.left = panel.x / _scale - InteractIconSize * 0.5f;
            _interact.style.top = panel.y / _scale - InteractIconSize * 0.5f;
            if (!ReferenceEquals(key, _iconKey))
            {
                _iconKey = key;
                _interactKey.text = string.IsNullOrEmpty(key) ? string.Empty : PadIcons.Upper(key);
            }
            _ring.style.rotate = new Rotate(new Angle(Time.time / InteractSpinSeconds * 360f % 360f, AngleUnit.Degree));
            SetVisible(_interact, true);
        }

        /// <summary>
        /// The card over an item in reach, centred on <paramref name="screenPosition"/> (screen pixels, bottom-left
        /// origin) and <paramref name="screenHeight"/> pixels high, with the Interact key under it. An invalid card
        /// or a null position fades it out.
        /// </summary>
        private string _cardKeySource;

        public void SetPickupCard(PickupCard card, Vector2? screenPosition, float screenHeight, string key)
        {
            PickupCardOnScreen = null;
            if (!card.IsValid || screenPosition == null || Root.panel == null)
            {
                SetVisible(_cards, false);
                return;
            }
            var panel = RuntimePanelUtils.ScreenToPanel(Root.panel, new Vector2(screenPosition.Value.x, Screen.height - screenPosition.Value.y));
            var position = panel / _scale;
            // Screen pixels to stage pixels: the stage is the screen height in 320 reference pixels.
            var scale = screenHeight / Mathf.Max(1f, Screen.height) * ReferenceHeight / PickupCardHeight;
            // An item low in the view (most lie on the floor) would put its card half off the screen: keep the card,
            // and the key under it, on screen.
            var half = PickupCardHeight * 0.5f * scale;
            var stageWidth = Root.resolvedStyle.width / Mathf.Max(0.0001f, _scale);
            if (stageWidth > 2f * half) position.x = Mathf.Clamp(position.x, half, stageWidth - half);
            position.y = Mathf.Clamp(position.y, half, Mathf.Max(half, ReferenceHeight - half - InteractIconSize));
            if (_card.Show(card, position, scale) == null)
            {
                SetVisible(_cards, false);
                return;
            }
            // A refused item's card dips and comes back up (GameObjectPickup's 500 ms timer, alpha 0.6 to 1).
            var pulse = Time.unscaledTime - _pulseStart;
            _card.Current.style.opacity = pulse >= 0f && pulse < PulseSeconds ? Mathf.Lerp(PulseLow, 1f, pulse / PulseSeconds) : 1f;
            if (!ReferenceEquals(key, _cardKeySource))
            {
                _cardKeySource = key;
                _cardKey.text = string.IsNullOrEmpty(key) ? string.Empty : PadIcons.Upper(key);
            }
            _cardKey.style.left = position.x - InteractIconSize * 1.5f;
            _cardKey.style.top = position.y + PickupCardHeight * 0.5f * scale;
            SetVisible(_cards, true);
            var unit = Screen.height / ReferenceHeight;
            PickupCardOnScreen = (new Vector2(position.x * unit, Screen.height - position.y * unit), PickupCardHeight * scale * unit);
        }

        /// <summary>
        /// Where the item card is drawn now, its middle and its size in screen pixels (bottom-left origin), or null
        /// while there is none. It is kept on screen, so it can be a long way from the item: touch has to use this.
        /// </summary>
        public (Vector2 Centre, float Size)? PickupCardOnScreen { get; private set; }

        private const float PulseSeconds = 0.5f, PulseLow = 0.6f;
        private float _pulseStart = float.NegativeInfinity;

        /// <summary>The item in reach couldn't be taken (an ammo slot that is full): its card pulses.</summary>
        public void PulsePickupCard() => _pulseStart = Time.unscaledTime;

        /// <summary>Hides the in-world prompts (interaction icon, pickup card, kinesis markers) during a scripted scene.</summary>
        public void HidePrompts()
        {
            SetVisible(_interact, false);
            SetVisible(_cards, false);
            PickupCardOnScreen = null;
            SetKinesisMarkers(null);
            _cues.Hide();
        }

        /// <summary>
        /// The swipe arrow at <paramref name="screenPosition"/> (screen pixels, bottom-left origin) pointing
        /// <paramref name="angleRadians"/> from screen right with y down, with the key that does it under it.
        /// </summary>
        public void SetSwipeCue(Vector2 screenPosition, float angleRadians, string key)
        {
            if (Root.panel == null) return;
            var panel = RuntimePanelUtils.ScreenToPanel(Root.panel, new Vector2(screenPosition.x, Screen.height - screenPosition.y));
            var stage = new Vector2(Root.resolvedStyle.width / _scale, ReferenceHeight);
            _cues.ShowSwipe(panel / _scale, stage, angleRadians, key);
        }

        /// <summary>
        /// The swipe arrow as the touch game draws it, with <paramref name="word"/> along it: over
        /// <paramref name="screenPosition"/> (screen pixels, bottom-left origin; kept inside the edges), or with none at
        /// <paramref name="stagePoint"/> (reference pixels from the top-left), where the stomp / saw box is.
        /// </summary>
        public void SetTouchSwipeCue(Vector2? screenPosition, Vector2 stagePoint, float angleRadians, string word)
        {
            if (Root.panel == null) return;
            var stage = new Vector2(Root.resolvedStyle.width / _scale, ReferenceHeight);
            if (screenPosition.HasValue)
            {
                var p = screenPosition.Value;
                var panel = RuntimePanelUtils.ScreenToPanel(Root.panel, new Vector2(p.x, Screen.height - p.y));
                _cues.ShowTouchSwipe(panel / _scale, stage, angleRadians, word, clamp: true);
            }
            else
            {
                // The stomp / saw box is on the move side, the right one when the touch layout is swapped.
                if (TouchMirrored) stagePoint.x = stage.x - stagePoint.x;
                _cues.ShowTouchSwipe(stagePoint, stage, angleRadians, word, clamp: false);
            }
        }

        /// <summary>
        /// The tap prompt with the key to press: in its own place (a lurker's tug of war), or over
        /// <paramref name="screenPosition"/> (screen pixels, bottom-left origin), the swarm creature to tear off.
        /// </summary>
        public void SetTapCue(string key, Vector2? screenPosition = null)
        {
            Vector2? stagePoint = null;
            if (screenPosition.HasValue && Root.panel != null)
            {
                var p = screenPosition.Value;
                stagePoint = RuntimePanelUtils.ScreenToPanel(Root.panel, new Vector2(p.x, Screen.height - p.y)) / _scale;
            }
            _cues.ShowTap(key, stagePoint);
        }

        public void HideGestureCues() => _cues.Hide();

        /// <summary>
        /// The kinesis marker (hud/hud_telekinesis_on) over each prop kinesis could lift
        /// (Hud::renderHUDInteractTelekinesis), at screen positions in pixels with a bottom-left origin.
        /// </summary>
        private static readonly Color KinesisMarkerColor = new Color32(110, 225, 225, 255);

        public void SetKinesisMarkers(IReadOnlyList<Vector2> screenPositions)
        {
            var count = screenPositions != null && Root.panel != null ? screenPositions.Count : 0;
            while (_kinesisMarkers.Count < count)
            {
                var marker = new VisualElement { name = "kinesis-marker", pickingMode = PickingMode.Ignore };
                marker.style.position = Position.Absolute;
                marker.style.width = marker.style.height = KinesisMarkerSize;
                if (_kinesisSprite != null) marker.style.backgroundImage = new StyleBackground(_kinesisSprite);
                // The sprite is white; the game draws it in its interaction blue (tweak colour 110, 225, 225).
                marker.style.unityBackgroundImageTintColor = KinesisMarkerColor;
                SetVisible(marker, false, instant: true);
                _stage.Add(marker);
                _kinesisMarkers.Add(marker);
            }
            for (var i = 0; i < _kinesisMarkers.Count; i++)
            {
                var marker = _kinesisMarkers[i];
                if (i >= count)
                {
                    SetVisible(marker, false);
                    continue;
                }
                var screen = screenPositions[i];
                var panel = RuntimePanelUtils.ScreenToPanel(Root.panel, new Vector2(screen.x, Screen.height - screen.y));
                marker.style.left = panel.x / _scale - KinesisMarkerSize * 0.5f;
                marker.style.top = panel.y / _scale - KinesisMarkerSize * 0.5f;
                SetVisible(marker, true);
            }
        }

        /// <summary>Rewrites the visible hint for the device the player just switched to.</summary>
        public void OnDeviceChanged()
        {
            if (_tutorial == null || _tutorial.Root.resolvedStyle.opacity <= 0f || _hintId == null) return;
            if (!RenderHint()) SetVisible(_tutorial.Root, false);
        }

        /// <summary>Clears everything (level change).</summary>
        public void Clear()
        {
            _hintTimer?.Pause();
            _titleTimer?.Pause();
            _objectiveTimer?.Pause();
            _hintId = null;
            _chapterShown = false;
            foreach (var view in _views) SetVisible(view.Root, false, instant: true);
            SetVisible(_interact, false, instant: true);
            _cues.Hide();
            SetVisible(_cards, false, instant: true);
            PickupCardOnScreen = null;
            foreach (var marker in _kinesisMarkers) SetVisible(marker, false, instant: true);
        }

        private void ShowObjective(string titleKey)
        {
            if (_objective == null) return;
            _objective.SetText("TEXT_OBJECTIVES", _layouts.Localize(titleKey));
            PlaceObjective();
            SetVisible(_objective.Root, true);
            _objectiveTimer?.Pause();
            _objectiveTimer = _objective.Root.schedule.Execute(() => SetVisible(_objective.Root, false))
                .StartingIn((long)(ObjectiveSeconds * 1000f));
        }

        private bool RenderHint()
        {
            var text = _prompts.Text(_hintId, _device(), _layouts.Localize(_hintTextKey));
            if (text == null) return false;
            _tutorial.SetText("TEXT", text);
            return true;
        }

        private readonly Dictionary<string, TutorialGestureView> _gestures = new();
        private TutorialGestureView _gesture;

        /// <summary>
        /// On touch, a tutorial with a gesture picture the port knows (TutorialAnim): its HUD_TUTORIAL_* layout,
        /// animated, with the text in its own panel. False to fall back to the text panel.
        /// </summary>
        private bool ShowGesture(string gestureId, string tutorialId, string titleKey, string textKey)
        {
            if (_device() != ControlDevice.Touch || string.IsNullOrEmpty(gestureId) || !TutorialGestureView.Knows(tutorialId))
                return false;
            if (!_gestures.TryGetValue(gestureId, out var gesture))
            {
                var view = AddLayout(gestureId);
                if (view == null) return false;
                gesture = new TutorialGestureView(gestureId, view);
                _gestures[gestureId] = gesture;
                Arrange();
            }
            if (_gesture != null && _gesture != gesture) _gesture.Stop();
            if (_tutorial != null) SetVisible(_tutorial.Root, false);
            _hintTimer?.Pause();
            _gesture = gesture;
            gesture.Start(tutorialId, _layouts.Localize(titleKey), _layouts.Localize(textKey), _touchRig, RememberedTutorialActions);
            return true;
        }

        /// <summary>Each frame: plays the touch tutorial's animation; it closes once the player has done it.</summary>
        public void UpdateTutorialGesture(float deltaSeconds, in TutorialProgress progress)
        {
            if (_gesture == null) return;
            // Touch put down: the picture no longer applies.
            if (_device() != ControlDevice.Touch) _gesture.End();
            _gesture.Update(deltaSeconds, progress);
            if (!_gesture.Active) _gesture = null;
        }

        /// <summary>The RIG buttons touch keeps on screen during play (see <see cref="TouchRigView"/>).</summary>
        public TouchRigView CreateTouchRig(DeadSpace.UI.Screens.IRig rig)
        {
            _rig = rig;
            return _touchRig = new(AddLayout("HUD_RIG"), rig) { Mirrored = _touchMirrored };
        }

        /// <summary>Accessibility > Mirror menus: a weapon change shows its icon where the mirrored RIG menu has it.</summary>
        public bool MirrorMenus { get; set; }

        // What Isaac owns, for where the add-on rifle's button sits when a weapon change shows it.
        private DeadSpace.UI.Screens.IRig _rig;

        private TouchRigView _touchRig;

        /// <summary>The touch layout is swapped (left-handed): the touch buttons and the swipe box change sides.</summary>
        public bool TouchMirrored
        {
            get => _touchMirrored;
            set
            {
                _touchMirrored = value;
                if (_touchRig != null) _touchRig.Mirrored = value;
            }
        }

        private bool _touchMirrored;

        /// <summary>
        /// Actions the player did before (kept in the save, as the original's tutorial flags are): a tutorial waiting
        /// for one of them closes as soon as it has opened.
        /// </summary>
        public TutorialActions RememberedTutorialActions { get; set; }

        private LayoutView AddLayout(string id)
        {
            if (!_layouts.Document.TryGetLayout(id, out var layout)) return null;
            var view = new LayoutView(layout, _layouts);
            _views.Add(view);
            _stage.Add(view.Root);
            return view;
        }

        /// <summary>Scales the stage to the screen height and lays the layouts out over its width.</summary>
        private void Arrange()
        {
            // The subtitle layer stays laid out while a cutscene has the HUD itself away.
            var sized = Root.resolvedStyle.width > 0f ? Root : SubtitleRoot;
            var width = sized.resolvedStyle.width;
            var height = sized.resolvedStyle.height;
            if (width <= 0f || height <= 0f) return;
            _scale = height / ReferenceHeight;
            var stageWidth = width / _scale;
            _stage.style.width = stageWidth;
            _stage.style.height = ReferenceHeight;
            _stage.style.scale = new Scale(new Vector3(_scale, _scale, 1f));
            // The area the corner pieces are laid out over: the whole width, or a centred 16:9 part of it.
            var area = _limited ? Mathf.Min(stageWidth, ReferenceHeight * WidestAspect) : stageWidth;
            var inset = (stageWidth - area) * 0.5f;
            foreach (var view in _views)
            {
                var full = _fullWidth.Contains(view);
                view.Root.style.left = full ? 0f : inset;
                view.Root.style.top = 0;
                view.Arrange(full ? stageWidth : area, ReferenceHeight);
            }
            _subtitleStage.style.width = stageWidth;
            _subtitleStage.style.height = ReferenceHeight;
            _subtitleStage.style.scale = new Scale(new Vector3(_scale, _scale, 1f));
            if (_subtitle != null)
            {
                // Laid out narrower by its size, then scaled up to the area's width: a larger subtitle wraps
                // into more lines instead of running off the sides.
                var subtitleWidth = area / Mathf.Max(0.1f, _subtitleScale);
                // Centred in the area: it scales about its own bottom centre.
                _subtitle.Root.style.left = inset + (area - subtitleWidth) * 0.5f;
                _subtitle.Root.style.top = 0;
                _subtitle.Arrange(subtitleWidth, ReferenceHeight);
                StyleSubtitle(subtitleWidth);
            }
            // The checkpoint layout is centred on the screen; move it into the corner.
            if (_checkpoint != null)
                _checkpoint.Root.style.translate = new Translate(area * 0.5f - CheckpointInset, CheckpointInset - ReferenceHeight * 0.5f);
            _crosshair.style.left = stageWidth * 0.5f - CrosshairSize * 0.5f;
            _crosshair.style.top = ReferenceHeight * 0.5f - CrosshairSize * 0.5f;
            foreach (var view in new[] { Popup.Confirm, Popup.Notice })
            {
                if (view == null) continue;
                view.Root.style.left = inset;
                view.Root.style.top = 0;
                view.Arrange(area, ReferenceHeight);
            }
        }

        private VisualElement _subtitleBox;

        /// <summary>
        /// The subtitle's size (the box grown from the bottom centre of the screen, so a larger one rises rather
        /// than running off the bottom) and the dark box fitted behind its lines.
        /// </summary>
        private void StyleSubtitle(float area)
        {
            var label = _subtitle.Find(SubtitleText) as Label;
            if (label == null) return;
            _subtitle.Root.style.transformOrigin = new TransformOrigin(area * 0.5f, ReferenceHeight, 0f);
            _subtitle.Root.style.scale = new Scale(new Vector3(_subtitleScale, _subtitleScale, 1f));
            FitSubtitleBox(label);
        }

        // The subtitle frame (framework/subs_bg.tif, 41 high): its blue lines run 5-6 and 35-36 down it.
        private const float FrameInnerTop = 6f / 41f, FrameInnerBottom = 35f / 41f;

        /// <summary>
        /// The box fills the subtitle frame between its blue lines, the whole width of the frame, drawn under the
        /// frame so the lines stay on top.
        /// </summary>
        private void FitSubtitleBox(Label label)
        {
            var left = _subtitle.Find("BG_LEFT");
            var right = _subtitle.Find("BG_RIGHT");
            if (left == null || right == null || left.parent == null) return;
            if (_subtitleBox == null)
            {
                _subtitleBox = new VisualElement { name = "subtitle-box", pickingMode = PickingMode.Ignore };
                _subtitleBox.style.position = Position.Absolute;
                left.parent.Insert(0, _subtitleBox);
            }
            var show = _subtitleBackground > 0f && !string.IsNullOrEmpty(label.text);
            _subtitleBox.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            if (!show) return;
            var x = left.style.left.value.value;
            var top = left.style.top.value.value;
            var height = left.style.height.value.value;
            _subtitleBox.style.left = x;
            _subtitleBox.style.width = right.style.left.value.value + right.style.width.value.value - x;
            _subtitleBox.style.top = top + height * FrameInnerTop;
            _subtitleBox.style.height = height * (FrameInnerBottom - FrameInnerTop);
            _subtitleBox.style.backgroundColor = new Color(0f, 0f, 0f, _subtitleBackground);
        }

        // Built once: SetVisible runs every frame for the interaction icon.
        private static readonly StyleList<TimeValue> Fade = new(new List<TimeValue> { new(FadeSeconds, TimeUnit.Second) });
        private static readonly StyleList<TimeValue> Instant = new(new List<TimeValue> { new(0f, TimeUnit.Second) });
        private static readonly StyleList<StylePropertyName> Opacity = new(new List<StylePropertyName> { new("opacity") });

        private static void SetVisible(VisualElement element, bool visible, bool instant = false)
        {
            var target = visible ? 1f : 0f;
            if (!instant && Mathf.Approximately(element.style.opacity.value, target) && element.style.opacity.keyword == StyleKeyword.Undefined) return;
            element.style.transitionDuration = instant ? Instant : Fade;
            element.style.transitionProperty = Opacity;
            element.style.opacity = target;
        }
    }
}
