using System.Collections.Generic;
using DeadSpace.UI.Layouts;
using DeadSpace.Input;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Hud
{
    /// <summary>
    /// The original's in-game popups: a question with OK / No buttons (UI_CONFIRMATION) and a notice with an OK
    /// button (UI_NOTIFICATION). On PC the key for each button is written above it.
    /// </summary>
    public sealed class PopupView
    {
        private readonly LayoutContext _layouts;
        private readonly LayoutView _confirm;
        private readonly LayoutView _notice;
        // Each key is written on both the unlit and the lit frame (only one shows at a time).
        private readonly Label[] _confirmYesKey, _confirmNoKey, _noticeOkKey;

        public bool IsOpen { get; private set; }

        // Popup's ConfirmationUIAnimator / NotificationUIAnimator (275 ms): the box opens out from its middle (its
        // vertices start a quarter of the screen in from each side) and fades in over the first 30%, the buttons
        // rise from 30% of the screen below, and the text fades in over the last 30%. Closing plays it backwards.
        private const float AnimationMs = 275f;
        private const float BoxSqueeze = 0.25f;
        private const float BoxFade = 0.3f;
        private const float TextFadeFrom = 0.7f;
        private const float ButtonDrop = 0.3f;

        private readonly VisualElement _stage;
        private LayoutView _shown;
        private bool _opening;
        private float _start, _delayMs;
        private System.Action _closed;
        private IVisualElementScheduledItem _tick;

        public PopupView(LayoutContext layouts, VisualElement stage)
        {
            _layouts = layouts;
            _stage = stage;
            _confirm = Create("UI_CONFIRMATION", stage);
            _notice = Create("UI_NOTIFICATION", stage);
            if (_confirm != null)
            {
                Configure(_confirm.Child("BTN_OK"), "ICON_OK_OFF");
                Configure(_confirm.Child("BTN_NO"), "ICON_CLOSE_OFF");
                _confirmYesKey = AddKeyLabel(_confirm.Child("BTN_OK"));
                _confirmNoKey = AddKeyLabel(_confirm.Child("BTN_NO"));
            }
            if (_notice != null)
            {
                Configure(_notice.Child("BTN_OK"), "ICON_OK_OFF");
                _noticeOkKey = AddKeyLabel(_notice.Child("BTN_OK"));
            }
            Hide();
        }

        public LayoutView Confirm => _confirm;
        public LayoutView Notice => _notice;

        /// <summary>
        /// A yes/no question; the keys are written above the buttons. It opens after <paramref name="delayMs"/>
        /// (the screen behind going back first).
        /// </summary>
        public void ShowQuestion(string textKey, string yesKey, string noKey, float delayMs = 0f)
        {
            if (_confirm == null) return;
            Hide();
            var text = _layouts.Localize(textKey);
            _confirm.SetText("TEXT_CONFIRMATION", text);
            FitLongText(_confirm.Text("TEXT_CONFIRMATION"), text);
            SetKey(_confirmYesKey, yesKey);
            SetKey(_confirmNoKey, noKey);
            _confirm.Root.style.display = DisplayStyle.Flex;
            IsOpen = true;
            Animate(_confirm, true, delayMs, null);
        }

        // The original's questions are a line or two. The port's longer ones (the DLC claims) are set a little
        // smaller and held in from the frame's brackets, so they don't run up against them.
        private const int LongTextLength = 100;
        private const float LongTextScale = 0.85f;
        private float _confirmFontSize;

        private void FitLongText(Label label, string text)
        {
            if (label == null) return;
            if (_confirmFontSize <= 0f) _confirmFontSize = label.style.fontSize.value.value;
            var size = _confirmFontSize;
            var isLong = text != null && text.Length > LongTextLength;
            label.style.fontSize = isLong ? size * LongTextScale : size;
            label.style.paddingLeft = label.style.paddingRight = isLong ? size * 1.2f : 0f;
            label.style.paddingTop = label.style.paddingBottom = isLong ? size * 0.5f : 0f;
        }

        /// <summary>A notice with an OK button.</summary>
        public void ShowNotice(string textKey, string okKey, float delayMs = 0f)
        {
            if (_notice == null) return;
            Hide();
            _notice.SetText("TEXT_CONFIRMATION", _layouts.Localize(textKey));
            SetKey(_noticeOkKey, okKey);
            _notice.Root.style.display = DisplayStyle.Flex;
            IsOpen = true;
            Animate(_notice, true, delayMs, null);
        }

        /// <summary>
        /// Closes the open popup the way it opened (Popup::dismissPopup); <paramref name="closed"/> runs once it is
        /// gone. It takes no input meanwhile.
        /// </summary>
        public void Dismiss(System.Action closed)
        {
            var view = _confirm != null && _confirm.Root.style.display == DisplayStyle.Flex ? _confirm
                : _notice != null && _notice.Root.style.display == DisplayStyle.Flex ? _notice : null;
            IsOpen = false;
            if (view == null)
            {
                closed?.Invoke();
                return;
            }
            Animate(view, false, 0f, closed);
        }

        private void Animate(LayoutView view, bool opening, float delayMs, System.Action closed)
        {
            _shown = view;
            _opening = opening;
            _delayMs = delayMs;
            _closed = closed;
            _start = Time.unscaledTime;
            Pose(view, opening ? 0f : 1f);
            if (_tick == null) _tick = _stage.schedule.Execute(Step).Every(16);
            else _tick.Resume();
        }

        private void Step()
        {
            if (_shown == null)
            {
                _tick?.Pause();
                return;
            }
            var ms = (Time.unscaledTime - _start) * 1000f - _delayMs;
            var t = Mathf.Clamp01(ms / AnimationMs);
            Pose(_shown, _opening ? t : 1f - t);
            if (t < 1f) return;
            _tick.Pause();
            if (_opening) return;
            _shown.Root.style.display = DisplayStyle.None;
            _shown = null;
            var closed = _closed;
            _closed = null;
            closed?.Invoke();
        }

        /// <summary>The popup <paramref name="open"/> (0-1) of the way open.</summary>
        private static void Pose(LayoutView view, float open)
        {
            var squeeze = (1f - open) * BoxSqueeze;
            view.Shift("BASE", squeeze, -squeeze, 0f);
            if (view.Element("BASE") is { } box) box.style.opacity = Mathf.Clamp01(open / BoxFade);
            if (view.Text("TEXT_CONFIRMATION") is { } text)
                text.style.opacity = Mathf.Clamp01((open - TextFadeFrom) / (1f - TextFadeFrom));
            var drop = (1f - open) * ButtonDrop;
            view.Shift("BTN_OK", 0f, 0f, drop);
            view.Shift("BTN_NO", 0f, 0f, drop);
        }

        /// <summary>Lights the chosen button of the open popup (keys and pads choose between OK and No).</summary>
        public void Highlight(bool yes)
        {
            Light(_confirm?.Child("BTN_OK"), "ICON_OK", yes);
            Light(_confirm?.Child("BTN_NO"), "ICON_CLOSE", !yes);
            Light(_notice?.Child("BTN_OK"), "ICON_OK", true);
        }

        private static void Light(LayoutView button, string icon, bool lit)
        {
            if (button == null) return;
            button.ShowOnly("BTN_", lit ? "BTN_ON" : "BTN_OFF", "BTN_REGION");
            button.ShowOnly("ICON_", icon + (lit ? "_ON" : "_OFF"));
        }

        public void Hide()
        {
            _tick?.Pause();
            _shown = null;
            _closed = null;
            if (_confirm != null) _confirm.Root.style.display = DisplayStyle.None;
            if (_notice != null) _notice.Root.style.display = DisplayStyle.None;
            IsOpen = false;
        }

        private LayoutView Create(string id, VisualElement stage)
        {
            if (!_layouts.Document.TryGetLayout(id, out var layout)) return null;
            var view = new LayoutView(layout, _layouts);
            stage.Add(view.Root);
            return view;
        }

        /// <summary>A button shows its idle frame and one icon; the other icons and the pressed frame are hidden.</summary>
        private static void Configure(LayoutView button, string icon)
        {
            if (button == null) return;
            button.ShowOnly("ICON_", icon);
            button.ShowOnly("BTN_", "BTN_OFF", "BTN_REGION");
        }

        private Label[] AddKeyLabel(LayoutView button)
        {
            if (button == null) return null;
            var labels = new List<Label>();
            foreach (var frame in new[] { "BTN_OFF", "BTN_ON" })
                if (button.Element(frame) is { } element) labels.Add(KeyLabel(element));
            if (labels.Count == 0) labels.Add(KeyLabel(button.Root));
            return labels.ToArray();
        }

        private Label KeyLabel(VisualElement frame)
        {
            var style = _layouts.Text("FONT_NORMAL_WHITE");
            var label = new Label { pickingMode = PickingMode.Ignore };
            label.style.position = Position.Absolute;
            label.style.left = -20;
            label.style.right = -20;
            // Above the button: the buttons sit on the bottom edge of the screen, so under them is off it. Placed on
            // the button's drawn frame (its region is wider), clear of its top edge.
            label.style.bottom = Length.Percent(100);
            label.style.marginBottom = 2;
            label.style.unityTextAlign = TextAnchor.MiddleCenter;
            label.style.unityFontDefinition = style.Font;
            label.style.fontSize = style.Size;
            label.style.color = style.Color;
            frame.Add(label);
            return label;
        }

        /// <summary>
        /// The open question's or notice's keys again, for the device now in use (a tap that opened it can come
        /// before the switch to touch is seen, or the player picks up another device while it is up).
        /// </summary>
        public void SetKeys(string yesKey, string noKey)
        {
            if (!IsOpen) return;
            SetKey(_confirmYesKey, yesKey);
            SetKey(_confirmNoKey, noKey);
            SetKey(_noticeOkKey, string.IsNullOrEmpty(yesKey) ? string.Empty : yesKey + " / " + noKey);
        }

        private static void SetKey(Label[] labels, string key)
        {
            if (labels == null) return;
            foreach (var label in labels) label.text = string.IsNullOrEmpty(key) ? string.Empty : PadIcons.Upper(key);
        }
    }
}
