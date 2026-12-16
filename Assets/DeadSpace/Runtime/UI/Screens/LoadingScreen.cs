using System;
using DeadSpace.Input;
using DeadSpace.UI.Layouts;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Screens
{
    /// <summary>
    /// The loading screen (LayerLoadingWait): black, with UI_LOADER over it: a hint (LoadingTips) to read while the
    /// level loads, the arrows and hint line to page through the others, and the loader's three rings turning (3 rad/s,
    /// at -0.5, 1 and -1.9 times that). Once the level is ready the rings fade out (about half a second) and
    /// "Tap to continue" pulses at the bottom until the player goes on (Application::loadLevel's wait).
    /// The hint line, the continue line and the hints themselves name the controls of the device in use.
    /// </summary>
    public sealed class LoadingScreen : MenuScreen
    {
        private const float SpinRate = 3f;
        private static readonly float[] RingRates = { -0.5f, 1f, -1.9f };
        private const float IconFadeSeconds = 0.55f;
        private const float PulseRate = 4f;
        private const float SlideSeconds = 0.18f, SlideDistance = 40f;
        // TapToContinueMessage::draw: centred, 20 reference pixels above the bottom.
        private const float ContinueFromBottom = 20f;

        private readonly Func<int, ControlDevice, string> _tipText;
        private readonly Func<int, int, ControlDevice, int> _nextTip;
        private readonly Func<ControlDevice> _device;
        private readonly Func<ControlDevice, string> _browseHint, _continueHint;
        private readonly Func<TouchGesture> _gesture;
        private readonly VisualElement _arrowLeft, _arrowRight;
        private readonly VisualElement[] _rings = new VisualElement[3];
        private readonly VisualElement _icon, _tipElement;
        private readonly Label _continue;
        private int _tip = 1, _pendingTip;
        private float _angle, _loadedAt = -1f, _slideStart = -1f;
        private int _slideDirection;
        private ControlDevice _shownDevice = (ControlDevice)(-1);

        /// <summary>The level is ready and the player chose to go on.</summary>
        public event Action Continued;

        public bool IsLoaded => _loadedAt >= 0f;

        public LoadingScreen(LayoutContext layouts, VisualElement parent, Func<int, ControlDevice, string> tipText,
            Func<int, int, ControlDevice, int> nextTip, Func<ControlDevice> device,
            Func<ControlDevice, string> browseHint, Func<ControlDevice, string> continueHint, Func<TouchGesture> gesture = null)
            : base(layouts, parent, "UI_LOADER")
        {
            _gesture = gesture;
            _tipText = tipText;
            _nextTip = nextTip;
            _device = device;
            _browseHint = browseHint;
            _continueHint = continueHint;
            Root.style.backgroundColor = Color.black;

            if (View != null)
            {
                _icon = View.Find("ICON_LOADER");
                for (var i = 0; i < _rings.Length; i++)
                {
                    _rings[i] = View.Find("CIRCLE" + (i + 1));
                    if (_rings[i] != null) _rings[i].style.transformOrigin = new TransformOrigin(Length.Percent(50), Length.Percent(50), 0);
                }
                _tipElement = View.Find("TEXT_TIPS");
                Arrow(_arrowLeft = View.Find("ARROW_LEFT"), -1);
                Arrow(_arrowRight = View.Find("ARROW_RIGHT"), 1);
            }

            var style = layouts.Text("FONT_LARGE_WHITE");
            _continue = new Label { name = "loader-continue", pickingMode = PickingMode.Ignore, enableRichText = true };
            _continue.style.position = Position.Absolute;
            _continue.style.left = 0;
            _continue.style.right = 0;
            _continue.style.bottom = ContinueFromBottom;
            _continue.style.unityTextAlign = TextAnchor.LowerCenter;
            _continue.style.unityFontDefinition = style.Font;
            _continue.style.fontSize = style.Size;
            _continue.style.color = style.Color;
            _continue.style.display = DisplayStyle.None;
            Stage.Add(_continue);

            // Clicking anywhere goes on once the level is ready. Fingers are read from the touchscreen instead (see
            // ReadTouch): not every platform hands touches to the UI, and a swipe must not count as a tap.
            Root.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.pointerType == UnityEngine.UIElements.PointerType.touch && _gesture != null) return;
                if (e.button == 0 && IsLoaded && IsOpen) Continue();
            });
        }

        protected override string OpenSound => null;
        protected override string CloseSound => null;
        protected override bool Animates => false;

        /// <summary>Comes up for a level being loaded, on a random hint.</summary>
        public void Show()
        {
            _loadedAt = -1f;
            _slideStart = -1f;
            var device = _device();
            _tip = _nextTip(UnityEngine.Random.Range(1, Hud.LoadingTips.Count + 1), 0, device);
            if (_tipText(_tip, device) == null) _tip = _nextTip(_tip, 1, device);
            Open();
            if (_icon != null) _icon.style.opacity = 1f;
            _continue.style.display = DisplayStyle.None;
            Root.BringToFront();
            Refresh(force: true);
        }

        /// <summary>The level is ready: the rings fade and the continue line comes up.</summary>
        public void MarkLoaded()
        {
            if (IsLoaded) return;
            _loadedAt = Time.unscaledTime;
            _continue.style.display = DisplayStyle.Flex;
            Refresh(force: true);
        }

        protected override void OnNavigate(Vector2Int direction)
        {
            if (direction.x != 0) Browse(direction.x);
        }

        protected override void OnSubmit()
        {
            if (IsLoaded) Continue();
        }

        // Back doesn't leave a loading screen; once loaded it goes on, like any tap.
        protected override void OnBack()
        {
            if (IsLoaded) Continue();
        }

        protected override void OnTick()
        {
            ReadTouch();
            var dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            _angle += SpinRate * dt;
            for (var i = 0; i < _rings.Length; i++)
                if (_rings[i] != null) _rings[i].style.rotate = new Rotate(new Angle(_angle * RingRates[i], AngleUnit.Radian));

            if (IsLoaded)
            {
                var since = Time.unscaledTime - _loadedAt;
                if (_icon != null) _icon.style.opacity = Mathf.Clamp01(1f - since / IconFadeSeconds);
                _continue.style.opacity = 0.5f + 0.5f * Mathf.Cos(since * PulseRate);
            }

            // The hint slides out one way and the next in from the other.
            if (_slideStart >= 0f && _tipElement != null)
            {
                var t = (Time.unscaledTime - _slideStart) / SlideSeconds;
                if (t < 1f)
                {
                    _tipElement.style.translate = new Translate(-_slideDirection * SlideDistance * t, 0f);
                    _tipElement.style.opacity = 1f - t;
                }
                else
                {
                    if (_pendingTip != 0)
                    {
                        _tip = _pendingTip;
                        _pendingTip = 0;
                        Refresh(force: true);
                    }
                    var u = Mathf.Clamp01(t - 1f);
                    _tipElement.style.translate = new Translate(_slideDirection * SlideDistance * (1f - u), 0f);
                    _tipElement.style.opacity = u;
                    if (u >= 1f) _slideStart = -1f;
                }
            }

            // Follows the device as soon as the player picks up another one.
            if (_device() != _shownDevice) Refresh(force: true);
        }

        /// <summary>
        /// The touch game's loader (LayerLoadingWait): a swipe left or right pages through the hints, a tap on an
        /// arrow does the same, and any other tap goes on once the level is ready.
        /// </summary>
        private void ReadTouch()
        {
            if (_gesture == null || !IsOpen) return;
            var gesture = _gesture();
            switch (gesture.Kind)
            {
                case TouchGestureKind.SwipeLeft:
                    Browse(1);
                    break;
                case TouchGestureKind.SwipeRight:
                    Browse(-1);
                    break;
                case TouchGestureKind.Tap:
                    if (Hits(_arrowLeft, gesture.End)) Browse(-1);
                    else if (Hits(_arrowRight, gesture.End)) Browse(1);
                    else if (IsLoaded) Continue();
                    break;
            }
        }

        /// <summary>A screen point (pixels, origin bottom-left) is on the element, give or take a finger's width.</summary>
        private bool Hits(VisualElement element, Vector2 screenPoint)
        {
            if (element?.panel == null || element.resolvedStyle.display == DisplayStyle.None) return false;
            var point = RuntimePanelUtils.ScreenToPanel(element.panel, new Vector2(screenPoint.x, Screen.height - screenPoint.y));
            var bounds = element.worldBound;
            const float slack = 12f;
            return point.x >= bounds.xMin - slack && point.x <= bounds.xMax + slack &&
                   point.y >= bounds.yMin - slack && point.y <= bounds.yMax + slack;
        }

        private void Browse(int step)
        {
            if (_slideStart >= 0f) return;
            var next = _nextTip(_tip, step, _device());
            if (next == _tip) return;
            _pendingTip = next;
            _slideDirection = step;
            _slideStart = Time.unscaledTime;
            PlaySound(SelectSound);
        }

        private void Continue()
        {
            Close();
            Continued?.Invoke();
        }

        private void Refresh(bool force)
        {
            var device = _device();
            if (!force && device == _shownDevice) return;
            if (_tipText(_tip, device) == null) _tip = _nextTip(_tip, 1, device);
            _shownDevice = device;
            View?.SetText("TEXT_TIPS", _tipText(_tip, device) ?? string.Empty);
            View?.SetText("TEXT_SWIPE", _browseHint(device));
            _continue.text = _continueHint(device);
        }

        private void Arrow(VisualElement arrow, int step)
        {
            if (arrow == null) return;
            arrow.pickingMode = PickingMode.Position;
            arrow.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.pointerType == UnityEngine.UIElements.PointerType.touch && _gesture != null)
                {
                    e.StopPropagation();
                    return;
                }
                if (e.button != 0 || !IsOpen) return;
                Browse(step);
                e.StopPropagation();
            });
        }
    }
}
