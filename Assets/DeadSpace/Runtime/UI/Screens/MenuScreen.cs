using System;
using System.Collections.Generic;
using DeadSpace.Input;
using DeadSpace.UI.Hud;
using DeadSpace.UI.Layouts;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Screens
{
    /// <summary>
    /// A full-screen menu drawn from one of the original's layouts (the store, the bench): the layout on a stage of
    /// the layouts' 480x320 reference size scaled to the screen height, with buttons that light up (their _ON
    /// entities) when chosen. Driven by the menu controls each frame (<see cref="Tick"/>): arrows, sticks or d-pad
    /// move, Submit presses, Back leaves, Tab changes tab; the mouse points and clicks.
    /// </summary>
    public abstract class MenuScreen
    {
        protected const float ReferenceHeight = 320f;
        // The original's screen, 480 x 320: the narrowest the menus are laid out for.
        private const float MinStageWidth = 480f;
        private const float RepeatDelay = 0.4f, RepeatInterval = 0.12f;

        protected readonly LayoutContext Layouts;
        protected readonly VisualElement Stage;
        protected readonly LayoutView View;
        protected readonly PopupView Popup;
        private readonly List<MenuButton> _buttons = new();
        private Vector2Int _held;
        private float _repeatAt;
        private Action _onConfirm;

        public VisualElement Root { get; }
        public bool IsOpen { get; private set; }
        /// <summary>Includes the time during which the closing animation is still on screen.</summary>
        public bool IsVisible => Root.panel != null && Root.style.display.value != DisplayStyle.None;
        protected float StageWidth { get; private set; } = 480f;

        /// <summary>The screen was closed.</summary>
        public event Action Closed;

        /// <summary>
        /// Raised when the screen has finished going out and is hidden (from the panel's update, before the frame is
        /// drawn), so the next screen can open in the same frame and nothing drawn by both, like the vignette, blinks.
        /// </summary>
        public event Action Hidden;

        protected MenuScreen(LayoutContext layouts, VisualElement parent, string layoutId)
        {
            Layouts = layouts;
            Root = new VisualElement { name = layoutId.ToLowerInvariant() };
            Root.style.position = Position.Absolute;
            Root.style.left = Root.style.right = Root.style.top = Root.style.bottom = 0;
            Root.style.backgroundColor = new Color(0f, 0f, 0f, 0.85f);
            Root.style.display = DisplayStyle.None;
            Stage = new VisualElement { name = "menu-stage", pickingMode = PickingMode.Ignore };
            Stage.style.position = Position.Absolute;
            Stage.style.transformOrigin = new TransformOrigin(0, 0, 0);
            Root.Add(Stage);
            if (layouts.Document.TryGetLayout(layoutId, out var layout))
            {
                View = new LayoutView(layout, layouts);
                Stage.Add(View.Root);
            }
            Popup = new PopupView(layouts, Stage);
            Clickable(Popup.Confirm?.Child("BTN_OK"), () => Answer(true));
            Clickable(Popup.Confirm?.Child("BTN_NO"), () => Answer(false));
            Clickable(Popup.Notice?.Child("BTN_OK"), () => Answer(true));
            Root.RegisterCallback<GeometryChangedEvent>(_ => Arrange());
            parent.Add(Root);
        }

        /// <summary>Plays a menu sound by event name (set by the game).</summary>
        public static Action<string> Sound;

        /// <summary>Whether the game's sounds have an event (the releases name a few differently).</summary>
        public static Func<string, bool> HasSound;

        public const string SelectSound = "deadspace/ui/select";
        public const string ConfirmSound = "deadspace/ui/confirm";
        public const string BackSound = "deadspace/ui/back";
        public const string FailSound = "deadspace/ui/fail";

        protected static void PlaySound(string eventName)
        {
            if (eventName != null) Sound?.Invoke(eventName);
        }

        /// <summary>Played as the screen comes up and goes away (in-game menus); null for none.</summary>
        protected virtual string OpenSound => "deadspace/ui/pause_menu_open";
        protected virtual string CloseSound => "deadspace/ui/pause_menu_closed";

        /// <summary>
        /// Whether the screen comes in and goes out animated, like the original's OpenFadeRiseUIAnimator (the
        /// panels rise into place as they fade in; the reverse on the way out).
        /// </summary>
        protected virtual bool Animates => true;

        private const float InSeconds = 0.3f, OutSeconds = 0.2f, RiseDistance = 18f;
        private IVisualElementScheduledItem _transition;
        private float _transitionStart, _backdropAlpha = -1f;
        private bool _transitionIn;
        private bool _opening;
        protected virtual bool WaitForOpenAnimation => false;
        private bool CanReceiveInput => IsOpen && (!_opening || !WaitForOpenAnimation);

        public void Open()
        {
            if (IsOpen) return;
            IsOpen = true;
            Root.style.display = DisplayStyle.Flex;
            Root.pickingMode = PickingMode.Position;
            foreach (var button in _buttons) button.Region.pickingMode = PickingMode.Position;
            OnOpen();
            Arrange();
            PlaySound(OpenSound);
            StartTransition(true);
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            foreach (var button in _buttons) button.Region.pickingMode = PickingMode.Ignore;
            Popup.Hide();
            DimBehindPopup(false, instant: true);
            _onConfirm = null;
            PlaySound(CloseSound);
            if (Animates) StartTransition(false);
            else Root.style.display = DisplayStyle.None;
            OnClose();
            Closed?.Invoke();
        }

        private void StartTransition(bool opening)
        {
            if (!Animates) return;
            if (_backdropAlpha < 0f) _backdropAlpha = Root.style.backgroundColor.value.a;
            _transitionIn = opening;
            _opening = opening;
            _transitionStart = Time.unscaledTime;
            // Open screens advance from Tick. A closed screen uses its panel until its exit has finished.
            _transition?.Pause();
            if (!opening)
            {
                Root.pickingMode = PickingMode.Ignore;
                _transition ??= Root.schedule.Execute(StepTransition).Every(1);
                _transition.Resume();
            }
            StepTransition();
        }

        /// <summary>How long the screen takes to come in or go out.</summary>
        protected virtual float TransitionSeconds(bool opening) => opening ? InSeconds : OutSeconds;

        /// <summary>Poses the screen <paramref name="t"/> (0-1) of the way through coming in or going out.</summary>
        protected virtual void ApplyTransition(float t, bool opening)
        {
            var shown = opening ? Mathf.SmoothStep(0f, 1f, t) : 1f - Mathf.SmoothStep(0f, 1f, t);
            Stage.style.opacity = shown;
            Stage.style.translate = new Translate(0f, (1f - shown) * RiseDistance);
        }

        private void StepTransition()
        {
            var t = Mathf.Clamp01((Time.unscaledTime - _transitionStart) / TransitionSeconds(_transitionIn));
            var shown = _transitionIn ? Mathf.SmoothStep(0f, 1f, t) : 1f - Mathf.SmoothStep(0f, 1f, t);
            ApplyTransition(t, _transitionIn);
            var backdrop = Root.style.backgroundColor.value;
            backdrop.a = _backdropAlpha * shown;
            Root.style.backgroundColor = backdrop;
            if (t < 1f) return;
            _transition?.Pause();
            _opening = false;
            if (_transitionIn || IsOpen) return;
            Root.style.display = DisplayStyle.None;
            Hidden?.Invoke();
        }

        /// <summary>Reads the menu controls (each frame while open; runs on unscaled time, the game is paused).</summary>
        public void Tick(GameInput input)
        {
            LastInput = input;
            if (_opening) StepTransition();
            if (!CanReceiveInput) return;
            if (Popup.IsOpen)
            {
                Popup.SetKeys(ButtonKey(true), ButtonKey(false));
                // Left (No) and right (OK) choose the lit button; Submit answers the lit one, Back says No.
                var choose = input.MenuDirectionPressed.x;
                if (choose != 0 && _popupYes != choose > 0 && _onConfirm != null)
                {
                    _popupYes = choose > 0;
                    Popup.Highlight(_popupYes);
                    PlaySound(SelectSound);
                }
                if (input.MenuSubmitPressed) Answer(_popupYes || _onConfirm == null);
                else if (input.MenuBackPressed) Answer(false);
                return;
            }
            // A press moves once; holding it moves on after a pause, then steadily.
            var pressed = input.MenuDirectionPressed;
            var held = input.MenuDirection;
            if (pressed != Vector2Int.zero)
            {
                _held = pressed;
                _repeatAt = Time.unscaledTime + RepeatDelay;
                OnNavigate(pressed);
            }
            else if (held != Vector2Int.zero && held == _held && Time.unscaledTime >= _repeatAt)
            {
                _repeatAt = Time.unscaledTime + RepeatInterval;
                OnNavigate(held);
            }
            else if (held != _held) _held = held;
            var tab = input.MenuTabPressed;
            if (tab != 0) OnTab(tab);
            if (input.MenuSubmitPressed) OnSubmit();
            else if (input.MenuBackPressed) OnBack();
            OnTick();
        }

        protected virtual void OnOpen() { }
        protected virtual void OnClose() { }
        /// <summary>The input the screen was last ticked with.</summary>
        protected GameInput LastInput { get; private set; }

        protected virtual void OnTick() { }
        protected virtual void OnTab(int direction) { }

        /// <summary>Up is +y.</summary>
        protected virtual void OnNavigate(Vector2Int direction) { }

        protected virtual void OnSubmit() { }
        protected virtual void OnBack() => Close();

        /// <summary>Lays the layouts out for the screen (called when it opens and when the screen size changes).</summary>
        protected virtual void OnArrange() { }

        private void Arrange()
        {
            var width = Root.resolvedStyle.width;
            var height = Root.resolvedStyle.height;
            if (width <= 0f || height <= 0f || float.IsNaN(width)) return;
            // Fit the height, but never narrower than the original's 3:2 screen: on a 4:3 or 5:4 one the layouts,
            // laid out for that width at least, ran off the side and under the page arrows. There it fits the width
            // instead, centred top to bottom.
            var scale = Mathf.Min(height / ReferenceHeight, width / MinStageWidth);
            StageWidth = width / scale;
            Stage.style.top = (height - ReferenceHeight * scale) * 0.5f;
            Stage.style.width = StageWidth;
            Stage.style.height = ReferenceHeight;
            Stage.style.scale = new Scale(new Vector3(scale, scale, 1f));
            if (View != null)
            {
                View.Root.style.left = View.Root.style.top = 0;
                View.Arrange(StageWidth, ReferenceHeight);
            }
            foreach (var popup in new[] { Popup.Confirm, Popup.Notice })
            {
                if (popup == null) continue;
                popup.Root.style.left = popup.Root.style.top = 0;
                popup.Arrange(StageWidth, ReferenceHeight);
            }
            OnArrange();
        }

        /// <summary>Asks a yes/no question (UI_CONFIRMATION); <paramref name="onYes"/> runs if the answer is yes.</summary>
        protected void Confirm(string textKey, Action onYes)
        {
            _onConfirm = onYes;
            var wait = DimBehindPopup(true);
            Popup.ShowQuestion(textKey, ButtonKey(true), ButtonKey(false), wait);
            RaisePopups();
            _popupYes = true;
            Popup.Highlight(true);
        }

        /// <summary>A popup goes over anything the screen has put on top since (a wallpaper shown full screen).</summary>
        private void RaisePopups()
        {
            Popup.Confirm?.Root.BringToFront();
            Popup.Notice?.Root.BringToFront();
        }

        /// <summary>A notice with an OK button (UI_NOTIFICATION).</summary>
        protected void Notify(string textKey)
        {
            _onConfirm = null;
            // Its one button dismisses it, from either key (a notice has no No to back out with).
            var wait = DimBehindPopup(true);
            Popup.ShowNotice(textKey, string.IsNullOrEmpty(ButtonKey(true)) ? string.Empty : ButtonKey(true) + " / " + ButtonKey(false), wait);
            RaisePopups();
            _popupYes = true;
            Popup.Highlight(true);
        }

        // The popup button keys and pads have lit (No on the left, OK on the right).
        private bool _popupYes = true;

        private void Answer(bool yes)
        {
            if (!Popup.IsOpen) return;
            var action = _onConfirm;
            _onConfirm = null;
            // The popup closes first, then the screen comes back (Popup::updateAnimationOut). A popup the answer
            // raises in turn takes over the dimmed screen.
            // The popup's buttons sound like any other (LayerMainMenu::onPointerPressEvent): OK confirms, No backs out.
            PlaySound(yes ? ConfirmSound : BackSound);
            Popup.Dismiss(() => DimBehindPopup(false));
            if (yes) action?.Invoke();
            OnPopupAnswered(yes);
        }

        /// <summary>A question or notice was answered (after its action ran).</summary>
        protected virtual void OnPopupAnswered(bool yes) { }

        /// <summary>
        /// The screen behind a popup fades back so the popup's see-through box reads clearly. The original hides
        /// the screen with its own animator, run at three times its speed (Popup::updateAnimationIn), before the
        /// popup opens; it comes back once the popup has closed. Returns how long (ms) until it is done.
        /// </summary>
        private float DimBehindPopup(bool dim, bool instant = false)
        {
            var to = dim ? PopupDim : 1f;
            if (instant || Mathf.Approximately(_dim, to))
            {
                _dimTick?.Pause();
                SetDim(to);
                return 0f;
            }
            _dimFrom = _dim;
            _dimTo = to;
            _dimStart = Time.unscaledTime;
            if (_dimTick == null) _dimTick = Root.schedule.Execute(StepDim).Every(16);
            else _dimTick.Resume();
            return DimMs * Mathf.Abs(to - _dim) / (1f - PopupDim);
        }

        private void StepDim()
        {
            var full = DimMs * Mathf.Abs(_dimTo - _dimFrom) / (1f - PopupDim);
            var t = full <= 0f ? 1f : Mathf.Clamp01((Time.unscaledTime - _dimStart) * 1000f / full);
            SetDim(Mathf.Lerp(_dimFrom, _dimTo, t));
            if (t >= 1f) _dimTick.Pause();
        }

        private void SetDim(float opacity)
        {
            _dim = opacity;
            if (View != null) View.Root.style.opacity = opacity;
            OnPopupDim(opacity);
        }

        // StoreHUDUIAnimator's 1100 ms at Popup's 3x.
        private const float DimMs = 1100f / 3f;
        private float _dim = 1f, _dimFrom = 1f, _dimTo = 1f, _dimStart;
        private IVisualElementScheduledItem _dimTick;

        /// <summary>Anything the screen draws outside its layout fades back with it behind a popup.</summary>
        protected virtual void OnPopupDim(float opacity) { }

        private const float PopupDim = 0.2f;

        /// <summary>The button nearest <paramref name="from"/> in a direction (up is +y) on screen, or null.</summary>
        protected static MenuButton Nearest(IReadOnlyList<MenuButton> buttons, MenuButton from, Vector2Int direction)
        {
            if (from == null) return buttons.Count > 0 ? buttons[0] : null;
            var origin = from.Region.worldBound.center;
            var want = new Vector2(direction.x, -direction.y);
            MenuButton best = null;
            var bestScore = float.MaxValue;
            foreach (var button in buttons)
            {
                if (button == from || button.View.Root.resolvedStyle.display == DisplayStyle.None) continue;
                var d = button.Region.worldBound.center - origin;
                var along = Vector2.Dot(d, want);
                if (along <= 1f) continue;
                var across = Mathf.Abs(want.x != 0 ? d.y : d.x);
                var score = along + across * 2f;
                if (score >= bestScore) continue;
                bestScore = score;
                best = button;
            }
            return best;
        }

        /// <summary>
        /// The yes / no control names a popup shows, for the device last used (set by the game; "Enter" / "Esc"
        /// until then); empty when no control is named (touch: the buttons are tapped).
        /// </summary>
        public static Func<bool, string> ConfirmKeys { get; set; }

        /// <summary>The tap or swipe a finger finished this frame (set by the game), for screens that page by swiping.</summary>
        public static Func<TouchGesture> TouchGesture { get; set; }

        protected static string ButtonKey(bool yes) => ConfirmKeys?.Invoke(yes) ?? (yes ? "Enter" : "Esc");

        protected static void Clickable(LayoutView button, Action press)
        {
            if (button == null) return;
            var region = button.Find("BTN_REGION") ?? button.Root;
            region.pickingMode = PickingMode.Position;
            region.RegisterCallback<PointerDownEvent>(e => { if (e.button == 0) press(); });
        }

        /// <summary>
        /// Makes a sub-layout of the original's into a button: its _ON entities show while it is lit, its _OFF
        /// ones otherwise; of the ICON_ ones only <paramref name="icon"/>'s (e.g. "PURCHASE" for ICON_PURCHASE_ON).
        /// The mouse lights it on hover and presses it on click.
        /// </summary>
        protected MenuButton Button(LayoutView view, string icon, Action press, Action hover = null)
        {
            if (view == null) return null;
            var region = view.Find("BTN_REGION") ?? view.Find("BTN_OFF") ?? view.Root;
            var button = new MenuButton(view, icon, region);
            region.pickingMode = PickingMode.Position;
            // The pointer moving over it, not merely being there: a menu opening under a resting cursor kept its
            // own first choice (the RIG's play button) only to lose it to whatever the cursor sat on.
            region.RegisterCallback<PointerMoveEvent>(_ => { if (CanReceiveInput && !Popup.IsOpen) hover?.Invoke(); });
            region.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0 || !CanReceiveInput || Popup.IsOpen) return;
                hover?.Invoke();
                press?.Invoke();
            });
            button.SetLit(false);
            _buttons.Add(button);
            return button;
        }
    }

    /// <summary>A button made from a layout (see <see cref="MenuScreen.Button"/>).</summary>
    public sealed class MenuButton
    {
        public LayoutView View { get; }
        public string Icon { get; set; }
        public bool IsLit { get; private set; }

        /// <summary>Where it is on screen (its hit region).</summary>
        public VisualElement Region { get; }

        public MenuButton(LayoutView view, string icon, VisualElement region = null)
        {
            View = view;
            Icon = icon;
            Region = region ?? view.Root;
        }

        public void SetLit(bool lit)
        {
            IsLit = lit;
            View.SetVisible(name =>
            {
                var on = name.EndsWith("_ON", StringComparison.Ordinal);
                var off = name.EndsWith("_OFF", StringComparison.Ordinal);
                if (!on && !off) return null;
                if (name.StartsWith("ICON_", StringComparison.Ordinal) &&
                    (Icon == null || !name.StartsWith("ICON_" + Icon + "_", StringComparison.Ordinal))) return false;
                return on == lit;
            });
        }

        public void SetText(string text)
        {
            View.SetText("BTN_TEXT_ON", text);
            View.SetText("BTN_TEXT_OFF", text);
            View.SetText("BTN_NAME_ON", text);
            View.SetText("BTN_NAME_OFF", text);
            View.SetText("TEXT_ON", text);
            View.SetText("TEXT_OFF", text);
        }
    }
}
