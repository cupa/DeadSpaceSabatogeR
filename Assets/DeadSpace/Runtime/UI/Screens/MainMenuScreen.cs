using System;
using DeadSpace.UI.Layouts;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Screens
{
    /// <summary>
    /// The main menu (UI_MAIN): Play, Options, Extras and Info along the bottom (UI_BUTTON_MAIN, each showing its
    /// own icon), the Dead Space logo above. The store/DLC and More Games buttons at the top, the news ticker and
    /// the banner belong to the phone version's online services and stay hidden.
    /// </summary>
    public sealed class MainMenuScreen : FrontEndScreen
    {
        // Use the unlit frame's width for both states so the pairs meet and their hit regions stay put.
        private const float ButtonWidth = 109f, Margin = 14f;

        private const float LineShare = 0.4f;
        private readonly VisualElement _header;
        private readonly VisualElement[] _fadeOrder;
        private readonly MenuButton _play, _options, _extras, _info;

        protected override bool Animates => _header != null;

        public event Action PlayChosen, OptionsChosen, ExtrasChosen, InfoChosen;

        /// <summary>Back on the main menu, confirmed: leave the game.</summary>
        public event Action ExitRequested;

        /// <summary>
        /// The next unlock to announce (Hard, New Game+) as the menu comes up, or null: each is shown in turn
        /// (LayerMainMenu states 5 and 6).
        /// </summary>
        public Func<string> NextNotice { get; set; }

        public MainMenuScreen(LayoutContext layouts, VisualElement parent) : base(layouts, parent, "UI_MAIN", null)
        {
            if (View == null) return;
            _header = View.Element("HEADER_MAIN");
            // Keep the original timing slots for the two online buttons and the ticker.
            _fadeOrder = new[] { View.Element("LOGO"), View.Element("BTN_DS"), View.Element("BTN_EA"),
                View.Element("BTN_PLAY"), View.Element("BTN_OPTIONS"), View.Element("BTN_EXTRAS"),
                View.Element("BTN_INFO"), View.Element("TEXT_TICKER") };
            _play = MainButton("BTN_PLAY", "STORY", "BTN_PLAY", () => PlayChosen?.Invoke());
            _options = MainButton("BTN_OPTIONS", "OPTIONS", "BTN_OPTIONS", () => OptionsChosen?.Invoke());
            _extras = MainButton("BTN_EXTRAS", "EXTRAS", "BTN_EXTRAS", () => ExtrasChosen?.Invoke());
            _info = MainButton("BTN_INFO", "INFO", "BTN_INFO", () => InfoChosen?.Invoke());
            View.Child("BTN_DS")?.Root.SetDisplay(false);
            View.Child("BTN_EA")?.Root.SetDisplay(false);
            View.SetVisible("BANNER", false);
            View.SetVisible("TEXT_TICKER", false);
        }

        /// <summary>
        /// A UI_BUTTON_MAIN: its lit and unlit halves (STORY_ON / STORY_OFF) each carry the four icons and the
        /// label; only this button's icon shows.
        /// </summary>
        private MenuButton MainButton(string entity, string icon, string label, Action press)
        {
            var view = View.Child(entity);
            if (view == null) return null;
            foreach (var half in new[] { "STORY_ON", "STORY_OFF" })
            {
                var part = view.Child(half);
                if (part == null) continue;
                part.SetVisible(name => name is "STORY" or "OPTIONS" or "EXTRAS" or "INFO" ? name == icon : null);
                part.SetText("BTN_TEXT", Text(label));
            }
            return Add(view, null, press);
        }

        protected override void ApplyTransition(float t, bool opening)
        {
            var progress = opening ? t : 1f - t;
            var line = Mathf.Clamp01(progress / LineShare);
            var content = Mathf.Clamp01((progress - LineShare) / (1f - LineShare));
            _header.style.scale = new Scale(new Vector3(line, 1f, 1f));
            _header.style.opacity = Mathf.Clamp01(line / 0.3f) * ScanlineFlicker(content);
            for (var i = 0; i < _fadeOrder.Length; i++)
                if (_fadeOrder[i] is { } element)
                    element.style.opacity = Mathf.Clamp01(content * _fadeOrder.Length - i);
        }

        // FadeUIAnimator's scanlines (HEADER_MAIN for the main menu): each element's turn to fade starts with the
        // background dropping to 0.7, which climbs back at 0.01 a millisecond.
        private const float FlickerLow = 0.7f, FlickerRecoverPerSecond = 10f;

        private float ScanlineFlicker(float content)
        {
            if (content <= 0f || content >= 1f || _fadeOrder.Length == 0) return 1f;
            var slots = content * _fadeOrder.Length;
            var slotSeconds = TransitionSeconds(true) * (1f - LineShare) / _fadeOrder.Length;
            var intoSlot = (slots - Mathf.Floor(slots)) * slotSeconds;
            return Mathf.Min(1f, FlickerLow + intoSlot * FlickerRecoverPerSecond);
        }

        protected override void OnArrange()
        {
            // Play and Options at the left edge, Extras and Info at the right, as far in as each other.
            var width = Mathf.Min(ButtonWidth, Mathf.Max(0f, StageWidth - Margin * 2f) / 4f);
            var right = Mathf.Max(Margin + 2f * width, StageWidth - Margin - 2f * width);
            Place(_play, Margin, width);
            Place(_options, Margin + width, width);
            Place(_extras, right, width);
            Place(_info, right + width, width);
        }

        private static void Place(MenuButton button, float left, float width)
        {
            if (button == null) return;
            var view = button.View;
            view.Root.style.left = left;
            view.Root.style.width = width;
            if (button.Region != view.Root)
            {
                button.Region.style.left = 0f;
                button.Region.style.width = width;
            }

            FitFrame(view.Child("STORY_OFF"), width, 0f);
            // The lit frame has a four-pixel glow outside each solid edge in its 121-pixel artwork.
            FitFrame(view.Child("STORY_ON"), width, 4f / 121f);
        }

        private static void FitFrame(LayoutView art, float width, float glowFraction)
        {
            var frame = art?.Element("BTN");
            if (frame == null) return;
            var sourceWidth = frame.style.width.value.value;
            if (sourceWidth <= 0f) return;

            var glow = sourceWidth * glowFraction;
            var scale = width / (sourceWidth - 2f * glow);
            var style = art.Root.style;
            style.left = -(frame.style.left.value.value + glow) * scale;
            style.transformOrigin = new TransformOrigin(0f, 0f);
            style.scale = new Scale(new Vector3(scale, 1f, 1f));
        }

        protected override void OnOpen()
        {
            base.OnOpen();
            Announce();
        }

        protected override void OnPopupAnswered(bool yes) => Announce();

        private void Announce()
        {
            var notice = NextNotice?.Invoke();
            if (notice != null) Notify(notice);
        }

        /// <summary>Back on the main menu asks to leave the game (EXIT_CONFIRMATION_POPUP).</summary>
        protected override void OnBack()
        {
            Sound?.Invoke(BackSound);
            Confirm("EXIT_CONFIRMATION_POPUP", () => ExitRequested?.Invoke());
        }
    }
}
