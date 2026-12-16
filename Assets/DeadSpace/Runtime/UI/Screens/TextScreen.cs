using DeadSpace.UI.Layouts;
using DeadSpace.Input;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Screens
{
    /// <summary>
    /// A page of text in the menu's text window (UI_HELP, UI_ABOUT, UI_CREDITS: UI_HELP_WINDOW). The text is set
    /// in the window's text style (its pane's TEXT entity) in a scrolling view over the window's scroll region;
    /// up and down or the mouse wheel scroll it.
    /// </summary>
    public sealed class TextScreen : FrontEndScreen
    {
        private const float ScrollStep = 24f;
        private const float Inset = 8f;
        private readonly LayoutView _window;
        private readonly ScrollView _scroll;
        private readonly Label _text;

        public TextScreen(LayoutContext layouts, VisualElement parent, string layoutId, string titleKey)
            : base(layouts, parent, layoutId, titleKey)
        {
            if (View == null) return;
            View.Child("BTN_HOME")?.Root.SetDisplay(false);
            // UI_CREDITS carries a second, empty text window over its own.
            var first = true;
            View.SetVisible(name =>
            {
                if (name != "WINDOW") return null;
                var keep = first;
                first = false;
                return keep;
            });
            _window = View.Child("WINDOW");
            if (_window == null) return;
            var pane = _window.Child("WINDOW_CONTENT");
            var template = pane?.Find("TEXT") as Label;
            pane?.Root.SetDisplay(false);

            _scroll = new ScrollView(ScrollViewMode.Vertical) { name = "text-scroll" };
            _scroll.style.position = Position.Absolute;
            _scroll.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            _scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _scroll.mouseWheelScrollSize = ScrollStep;
            _text = new Label { enableRichText = false };
            _text.style.whiteSpace = WhiteSpace.Normal;
            if (template != null)
            {
                _text.style.unityFontDefinition = template.style.unityFontDefinition;
                _text.style.fontSize = template.style.fontSize;
                _text.style.color = template.style.color;
                _text.style.unityTextAlign = template.style.unityTextAlign;
                _text.userData = template.userData;
            }
            _scroll.Add(_text);
            _window.Root.Add(_scroll);
            // The window's scroll bar (ScrollingTextWindow's SmallScrollbar), which can be dragged.
            LayoutScrollBar.ForScrollView(_window.Child("VSCROLLER"), _scroll, vertical: true, () => IsOpen);
        }

        public void SetText(string text)
        {
            if (_text == null) return;
            // Plain text as written (the credits and legal text may hold a '<'), except a page with controller icons.
            _text.enableRichText = text != null && text.Contains("<sprite", System.StringComparison.Ordinal);
            _text.text = _text.userData is true ? (text == null ? null : PadIcons.Upper(text)) : text;
            _scroll.scrollOffset = Vector2.zero;
        }

        protected override void OnNavigate(Vector2Int direction)
        {
            if (direction.y == 0 || _scroll == null) return;
            _scroll.scrollOffset += new Vector2(0f, -direction.y * ScrollStep);
        }

        protected override void OnArrange()
        {
            var region = _window?.Find("SCROLL_WINDOW");
            if (region == null || _scroll == null) return;
            _scroll.style.left = region.style.left.value.value + Inset;
            _scroll.style.top = region.style.top.value.value + Inset;
            _scroll.style.width = region.style.width.value.value - Inset * 2f;
            _scroll.style.height = region.style.height.value.value - Inset * 2f;
        }
    }
}
