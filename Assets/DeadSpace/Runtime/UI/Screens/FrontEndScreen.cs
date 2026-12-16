using System;
using System.Collections.Generic;
using DeadSpace.UI.Layouts;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Screens
{
    /// <summary>
    /// A screen of the main menu (LayerMainMenu's layouts): drawn over the menu's 3D backdrop, with a header
    /// title, a set of buttons the controls move between and Back (BTN_BACK) to leave. Menu sounds go through
    /// <see cref="Sound"/>: select as the light moves, confirm on a press, back on leaving.
    /// </summary>
    public abstract class FrontEndScreen : MenuScreen
    {
        // OpenFadeRiseUIAnimator gives the moving borders 40% of its 1.1 seconds, then reveals the contents.
        private const float BorderShare = 0.4f;
        private readonly VisualElement _topBorder, _bottomBorder, _scanlines;
        private readonly bool _fadeLayout;
        private readonly List<VisualElement> _staggered = new();
        private readonly List<VisualElement> _contents = new();
        private readonly List<VisualElement> _footer = new();

        protected override bool Animates => _fadeLayout || (_topBorder != null && _bottomBorder != null);
        protected override bool WaitForOpenAnimation => true;
        protected override float TransitionSeconds(bool opening) => 1.1f;
        protected override string OpenSound => null;
        protected override string CloseSound => null;

        private readonly Dictionary<MenuButton, Action> _presses = new();
        protected readonly List<MenuButton> Buttons = new();
        protected MenuButton Focus { get; private set; }

        /// <summary>Back was chosen (BTN_BACK or the Back control).</summary>
        public event Action BackChosen;

        protected FrontEndScreen(LayoutContext layouts, VisualElement parent, string layoutId, string titleKey)
            : base(layouts, parent, layoutId)
        {
            Root.style.backgroundColor = Color.clear;
            if (titleKey != null) SetTitle(titleKey);
            if (View == null) return;
            var options = View.Child("OPTIONS_WINDOW");
            var mapWindow = layoutId switch
            {
                "UI_CHAPTER_SELECT" => "SURVIVAL_CHAPTER_WINDOW",
                "UI_SURVIVAL_SELECT_TIMED" => "SURVIVAL_TIMED_WINDOW",
                "UI_SURVIVAL_SELECT_ENDLESS" => "SURVIVAL_ENDLESS_WINDOW",
                _ => null,
            };
            var window = options ?? View.Child(mapWindow);
            var header = View.Child("HEADER_MAIN") ?? window?.Child("HEADER_MAIN");
            _topBorder = header?.Element("HEADER_TOP");
            _bottomBorder = header?.Element("HEADER_BOTTOM");
            _scanlines = View.Element("BG_LINES");
            _fadeLayout = layoutId == "UI_CREDITS";
            if (!_fadeLayout && _topBorder != null && _bottomBorder != null && layoutId != "UI_MAIN")
                BindAnimation(layoutId, header, window, options?.Child("WINDOW_CONTENT"));
            var back = View.Child("BTN_BACK");
            if (back != null) Add(back, "BACK", Back);
        }

        private void BindAnimation(string layoutId, LayoutView header, LayoutView window, LayoutView optionsPane)
        {
            foreach (var name in new[] { "BTN_BACK", "BTN_HOME", "BTN_OK", "BTN_RESET", "BTN_DELETE" })
                if (View.Element(name) is { } button) _footer.Add(button);
            if (layoutId == "UI_PLAY" && View.Element("INFO_DESCRIPTIONS") is { } descriptions)
                _footer.Add(descriptions);

            var order = layoutId switch
            {
                "UI_HELP&INFO" => new[] { "BTN_ABOUT", "BTN_HELP", "BTN_END_USER_LICENCE_AGREEMENT",
                    "BTN_PRIVACY_POLICY", "BTN_TERMS_OF_SERVICE", "BTN_USAGE_SHARING" },
                "UI_EXTRAS" => new[] { "BTN_ACHIEVEMENTS", "BTN_WALLPAPER", "BTN_REGISTER_GAME" },
                "UI_PROFILE" => new[] { "BTN_PROFILE1", "BTN_PROFILE2", "BTN_PROFILE3" },
                "UI_DIFFICULTY" or "UI_DIFFICULTY2" => new[] { "BTN_EASY", "BTN_NORMAL", "BTN_HARD", "BTN_NIGHTMARE" },
                "UI_HELP" or "UI_HELP_PAUSE" or "UI_ABOUT" => new[] { "WINDOW" },
                "UI_PLAY" => new[] { "BTN_STORY", "BTN_CHAPTER", "BTN_ENDLESS", "BTN_TIMED" },
                "UI_OPTIONS_MAIN" or "HUD_OPTIONS" => new[] { "BTN_ARROW_LEFT", "BTN_ARROW_RIGHT" },
                "UI_CHAPTER_SELECT" or "UI_SURVIVAL_SELECT_TIMED" or "UI_SURVIVAL_SELECT_ENDLESS" =>
                    new[] { "BTN_ARROW_LEFT", "BTN_ARROW_RIGHT" },
                _ => Array.Empty<string>(),
            };

            if (optionsPane != null)
            {
                foreach (var name in new[] { "BTN_SFX", "BTN_MUSIC", "BTN_BRIGHTNESS", "BTN_LANGUAGE",
                    "BTN_SUBTITLES", "BTN_TUTORIALS", "BTN_AUTO_RELOAD", "BTN_FIRE_MODE", "BTN_SENSITIVITY", "BTN_INVERT_Y" })
                    if (optionsPane.Element(name) is { } row) _staggered.Add(row);
            }
            else if (window?.Element("WINDOW_CONTENT") is { } mapPane)
            {
                _staggered.Add(mapPane);
            }
            foreach (var name in order)
                if ((View.Child(name)?.Root ?? View.Element(name)) is { } element) _staggered.Add(element);

            var vignette = View.Element("BG_VIGNETTE");
            foreach (var element in View.Root.Children())
            {
                if (element == header.Root || element == _scanlines || element == vignette ||
                    _footer.Contains(element) || _staggered.Contains(element)) continue;
                if (element != window?.Root) _contents.Add(element);
                else
                {
                    // The pane's own translation positions the current page inside the window.
                    foreach (var child in element.Children())
                        if (child != header.Root && child != optionsPane?.Root && !_staggered.Contains(child))
                            _contents.Add(child);
                }
            }
        }

        // Elements a screen adds itself after the layout (the map cards): they fade with the first staggered part.
        private readonly List<VisualElement> _followers = new();

        /// <summary>Fades <paramref name="element"/> in and out with the window's contents.</summary>
        protected void FadeWithContents(VisualElement element)
        {
            if (element != null) _followers.Add(element);
        }

        protected override void ApplyTransition(float t, bool opening)
        {
            var progress = opening ? t : 1f - t;
            if (_fadeLayout)
            {
                View.Root.style.opacity = progress;
                return;
            }
            var border = Mathf.Clamp01(progress / BorderShare);
            var content = Mathf.Clamp01((progress - BorderShare) / (1f - BorderShare));
            var offset = (1f - border) * ReferenceHeight * 0.35f;
            _topBorder.style.translate = new Translate(0f, offset);
            _bottomBorder.style.translate = new Translate(0f, -offset);
            var borderAlpha = opening ? border : Mathf.Clamp01(border * 2f);
            _topBorder.style.opacity = _bottomBorder.style.opacity = borderAlpha;
            if (_scanlines != null) _scanlines.style.opacity = Mathf.Clamp01(content * 6.6f);
            foreach (var element in _contents) element.style.opacity = content;
            for (var i = 0; i < _staggered.Count; i++)
                _staggered[i].style.opacity = Mathf.Clamp01(content * _staggered.Count - i);
            var followerAlpha = _staggered.Count > 0 ? Mathf.Clamp01(content * _staggered.Count) : content;
            foreach (var element in _followers) element.style.opacity = followerAlpha;

            var footerOffset = (1f - content) * ReferenceHeight * 0.3f;
            foreach (var button in _footer) button.style.translate = new Translate(0f, footerOffset);
        }

        /// <summary>The header's title, as the string has it (most begin with "//", which the original shows).</summary>
        protected void SetTitle(string key) => View?.SetText("TEXT_HEADER", Text(key));

        protected string Text(string key) => Layouts.Localize != null ? Layouts.Localize(key) : key;

        /// <summary>Makes a sub-layout a button: lit by the controls or the pointer, pressed by Submit or a click.</summary>
        protected MenuButton Add(LayoutView view, string icon, Action press)
        {
            if (view == null) return null;
            MenuButton button = null;
            button = Button(view, icon, () => Press(button), () => Light(button));
            if (button == null) return null;
            _presses[button] = press;
            Buttons.Add(button);
            return button;
        }

        protected void Remove(MenuButton button)
        {
            if (button == null) return;
            button.View.Root.style.display = DisplayStyle.None;
            Buttons.Remove(button);
            _presses.Remove(button);
            if (Focus == button) Focus = null;
        }

        protected void Press(MenuButton button)
        {
            if (button == null || !_presses.TryGetValue(button, out var press)) return;
            Sound?.Invoke(button.Icon == "BACK" ? BackSound : ConfirmSound);
            press?.Invoke();
        }

        /// <summary>Lights a button (and puts out the last one).</summary>
        protected void Light(MenuButton button, bool quiet = false)
        {
            if (button == Focus) return;
            Focus?.SetLit(false);
            Focus = button;
            Focus?.SetLit(true);
            if (!quiet && button != null) Sound?.Invoke(SelectSound);
            OnFocusChanged(button);
        }

        protected virtual void OnFocusChanged(MenuButton button) { }

        /// <summary>The button lit when the screen opens.</summary>
        protected virtual MenuButton FirstFocus => Buttons.Count > 0 ? Buttons[0] : null;

        protected override void OnOpen()
        {
            foreach (var button in Buttons) button.SetLit(false);
            Focus = null;
            Light(FirstFocus, quiet: true);
        }

        protected override void OnNavigate(Vector2Int direction)
        {
            var next = Nearest(Buttons, Focus, direction);
            if (next != null) Light(next);
        }

        protected override void OnSubmit() => Press(Focus);

        protected override void OnBack()
        {
            Sound?.Invoke(BackSound);
            Back();
        }

        private void Back() => BackChosen?.Invoke();
    }
}
