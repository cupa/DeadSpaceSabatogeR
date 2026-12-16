using System.Collections.Generic;
using DeadSpace.UI.Layouts;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Screens
{
    public enum StoreTab { Shop, Inventory, Dlc }

    /// <summary>One line of the store's list (StoreItemList::StoreItem).</summary>
    public readonly struct StoreEntry
    {
        /// <summary>The item (pickup item type, e.g. AMMO_RIPPER).</summary>
        public readonly string Item;
        public readonly string NameId;
        public readonly string DescriptionId;
        /// <summary>Its picture in UI_STORE_ITEMS_LRG (ICON_AMMO_RIPPER) and its list icon kind (AMMO, NODE, SUIT...).</summary>
        public readonly string Picture, ListIcon;
        public readonly int Quantity;
        public readonly int Price;
        /// <summary>It can be bought (or sold) now.</summary>
        public readonly bool Available;
        /// <summary>Shown instead of the price (a string id, e.g. DLC_FREE), or null.</summary>
        public readonly string PriceLabel;

        public StoreEntry(string item, string nameId, string descriptionId, string picture, string listIcon, int quantity,
            int price, bool available, string priceLabel = null)
        {
            PriceLabel = priceLabel;
            Item = item;
            NameId = nameId;
            DescriptionId = descriptionId;
            Picture = picture;
            ListIcon = listIcon;
            Quantity = quantity;
            Price = price;
            Available = available;
        }
    }

    /// <summary>What the store sells and buys, from the player's point of view.</summary>
    public interface IStore
    {
        int Credits { get; }
        int Nodes { get; }
        void List(StoreTab tab, List<StoreEntry> into);

        /// <summary>Buys an entry; false with the reason's string id when it can't be done.</summary>
        bool Buy(StoreEntry entry, out string failId);

        bool Sell(StoreEntry entry);
    }

    /// <summary>
    /// The store (Store / StorePanel, layout HUD_STORE): Shop and Inventory tabs over a list of items with their
    /// picture and description, the credits and nodes Isaac has, and Purchase (or Sell) with a confirmation.
    /// Up and down choose an item, Tab changes tab, Submit buys or sells, Back leaves.
    /// </summary>
    public sealed class StoreScreen : MenuScreen
    {
        private const float RowHeight = 30f;
        private const float RowInset = 7f;
        // The DLC tab's Heavy Pulse Rifle (the iOS "burst_rifle" module); the other DLC lines are boosters.
        private const string RifleDlcItem = "ITM_BURST_RIFLE";

        private readonly IStore _store;
        private readonly List<StoreEntry> _entries = new();
        private readonly List<LayoutView> _rows = new();
        private readonly VisualElement _list;
        private readonly LayoutView _window;
        private readonly MenuButton _purchase, _back, _shopTab, _inventoryTab, _dlcTab;
        private StoreTab _tab;
        private int _selected;
        private float _scroll;
        private readonly LayoutScrollBar _scrollBar;

        public StoreScreen(LayoutContext layouts, VisualElement parent, IStore store) : base(layouts, parent, "HUD_STORE")
        {
            _store = store;
            if (View == null) return;
            View.Child("HEADER_MAIN")?.SetText("TEXT_HEADER", layouts.Localize("STORE"));
            _window = View.Child("STORE_WINDOW");
            var template = _window?.Child("WINDOW_CONTENT");
            if (template != null) template.Root.style.display = DisplayStyle.None;

            _list = new VisualElement { name = "store-list", pickingMode = PickingMode.Ignore };
            _list.style.position = Position.Absolute;
            _list.style.overflow = Overflow.Hidden;
            _window?.Root.Add(_list);
            // The wheel anywhere over the store moves through the list (the list itself lets the pointer through).
            Root.RegisterCallback<WheelEvent>(e =>
            {
                if (!IsOpen || Popup.IsOpen || e.delta.y == 0f) return;
                Choose(_selected + (e.delta.y > 0 ? 1 : -1));
                e.StopPropagation();
            });
            // The scroll bar shows how far down the list is, and its handle can be dragged to scroll it.
            _scrollBar = new LayoutScrollBar(_window?.Child("VSCROLLER"), vertical: true,
                () => _list.style.height.value.value,
                () => _entries.Count * RowHeight + RowInset,
                () => _scroll,
                offset =>
                {
                    _scroll = offset;
                    LayRows();
                },
                () => IsOpen && !Popup.IsOpen);

            var tabs = _window?.Child("BTN_TABS");
            _dlcTab = Button(tabs?.Child("BTN_DLC"), "DLC", () => SetTab(StoreTab.Dlc));
            _dlcTab?.SetText(layouts.Localize("TAB_DLC"));
            _shopTab = Button(tabs?.Child("BTN_SHOP"), "SHOP", () => SetTab(StoreTab.Shop));
            _inventoryTab = Button(tabs?.Child("BTN_INVENTORY"), "INVENTORY", () => SetTab(StoreTab.Inventory));
            _shopTab?.SetText(layouts.Localize("BTN_STORE"));
            _inventoryTab?.SetText(layouts.Localize("TAB_INVENTORY"));
            _purchase = Button(View.Child("BTN_PURCHASE"), "PURCHASE", OnSubmit, () => Light(_purchase));
            _back = Button(View.Child("BTN_BACK"), "BACK", Close, () => Light(_back));
            View.Child("STORE_INFO")?.Root.SetDisplay(false);
        }

        // StoreUIAnimator (StoreHUDUIAnimator in play): OpenFadeRise over 1100 ms, the scanlines and the Back and
        // Purchase buttons rising in.
        private FadeRiseFrame _frame;

        protected override float TransitionSeconds(bool opening) => FadeRiseFrame.Seconds;

        protected override void ApplyTransition(float t, bool opening)
        {
            _frame ??= new FadeRiseFrame(View, ReferenceHeight, fadeContents: true, "BTN_BACK", "BTN_PURCHASE");
            Stage.style.opacity = 1f;
            Stage.style.translate = new Translate(0f, 0f);
            _frame.Apply(t, opening);
        }

        protected override void OnOpen()
        {
            _tab = StoreTab.Shop;
            Refresh(keepSelection: false);
        }

        protected override void OnArrange()
        {
            var window = _window?.Find("SCROLL_WINDOW");
            if (window == null) return;
            _list.style.left = window.style.left;
            _list.style.top = window.style.top;
            _list.style.width = window.style.width;
            _list.style.height = window.style.height;
            LayRows();
        }

        // Tabs in the order they sit on screen.
        private static readonly StoreTab[] TabOrder = { StoreTab.Shop, StoreTab.Inventory, StoreTab.Dlc };

        protected override void OnTab(int direction)
        {
            var at = System.Array.IndexOf(TabOrder, _tab);
            SetTab(TabOrder[((at + (direction < 0 ? -1 : 1)) % TabOrder.Length + TabOrder.Length) % TabOrder.Length]);
        }

        protected override void OnNavigate(Vector2Int direction)
        {
            if (direction.y != 0) Choose(_selected - direction.y);
            else OnTab(direction.x);
        }

        /// <summary>Selects a line the player moved to, with the menu's select sound.</summary>
        private void Choose(int index)
        {
            var before = _selected;
            Select(index);
            if (_selected != before) PlaySound(SelectSound);
        }


        /// <summary>The suit on sale now: the first one listed (the later ones wait for it).</summary>
        private bool IsNextSuit(int index) => _entries.FindIndex(e => e.ListIcon == "SUIT") == index;

        protected override void OnSubmit()
        {
            if (_selected < 0 || _selected >= _entries.Count) return;
            var entry = _entries[_selected];
            if (_tab != StoreTab.Inventory)
            {
                if (!entry.Available)
                {
                    // Store::onEvent offers nothing for an item that can't be bought (StoreItemList::isAvailable:
                    // Item::isAvailable and Inventory::canAddItem). Only the shortfall in credits has a message of
                    // its own; a full ammo stack or a suit that isn't next only sounds the refusal.
                    PlaySound(FailSound);
                    if (_tab == StoreTab.Dlc) Notify("DLC_INSTALLED");
                    return;
                }
                if (_tab != StoreTab.Dlc && entry.Price > _store.Credits)
                {
                    // Lit but short of credits: it says so.
                    PlaySound(FailSound);
                    Notify("CREDITS_NO");
                    return;
                }
                PlaySound(SelectSound);
                // The DLC was paid for in the original: claiming it asks the player to have bought it there.
                var question = _tab != StoreTab.Dlc ? "CONFIRM_BUY"
                    : entry.Item == RifleDlcItem ? "CONFIRM_CLAIM_RIFLE" : "CONFIRM_CLAIM_BOOSTER";
                Confirm(question, () =>
                {
                    if (_store.Buy(entry, out var fail))
                    {
                        PlaySound(ConfirmSound);
                        Refresh(keepSelection: true);
                    }
                    else
                    {
                        PlaySound(FailSound);
                        Notify(fail);
                    }
                });
            }
            else
            {
                if (!entry.Available) return;
                PlaySound(SelectSound);
                Confirm("CONFIRM_SELL", () =>
                {
                    if (!_store.Sell(entry)) return;
                    PlaySound(ConfirmSound);
                    Refresh(keepSelection: true);
                });
            }
        }

        private void SetTab(StoreTab tab)
        {
            if (tab == _tab) return;
            _tab = tab;
            PlaySound(SelectSound);
            Refresh(keepSelection: false);
        }

        private void Light(MenuButton button)
        {
            _purchase?.SetLit(button == _purchase);
            _back?.SetLit(button == _back);
        }

        /// <summary>Reloads the list and the header numbers.</summary>
        private void Refresh(bool keepSelection)
        {
            _entries.Clear();
            _store.List(_tab, _entries);
            if (!keepSelection) _selected = 0;
            _selected = Mathf.Clamp(_selected, 0, Mathf.Max(0, _entries.Count - 1));
            if (!keepSelection) _scroll = 0f;

            _shopTab?.SetLit(_tab == StoreTab.Shop);
            _inventoryTab?.SetLit(_tab == StoreTab.Inventory);
            _dlcTab?.SetLit(_tab == StoreTab.Dlc);
            _purchase?.SetText(Layouts.Localize(_tab != StoreTab.Inventory ? "BTN_PURCHASE" : "BTN_SELL"));
            if (_purchase != null) _purchase.Icon = _tab != StoreTab.Inventory ? "PURCHASE" : "DELETE";
            _purchase?.SetLit(false);
            _back?.SetLit(false);

            var nodes = View.Child("NODES");
            nodes?.SetText("HEADER", Layouts.Localize("NODES"));
            nodes?.SetText("VALUE", _store.Nodes.ToString());
            var credits = View.Child("CREDITS");
            credits?.SetText("HEADER", Layouts.Localize("CREDITS"));
            credits?.SetText("VALUE", _store.Credits.ToString("N0"));

            while (_rows.Count < _entries.Count) _rows.Add(MakeRow(_rows.Count));
            for (var i = 0; i < _rows.Count; i++) _rows[i].Root.SetDisplay(i < _entries.Count);
            for (var i = 0; i < _entries.Count; i++) FillRow(_rows[i], _entries[i]);
            Select(_selected);
            LayRows();
        }

        private LayoutView MakeRow(int index)
        {
            Layouts.Document.TryGetLayout("UI_STORE_ITEMS_LIST1", out var layout);
            var row = new LayoutView(layout, Layouts);
            var region = row.Find("BTN_REGION") ?? row.Root;
            region.pickingMode = PickingMode.Position;
            region.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0 || Popup.IsOpen) return;
                if (_selected == index && e.clickCount > 1) OnSubmit();
                else Choose(index);
            });
            _list.Add(row.Root);
            return row;
        }

        private void FillRow(LayoutView row, StoreEntry entry)
        {
            foreach (var box in new[] { "BTN_ITEM_ON", "BTN_ITEM_OFF1", "BTN_ITEM_OFF2" })
            {
                var view = row.Child(box);
                if (view == null) continue;
                view.SetText("TEXT_ITEM_NAME", Layouts.Localize(entry.NameId));
                view.SetText("TEXT_QTY", entry.Quantity > 0 ? entry.Quantity.ToString() : string.Empty);
                view.SetText("TEXT_PRICE", entry.PriceLabel != null ? Layouts.Localize(entry.PriceLabel) : entry.Price.ToString("N0"));
                var on = box == "BTN_ITEM_ON";
                view.Child("ICONS")?.ShowOnly("ICON_", "ICON_" + entry.ListIcon + (on ? "_ON" : "_OFF"));
            }
        }

        private void Select(int index)
        {
            if (_entries.Count == 0)
            {
                _selected = 0;
                ShowDetails(null);
                return;
            }
            _selected = Mathf.Clamp(index, 0, _entries.Count - 1);
            for (var i = 0; i < _entries.Count; i++)
            {
                var row = _rows[i];
                // StoreItem::setVisuals: the lit box when chosen, the blue one when it can be bought, the dark one when
                // it can't (it isn't on sale yet or there's no room for it).
                var available = _entries[i].Available;
                row.Child("BTN_ITEM_ON")?.Root.SetDisplay(i == _selected);
                row.Child("BTN_ITEM_OFF1")?.Root.SetDisplay(i != _selected && available);
                row.Child("BTN_ITEM_OFF2")?.Root.SetDisplay(i != _selected && !available);
            }
            // Keep the chosen line in view.
            var height = _list.style.height.value.value;
            if (height > 0f)
            {
                // The list runs from the window's top to the last line's bottom, rows starting RowInset down, so the
                // last line scrolled to sits whole above the window's bottom edge.
                var top = _selected * RowHeight;
                var bottom = top + RowHeight + RowInset;
                if (top < _scroll) _scroll = top;
                else if (bottom > _scroll + height) _scroll = bottom - height;
            }
            LayRows();
            ShowDetails(_entries[_selected]);
        }

        private void ShowDetails(StoreEntry? entry)
        {
            var picture = _window?.Child("STORE_ITEMS_PIC");
            picture?.ShowOnly("ICON_", entry.HasValue ? entry.Value.Picture : null);
            _window?.Child("TEXT_REGION")?.SetText("TEXT_DESCRIPTION", entry.HasValue ? Layouts.Localize(entry.Value.DescriptionId) : string.Empty);
        }

        private void LayRows()
        {
            var width = _list.style.width.value.value;
            if (width <= 0f) return;
            for (var i = 0; i < _rows.Count; i++)
            {
                var row = _rows[i];
                row.Root.style.left = 0;
                row.Root.style.top = i * RowHeight - _scroll + RowInset;
                // Rows are laid out like the pane they were made for: anchors are fractions of a full-screen parent.
                row.Arrange(width, ReferenceHeight);
            }
            _scrollBar?.Refresh();
        }
    }

    internal static class VisualElementDisplay
    {
        public static void SetDisplay(this VisualElement element, bool visible) =>
            element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
    }
}
