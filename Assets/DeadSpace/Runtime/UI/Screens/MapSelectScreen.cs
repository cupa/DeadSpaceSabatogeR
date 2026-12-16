using System;
using System.Collections.Generic;
using DeadSpace.Formats.Ui;
using DeadSpace.UI.Layouts;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Screens
{
    /// <summary>
    /// A row of map or level cards in the window's scroll area (ScrollingWindow: SurvivalWindow / ChapterSelectWindow),
    /// as many as fit side by side (two), the arrows paging through them and left / right moving the light; OK or a
    /// press plays the lit one. Survival's Map Select (UI_SURVIVAL_SELECT_TIMED / _ENDLESS) shows each map's bests;
    /// Chapter Select (UI_CHAPTER_SELECT) shows the story's levels, those not reached yet with the lock and not
    /// playable.
    /// </summary>
    public sealed class SurvivalSelectScreen : FrontEndScreen
    {
        private const float ReferenceWidth = 480f, ReferenceHeight2 = 320f;

        private readonly IReadOnlyList<SurvivalMapCard> _maps;
        private readonly List<MenuButton> _cards = new();
        private readonly List<LayoutView> _cardViews = new();
        // The scroll area's corners and a card's width, to lay the cards out on the stage's real width.
        private LayoutEntity _scroll;
        private float _cardWidth;
        private readonly bool _showTime, _showBests;
        private readonly int _perPage = 1;
        private int _index, _page;

        public event Action<int> MapChosen;

        /// <summary>Survival's Map Select.</summary>
        public SurvivalSelectScreen(LayoutContext layouts, VisualElement parent, bool timed, IReadOnlyList<SurvivalMapCard> maps)
            : this(layouts, parent, timed ? "UI_SURVIVAL_SELECT_TIMED" : "UI_SURVIVAL_SELECT_ENDLESS",
                timed ? "SURVIVAL_TIMED_WINDOW" : "SURVIVAL_ENDLESS_WINDOW", timed ? "SURV_TIMED" : "SURV_END", maps,
                showTime: !timed, showBests: true, start: 0) { }

        /// <summary>Chapter Select, starting on <paramref name="start"/>.</summary>
        public static SurvivalSelectScreen ChapterSelect(LayoutContext layouts, VisualElement parent, IReadOnlyList<SurvivalMapCard> levels, int start) =>
            new(layouts, parent, "UI_CHAPTER_SELECT", "SURVIVAL_CHAPTER_WINDOW", "CHAP_TITLE", levels, false, false, start);

        private SurvivalSelectScreen(LayoutContext layouts, VisualElement parent, string layoutId, string window, string title,
            IReadOnlyList<SurvivalMapCard> maps, bool showTime, bool showBests, int start)
            : base(layouts, parent, layoutId, null)
        {
            _maps = maps;
            _showTime = showTime;
            _showBests = showBests;
            _index = maps.Count > 0 ? Mathf.Clamp(start, 0, maps.Count - 1) : 0;
            if (View == null) return;
            var view = View.Child(window);
            view?.SetText("TEXT_HEADER", Text(title));
            var pane = view?.Child("WINDOW_CONTENT");
            var paneItem = pane?.Layout.Find("SURVIVAL_ITEM");
            var scroll = view?.Layout.Find("SCROLL_WINDOW");
            if (view != null && paneItem != null && scroll != null && scroll.Vertices.Count >= 2 &&
                layouts.Document.TryGetLayout(paneItem.SubLayout, out var itemLayout))
            {
                // The pane's own card stays hidden: the cards are laid in the scroll area like the original's items.
                pane.SetVisible("SURVIVAL_ITEM", false);
                var (sx0, sy0) = scroll.Vertices[0].Resolve(ReferenceWidth, ReferenceHeight2);
                var (sx1, _) = scroll.Vertices[1].Resolve(ReferenceWidth, ReferenceHeight2);
                var (w, h) = ItemSize(itemLayout, paneItem);
                _perPage = Mathf.Max(1, Mathf.FloorToInt((sx1 - sx0 + 1f) / w));
                _scroll = scroll;
                _cardWidth = w;
                var left = sx0 + ((sx1 - sx0) - _perPage * w) * 0.5f;
                for (var i = 0; i < _perPage; i++)
                {
                    var card = new LayoutView(itemLayout, layouts);
                    card.Root.style.left = left + i * w;
                    card.Root.style.top = sy0;
                    card.Arrange(w, h);
                    view.Root.Add(card.Root);
                    FadeWithContents(card.Root);
                    var slot = i;
                    _cardViews.Add(card);
                    _cards.Add(Add(card, null, () => Choose(_page * _perPage + slot)));
                }
            }
            Add(View.Child("BTN_ARROW_LEFT"), null, () => Page(-1));
            Add(View.Child("BTN_ARROW_RIGHT"), null, () => Page(1));
            Add(View.Child("BTN_OK"), "OK", () => Choose(_index));
            View.Child("BTN_HOME")?.Root.SetDisplay(false);
            _page = _index / _perPage;
            Show();
        }

        /// <summary>A card's size: its button region (or, failing that, the pane's rect for it).</summary>
        /// <summary>
        /// The scroll area is anchored to the window's edges, which stretch with the screen: on a screen wider than
        /// 480 the cards are centred on that, not on the 480 the layout was drawn for (they sat off to the left).
        /// </summary>
        protected override void OnArrange()
        {
            base.OnArrange();
            if (_scroll == null || _cardViews.Count == 0) return;
            var (sx0, _) = _scroll.Vertices[0].Resolve(StageWidth, ReferenceHeight2);
            var (sx1, _) = _scroll.Vertices[1].Resolve(StageWidth, ReferenceHeight2);
            var left = sx0 + ((sx1 - sx0) - _cardViews.Count * _cardWidth) * 0.5f;
            for (var i = 0; i < _cardViews.Count; i++) _cardViews[i].Root.style.left = left + i * _cardWidth;
        }

        private static (float, float) ItemSize(Layout item, LayoutEntity paneItem)
        {
            var region = item.Find("BTN_REGION");
            var source = region != null && region.Vertices.Count >= 2 ? region : paneItem;
            var (x0, y0) = source.Vertices[0].Resolve(ReferenceWidth, ReferenceHeight2);
            var (x1, y1) = source.Vertices[1].Resolve(ReferenceWidth, ReferenceHeight2);
            const float pad = 0f;
            return (Mathf.Max(1f, Mathf.Abs(x1 - x0) + pad), Mathf.Max(1f, Mathf.Abs(y1 - y0) + pad));
        }

        protected override MenuButton FirstFocus => CardOf(_index) ?? (_cards.Count > 0 ? _cards[0] : null);

        private MenuButton CardOf(int index)
        {
            var slot = index - _page * _perPage;
            return slot >= 0 && slot < _cards.Count ? _cards[slot] : null;
        }

        protected override void OnFocusChanged(MenuButton button)
        {
            var slot = _cards.IndexOf(button);
            if (slot >= 0 && _page * _perPage + slot < _maps.Count) _index = _page * _perPage + slot;
        }

        protected override void OnNavigate(Vector2Int direction)
        {
            if (direction.x != 0 && direction.y == 0 && _maps.Count > 0)
            {
                var next = Mathf.Clamp(_index + direction.x, 0, _maps.Count - 1);
                if (next == _index) return;
                _index = next;
                _page = _index / _perPage;
                Show();
                Light(CardOf(_index));
                return;
            }
            base.OnNavigate(direction);
        }

        private void Choose(int index)
        {
            if (index < 0 || index >= _maps.Count) return;
            _index = index;
            if (_maps[index].Locked)
            {
                Sound?.Invoke(FailSound);
                return;
            }
            MapChosen?.Invoke(index);
        }

        private void Page(int direction)
        {
            var pages = Mathf.Max(1, (_maps.Count + _perPage - 1) / _perPage);
            var next = Mathf.Clamp(_page + direction, 0, pages - 1);
            if (next == _page) return;
            _page = next;
            _index = Mathf.Min(_page * _perPage, _maps.Count - 1);
            Sound?.Invoke(SelectSound);
            Show();
            Light(CardOf(_index), quiet: true);
        }

        private void Show()
        {
            for (var slot = 0; slot < _cardViews.Count; slot++)
            {
                var index = _page * _perPage + slot;
                var card = _cardViews[slot];
                card.Root.style.display = index < _maps.Count ? DisplayStyle.Flex : DisplayStyle.None;
                if (index >= _maps.Count) continue;
                var map = _maps[index];
                foreach (var half in new[] { "BTN_ON", "BTN_OFF" })
                {
                    var part = card.Child(half);
                    if (part == null) continue;
                    part.SetText("TEXT_DECRIPTION", map.Name);
                    part.SetText("TEXT_AMOUNT_TIME", map.BestTime);
                    part.SetText("TEXT_AMOUNT_TOTAL", map.BestTotal);
                    part.SetVisible("TEXT_HEADER_TIME_BEST", _showTime);
                    part.SetVisible("TEXT_AMOUNT_TIME", _showTime);
                    part.SetVisible("TEXT_HEADER_TOTAL_BEST", _showBests);
                    part.SetVisible("TEXT_AMOUNT_TOTAL", _showBests);
                    part.SetImageVisible("icons/icon_lock.tif", map.Locked);
                    var thumbnail = part.Find("THUMBNAIL_REGION");
                    if (thumbnail == null) continue;
                    var sprite = map.Locked ? null : Layouts.Sprites.Get(map.Picture);
                    thumbnail.style.backgroundImage = sprite != null ? new StyleBackground(sprite) : StyleKeyword.None;
                    // The placeholder figure only where there is no picture (as the profile cards).
                    part.SetVisible("ICON", sprite == null && !map.Locked);
                }
            }
            var pages = Mathf.Max(1, (_maps.Count + _perPage - 1) / _perPage);
            View?.Child("BTN_ARROW_LEFT")?.Root.SetDisplay(_page > 0);
            View?.Child("BTN_ARROW_RIGHT")?.Root.SetDisplay(_page < pages - 1);
        }
    }
}
