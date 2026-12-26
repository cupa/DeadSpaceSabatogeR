using System;
using System.Collections.Generic;
using DeadSpace.DataSource;
using DeadSpace.DataSource.FilePicking;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Screens
{
    /// <summary>
    /// Game Files: the one place the player's own copy of Dead Space is given or changed. The first start shows it
    /// until a file is given; Extras > Game Files shows it again (with Back). It takes one file, the Android .apk or
    /// the iPhone / iPad .ipa, told apart by what is inside, and the game runs on whichever it is. Confirming a change
    /// loads everything again from the new file.
    /// <para>
    /// It is drawn in the port's own dark, cold console style, all from code: on the first start there is no game data
    /// to draw with. Opened from Extras it takes the menus' font from the player's copy.
    /// </para>
    /// </summary>
    public sealed class GameFilesScreen
    {
        // The palette: cold steel greys, an icy cyan for what can be worked, amber for a warning.
        private static readonly Color Backdrop = new(0.015f, 0.02f, 0.025f);
        private static readonly Color PanelFill = new(0.04f, 0.06f, 0.07f, 0.92f);
        private static readonly Color Line = new(0.35f, 0.75f, 0.85f, 0.35f);
        private static readonly Color Accent = new(0.5f, 0.9f, 1f);
        private static readonly Color AccentDim = new(0.5f, 0.9f, 1f, 0.12f);
        private static readonly Color TextColor = new(0.82f, 0.88f, 0.9f);
        private static readonly Color NoteColor = new(0.5f, 0.58f, 0.62f);
        private static readonly Color OkColor = new(0.55f, 0.95f, 0.7f);
        private static readonly Color ErrorColor = new(1f, 0.55f, 0.3f);
        private static readonly Color FieldFill = new(0.01f, 0.015f, 0.02f, 0.9f);

        private readonly GameDataLocator _locator;
        private const float PhoneScale = 1.3f;

        private readonly IFilePicker _picker;
        // The picker when it is a phone's, which the file comes from only (there is no path to type).
        private readonly IWaitingFilePicker _phone;
        private readonly Action _onConfirmed, _onBack;
        private readonly string _atOpen;
        private readonly FontAsset _font;

        private TextField _field;
        private Label _state, _status;
        private VisualElement _stateDot, _statusDot;

        public VisualElement Root { get; }

        /// <summary>
        /// <paramref name="onConfirmed"/> runs once a valid file is saved (on the first start, or after a change);
        /// <paramref name="onBack"/>, when given, adds Back and runs for Back or a confirm that changed nothing.
        /// <paramref name="font"/> is the menus' font when the game's files are loaded, or null.
        /// </summary>
        public GameFilesScreen(GameDataLocator locator, IFilePicker picker, Action onConfirmed, Action onBack = null,
            FontAsset font = null)
        {
            _locator = locator;
            _picker = picker;
            _phone = picker as IWaitingFilePicker;
            _onConfirmed = onConfirmed;
            _onBack = onBack;
            _font = font;
            // The file in use: the iOS one when there is one (it has everything the Android one has).
            _atOpen = !string.IsNullOrWhiteSpace(locator.SavedIpaPath) ? locator.SavedIpaPath : locator.SavedApkPath ?? "";

            Root = new VisualElement { name = "game-files" };
            Root.style.flexGrow = 1;
            Root.style.justifyContent = Justify.Center;
            Root.style.alignItems = Align.Center;
            Root.style.backgroundColor = Backdrop;
            Root.Add(Glow());
            Root.Add(Scanlines());

            var panel = new VisualElement { name = "game-files-panel" };
            panel.style.width = new Length(72, LengthUnit.Percent);
            panel.style.maxWidth = 1040;
            panel.style.backgroundColor = PanelFill;
            Border(panel, Line, 1);
            panel.style.paddingLeft = panel.style.paddingRight = 40;
            panel.style.paddingTop = 30;
            panel.style.paddingBottom = 32;
            // A phone's screen is small in the hand: the same panel, larger.
            if (_phone != null) panel.style.scale = new Scale(new Vector2(PhoneScale, PhoneScale));
            Root.Add(panel);
            AddCorners(panel);

            AddHeader(panel);
            AddReleases(panel);
            AddFileRow(panel);
            AddButtons(panel);

            Describe();
        }

        // ---- Layout ---------------------------------------------------------------------------------------------

        private void AddHeader(VisualElement panel)
        {
            var kicker = MakeLabel("SETUP  //  YOUR COPY", 15, Accent);
            kicker.style.letterSpacing = 6;
            kicker.style.marginBottom = 4;
            panel.Add(kicker);

            var title = MakeLabel("GAME FILES", 46, TextColor, bold: true);
            title.style.letterSpacing = 8;
            title.style.marginBottom = 6;
            panel.Add(title);

            panel.Add(Divider());

            var blurb = MakeLabel(
                "This port runs on the files from your own copy of Dead Space. Give it one of these:", 19, TextColor);
            blurb.style.marginTop = 14;
            blurb.style.marginBottom = 12;
            panel.Add(blurb);
        }

        private void AddReleases(VisualElement panel)
        {
            var list = new VisualElement();
            list.style.marginBottom = 18;
            panel.Add(list);
            list.Add(Release("ANDROID", ".apk", "The base game.", recommended: false));
            list.Add(Release("IPHONE", ".ipa",
                "The base game plus the iOS extras: the Heavy Pulse Rifle, Survival mode (Endless and 5 Minutes to Kill, " +
                "on four maps) and Chapter Select.", recommended: false));
            list.Add(Release("IPAD", ".ipa", "All the iOS extras plus HD textures and models.", recommended: true));
        }

        private VisualElement Release(string name, string extension, string text, bool recommended)
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.FlexStart;
            row.style.marginBottom = 6;
            row.style.paddingTop = row.style.paddingBottom = 8;
            row.style.paddingLeft = 14;
            row.style.paddingRight = 12;
            row.style.borderLeftWidth = 3;
            row.style.borderLeftColor = recommended ? Accent : Line;
            row.style.backgroundColor = recommended ? AccentDim : new Color(1f, 1f, 1f, 0.02f);

            var tag = new VisualElement();
            tag.style.width = 150;
            tag.style.flexShrink = 0;
            var nameLabel = MakeLabel(name, 18, recommended ? Accent : TextColor, bold: true);
            nameLabel.style.letterSpacing = 3;
            nameLabel.style.marginBottom = 0;
            tag.Add(nameLabel);
            var ext = MakeLabel(extension, 14, NoteColor);
            ext.style.marginBottom = 0;
            tag.Add(ext);
            row.Add(tag);

            var body = new VisualElement();
            body.style.flexGrow = 1;
            body.style.flexShrink = 1;
            var description = MakeLabel(text, 17, TextColor);
            description.style.marginBottom = 0;
            body.Add(description);
            if (recommended)
            {
                var badge = MakeLabel("RECOMMENDED  —  it has the whole base game and everything else", 13, Accent);
                badge.style.letterSpacing = 2;
                badge.style.marginTop = 4;
                badge.style.marginBottom = 0;
                body.Add(badge);
            }
            row.Add(body);
            return row;
        }

        private void AddFileRow(VisualElement panel)
        {
            var caption = MakeLabel("APK OR IPA", 14, NoteColor);
            caption.style.letterSpacing = 4;
            caption.style.marginBottom = 6;
            panel.Add(caption);

            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Stretch;
            panel.Add(row);

            _field = new TextField { value = _atOpen, isReadOnly = _phone != null };
            _field.style.flexGrow = 1;
            _field.style.flexShrink = 1;
            _field.style.flexBasis = 0;
            _field.style.minWidth = 0;
            _field.style.marginLeft = _field.style.marginRight = _field.style.marginTop = _field.style.marginBottom = 0;
            _field.style.overflow = Overflow.Hidden;
            row.Add(_field);
            _controls.Add(_field);
            // The field's own box: dark, thin cold border that lights up while it is being typed in.
            var input = _field.Q(className: TextField.inputUssClassName);
            if (input != null)
            {
                input.style.backgroundColor = FieldFill;
                Border(input, Line, 1);
                input.style.paddingLeft = 12;
                input.style.paddingTop = input.style.paddingBottom = 8;
                input.style.color = TextColor;
                input.style.fontSize = 18;
                ApplyFont(input);
                _field.RegisterCallback<FocusInEvent>(_ => Border(input, Accent, 1));
                _field.RegisterCallback<FocusOutEvent>(_ => Border(input, Line, 1));
            }
            _field.RegisterValueChangedCallback(_ => Describe());

            if (_picker.IsAvailable) row.Add(MakeButton("BROWSE", Browse, primary: false, leftGap: 10));
            row.Add(MakeButton("CLEAR", Clear, primary: false, leftGap: 10));

            (_state, _stateDot) = StatusLine(panel, 10);
        }

        private void AddButtons(VisualElement panel)
        {
            var spacer = Divider();
            spacer.style.marginTop = 22;
            panel.Add(spacer);

            var buttons = new VisualElement();
            buttons.style.flexDirection = FlexDirection.Row;
            buttons.style.justifyContent = Justify.FlexEnd;
            buttons.style.marginTop = 18;
            panel.Add(buttons);
            if (_onBack != null) buttons.Add(MakeButton("BACK", () => _onBack(), primary: false, leftGap: 0));
            buttons.Add(MakeButton("USE THIS FILE", Confirm, primary: true, leftGap: _onBack != null ? 12 : 0));

            (_status, _statusDot) = StatusLine(panel, 12);
            _status.parent.style.display = DisplayStyle.None;
        }

        // ---- Behaviour ------------------------------------------------------------------------------------------

        private void Browse()
        {
            if (_phone != null)
            {
                BrowsePhone();
                return;
            }
            var path = _picker.PickFile("Select your Dead Space APK or IPA", "Dead Space game file", "apk;*.ipa");
            if (path == null) return;
            _field.value = path;
            SetStatus("", NoteColor);
            Describe();
        }

        /// <summary>The phone's chooser, watched until the file is copied in (or not).</summary>
        private void BrowsePhone()
        {
            if (_busy) return;
            SetBusy(true);
            SetStatus("", NoteColor);
            _phone.Begin();
            IVisualElementScheduledItem watch = null;
            watch = Root.schedule.Execute(() =>
            {
                var now = _phone.Poll();
                switch (now.State)
                {
                    case FilePickState.Choosing:
                        return;
                    case FilePickState.Copying:
                        SetStatus(now.Copied >= 0f ? $"Copying the game file… {Mathf.FloorToInt(now.Copied * 100f)}%" : "Copying the game file…", Accent);
                        return;
                }
                watch.Pause();
                SetBusy(false);
                SetStatus(now.State == FilePickState.Failed ? now.Text : "", ErrorColor);
                if (now.State != FilePickState.Picked) return;
                _field.value = now.Text;
                Describe();
            }).Every(100);
        }

        private void Clear()
        {
            _field.value = "";
            SetStatus("", NoteColor);
            Describe();
        }

        /// <summary>What the file is (and so what it brings), or why it can't be used.</summary>
        private void Describe()
        {
            var path = Clean(_field.value);
            if (path.Length == 0)
            {
                SetLine(_state, _stateDot, "No file given.", NoteColor);
                return;
            }
            var apk = ApkValidator.Validate(path);
            if (apk.IsValid)
            {
                SetLine(_state, _stateDot, "Dead Space for Android: the base game.", OkColor);
                return;
            }
            var ipa = IpaValidator.Validate(path);
            if (ipa.IsValid)
            {
                SetLine(_state, _stateDot, IpaValidator.IsIpadRelease(path)
                    ? "Dead Space for iPad: the base game, the iOS extras and HD textures."
                    : "Dead Space for iPhone: the base game and the iOS extras.", OkColor);
                return;
            }
            SetLine(_state, _stateDot, Reason(path, apk), ErrorColor);
        }

        /// <summary>Why a file that is neither release can't be used.</summary>
        private static string Reason(string path, ApkValidationResult apk) =>
            apk.Status is ApkValidationStatus.NoPathSet or ApkValidationStatus.FileNotFound or ApkValidationStatus.NotAnArchive
                ? apk.Message
                : path.EndsWith(".ipa", StringComparison.OrdinalIgnoreCase) ? IpaValidator.Validate(path).Message
                : "This file doesn't look like Dead Space for Android (.apk) or for iPhone / iPad (.ipa).";

        private readonly List<VisualElement> _controls = new();
        private bool _busy;

        // Long enough for the screen to be drawn with the message before the work holds it.
        private const long ShowFirstMilliseconds = 100;

        /// <summary>
        /// Use this file: checking the file and loading the game take a while (longer on a Steam Deck), so the buttons
        /// go grey and a message shows first; the work starts once that has been drawn.
        /// </summary>
        private void Confirm()
        {
            if (_busy) return;
            var path = Clean(_field.value);
            if (_onBack != null && path == _atOpen)
            {
                _onBack();
                return;
            }
            SetBusy(true);
            SetStatus("Loading game files…", Accent);
            Root.schedule.Execute(() =>
            {
                ConfirmNow(path);
                if (Root.panel != null) SetBusy(false);
            }).ExecuteLater(ShowFirstMilliseconds);
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            foreach (var control in _controls) control.SetEnabled(!busy);
        }

        private void ConfirmNow(string path)
        {
            var isApk = path.Length > 0 && ApkValidator.Validate(path).IsValid;
            var isIpa = !isApk && path.Length > 0 && IpaValidator.Validate(path).IsValid;
            if (!isApk && !isIpa)
            {
                SetStatus(path.Length == 0 ? "Select your Dead Space .apk or .ipa." : Reason(path, ApkValidator.Validate(path)),
                    ErrorColor);
                return;
            }
            // The one file given is the game: the other slot is emptied.
            var result = _locator.TrySetFiles(isApk ? path : "", isIpa ? path : "");
            if (!result.IsValid)
            {
                SetStatus(result.Message, ErrorColor);
                return;
            }
            _phone?.Keep(path);
            SetStatus("", NoteColor);
            _onConfirmed();
        }

        private static string Clean(string path) => (path ?? "").Trim().Trim('"');

        private void SetStatus(string text, Color color)
        {
            _status.parent.style.display = text.Length == 0 ? DisplayStyle.None : DisplayStyle.Flex;
            SetLine(_status, _statusDot, text, color);
        }

        private static void SetLine(Label label, VisualElement dot, string text, Color color)
        {
            label.text = text;
            label.style.color = color;
            dot.style.backgroundColor = color;
        }

        // ---- Pieces ---------------------------------------------------------------------------------------------

        private (Label, VisualElement) StatusLine(VisualElement panel, float top)
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.marginTop = top;
            panel.Add(row);
            var dot = new VisualElement();
            dot.style.width = dot.style.height = 8;
            dot.style.marginRight = 10;
            dot.style.flexShrink = 0;
            row.Add(dot);
            var label = MakeLabel("", 17, NoteColor);
            label.style.marginBottom = 0;
            label.style.flexShrink = 1;
            row.Add(label);
            return (label, dot);
        }

        private Button MakeButton(string text, Action onClick, bool primary, float leftGap)
        {
            var button = new Button(onClick) { text = text };
            _controls.Add(button);
            ApplyFont(button);
            button.style.fontSize = 17;
            button.style.letterSpacing = 3;
            button.style.unityFontStyleAndWeight = FontStyle.Bold;
            button.style.marginLeft = leftGap;
            button.style.marginRight = button.style.marginTop = button.style.marginBottom = 0;
            button.style.paddingLeft = button.style.paddingRight = primary ? 28 : 18;
            button.style.paddingTop = button.style.paddingBottom = 9;
            button.style.borderTopLeftRadius = button.style.borderTopRightRadius =
                button.style.borderBottomLeftRadius = button.style.borderBottomRightRadius = 0;
            var idleFill = primary ? new Color(0.5f, 0.9f, 1f, 0.18f) : new Color(1f, 1f, 1f, 0.03f);
            var hoverFill = primary ? new Color(0.5f, 0.9f, 1f, 0.34f) : AccentDim;
            var idleLine = primary ? Accent : Line;
            button.style.backgroundColor = idleFill;
            button.style.color = primary ? Accent : TextColor;
            Border(button, idleLine, 1);
            button.RegisterCallback<PointerEnterEvent>(_ => { button.style.backgroundColor = hoverFill; Border(button, Accent, 1); });
            button.RegisterCallback<PointerLeaveEvent>(_ => { button.style.backgroundColor = idleFill; Border(button, idleLine, 1); });
            button.RegisterCallback<FocusInEvent>(_ => { button.style.backgroundColor = hoverFill; Border(button, Accent, 1); });
            button.RegisterCallback<FocusOutEvent>(_ => { button.style.backgroundColor = idleFill; Border(button, idleLine, 1); });
            return button;
        }

        private Label MakeLabel(string text, int size, Color color, bool bold = false)
        {
            var label = new Label(text);
            ApplyFont(label);
            label.style.fontSize = size;
            label.style.unityFontStyleAndWeight = bold ? FontStyle.Bold : FontStyle.Normal;
            label.style.color = color;
            label.style.whiteSpace = WhiteSpace.Normal;
            label.style.marginBottom = 8;
            label.style.paddingLeft = label.style.paddingRight = 0;
            return label;
        }

        private void ApplyFont(VisualElement element)
        {
            if (_font != null) element.style.unityFontDefinition = FontDefinition.FromSDFFont(_font);
        }

        private static VisualElement Divider()
        {
            var line = new VisualElement { pickingMode = PickingMode.Ignore };
            line.style.height = 1;
            line.style.backgroundColor = Line;
            var tick = new VisualElement { pickingMode = PickingMode.Ignore };
            tick.style.position = Position.Absolute;
            tick.style.left = 0;
            tick.style.top = -1;
            tick.style.width = 64;
            tick.style.height = 3;
            tick.style.backgroundColor = Accent;
            line.Add(tick);
            return line;
        }

        /// <summary>Bracket corners just outside the panel, in the accent colour.</summary>
        private static void AddCorners(VisualElement panel)
        {
            const float size = 22, thick = 2, outset = -6;
            foreach (var (left, top) in new[] { (true, true), (false, true), (true, false), (false, false) })
            {
                var corner = new VisualElement { pickingMode = PickingMode.Ignore };
                corner.style.position = Position.Absolute;
                corner.style.width = corner.style.height = size;
                if (left) corner.style.left = outset; else corner.style.right = outset;
                if (top) corner.style.top = outset; else corner.style.bottom = outset;
                corner.style.borderLeftWidth = left ? thick : 0;
                corner.style.borderRightWidth = left ? 0 : thick;
                corner.style.borderTopWidth = top ? thick : 0;
                corner.style.borderBottomWidth = top ? 0 : thick;
                corner.style.borderLeftColor = corner.style.borderRightColor =
                    corner.style.borderTopColor = corner.style.borderBottomColor = Accent;
                panel.Add(corner);
            }
        }

        private static void Border(VisualElement element, Color color, float width)
        {
            element.style.borderLeftWidth = element.style.borderRightWidth =
                element.style.borderTopWidth = element.style.borderBottomWidth = width;
            element.style.borderLeftColor = element.style.borderRightColor =
                element.style.borderTopColor = element.style.borderBottomColor = color;
        }

        private static Texture2D _scanlines, _glow;

        /// <summary>Faint horizontal lines over the whole screen, like an old monitor.</summary>
        private static VisualElement Scanlines()
        {
            if (_scanlines == null)
            {
                _scanlines = new Texture2D(1, 4, TextureFormat.RGBA32, false)
                    { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Point, hideFlags = HideFlags.DontSave };
                _scanlines.SetPixels(new[] { new Color(0, 0, 0, 0.35f), new Color(0, 0, 0, 0), new Color(0, 0, 0, 0), new Color(0, 0, 0, 0) });
                _scanlines.Apply();
            }
            var layer = FullScreen();
            layer.style.backgroundImage = _scanlines;
            layer.style.backgroundRepeat = new BackgroundRepeat(Repeat.Repeat, Repeat.Repeat);
            layer.style.backgroundSize = new BackgroundSize(new Length(4, LengthUnit.Pixel), new Length(4, LengthUnit.Pixel));
            return layer;
        }

        /// <summary>A cold glow in the middle of the screen, darkening to the edges.</summary>
        private static VisualElement Glow()
        {
            if (_glow == null)
            {
                const int size = 64;
                _glow = new Texture2D(size, size, TextureFormat.RGBA32, false)
                    { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave };
                var pixels = new Color[size * size];
                for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                {
                    var dx = (x + 0.5f) / size * 2f - 1f;
                    var dy = (y + 0.5f) / size * 2f - 1f;
                    var t = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    pixels[y * size + x] = new Color(0.12f, 0.3f, 0.36f, t * t * 0.55f);
                }
                _glow.SetPixels(pixels);
                _glow.Apply();
            }
            var layer = FullScreen();
            layer.style.backgroundImage = _glow;
            layer.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
            return layer;
        }

        private static VisualElement FullScreen()
        {
            var layer = new VisualElement { pickingMode = PickingMode.Ignore };
            layer.style.position = Position.Absolute;
            layer.style.left = layer.style.right = layer.style.top = layer.style.bottom = 0;
            return layer;
        }
    }
}
