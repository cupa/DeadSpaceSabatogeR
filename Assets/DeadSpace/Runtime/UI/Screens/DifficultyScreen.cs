using System;
using DeadSpace.UI.Layouts;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Screens
{
    /// <summary>
    /// Select Difficulty, before a new game: UI_DIFFICULTY2 (Easy, Normal) until the game has been finished once,
    /// then UI_DIFFICULTY (Easy, Normal, Hard, Nightmare). A press picks a difficulty (the button stays lit);
    /// pressing the picked one again, or OK, starts the game. OK is greyed out until one is picked.
    /// From Select Profile (LayerMainMenu state 10) Back returns there; before the first game (LayerDifficulty, over
    /// black) there is no going back. Both offer Nightmare once it is unlocked.
    /// Difficulties are SaveGame::Difficulty's numbers: 0 Normal, 1 Hard, 2 Easy, 3 Nightmare.
    /// </summary>
    public sealed class DifficultyScreen : FrontEndScreen
    {
        public const int None = -1, Normal = 0, Hard = 1, Easy = 2, Nightmare = 3;
        private const float DisabledOpacity = 0.35f;

        private readonly MenuButton[] _choices = new MenuButton[4];
        private readonly MenuButton _ok, _back, _unlock;
        private readonly string _unlockKey;
        private int _picked = None;
        // The Unlock All / Reset Unlock button's gap from the screen's top and right edges (reference pixels).
        private const float UnlockMargin = 8f;
        // The confirm button's own frame (UI_BUTTON_BOTTOM_SMALL), widened for a label instead of its icon. The label
        // takes the font of the labelled bottom button (UI_BUTTON_BOTTOM_LARGE's BTN_TEXT_OFF).
        private const string UnlockLayout = "UI_BUTTON_BOTTOM_SMALL", LabelLayout = "UI_BUTTON_BOTTOM_LARGE";
        private const float UnlockHeight = 36f;
        // The frame hugs its label: this much either side of the text (reference pixels), and never narrower.
        private const float LabelPad = 7f, MinUnlockWidth = 48f;
        // Kept small so it doesn't stand out: the label at this share of its font's size, the frame this tall.
        private const float LabelScale = 0.8f, FrameHeight = 26f;
        // How much bigger the lit frame is on every side (reference pixels).
        private const float LitGrow = 2f;
        // The frame's angled corners keep their shape as it widens (texture pixels cut off each side).
        private const int FrameSlice = 14;
        private static readonly string[] FrameParts = { "BTN_OFF", "BTN_ON", "BTN_REGION" };
        private Label _unlockLabel;
        private float _frameWidth = -1f;

        /// <summary>A difficulty was settled on: the game starts with it.</summary>
        public event Action<int> DifficultyChosen;

        /// <summary>Unlock All (confirmed) or Reset Unlock was pressed: the screen is to be rebuilt.</summary>
        public event Action UnlockToggled;

        /// <param name="unlockKey">The top-right button's label ("UNLOCK_ALL" or "RESET_UNLOCK"), or null for none.</param>
        public DifficultyScreen(LayoutContext layouts, VisualElement parent, bool full, bool fromProfiles, string unlockKey = null)
            : base(layouts, parent, full ? "UI_DIFFICULTY" : "UI_DIFFICULTY2", "UI_DIFFICULTY")
        {
            if (View == null) return;
            _unlockKey = unlockKey;
            _choices[Easy] = Choice("BTN_EASY", "EASY", Easy);
            _choices[Normal] = Choice("BTN_NORMAL", "NORMAL", Normal);
            _choices[Hard] = Choice("BTN_HARD", "HARD", Hard);
            _choices[Nightmare] = Choice("BTN_NIGHTMARE", "DIFF_NIGHT", Nightmare);
            _ok = Add(View.Child("BTN_OK"), "OK", Start);
            _back = Buttons.Find(b => b.Icon == "BACK");
            if (!fromProfiles && _back != null) Remove(_back);
            if (!fromProfiles) Root.style.backgroundColor = Color.black;
            _unlock = UnlockButton();
        }

        /// <summary>
        /// The port's Unlock All / Reset Unlock, top right: the confirm button's frame alone, no icon and none of the
        /// bottom bar's brackets, widened to hold its label. Laid out in OnArrange.
        /// </summary>
        private MenuButton UnlockButton()
        {
            if (_unlockKey == null || !Layouts.Document.TryGetLayout(UnlockLayout, out var layout)) return null;
            var view = new LayoutView(layout, Layouts);
            // Only the frame: the bottom bar (UI_BASE_BOTTOM_2, its brackets) goes. The icons stay hidden, as the
            // button is given none.
            foreach (var part in view.Root.Children())
                if (Array.IndexOf(FrameParts, part.name) < 0 && !part.name.StartsWith("ICON_", StringComparison.Ordinal))
                    part.style.display = DisplayStyle.None;
            var font = "FONT_LARGE_WHITE";
            if (Layouts.Document.TryGetLayout(LabelLayout, out var labelled))
                foreach (var e in labelled.Entities)
                    if (e.Name == "BTN_TEXT_OFF" && !string.IsNullOrEmpty(e.Font)) font = e.Font;
            var style = Layouts.Text(font);
            _unlockLabel = new Label(Text(_unlockKey)) { name = "unlock-label", pickingMode = PickingMode.Ignore };
            _unlockLabel.style.position = Position.Absolute;
            _unlockLabel.style.unityFontDefinition = style.Font;
            _unlockLabel.style.fontSize = style.Size * LabelScale;
            _unlockLabel.style.color = style.Color;
            _unlockLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
            _unlockLabel.style.whiteSpace = WhiteSpace.NoWrap;
            _unlockLabel.style.marginLeft = _unlockLabel.style.marginRight = _unlockLabel.style.marginTop = _unlockLabel.style.marginBottom = 0;
            _unlockLabel.style.paddingLeft = _unlockLabel.style.paddingRight = _unlockLabel.style.paddingTop = _unlockLabel.style.paddingBottom = 0;
            view.Root.Add(_unlockLabel);
            View.Root.Add(view.Root);
            return Add(view, null, PressUnlock);
        }

        private void PressUnlock()
        {
            Confirm(_unlockKey == "UNLOCK_ALL" ? "UNLOCK_ALL_CONFIRM" : "RESET_UNLOCK_CONFIRM", () => UnlockToggled?.Invoke());
        }

        protected override void OnArrange()
        {
            base.OnArrange();
            if (_unlock == null) return;
            var view = _unlock.View;
            var text = _unlockLabel.MeasureTextSize(_unlockLabel.text, 0f, VisualElement.MeasureMode.Undefined, 0f,
                VisualElement.MeasureMode.Undefined).x;
            var width = Mathf.Max(MinUnlockWidth, text + LabelPad * 2f);
            view.Root.style.left = StageWidth - width - UnlockMargin - LitGrow;
            view.Root.style.top = UnlockMargin;
            view.Arrange(width, UnlockHeight);
            // The layout places its frame at the confirm button's own width; stretch it out to the button's.
            VisualElement region = null;
            foreach (var name in FrameParts)
            {
                var part = view.Root.Q(name);
                if (part == null) continue;
                var w = part.style.width.value.value;
                if (name == "BTN_REGION") { region = part; if (_frameWidth < 0f) _frameWidth = w; }
            }
            if (region == null || _frameWidth <= 0f) return;
            // The lit image is drawn with a margin round its frame (the layout gives it a box that much bigger than
            // the unlit one's): measured before the frames are reshaped, as each arrange lays them out afresh.
            var offPart = view.Root.Q("BTN_OFF");
            var onPart = view.Root.Q("BTN_ON");
            var litInset = offPart != null && onPart != null
                ? Mathf.Max(0f, (onPart.style.width.value.value - offPart.style.width.value.value) * 0.5f) : 0f;
            var extra = width - _frameWidth - region.style.left.value.value * 2f;
            foreach (var name in FrameParts)
            {
                var part = view.Root.Q(name);
                if (part == null) continue;
                part.style.width = part.style.width.value.value + extra;
                part.style.unitySliceLeft = part.style.unitySliceRight = FrameSlice;
                part.style.unitySliceTop = part.style.unitySliceBottom = FrameSlice;
                // Shorter, its middle kept where it was.
                if (name == "BTN_REGION") continue;
                var h = part.style.height.value.value;
                part.style.top = part.style.top.value.value + (h - FrameHeight) * 0.5f;
                part.style.height = FrameHeight;
            }
            // The lit frame grows round the unlit one when the button is chosen: its box is the unlit one's, plus the
            // lit image's own margin, plus the growth.
            var frame = view.Root.Q("BTN_OFF") ?? region;
            var lit = view.Root.Q("BTN_ON");
            if (lit != null && frame != region)
            {
                var grow = litInset + LitGrow;
                lit.style.left = frame.style.left.value.value - grow;
                lit.style.top = frame.style.top.value.value - grow;
                lit.style.width = frame.style.width.value.value + grow * 2f;
                lit.style.height = frame.style.height.value.value + grow * 2f;
                // Its corners: the margin in the slice too, so they match the unlit frame's.
                var slice = FrameSlice + Mathf.RoundToInt(litInset * 2f);
                lit.style.unitySliceLeft = lit.style.unitySliceRight = slice;
                lit.style.unitySliceTop = lit.style.unitySliceBottom = slice;
            }
            // The label on the frame itself, and the frame (placed a little above the layout's top) the margin down.
            _unlockLabel.style.left = frame.style.left;
            _unlockLabel.style.top = frame.style.top;
            _unlockLabel.style.width = frame.style.width;
            _unlockLabel.style.height = frame.style.height;
            view.Root.style.top = UnlockMargin + LitGrow - Mathf.Min(0f, frame.style.top.value.value);
        }

        protected override MenuButton FirstFocus => _choices[Easy] ?? _choices[Normal];

        protected override void OnOpen()
        {
            _picked = None;
            base.OnOpen();
            ShowPicked();
        }

        protected override void OnFocusChanged(MenuButton button) => ShowPicked();

        /// <summary>A UI_BUTTON_STRETCH with its label on both halves.</summary>
        private MenuButton Choice(string entity, string label, int difficulty)
        {
            var view = View.Child(entity);
            if (view == null) return null;
            view.SetVisible("BTN_NONE", false);
            view.Child("BTN_ON")?.SetText("BTN_TEXT", Text(label));
            view.Child("BTN_OFF")?.SetText("BTN_TEXT", Text(label));
            return Add(view, null, () => Pick(difficulty));
        }

        /// <summary>LayerMainMenu::setDifficulty: the first press picks it, a second press goes on.</summary>
        private void Pick(int difficulty)
        {
            if (_picked == difficulty)
            {
                Start();
                return;
            }
            _picked = difficulty;
            ShowPicked();
        }

        private void Start()
        {
            if (_picked == None) return;
            DifficultyChosen?.Invoke(_picked);
        }

        /// <summary>The picked difficulty stays lit (LayoutButton::setSelected); OK is usable once there is one.</summary>
        private void ShowPicked()
        {
            for (var i = 0; i < _choices.Length; i++)
                _choices[i]?.SetLit(i == _picked || _choices[i] == Focus);
            _unlock?.SetLit(_unlock == Focus);
            if (_ok != null) _ok.View.Root.style.opacity = _picked == None ? DisabledOpacity : 1f;
        }
    }
}
