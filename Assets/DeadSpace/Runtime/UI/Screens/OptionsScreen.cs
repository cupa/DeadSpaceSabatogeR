using System;
using System.Collections.Generic;
using DeadSpace.Input;
using DeadSpace.UI.Layouts;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Screens
{
    /// <summary>The options' categories, in the order their pages come.</summary>
    public static class OptionCategory
    {
        public const string Graphics = "Graphics";
        public const string Sound = "Sound";
        public const string Gameplay = "Gameplay";
        public const string Controls = "Controls";
        public const string Accessibility = "Accessibility";

        public static readonly string[] Order = { Sound, Graphics, Gameplay, Controls, Accessibility };
    }

    /// <summary>
    /// A setting the port adds: its label, the value shown, and a step to the previous (-1) or next (+1) value; or a
    /// level (a slider), or a button (pressing it steps).
    /// </summary>
    public sealed class OptionChoice
    {
        public readonly string Label;
        public readonly Func<string> Value;
        public readonly Action<int> Step;

        /// <summary>The page group it goes in (<see cref="OptionCategory"/>).</summary>
        public string Category { get; set; } = OptionCategory.Graphics;

        /// <summary>The label as it stands, when it changes (a note that a change waits for the main menu).</summary>
        public Func<string> LabelText { get; set; }

        /// <summary>Submit on this row works it (a control to rebind) rather than leaving the options.</summary>
        public bool SubmitSteps { get; set; }

        /// <summary>A button (its label on it) rather than a value with arrows; pressing it steps.</summary>
        public bool IsButton { get; set; }

        /// <summary>The icon the button shows (the layout's ICON_RESET...), or none.</summary>
        public string ButtonIcon { get; set; }

        /// <summary>Goes before the original's rows of its category rather than after them.</summary>
        public bool Leading { get; set; }

        /// <summary>A question (a string id) asked before a button does its thing.</summary>
        public string ConfirmKey { get; set; }

        /// <summary>Whether it can be changed now; a disabled row is dimmed and its value says why.</summary>
        public Func<bool> Enabled { get; set; }

        /// <summary>A level (0-1) shown as a slider, in place of <see cref="Value"/> and <see cref="Step"/>.</summary>
        public Func<float> GetLevel { get; private set; }
        public Action<float> SetLevel { get; private set; }

        public OptionChoice(string label, Func<string> value, Action<int> step)
        {
            Label = label;
            Value = value;
            Step = step;
        }

        public static OptionChoice Slider(string label, string category, Func<float> get, Action<float> set) =>
            new(label, null, null) { Category = category, GetLevel = get, SetLevel = set };
    }

    /// <summary>What the options screen changes; the game applies a value as soon as it is set.</summary>
    public interface IOptionsModel
    {
        float Music { get; set; }
        float Effects { get; set; }
        float Voice { get; set; }
        float Sensitivity { get; set; }
        bool InvertY { get; set; }
        bool Tutorials { get; set; }
        bool AutoReload { get; set; }
        bool Subtitles { get; set; }
        float Brightness { get; set; }

        /// <summary>The port's own settings, each in its category after the original's rows there.</summary>
        IReadOnlyList<OptionChoice> MoreChoices { get; }

        /// <summary>Goes up whenever the further settings change on their own (a rebind finishing).</summary>
        int ChoicesVersion { get; }

        /// <summary>Keeps the values (OK).</summary>
        void Save();

        /// <summary>Goes back to the values kept last (Back).</summary>
        void Revert();

        /// <summary>The game's defaults (Reset).</summary>
        void Reset();
    }

    /// <summary>
    /// Options (UI_OPTIONS_MAIN; in a level HUD_OPTIONS from the RIG menu). The settings pane holds pages side by side,
    /// paged with the arrows (the bumpers jump a category): Sound, Graphics, Gameplay and Controls, as PC games
    /// group them, the window's header naming the category and page. The original's rows (the sound and music
    /// sliders, subtitles, tutorials, auto reload, sensitivity, invert Y; brightness in a level) are moved into
    /// their category, followed by the port's own (<see cref="IOptionsModel.MoreChoices"/>): a level is the
    /// original's slider row (UI_HEADER_OPTIONS2), a choice its arrows row (UI_HEADER_OPTIONS4), a button its
    /// Reset button (UI_BUTTON_BOTTOM_LARGE). Up and down move between the rows, left and right change the lit
    /// one. OK keeps the changes, Back undoes them, Reset restores defaults. The language row (English only here)
    /// is left out.
    /// </summary>
    public sealed class OptionsScreen : FrontEndScreen
    {
        private const float PageWidth = 480f;
        private const float Step = 0.1f;
        // Row placing within a page of the 186-high scroll window: a choice or button row takes 45, a slider 60.
        private const float PageTop = 6f, PageBottom = 192f, ChoiceStep = 45f, SliderStep = 60f;
        private const float SliderX = 67f, SliderDrop = 12f, ChoiceX = 301f;
        private const string ChoiceRowLayout = "UI_HEADER_OPTIONS4";
        private const string SliderRowLayout = "UI_HEADER_OPTIONS2";
        private const string ButtonRowLayout = "UI_BUTTON_BOTTOM_LARGE";
        private const float ChoiceRowWidth = 100f, ChoiceRowHeight = 40f, SliderRowWidth = 333f, SliderRowHeight = 50f;
        // The button layout is placed at the bottom of a 480 x 320 screen (its region 1-146 across, 276-320 down).
        private const float ButtonTop = 276f, ButtonWidth = 146f;
        private const float DisabledAlpha = 0.4f;
        private int _choicesVersion;

        private enum Kind { Slider, Choice, Button }

        private readonly IOptionsModel _model;
        private readonly LayoutView _window, _pane;
        private readonly List<Row> _rows = new();
        private readonly List<(string Category, int First, int Count)> _categories = new();
        private readonly MenuButton _ok, _reset, _left, _right;
        private int _page, _row, _pages = 1;

        public const string FrontEndLayout = "UI_OPTIONS_MAIN";
        public const string InGameLayout = "HUD_OPTIONS";

        public OptionsScreen(LayoutContext layouts, VisualElement parent, IOptionsModel model, string layoutId = FrontEndLayout)
            : base(layouts, parent, layoutId, null)
        {
            _model = model;
            if (View == null) return;
            _window = View.Child("OPTIONS_WINDOW");
            _pane = _window?.Child("WINDOW_CONTENT");
            _ok = Add(View.Child("BTN_OK"), "OK", () => { _model.Save(); Leave(); });
            _reset = Add(View.Child("BTN_RESET"), "RESET", () => { _model.Reset(); Refresh(); });
            View.Child("BTN_RESET")?.SetText("BTN_TEXT_ON", Text("RESET"));
            View.Child("BTN_RESET")?.SetText("BTN_TEXT_OFF", Text("RESET"));
            // The arrows go round: past the last page to the first and back.
            _left = Add(View.Child("BTN_ARROW_LEFT"), null, () => Page(Wrap(_page - 1)));
            _right = Add(View.Child("BTN_ARROW_RIGHT"), null, () => Page(Wrap(_page + 1)));
            SubstitutePageArrow(_left, pointsRight: false);
            SubstitutePageArrow(_right, pointsRight: true);
            _pane?.Child("BTN_LANGUAGE")?.Root.SetDisplay(false);

            var more = _model.MoreChoices ?? Array.Empty<OptionChoice>();
            foreach (var category in OptionCategory.Order)
            {
                foreach (var choice in more)
                    if (choice.Category == category && choice.Leading) AddChoice(choice);
                switch (category)
                {
                    case OptionCategory.Graphics:
                        Slider(category, "BTN_BRIGHTNESS", "BTN_BRIGHTNESS", "Brightness", () => _model.Brightness, v => _model.Brightness = v);
                        break;
                    case OptionCategory.Sound:
                        Slider(category, "BTN_SFX", "BTN_SFX", null, () => _model.Effects, v => _model.Effects = v);
                        Slider(category, "BTN_MUSIC", "BTN_MUSIC", null, () => _model.Music, v => _model.Music = v);
                        Slider(category, null, null, "Voice", () => _model.Voice, v => _model.Voice = v);
                        break;
                    case OptionCategory.Gameplay:
                        Choice(category, "BTN_TUTORIALS", "BTN_TUTORIALS", () => _model.Tutorials, v => _model.Tutorials = v);
                        Choice(category, "BTN_AUTO_RELOAD", "BTN_AUTO_RELOAD", () => _model.AutoReload, v => _model.AutoReload = v);
                        break;
                    case OptionCategory.Accessibility:
                        // Subtitles with their look (the size and box rows follow).
                        Choice(category, "BTN_SUBTITLES", "BTN_SUBTITLES", () => _model.Subtitles, v => _model.Subtitles = v);
                        break;
                    case OptionCategory.Controls:
                        Slider(category, "BTN_SENSITIVITY", "BTN_SENSITIVITY", null, () => _model.Sensitivity, v => _model.Sensitivity = v);
                        Choice(category, "BTN_INVERT_Y", "BTN_INVERT_Y", () => _model.InvertY, v => _model.InvertY = v);
                        break;
                }
                foreach (var choice in more)
                    if (choice.Category == category && !choice.Leading) AddChoice(choice);
            }
            PlaceRows();
            BackChosen += () =>
            {
                _model.Revert();
                Leave();
            };
        }

        /// <summary>Back leaves the options without keeping what changed.</summary>
        public event Action Left;

        private void Leave() => Left?.Invoke();

        protected override void OnBack()
        {
            Sound?.Invoke(BackSound);
            _model.Revert();
            Leave();
        }

        protected override void OnOpen()
        {
            base.OnOpen();
            Page(0);
            Refresh();
        }

        protected override MenuButton FirstFocus => null;

        // ---- building the rows ----

        /// <summary>
        /// A slider row: the layout's own (<paramref name="entity"/>) where the pane has it, else the music row's
        /// layout under <paramref name="label"/>.
        /// </summary>
        private void Slider(string category, string entity, string widget, string label, Func<float> get, Action<float> set)
        {
            var view = entity != null ? _pane?.Child(entity) : null;
            var created = false;
            if (view == null)
            {
                if (label == null || (view = NewRow(SliderRowLayout, SliderRowWidth, SliderRowHeight)) == null) return;
                widget = "BTN_MUSIC";
                view.SetText("HEADER_MUSIC", PortText.T(label));
                created = true;
            }
            var slider = view.Child(widget);
            if (slider == null) return;
            var r = new Row(category, Kind.Slider, view, slider) { GetLevel = get, SetLevel = set, Created = created };
            r.Minus = Add(slider.Child("BTN_LEFT"), "MINUS", () => Change(r, -1));
            r.Plus = Add(slider.Child("BTN_RIGHT"), "PLUS", () => Change(r, 1));
            _rows.Add(r);
        }

        private void Choice(string category, string entity, string widget, Func<bool> get, Action<bool> set)
        {
            var view = _pane?.Child(entity);
            var arrows = view?.Child(widget);
            if (arrows == null) return;
            var r = new Row(category, Kind.Choice, view, arrows) { GetChoice = get, SetChoice = set };
            r.Minus = Add(arrows.Child("BTN_LEFT"), "ARROW", () => Change(r, -1));
            r.Plus = Add(arrows.Child("BTN_RIGHT"), "ARROW", () => Change(r, 1));
            _rows.Add(r);
        }

        private void AddChoice(OptionChoice choice)
        {
            if (choice.GetLevel != null)
            {
                Slider(choice.Category, null, null, choice.Label, choice.GetLevel, choice.SetLevel);
                return;
            }
            if (choice.IsButton)
            {
                var view = NewRow(ButtonRowLayout, PageWidth, 320f);
                if (view == null) return;
                // Its unnamed base (UI_BASE_BOTTOM) is the screen's bottom bar, not part of a button in a list.
                foreach (var part in view.Root.Children())
                    if (string.IsNullOrEmpty(part.name)) part.style.display = DisplayStyle.None;
                var r = new Row(choice.Category, Kind.Button, view, view) { Option = choice, SubmitSteps = true };
                r.Plus = Add(view, choice.ButtonIcon, () => Change(r, 1));
                _rows.Add(r);
                return;
            }
            var row = NewRow(ChoiceRowLayout, ChoiceRowWidth, ChoiceRowHeight);
            if (row == null) return;
            row.SetText("HEADER_SUBTITLES", PortText.T(choice.Label));
            var arrows = row.Child("BTN_SUBTITLES");
            if (arrows == null) return;
            var c = new Row(choice.Category, Kind.Choice, row, arrows)
            {
                Option = choice, Text = choice.Value, StepChoice = choice.Step, LabelText = choice.LabelText,
                SubmitSteps = choice.SubmitSteps, Created = true,
            };
            c.Minus = Add(arrows.Child("BTN_LEFT"), "ARROW", () => Change(c, -1));
            c.Plus = Add(arrows.Child("BTN_RIGHT"), "ARROW", () => Change(c, 1));
            _rows.Add(c);
        }

        /// <summary>A row of the port's own, in the pane, fading in and out with the window's rows.</summary>
        private LayoutView NewRow(string layoutId, float width, float height)
        {
            if (_pane == null || !Layouts.Document.TryGetLayout(layoutId, out var layout)) return null;
            var view = new LayoutView(layout, Layouts);
            view.Root.style.position = Position.Absolute;
            _pane.Root.Add(view.Root);
            view.Arrange(width, height);
            FadeWithContents(view.Root);
            return view;
        }

        /// <summary>
        /// Puts every row on its category's pages, top down, a new page when one is full; the layout's own rows are
        /// moved from where the original had them.
        /// </summary>
        private void PlaceRows()
        {
            _categories.Clear();
            var page = -1;
            var y = PageBottom;
            string category = null;
            foreach (var row in _rows)
            {
                var height = row.Kind == Kind.Slider ? SliderStep : ChoiceStep;
                if (row.Category != category)
                {
                    category = row.Category;
                    page++;
                    y = PageTop;
                    _categories.Add((category, page, 1));
                }
                else if (y + height > PageBottom)
                {
                    page++;
                    y = PageTop;
                    var last = _categories[^1];
                    _categories[^1] = (last.Category, last.First, last.Count + 1);
                }
                row.Page = page;
                row.Top = y;
                y += height;
            }
            _pages = Mathf.Max(1, page + 1);
            ApplyRowPlaces();
        }

        private void ApplyRowPlaces()
        {
            foreach (var row in _rows)
            {
                var x = row.Page * PageWidth;
                var style = row.View.Root.style;
                switch (row.Kind)
                {
                    case Kind.Slider:
                        style.left = x + SliderX;
                        style.top = row.Top + SliderDrop;
                        break;
                    case Kind.Choice:
                        style.left = x + ChoiceX;
                        style.top = row.Top;
                        break;
                    case Kind.Button:
                        style.left = x + (PageWidth - ButtonWidth) * 0.5f;
                        style.top = row.Top - ButtonTop;
                        break;
                }
            }
        }

        /// <summary>
        /// The page arrows' own art (buttons/btn_arrow_menu_*, icons/icon_arrow_menu) is not in every APK; without
        /// it they are drawn with the option rows' chevron buttons instead, so the pages can be seen to go on.
        /// </summary>
        private void SubstitutePageArrow(MenuButton arrow, bool pointsRight)
        {
            if (arrow == null || Layouts.Sprites.Get("buttons/btn_arrow_menu_off.tif") != null) return;
            arrow.View.SetVisible("BTN_INACTIVE", false);
            var region = arrow.View.Find("BTN_REGION");
            foreach (var half in new[] { "BTN_OFF", "BTN_ON" })
            {
                var part = arrow.View.Find(half);
                if (part == null) continue;
                // The menu arrow's own pieces are bigger: stretched, the chevron button's art bloats and its arrow
                // drifts off centre. A chevron button at its own size (UI_BUTTON_OPTIONS_LEFT's pieces, placed as
                // there) goes in their place, centred on the arrow's touch region.
                foreach (var child in part.Children()) child.style.display = DisplayStyle.None;
                var chevron = Chevron(half == "BTN_ON", pointsRight);
                part.Add(chevron);
                if (region == null) continue;
                // Again whenever either moves: a half that was hidden is placed only once it shows.
                region.RegisterCallback<GeometryChangedEvent>(_ => CentreOn(chevron, part, region));
                part.RegisterCallback<GeometryChangedEvent>(_ => CentreOn(chevron, part, region));
            }
        }

        // UI_BUTTON_OPTIONS_LEFT's pieces, from its unlit back's corner: the back 40 x 37; its arrow 11 x 12 at
        // (16, 13); lit, the white back 26 x 23 at (7, 7) over it, the arrow 12 x 13 at (15, 12).
        private const float ChevronWidth = 40f, ChevronHeight = 37f;

        private VisualElement Chevron(bool lit, bool pointsRight)
        {
            var box = new VisualElement { name = "page-chevron", pickingMode = PickingMode.Ignore };
            box.style.position = Position.Absolute;
            box.style.width = ChevronWidth;
            box.style.height = ChevronHeight;
            // The chevron art points left: turned half round for the right-hand arrow (it is symmetric top to bottom).
            if (pointsRight) box.style.rotate = new Rotate(new Angle(180f, AngleUnit.Degree));
            Piece(box, "buttons/btn_optn_back_off.tif", 0f, 0f, 40f, 37f);
            if (lit)
            {
                Piece(box, "buttons/btn_optn_back_on.tif", 7f, 7f, 26f, 23f);
                Piece(box, "icons/icon_arrow_left_off.tif", 15f, 12f, 12f, 13f);
            }
            else Piece(box, "icons/icon_arrow_left_on.tif", 16f, 13f, 11f, 12f);
            return box;
        }

        private void Piece(VisualElement box, string image, float x, float y, float width, float height)
        {
            var piece = new VisualElement { pickingMode = PickingMode.Ignore };
            piece.style.position = Position.Absolute;
            piece.style.left = x;
            piece.style.top = y;
            piece.style.width = width;
            piece.style.height = height;
            SetImage(piece, image);
            box.Add(piece);
        }

        private static void CentreOn(VisualElement chevron, VisualElement parent, VisualElement region)
        {
            var bounds = region.worldBound;
            if (float.IsNaN(bounds.width) || bounds.width <= 0f || parent.resolvedStyle.display == DisplayStyle.None) return;
            var centre = parent.WorldToLocal(bounds.center);
            chevron.style.left = centre.x - ChevronWidth * 0.5f;
            chevron.style.top = centre.y - ChevronHeight * 0.5f;
        }

        private void SetImage(VisualElement element, string image)
        {
            var sprite = Layouts.Sprites.Get(image);
            if (sprite != null) element.style.backgroundImage = new StyleBackground(sprite);
        }

        // ---- using them ----

        private static bool IsEnabled(Row row) => row.Option?.Enabled == null || row.Option.Enabled();

        private void Change(Row row, int direction)
        {
            if (!IsEnabled(row))
            {
                Sound?.Invoke(FailSound);
                return;
            }
            if (row.Kind == Kind.Button)
            {
                Light(row);
                var option = row.Option;
                if (option.ConfirmKey != null) Confirm(option.ConfirmKey, () => { option.Step?.Invoke(1); Refresh(); });
                else option.Step?.Invoke(1);
                Refresh();
                return;
            }
            if (row.StepChoice != null) row.StepChoice(direction);
            else if (row.GetLevel != null) row.SetLevel(Mathf.Clamp01(Mathf.Round((row.GetLevel() + direction * Step) * 10f) / 10f));
            else row.SetChoice(!row.GetChoice());
            Sound?.Invoke(SelectSound);
            Light(row);
            Refresh();
        }

        private int Wrap(int page) => (page % _pages + _pages) % _pages;

        private void Page(int page)
        {
            _page = Mathf.Clamp(page, 0, _pages - 1);
            PlacePane();
            foreach (var row in _rows) row.View.Root.SetDisplay(row.Page == _page);
            _left?.View.Root.SetDisplay(_pages > 1);
            _right?.View.Root.SetDisplay(_pages > 1);
            _row = _rows.FindIndex(r => r.Page == _page);
            if (_row >= 0) Light(_rows[_row]);
            ShowHeader();
        }

        /// <summary>The window's header names the category, and the page in it when it has more than one.</summary>
        private void ShowHeader()
        {
            var title = Text("UI_OPTIONS");
            foreach (var (category, first, count) in _categories)
            {
                if (_page < first || _page >= first + count) continue;
                title = count > 1 ? $"{PortText.T(category)}  {_page - first + 1}/{count}" : PortText.T(category);
                break;
            }
            // Written as the original's menu titles are ("//Options").
            if (!title.StartsWith("//", StringComparison.Ordinal)) title = "//" + title;
            _window?.SetText("TEXT_HEADER", title);
        }

        /// <summary>
        /// The pane sits in the window's scroll region (OptionsWindow: its rows are laid out from the region's
        /// corner), moved left a page width for each page along.
        /// </summary>
        private void PlacePane()
        {
            if (_pane == null) return;
            var region = _window?.Find("SCROLL_WINDOW");
            var dx = region != null ? region.style.left.value.value - _pane.Root.style.left.value.value : 0f;
            var dy = region != null ? region.style.top.value.value - _pane.Root.style.top.value.value : 0f;
            // The window stretches to a wide screen with its frame centred, but the region keeps its 480 width
            // from the left edge: the rows go in the middle of the frame.
            if (region != null && _window != null)
                dx += Mathf.Max(0f, _window.Root.style.width.value.value - region.style.width.value.value) * 0.5f;
            _pane.Root.style.translate = new Translate(dx - _page * PageWidth, dy);
        }

        protected override void OnArrange()
        {
            // Laying the layouts out again puts the original's rows back where it had them.
            ApplyRowPlaces();
            PlacePane();
        }

        protected override void OnTick()
        {
            // A swipe across turns the page, as the arrows do (and round): to the left for the next page.
            var swipe = TouchGesture?.Invoke().Kind ?? TouchGestureKind.None;
            var step = swipe == TouchGestureKind.SwipeLeft ? 1 : swipe == TouchGestureKind.SwipeRight ? -1 : 0;
            if (step != 0 && _pages > 1 && !Popup.IsOpen)
            {
                Page(Wrap(_page + step));
                Sound?.Invoke(SelectSound);
            }
            if (_model.ChoicesVersion == _choicesVersion) return;
            _choicesVersion = _model.ChoicesVersion;
            Refresh();
        }

        /// <summary>The bumpers (and Q / E) go to the next or previous category.</summary>
        protected override void OnTab(int direction)
        {
            var at = _categories.FindIndex(c => _page >= c.First && _page < c.First + c.Count);
            if (at < 0 || _categories.Count == 0) return;
            var next = ((at + direction) % _categories.Count + _categories.Count) % _categories.Count;
            Page(_categories[next].First);
            Sound?.Invoke(SelectSound);
        }

        protected override void OnNavigate(Vector2Int direction)
        {
            var onPage = _rows.FindAll(r => r.Page == _page);
            if (direction.x != 0 && _row >= 0 && _row < _rows.Count && _rows[_row].Page == _page)
            {
                if (_rows[_row].Kind != Kind.Button) Change(_rows[_row], direction.x);
                return;
            }
            if (direction.y == 0 || onPage.Count == 0) return;
            var at = onPage.IndexOf(_row >= 0 && _row < _rows.Count ? _rows[_row] : null);
            var next = at - direction.y;
            // Past the last row is the next page, above the first the page before (the page arrows, for keys
            // and pads).
            if (next >= onPage.Count && _page < _pages - 1)
            {
                Page(_page + 1);
                Sound?.Invoke(SelectSound);
                return;
            }
            if (next < 0 && _page > 0)
            {
                Page(_page - 1);
                var previous = _rows.FindAll(r => r.Page == _page);
                if (previous.Count > 0) Light(previous[^1]);
                Sound?.Invoke(SelectSound);
                return;
            }
            next = Mathf.Clamp(next, 0, onPage.Count - 1);
            if (next == at) return;
            _row = _rows.IndexOf(onPage[next]);
            Light(_rows[_row]);
            Sound?.Invoke(SelectSound);
        }

        protected override void OnSubmit()
        {
            if (_row >= 0 && _row < _rows.Count && _rows[_row].SubmitSteps && _rows[_row].Page == _page)
            {
                Change(_rows[_row], 1);
                return;
            }
            _model.Save();
            Sound?.Invoke(ConfirmSound);
            Leave();
        }

        private void Light(Row row)
        {
            _row = _rows.IndexOf(row);
            foreach (var r in _rows)
            {
                r.Minus?.SetLit(r == row);
                r.Plus?.SetLit(r == row);
            }
        }

        private void Refresh()
        {
            foreach (var row in _rows)
            {
                var enabled = IsEnabled(row);
                row.Widget.Root.style.opacity = enabled ? 1f : DisabledAlpha;
                if (row.Kind == Kind.Button)
                {
                    row.Plus?.SetText(PortText.T(row.Option.Value?.Invoke() ?? row.Option.Label));
                    continue;
                }
                if (row.LabelText != null) row.View.SetText("HEADER_SUBTITLES", PortText.T(row.LabelText()));
                if (row.Text != null) row.Widget.SetText("SLIDE_TEXT", PortText.T(row.Text()));
                else if (row.GetLevel != null)
                {
                    var level = row.GetLevel();
                    var fill = row.Widget.Find("SLIDE_FILL");
                    if (fill != null)
                    {
                        fill.style.transformOrigin = new TransformOrigin(0, Length.Percent(50), 0);
                        fill.style.scale = new Scale(new Vector3(Mathf.Max(0.001f, level), 1f, 1f));
                    }
                    row.Widget.SetText("BTN_NAME", Mathf.RoundToInt(level * 10f).ToString());
                }
                else row.Widget.SetText("SLIDE_TEXT", Text(row.GetChoice() ? "YES" : "NO"));
            }
        }

        private sealed class Row
        {
            public readonly string Category;
            public readonly Kind Kind;
            public readonly LayoutView View, Widget;
            public int Page;
            public float Top;
            public bool Created;
            public OptionChoice Option;
            public Func<float> GetLevel;
            public Action<float> SetLevel;
            public Func<bool> GetChoice;
            public Action<bool> SetChoice;
            public MenuButton Minus, Plus;
            public Func<string> Text;
            public Action<int> StepChoice;
            public Func<string> LabelText;
            public bool SubmitSteps;

            public Row(string category, Kind kind, LayoutView view, LayoutView widget)
            {
                Category = category;
                Kind = kind;
                View = view;
                Widget = widget;
            }
        }
    }
}
