using System;
using System.Collections.Generic;
using DeadSpace.UI.Layouts;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Screens
{
    /// <summary>A wallpaper as the gallery shows it.</summary>
    public readonly struct WallpaperTile
    {
        public readonly string Thumbnail, Image;
        public readonly bool Unlocked;
        public readonly int Required;

        public WallpaperTile(string thumbnail, string image, bool unlocked, int required)
        {
            Thumbnail = thumbnail;
            Image = image;
            Unlocked = unlocked;
            Required = required;
        }
    }

    /// <summary>
    /// Wallpapers (UI_WALLPAPER, WallpaperWindow): a row of thumbnails (UI_WALLPAPER_ITEM), those not yet earned
    /// under a padlock with the number of achievements they need. Left and right move along; OK shows the lit
    /// one full screen, where Save (BTN_SAVE, the phone's "save to photos") writes it to the Pictures folder.
    /// </summary>
    public sealed class WallpapersScreen : FrontEndScreen
    {
        private const float ItemWidth = 180f;
        private const float ItemHeight = 150f;

        private readonly LayoutView _window;
        private readonly ScrollView _row;
        private readonly List<LayoutView> _items = new();
        private readonly VisualElement _full;
        private readonly LayoutView _fullButtons;
        private IReadOnlyList<WallpaperTile> _tiles = new List<WallpaperTile>();
        private int _lit;

        /// <summary>Save was chosen for a wallpaper (its image name); the game writes the file and returns a notice key.</summary>
        public Func<string, string> SaveWallpaper { get; set; }

        public bool IsViewing => _full != null && _full.style.display == DisplayStyle.Flex;

        public WallpapersScreen(LayoutContext layouts, VisualElement parent) : base(layouts, parent, "UI_WALLPAPER", "UI_WALLPAPERS")
        {
            if (View == null) return;
            View.Child("BTN_HOME")?.Root.SetDisplay(false);
            _window = View.Child("ITEM_WINDOW");
            if (_window == null) return;
            _window.Child("WINDOW_CONTENT")?.Root.SetDisplay(false);
            _fullButtons = _window.Child("DISPLAY_BUTTONS");
            _fullButtons?.Root.SetDisplay(false);

            _row = new ScrollView(ScrollViewMode.Horizontal) { name = "wallpaper-row" };
            _row.style.position = Position.Absolute;
            _row.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            _row.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            _row.contentContainer.style.flexDirection = FlexDirection.Row;
            _window.Root.Add(_row);
            // The bar along the window's foot (ScrollingWindow's SmallScrollbar), which can be dragged.
            LayoutScrollBar.ForScrollView(_window.Child("HSCROLLER"), _row, vertical: false,
                () => IsOpen && _full.resolvedStyle.display == DisplayStyle.None);

            // The full-screen view: the picture over black, with the window's Back and Save buttons.
            _full = new VisualElement { name = "wallpaper-full" };
            _full.style.position = Position.Absolute;
            _full.style.left = _full.style.top = 0;
            _full.style.backgroundColor = Color.black;
            _full.SetBackgroundScale(ScaleMode.ScaleToFit);
            _full.style.display = DisplayStyle.None;
            _full.RegisterCallback<PointerDownEvent>(e => { if (e.button == 0 && e.target == _full) CloseFull(); });
            Stage.Add(_full);
            if (_fullButtons != null)
            {
                var save = _fullButtons.Child("BTN_SAVE");
                save?.SetText("BTN_TEXT_ON", Text("BTN_SAVETOPHOTOS"));
                save?.SetText("BTN_TEXT_OFF", Text("BTN_SAVETOPHOTOS"));
                Add(save, null, Save);
                Add(_fullButtons.Child("BTN_BACK"), "BACK", CloseFull);
            }
        }

        public void SetWallpapers(IReadOnlyList<WallpaperTile> tiles)
        {
            _tiles = tiles;
            if (_row == null) return;
            _row.Clear();
            _items.Clear();
            if (!Layouts.Document.TryGetLayout("UI_WALLPAPER_ITEM", out var layout)) return;
            for (var i = 0; i < tiles.Count; i++)
            {
                var index = i;
                var tile = tiles[i];
                var item = new LayoutView(layout, Layouts);
                item.Root.style.position = Position.Relative;
                item.Root.style.width = ItemWidth;
                item.Root.style.height = ItemHeight;
                item.Root.style.flexShrink = 0;
                item.Root.pickingMode = PickingMode.Position;
                item.Root.RegisterCallback<PointerDownEvent>(e =>
                {
                    if (e.button != 0) return;
                    if (index == _lit) ShowFull();
                    else Select(index);
                });
                // The item carries every thumbnail; only this wallpaper's shows.
                item.SetVisible(name => name.StartsWith("ITEM") && name != "ITEM_LOCKED" && name != "ITEM_BORDER"
                    ? IsThumbnail(item, name, tile.Thumbnail) : null);
                item.SetVisible("ITEM_LOCKED", !tile.Unlocked);
                item.SetText("TEXT_DESCRIPTION", tile.Unlocked ? string.Empty
                    : string.Format(Text("ACHIEVEMENTS_REQUIRED"), tile.Required));
                item.Arrange(ItemWidth, ItemHeight);
                _items.Add(item);
                _row.Add(item.Root);
            }
            Select(Mathf.Clamp(_lit, 0, Mathf.Max(0, tiles.Count - 1)), quiet: true);
        }

        private static bool IsThumbnail(LayoutView item, string entity, string thumbnail)
        {
            foreach (var e in item.Layout.Entities)
                if (e.Name == entity) return e.Image == thumbnail;
            return false;
        }

        protected override MenuButton FirstFocus => null;

        protected override void OnNavigate(Vector2Int direction)
        {
            if (IsViewing) return;
            if (direction.x != 0) Select(_lit + direction.x);
        }

        protected override void OnTab(int direction) => OnNavigate(new Vector2Int(direction, 0));

        protected override void OnSubmit()
        {
            if (IsViewing) Save();
            else ShowFull();
        }

        protected override void OnBack()
        {
            if (IsViewing)
            {
                Sound?.Invoke(BackSound);
                CloseFull();
                return;
            }
            base.OnBack();
        }

        protected override void OnClose() => CloseFull();

        private void Select(int index, bool quiet = false)
        {
            if (_tiles.Count == 0) return;
            index = Mathf.Clamp(index, 0, _tiles.Count - 1);
            if (!quiet && index != _lit) Sound?.Invoke(SelectSound);
            _lit = index;
            for (var i = 0; i < _items.Count; i++) _items[i].SetVisible("ITEM_BORDER", i == _lit);
            if (_lit < _items.Count) _row.ScrollTo(_items[_lit].Root);
        }

        private void ShowFull()
        {
            if (_tiles.Count == 0 || !_tiles[_lit].Unlocked || _full == null) return;
            var sprite = Layouts.Sprites.Get(_tiles[_lit].Image);
            if (sprite == null) return;
            Sound?.Invoke(ConfirmSound);
            _full.style.backgroundImage = new StyleBackground(sprite);
            _full.style.display = DisplayStyle.Flex;
            _full.BringToFront();
            if (_fullButtons != null)
            {
                // The window's buttons ride on top of the picture.
                _full.Add(_fullButtons.Root);
                _fullButtons.Root.SetDisplay(true);
            }
        }

        private void CloseFull()
        {
            if (_full == null || !IsViewing) return;
            _full.style.display = DisplayStyle.None;
            if (_fullButtons != null)
            {
                _fullButtons.Root.SetDisplay(false);
                _window.Root.Add(_fullButtons.Root);
            }
        }

        private void Save()
        {
            if (!IsViewing || SaveWallpaper == null) return;
            var image = _tiles[_lit].Image;
            // Asked first; saved only on yes, then the result.
            Confirm("WALLPAPER_SAVE_CONFIRM", () =>
            {
                var notice = SaveWallpaper(image);
                if (notice != null) Notify(notice);
            });
        }

        // The picture's own buttons fade back behind a popup with the rest of the screen.
        protected override void OnPopupDim(float opacity)
        {
            if (_fullButtons != null) _fullButtons.Root.style.opacity = opacity;
        }

        protected override void OnArrange()
        {
            if (_window == null || _row == null) return;
            var region = _window.Find("SCROLL_WINDOW");
            var left = region != null ? region.style.left.value.value : 36f;
            var top = region != null ? region.style.top.value.value : 77f;
            _row.style.left = left;
            _row.style.top = top;
            _row.style.width = StageWidth - left * 2f;
            _row.style.height = ItemHeight;
            if (_full != null)
            {
                _full.style.width = StageWidth;
                _full.style.height = ReferenceHeight;
            }
            if (_fullButtons != null) _fullButtons.Arrange(StageWidth, ReferenceHeight);
        }
    }
}
