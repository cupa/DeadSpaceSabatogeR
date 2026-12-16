using System;
using System.Collections.Generic;
using DeadSpace.Formats.Ui;
using DeadSpace.UI.Layouts;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Screens
{
    /// <summary>Something the bench upgrades: a weapon, the RIG or the stasis module.</summary>
    public readonly struct BenchItem
    {
        public readonly string Id;
        /// <summary>The item's picture entity (ITM_PLASMACUTTER) and name string.</summary>
        public readonly string Picture, NameId;
        /// <summary>Its node grid (HUD_BENCH_UPGRADE_PLASMA_BUTTON).</summary>
        public readonly string Grid;

        public BenchItem(string id, string picture, string nameId, string grid)
        {
            Id = id;
            Picture = picture;
            NameId = nameId;
            Grid = grid;
        }
    }

    /// <summary>What the bench works on, from the player's point of view.</summary>
    public interface IBench
    {
        int Nodes { get; }
        void Items(List<BenchItem> into);
        bool IsBought(string item, string node);

        /// <summary>Spends a power node on a grid node of the given upgrade type (DMG, CAP... or BLANK).</summary>
        bool Buy(string item, string node, string type);

        /// <summary>
        /// The item's stats as they would be with the upgrade types in <paramref name="cart"/> bought too: (name,
        /// value) lines (Bench::getShoppingCartStats).
        /// </summary>
        void Stats(string item, IReadOnlyList<string> cart, List<(string Name, string Value)> into);
    }

    /// <summary>
    /// The upgrade bench (Bench, layout HUD_BENCH_MAIN). First the items to upgrade side by side in a scrolling
    /// window (BenchWindow, with its scroll bar); Upgrade (or choosing an item) shows its node grid
    /// (HUD_BENCH_UPGRADE_*_BUTTON, Bench state 7). Nodes go into a cart (BenchGridButton::preInteract): one that
    /// joins the start of the grid (the arrows) or a node bought or already in the cart, while there are nodes
    /// left to spend, goes in with the select sound; one in the cart comes out again with the deselect sound, and
    /// so does any it was the only way back to the start for; anything else fails with the fail sound and its X
    /// blinking. The stats show the cart's effect as it fills. Purchase asks (CONFIRM_BUY) and then spends a power
    /// node on each node in the cart (Bench::checkout). Back empties the cart and returns to the items.
    /// The screen comes in over 1.1 s (BenchUIAnimator, an OpenFadeRiseUIAnimator): its panels fade in one after
    /// another, then the item cards rise into the window; going out runs it backwards.
    /// </summary>
    public sealed class BenchScreen : MenuScreen
    {
        private const float ItemSpacing = 92f;
        // The layouts were made for a 480-wide screen: the node grids are placed for that width.
        private const float LayoutWidth = 480f;
        private const string SelectNodeSound = "deadspace/ui/bench_select";
        private const string DeselectSound = "deadspace/ui/bench_deselect";
        private const string BenchFailSound = "deadspace/ui/bench_fail";
        // Bench::checkout plays "deadspace/props/power_node_use" (the iOS events' name); the Android sound bank
        // names it node_use.
        private const string NodeUseSound = "deadspace/props/power_node_use";
        private const string NodeUseBankSound = "deadspace/props/node_use";
        private const string NodePrefix = "HUD_BUTTON_BENCH_";

        // BenchGridButton::preInteract: a refused node's X blinks off and on every 200 ms for 1.2 s.
        private const float FailSeconds = 1.2f, FailBlinkSeconds = 0.2f;
        // BenchGridButton: the selection ring turns from 0 to -360 degrees every 3 s.
        private const float RingDegreesPerSecond = -120f;

        // BenchUIAnimator: 1.1 s; the panels fade in over the first 60%, the item cards rise over the rest.
        private const float AnimationSeconds = 1.1f, FadeShare = 0.6f, CardRise = 40f;
        private static readonly string[] FadeParts =
            { "ITEM_PICS", "ITEM_STATS", "NODES", "HUD_BENCH_WINDOW", "BTN_BACK", "BTN_UPGRADE" };

        // The scroll bar's arrows take this much of each end of the bar (UI_BUTTON_SCROLL3).

        private readonly IBench _bench;
        private readonly List<BenchItem> _items = new();
        private readonly List<LayoutView> _cards = new();
        private readonly List<(string Name, string Value)> _stats = new();
        private readonly List<string> _cartTypes = new();
        private readonly Dictionary<string, LayoutView> _grids = new();
        private readonly List<Node> _nodes = new();
        private readonly List<Node> _cart = new();
        private readonly VisualElement _cardRow;
        private readonly LayoutView _window, _scroller;
        private readonly MenuButton _upgrade, _back;
        private LayoutView _grid;
        private int _item;
        private int _cursor;
        private bool _onPurchase;
        private float _cardScroll;
        private readonly LayoutScrollBar _scrollBar;
        private float _ringAngle;

        private sealed class Node
        {
            public string Name, Type;
            public Vector2 Position;
            public LayoutView View;
            public bool Entry;
            public float FailedAt = -1f;
            public readonly List<Node> Links = new();
        }

        public BenchScreen(LayoutContext layouts, VisualElement parent, IBench bench) : base(layouts, parent, "HUD_BENCH_MAIN")
        {
            _bench = bench;
            if (View == null) return;
            View.Child("HEADER_MAIN")?.Child("HEADER_TOP")?.SetText("TEXT_HEADER", layouts.Localize("BENCH"));
            _window = View.Child("HUD_BENCH_WINDOW");
            var template = _window?.Child("WINDOW_CONTENT");
            if (template != null) template.Root.SetDisplay(false);
            _scroller = _window?.Child("HSCROLLER");
            _cardRow = new VisualElement { name = "bench-items", pickingMode = PickingMode.Ignore };
            _cardRow.style.position = Position.Absolute;
            // More items than fit scroll sideways (BenchWindow's first / last visible item).
            _cardRow.style.overflow = Overflow.Hidden;
            _window?.Root.Add(_cardRow);
            Root.RegisterCallback<WheelEvent>(e =>
            {
                if (!IsOpen || Popup.IsOpen || e.delta.y == 0f) return;
                if (InGrid) MoveCursor(new Vector2Int(0, e.delta.y > 0 ? -1 : 1));
                else Choose(_item + (e.delta.y > 0 ? 1 : -1));
                e.StopPropagation();
            });
            ScrollArrow("LEFT", -1);
            ScrollArrow("RIGHT", 1);
            // The bar under the row: its handle can be dragged to scroll the cards.
            _scrollBar = new LayoutScrollBar(_scroller, vertical: false,
                () => _cardRow.style.width.value.value,
                () => Mathf.Min(_items.Count, _cards.Count) * ItemSpacing,
                () => _cardScroll,
                offset =>
                {
                    _cardScroll = offset;
                    LayCards(keepChosenInView: false);
                },
                () => IsOpen && !Popup.IsOpen && !InGrid);
            _upgrade = Button(View.Child("BTN_UPGRADE"), "PURCHASE", Upgrade, () => LightButton(_upgrade));
            _back = Button(View.Child("BTN_BACK"), "BACK", OnBack, () => LightButton(_back));
        }

        private bool InGrid => _grid != null;

        /// <summary>Power nodes left once the cart is paid for (Bench::getNodesLeft).</summary>
        private int NodesLeft => _bench.Nodes - _cart.Count;

        protected override void OnOpen()
        {
            _items.Clear();
            _bench.Items(_items);
            while (_cards.Count < _items.Count) _cards.Add(MakeCard(_cards.Count));
            for (var i = 0; i < _cards.Count; i++) _cards[i].Root.SetDisplay(i < _items.Count);
            _item = Mathf.Clamp(_item, 0, Mathf.Max(0, _items.Count - 1));
            CloseGrid();
            Refresh();
        }

        protected override void OnClose()
        {
            _cart.Clear();
            CloseGrid();
        }

        // ---- coming in and going out (BenchUIAnimator) ----

        protected override float TransitionSeconds(bool opening) => AnimationSeconds;

        // BenchUIAnimator is an OpenFadeRise too: the header's borders slide in, the scanlines come up and the Back
        // and Upgrade buttons rise, around the panels' own fade and the cards' rise below.
        private FadeRiseFrame _frame;

        protected override void ApplyTransition(float t, bool opening)
        {
            Stage.style.opacity = 1f;
            Stage.style.translate = new Translate(0f, 0f);
            _frame ??= new FadeRiseFrame(View, ReferenceHeight, fadeContents: false, "BTN_BACK", "BTN_UPGRADE");
            _frame.Apply(t, opening);
            // Opening fades the panels in, then the cards rise; closing takes the cards away, then fades the panels.
            float fade, rise;
            if (opening)
            {
                fade = Mathf.Clamp01(t / FadeShare);
                rise = Mathf.Clamp01((t - FadeShare) / (1f - FadeShare));
            }
            else
            {
                rise = 1f - Mathf.Clamp01(t / (1f - FadeShare));
                fade = 1f - Mathf.Clamp01((t - (1f - FadeShare)) / FadeShare);
            }
            // The panels come in one after another, each over its share of the fade.
            for (var i = 0; i < FadeParts.Length; i++)
            {
                var part = View?.Child(FadeParts[i]);
                if (part == null) continue;
                var slot = opening ? i : FadeParts.Length - 1 - i;
                var own = Mathf.Clamp01(fade * FadeParts.Length - slot);
                part.Root.style.opacity = Mathf.SmoothStep(0f, 1f, own);
            }
            var shown = Mathf.SmoothStep(0f, 1f, rise);
            _cardRow.style.opacity = shown;
            _cardRow.style.translate = new Translate(0f, (1f - shown) * CardRise);
            if (_grid != null) _grid.Root.style.opacity = shown;
        }

        protected override void OnPopupDim(float opacity)
        {
            if (_grid != null) _grid.Root.style.opacity = opacity;
        }

        // ---- layout ----

        protected override void OnArrange()
        {
            var window = _window?.Find("SCROLL_WINDOW");
            if (window != null)
            {
                _cardRow.style.left = window.style.left;
                _cardRow.style.top = window.style.top;
                _cardRow.style.width = window.style.width;
                _cardRow.style.height = window.style.height;
            }
            LayCards();
            if (_grid != null)
            {
                // Centred on the screen as the grid is on the original's 480-wide one.
                _grid.Root.style.left = Mathf.Max(0f, (StageWidth - LayoutWidth) * 0.5f);
                _grid.Root.style.top = 0;
                _grid.Arrange(LayoutWidth, ReferenceHeight);
            }
        }

        /// <summary>Places the item cards, scrolled so the chosen one is in view, and sets the scroll bar.</summary>
        private void LayCards(bool keepChosenInView = true)
        {
            var width = _cardRow.style.width.value.value;
            var height = _cardRow.style.height.value.value;
            var count = Mathf.Min(_items.Count, _cards.Count);
            var total = count * ItemSpacing;
            if (width > 0f && count > 0)
            {
                var left = _item * ItemSpacing;
                if (keepChosenInView)
                {
                    if (left < _cardScroll) _cardScroll = left;
                    else if (left + ItemSpacing > _cardScroll + width) _cardScroll = left + ItemSpacing - width;
                }
                _cardScroll = Mathf.Clamp(_cardScroll, 0f, Mathf.Max(0f, total - width));
            }
            // The cards sit in the middle of the window, across and down, when they don't fill it.
            var across = width > total ? (width - total) * 0.5f : 0f;
            for (var i = 0; i < _cards.Count; i++)
            {
                var card = _cards[i];
                card.Arrange(ItemSpacing, ReferenceHeight);
                var cardHeight = CardHeight(card);
                card.Root.style.left = across + i * ItemSpacing - _cardScroll;
                card.Root.style.top = height > cardHeight ? (height - cardHeight) * 0.5f : 0f;
            }
            PlaceScrollBar(width, total);
        }

        /// <summary>A card's drawn height: its frame and the name under it.</summary>
        private static float CardHeight(LayoutView card)
        {
            var bottom = 0f;
            foreach (var name in new[] { "BTN_OFF", "BTN_ON", "TEXT_OFF", "TEXT_ON" })
            {
                var part = card.Find(name);
                if (part == null) continue;
                var top = part.style.top.value.value;
                var h = part.style.height.value.value;
                // A text's box is its line; the frames have their size.
                bottom = Mathf.Max(bottom, top + (h > 0f ? h : 12f));
            }
            return bottom;
        }

        /// <summary>
        /// The scroll bar under the window: its handle is as long as the window shows of the row of cards and sits
        /// where the row is scrolled to.
        /// </summary>
        private void PlaceScrollBar(float width, float total)
        {
            if (_scroller == null) return;
            _scroller.Root.SetDisplay(!InGrid);
            _scrollBar?.Refresh();
        }

        private void ScrollArrow(string entity, int direction)
        {
            var arrow = _scroller?.Find(entity);
            if (arrow == null) return;
            arrow.pickingMode = PickingMode.Position;
            arrow.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0 || Popup.IsOpen || InGrid) return;
                Choose(_item + direction);
                // Not a press on the bar as well.
                e.StopPropagation();
            });
        }

        // ---- the item list ----

        /// <summary>Selects an item the player moved to, with the bench's select sound.</summary>
        private void Choose(int index)
        {
            var before = _item;
            SelectItem(index);
            if (_item != before) PlaySound(SelectSound);
        }

        protected override void OnNavigate(Vector2Int direction)
        {
            if (!InGrid)
            {
                if (direction.x != 0) Choose(_item + direction.x);
                return;
            }
            MoveCursor(direction);
        }

        protected override void OnTab(int direction)
        {
            if (InGrid) LeaveGrid();
            Choose(_item + direction);
        }

        /// <summary>Upgrade on the item list opens the grid; in the grid it is Purchase.</summary>
        private void Upgrade()
        {
            if (Popup.IsOpen || _items.Count == 0) return;
            if (!InGrid)
            {
                PlaySound(ConfirmSound);
                OpenGrid();
                return;
            }
            Purchase();
        }

        protected override void OnSubmit()
        {
            if (_items.Count == 0) return;
            if (!InGrid || _onPurchase)
            {
                Upgrade();
                return;
            }
            if (_cursor >= 0 && _cursor < _nodes.Count) Toggle(_nodes[_cursor]);
        }

        protected override void OnBack()
        {
            if (InGrid)
            {
                PlaySound(BackSound);
                LeaveGrid();
            }
            else Close();
        }

        /// <summary>Bench state 7 Back: the cart is emptied and the items come back.</summary>
        private void LeaveGrid()
        {
            _cart.Clear();
            CloseGrid();
            Refresh();
        }

        private void LightButton(MenuButton button)
        {
            _upgrade?.SetLit(button == _upgrade);
            _back?.SetLit(button == _back);
        }

        private LayoutView MakeCard(int index)
        {
            Layouts.Document.TryGetLayout("HUD_BUTTON_ITEMS", out var layout);
            var card = new LayoutView(layout, Layouts);
            var region = card.Find("BTN_REGION") ?? card.Root;
            region.pickingMode = PickingMode.Position;
            region.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0 || Popup.IsOpen) return;
                if (index == _item) OpenGrid();
                else Choose(index);
            });
            _cardRow.Add(card.Root);
            return card;
        }

        private void SelectItem(int index)
        {
            if (_items.Count == 0) return;
            _item = (index % _items.Count + _items.Count) % _items.Count;
            Refresh();
        }

        private void Refresh()
        {
            View.Child("NODES")?.SetText("NODE_AMOUNT", NodesLeft.ToString());
            for (var i = 0; i < _items.Count; i++)
            {
                var card = _cards[i];
                var lit = i == _item;
                card.ShowOnly("ITM_", _items[i].Picture);
                card.SetVisible("BTN_ON", lit);
                card.SetVisible("BTN_OFF", !lit);
                card.SetVisible("TEXT_ON", lit);
                card.SetVisible("TEXT_OFF", !lit);
                card.SetText("TEXT_ON", Layouts.Localize(_items[i].NameId));
                card.SetText("TEXT_OFF", Layouts.Localize(_items[i].NameId));
            }
            _cardRow.SetDisplay(!InGrid);
            LayCards();
            // Upgrade (+) on the items; Purchase (the disk icon, ICON_DELETE in the layout) in the grid.
            if (_upgrade != null)
            {
                _upgrade.Icon = InGrid ? "DELETE" : "PURCHASE";
                _upgrade.SetText(Layouts.Localize(InGrid ? "BTN_PURCHASE" : "BTN_UPGRADE"));
                _upgrade.SetLit(_upgrade.IsLit || (InGrid && _onPurchase));
            }
            if (_items.Count == 0) return;

            var item = _items[_item];
            View.Child("ITEM_PICS")?.ShowOnly("ITM_", item.Picture);
            var stats = View.Child("ITEM_STATS");
            if (stats != null)
            {
                stats.SetText("ITEM", Layouts.Localize(item.NameId));
                _stats.Clear();
                _cartTypes.Clear();
                foreach (var node in _cart) _cartTypes.Add(node.Type);
                _bench.Stats(item.Id, _cartTypes, _stats);
                for (var i = 1; i <= 5; i++)
                {
                    var line = stats.Child("STAT_" + i);
                    if (line == null) continue;
                    var has = i - 1 < _stats.Count;
                    line.Root.SetDisplay(has);
                    if (!has) continue;
                    line.SetText("TEXT_STAT_NAME", Layouts.Localize(_stats[i - 1].Name));
                    line.SetText("TEXT_STAT", _stats[i - 1].Value);
                }
            }
            if (InGrid) PaintGrid();
        }

        // ---- the node grid ----

        private void OpenGrid()
        {
            CloseGrid();
            var item = _items[_item];
            if (!_grids.TryGetValue(item.Grid, out _grid))
            {
                if (!Layouts.Document.TryGetLayout(item.Grid, out var layout)) return;
                _grid = new LayoutView(layout, Layouts);
                Stage.Insert(Stage.IndexOf(Popup.Confirm?.Root ?? Popup.Notice?.Root) is var at && at >= 0 ? at : Stage.childCount, _grid.Root);
                _grids[item.Grid] = _grid;
            }
            _grid.Root.SetDisplay(true);
            _grid.Root.style.opacity = 1f;
            _cart.Clear();
            ReadNodes(_grid);
            _cursor = FirstChoice();
            _onPurchase = false;
            OnArrange();
            Refresh();
        }

        /// <summary>
        /// Whether every node of every grid given (item id, grid layout) has been bought, the blank links between
        /// them aside: everything upgraded (Bench::checkout's UPGRADE_EVERY_WEAPON check).
        /// </summary>
        public bool AllBought(IEnumerable<(string Item, string Grid)> items)
        {
            foreach (var (item, grid) in items)
            {
                if (!Layouts.Document.TryGetLayout(grid, out var layout)) return false;
                foreach (var entity in layout.Entities)
                {
                    if (entity.Type != LayoutEntityType.SubLayout || entity.SubLayout == null ||
                        !entity.SubLayout.StartsWith(NodePrefix, StringComparison.Ordinal) ||
                        entity.SubLayout.EndsWith("BLANK_BUTTON", StringComparison.Ordinal)) continue;
                    if (!_bench.IsBought(item, entity.Name)) return false;
                }
            }
            return true;
        }

        private void CloseGrid()
        {
            if (_grid != null) _grid.Root.SetDisplay(false);
            _grid = null;
            _nodes.Clear();
            _onPurchase = false;
        }

        /// <summary>The grid's nodes (sub-layouts of HUD_BUTTON_BENCH_*), the links between them and the entry nodes.</summary>
        private void ReadNodes(LayoutView grid)
        {
            _nodes.Clear();
            var byName = new Dictionary<string, Node>();
            foreach (var entity in grid.Layout.Entities)
            {
                if (entity.Type != LayoutEntityType.SubLayout || entity.SubLayout == null ||
                    !entity.SubLayout.StartsWith(NodePrefix, StringComparison.Ordinal)) continue;
                var type = entity.SubLayout.Substring(NodePrefix.Length) switch
                {
                    "BLANK_BUTTON" => "BLANK",
                    "WIDTH" => "WID",
                    "MINE" => "MIN",
                    var t => t,
                };
                var node = new Node
                {
                    Name = entity.Name,
                    Type = type,
                    Position = entity.Vertices.Count > 0 ? new Vector2(entity.Vertices[0].X, entity.Vertices[0].Y) : Vector2.zero,
                    View = grid.Child(entity.Name),
                };
                byName[node.Name] = node;
                _nodes.Add(node);
                var index = _nodes.Count - 1;
                var region = node.View?.Find("BTN_REGION") ?? node.View?.Root;
                if (region != null && region.userData == null)
                {
                    // Handlers are added once per node view (the grid views are kept); they act on the node there now.
                    region.userData = node.Name;
                    region.pickingMode = PickingMode.Position;
                    region.RegisterCallback<PointerEnterEvent>(_ => { if (!Popup.IsOpen && InGrid) Hover(index); });
                    region.RegisterCallback<PointerDownEvent>(e =>
                    {
                        if (e.button != 0 || Popup.IsOpen || !InGrid || index >= _nodes.Count) return;
                        Hover(index);
                        Toggle(_nodes[index]);
                    });
                }
                var ring = node.View?.Find("BTN_SELECTED");
                if (ring != null) ring.style.transformOrigin = new TransformOrigin(Length.Percent(50), Length.Percent(50), 0);
                node.View?.SetText("TEXT", type == "BLANK" ? string.Empty : Layouts.Localize("UPG_" + type));
            }

            var arrows = new List<float>();
            var baseLayout = grid.Layout.Find("BASE") is { } baseEntity && Layouts.Document.TryGetLayout(baseEntity.SubLayout, out var b) ? b : null;
            if (baseLayout != null)
                foreach (var entity in baseLayout.Entities)
                {
                    if (entity.Image != null && entity.Image.Contains("arrow") && entity.Vertices.Count > 0) arrows.Add(entity.Vertices[0].Y);
                    var parts = entity.Name?.Split(new[] { "_BTN_" }, StringSplitOptions.None);
                    if (parts == null || parts.Length != 2) continue;
                    if (!byName.TryGetValue(parts[0], out var from) || !byName.TryGetValue("BTN_" + parts[1], out var to)) continue;
                    from.Links.Add(to);
                    to.Links.Add(from);
                }

            var firstColumn = float.MaxValue;
            foreach (var node in _nodes) firstColumn = Mathf.Min(firstColumn, node.Position.x);
            foreach (var node in _nodes)
            {
                if (node.Position.x > firstColumn + 1f) continue;
                node.Entry = arrows.Count == 0;
                foreach (var y in arrows)
                    if (Mathf.Abs(y - node.Position.y) < 15f) node.Entry = true;
            }
        }

        private bool Bought(Node node) => _bench.IsBought(_items[_item].Id, node.Name);

        /// <summary>The node joins the start or a node bought or in the cart (BenchGrid::isBase, isLinkActive).</summary>
        private bool Linked(Node node)
        {
            if (node.Entry) return true;
            foreach (var link in node.Links)
                if (Bought(link) || _cart.Contains(link)) return true;
            return false;
        }

        /// <summary>
        /// BenchGridButton::preInteract: a node in the cart comes out (with any that then no longer reach the
        /// start); a free one that is linked goes in while nodes are left; anything else is refused.
        /// </summary>
        private void Toggle(Node node)
        {
            if (Bought(node)) return;
            if (_cart.Contains(node))
            {
                PlaySound(DeselectSound);
                _cart.Remove(node);
                DropUnreachable();
                Refresh();
                return;
            }
            if (NodesLeft >= 1 && Linked(node))
            {
                PlaySound(SelectNodeSound);
                _cart.Add(node);
                Refresh();
                return;
            }
            PlaySound(BenchFailSound);
            node.FailedAt = Time.unscaledTime;
            PaintGrid();
        }

        /// <summary>Cart nodes with no way back to the start through bought or cart nodes go (BenchGridButton::pathToBase).</summary>
        private void DropUnreachable()
        {
            var reached = new HashSet<Node>();
            var open = new Stack<Node>();
            foreach (var node in _nodes)
                if (Bought(node) || (node.Entry && _cart.Contains(node)))
                {
                    reached.Add(node);
                    open.Push(node);
                }
            while (open.Count > 0)
            {
                var at = open.Pop();
                foreach (var link in at.Links)
                    if (_cart.Contains(link) && reached.Add(link)) open.Push(link);
            }
            _cart.RemoveAll(node => !reached.Contains(node));
        }

        /// <summary>Purchase: asks (CONFIRM_BUY), then spends a node on each node in the cart (Bench::checkout).</summary>
        private void Purchase()
        {
            if (_cart.Count == 0) return;
            PlaySound(SelectSound);
            Confirm("CONFIRM_BUY", () =>
            {
                var item = _items[_item].Id;
                var bought = false;
                foreach (var node in _cart) bought |= _bench.Buy(item, node.Name, node.Type);
                _cart.Clear();
                if (bought) PlaySound(HasSound == null || HasSound(NodeUseSound) ? NodeUseSound : NodeUseBankSound);
                Refresh();
            });
        }

        private int FirstChoice()
        {
            for (var i = 0; i < _nodes.Count; i++)
                if (!Bought(_nodes[i]) && Linked(_nodes[i])) return i;
            return 0;
        }

        private void Hover(int index)
        {
            if (_cursor == index && !_onPurchase) return;
            _cursor = index;
            _onPurchase = false;
            LightButton(null);
            PaintGrid();
        }

        /// <summary>
        /// Moves the cursor to the nearest node that way (layout y grows downwards from the bottom anchor). Down
        /// past the bottom row is the Purchase button, for keys and pads.
        /// </summary>
        private void MoveCursor(Vector2Int direction)
        {
            if (_nodes.Count == 0) return;
            if (_onPurchase)
            {
                if (direction.y <= 0) return;
                _onPurchase = false;
                LightButton(null);
                PlaySound(SelectSound);
                PaintGrid();
                return;
            }
            var from = _nodes[_cursor].Position;
            var want = new Vector2(direction.x, direction.y);
            var best = -1;
            var bestScore = float.MaxValue;
            for (var i = 0; i < _nodes.Count; i++)
            {
                if (i == _cursor) continue;
                var d = _nodes[i].Position - from;
                // Layout y is screen-down negative: up on screen is more negative y.
                var screen = new Vector2(d.x, -d.y);
                var along = Vector2.Dot(screen, want);
                if (along <= 1f) continue;
                var across = Mathf.Abs(want.x != 0 ? screen.y : screen.x);
                var score = along + across * 2f;
                if (score >= bestScore) continue;
                bestScore = score;
                best = i;
            }
            if (best < 0)
            {
                if (direction.y >= 0 || _upgrade == null) return;
                _onPurchase = true;
                LightButton(_upgrade);
                PlaySound(SelectSound);
                PaintGrid();
                return;
            }
            _cursor = best;
            PlaySound(SelectSound);
            PaintGrid();
        }

        protected override void OnTick()
        {
            if (!InGrid) return;
            _ringAngle = Mathf.Repeat(_ringAngle + RingDegreesPerSecond * Time.unscaledDeltaTime, 360f);
            PaintGrid();
        }

        /// <summary>
        /// BenchGridButton::onEvent: bought nodes lit; nodes in the cart, and the one under the cursor, ringed (the
        /// ring turning); others show as selectable only when they join the start or a bought or cart node. A refused
        /// node shows only its X, blinking.
        /// </summary>
        private void PaintGrid()
        {
            if (_items.Count == 0) return;
            var now = Time.unscaledTime;
            for (var i = 0; i < _nodes.Count; i++)
            {
                var node = _nodes[i];
                if (node.View == null) continue;
                var failing = node.FailedAt >= 0f && now - node.FailedAt < FailSeconds;
                if (!failing) node.FailedAt = -1f;
                var bought = Bought(node);
                var ringed = !bought && (_cart.Contains(node) || (i == _cursor && !_onPurchase));
                if (failing)
                {
                    var blinkOn = Mathf.FloorToInt((now - node.FailedAt) / FailBlinkSeconds) % 2 == 0;
                    node.View.SetVisible("BTN_ON", false);
                    node.View.SetVisible("BTN_SELECTED", false);
                    node.View.SetVisible("BTN_SELECTABLE", false);
                    node.View.SetVisible("BTN_NO_SELECT", blinkOn);
                }
                else
                {
                    node.View.SetVisible("BTN_ON", bought);
                    node.View.SetVisible("BTN_SELECTED", ringed);
                    node.View.SetVisible("BTN_SELECTABLE", !bought && !ringed && Linked(node));
                    node.View.SetVisible("BTN_NO_SELECT", false);
                }
                var ring = node.View.Find("BTN_SELECTED");
                if (ring != null) ring.style.rotate = new Rotate(new Angle(_ringAngle, AngleUnit.Degree));
                // The labels hang below the nodes into the next row: only the one under the cursor is named.
                node.View.SetVisible("TEXT", i == _cursor && !_onPurchase);
            }
        }
    }
}
