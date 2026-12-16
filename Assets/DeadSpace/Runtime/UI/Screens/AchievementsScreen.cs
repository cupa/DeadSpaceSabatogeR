using System.Collections.Generic;
using DeadSpace.UI.Layouts;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Screens
{
    /// <summary>An achievement as the list shows it.</summary>
    public readonly struct AchievementLine
    {
        public readonly string TitleKey, DescriptionKey, LargeIcon;
        public readonly bool Completed;

        public AchievementLine(string titleKey, string descriptionKey, string largeIcon, bool completed)
        {
            TitleKey = titleKey;
            DescriptionKey = descriptionKey;
            LargeIcon = largeIcon;
            Completed = completed;
        }
    }

    /// <summary>
    /// Achievements (UI_ACHIEVEMENTS, AchievementsWindow): the list of them (UI_BUTTON_STRETCH_ACHIEVEMENTS, a tick
    /// on those done and a padlock on the rest) beside the lit one's large icon in its ring and its goal written
    /// under it. Up and down or the mouse move the light; the list scrolls to keep it in view.
    /// </summary>
    public sealed class AchievementsScreen : FrontEndScreen
    {
        private const float ItemHeight = 44f;
        private const float LockedIconAlpha = 0.35f;

        private readonly LayoutView _window;
        private readonly ScrollView _list;
        private readonly VisualElement _icon;
        private readonly List<LayoutView> _items = new();
        private IReadOnlyList<AchievementLine> _lines = new List<AchievementLine>();
        private int _lit;

        public AchievementsScreen(LayoutContext layouts, VisualElement parent) : base(layouts, parent, "UI_ACHIEVEMENTS", "UI_ACHIEVEMENTS")
        {
            if (View == null) return;
            View.Child("BTN_HOME")?.Root.SetDisplay(false);
            _window = View.Child("ACHIEVEMENTS_WINDOW");
            if (_window == null) return;
            _window.Child("WINDOW_CONTENT")?.Root.SetDisplay(false);

            _list = new ScrollView(ScrollViewMode.Vertical) { name = "achievement-list" };
            _list.style.position = Position.Absolute;
            _list.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            _list.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _list.mouseWheelScrollSize = ItemHeight;
            _window.Root.Add(_list);
            // The window's scroll bar (ScrollingWindow's SmallScrollbar), which can be dragged.
            LayoutScrollBar.ForScrollView(_window.Child("VSCROLLER"), _list, vertical: true, () => IsOpen);

            _icon = new VisualElement { name = "achievement-icon", pickingMode = PickingMode.Ignore };
            _icon.style.position = Position.Absolute;
            _window.Child("ICONS_LARGE")?.Root.Add(_icon);
        }

        public void SetAchievements(IReadOnlyList<AchievementLine> lines)
        {
            _lines = lines;
            if (_list == null) return;
            _list.Clear();
            _items.Clear();
            if (!Layouts.Document.TryGetLayout("UI_BUTTON_STRETCH_ACHIEVEMENTS", out var layout)) return;
            for (var i = 0; i < lines.Count; i++)
            {
                var index = i;
                var item = new LayoutView(layout, Layouts);
                item.Root.style.position = Position.Relative;
                item.Root.style.height = ItemHeight;
                item.Root.style.flexShrink = 0;
                item.Root.pickingMode = PickingMode.Position;
                item.Root.RegisterCallback<PointerDownEvent>(e => { if (e.button == 0) Select(index); });
                item.SetVisible("BTN_NONE", false);
                foreach (var half in new[] { "BTN_ON", "BTN_OFF" })
                {
                    var part = item.Child(half);
                    if (part == null) continue;
                    part.SetText("BTN_TEXT", Text(lines[i].TitleKey));
                    part.SetVisible(name => name.StartsWith("ICON_TICK") ? lines[index].Completed
                        : name.StartsWith("ICON_LOCK") ? !lines[index].Completed : null);
                }
                _items.Add(item);
                _list.Add(item.Root);
            }
            _lit = 0;
            OnArrange();
            Select(0, quiet: true);
        }

        protected override void OnNavigate(Vector2Int direction)
        {
            if (direction.y != 0) Select(_lit - direction.y);
        }

        private void Select(int index, bool quiet = false)
        {
            if (_lines.Count == 0) return;
            index = Mathf.Clamp(index, 0, _lines.Count - 1);
            if (!quiet && index != _lit) Sound?.Invoke(SelectSound);
            _lit = index;
            for (var i = 0; i < _items.Count; i++)
            {
                _items[i].SetVisible("BTN_ON", i == _lit);
                _items[i].SetVisible("BTN_OFF", i != _lit);
            }
            var line = _lines[_lit];
            _window?.Child("TEXT_BASE")?.SetText("TEXT", Text(line.DescriptionKey));
            var sprite = Layouts.Sprites.Get(line.LargeIcon);
            _icon.style.backgroundImage = sprite != null ? new StyleBackground(sprite) : StyleKeyword.None;
            _icon.style.opacity = line.Completed ? 1f : LockedIconAlpha;
            if (sprite != null)
            {
                // Centred in the ring's inner circle (UI_ACHIEVEMENTS_ICON_MAIN: CIRCLE2, 148 across at 4,3).
                var size = Mathf.Min(DeadSpace.Import.UiSpriteLibrary.SizeOf(sprite).x, 140f);
                _icon.style.width = _icon.style.height = size;
                _icon.style.left = 78f - size * 0.5f;
                _icon.style.top = 77f - size * 0.5f;
            }
            if (_lit < _items.Count) _list.ScrollTo(_items[_lit].Root);
        }

        protected override void OnArrange()
        {
            if (_window == null || _list == null) return;
            // The list fills the window's scroll region (SCROLL_WINDOW: 9,42 to 251 short of the right and 65 short
            // of the foot), which ends where the scroll bar (VSCROLLER) starts.
            var region = _window.Find("SCROLL_WINDOW");
            var left = Length(region?.style.left, 9f);
            var top = Length(region?.style.top, 42f);
            var width = Length(region?.style.width, _window.Width - 251f - left);
            var height = Length(region?.style.height, _window.Height - 65f - top);
            _list.style.left = left;
            _list.style.top = top;
            _list.style.width = width;
            _list.style.height = height;
            foreach (var item in _items)
            {
                item.Root.style.width = width;
                item.Arrange(width, ItemHeight);
            }
        }

        private static float Length(StyleLength? length, float fallback) =>
            length is { keyword: StyleKeyword.Undefined } set && set.value.value > 0f ? set.value.value : fallback;
    }
}
