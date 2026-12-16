using System;
using DeadSpace.UI.Layouts;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Screens
{
    /// <summary>
    /// The death screen first draws BackgroundFog over the world, then fades in UI_ENDSCREEN_DEAD
    /// (LayerGameWorld states 3 and 4). Yes restores the checkpoint and No returns to the main menu. Like the confirm
    /// popups, each button shows the key or pad button that chooses it above it.
    /// </summary>
    public sealed class DeathScreen : FrontEndScreen
    {
        private const int FogCopies = 10;
        private const float FogSpin = 0.2f; // Radians per second.
        private const float FogSeconds = 2f;
        private const float PromptSeconds = 0.5f;

        private readonly (LayoutView View, VisualElement Image, Vector2 Offset, float Angle, float Speed)[] _fog =
            new (LayoutView, VisualElement, Vector2, float, float)[FogCopies];
        private readonly MenuButton _yes;
        private readonly Label[] _yesKey, _noKey;
        private float _openedAt;
        private bool _canChoose;

        public event Action ContinueChosen, QuitChosen;

        public DeathScreen(LayoutContext layouts, VisualElement parent) : base(layouts, parent, "UI_ENDSCREEN_DEAD", null)
        {
            if (View == null) return;
            _yes = Add(View.Child("BTN_YES"), "OK", () => { if (_canChoose) ContinueChosen?.Invoke(); });
            Add(View.Child("BTN_NO"), "NO", OnBack);
            _yesKey = AddKeyLabel(View.Child("BTN_YES"));
            _noKey = AddKeyLabel(View.Child("BTN_NO"));
            BuildFog();
        }

        protected override MenuButton FirstFocus => _yes;

        /// <summary>A key hint over each of the button's frames (PopupView's), above the button.</summary>
        private Label[] AddKeyLabel(LayoutView button)
        {
            if (button == null) return null;
            var style = Layouts.Text("FONT_NORMAL_WHITE");
            var labels = new System.Collections.Generic.List<Label>();
            var frames = new System.Collections.Generic.List<VisualElement>();
            foreach (var frame in new[] { "BTN_OFF", "BTN_ON" })
                if (button.Element(frame) is { } element) frames.Add(element);
            if (frames.Count == 0) frames.Add(button.Root);
            foreach (var host in frames)
            {
                var label = new Label { pickingMode = PickingMode.Ignore };
                label.style.position = Position.Absolute;
                label.style.left = -20;
                label.style.right = -20;
                label.style.bottom = Length.Percent(100);
                label.style.marginBottom = 2;
                label.style.unityTextAlign = TextAnchor.MiddleCenter;
                label.style.unityFontDefinition = style.Font;
                label.style.fontSize = style.Size;
                label.style.color = style.Color;
                host.Add(label);
                labels.Add(label);
            }
            return labels.ToArray();
        }

        // The device can change while it is up (a pad picked up): the hints follow it.
        private static void SetKey(Label[] labels, string key)
        {
            if (labels == null) return;
            var text = string.IsNullOrEmpty(key) ? string.Empty : DeadSpace.Input.PadIcons.Upper(key);
            foreach (var label in labels)
                if (label.text != text) label.text = text;
        }

        protected override void OnBack()
        {
            if (_canChoose) QuitChosen?.Invoke();
        }

        protected override void OnSubmit()
        {
            if (_canChoose) base.OnSubmit();
        }

        protected override void OnNavigate(Vector2Int direction)
        {
            if (_canChoose) base.OnNavigate(direction);
        }

        private void BuildFog()
        {
            var template = View.Child("FOG");
            if (template == null) return;
            View.SetVisible("FOG", false);

            // The original draws the fog across the viewport, independently of the end-screen widgets.
            var host = new VisualElement { pickingMode = PickingMode.Ignore };
            host.style.position = Position.Absolute;
            host.style.left = host.style.top = host.style.right = host.style.bottom = 0f;
            host.style.overflow = Overflow.Hidden;
            Stage.Insert(0, host);
            for (var i = 0; i < FogCopies; i++)
            {
                var copy = new LayoutView(template.Layout, Layouts);
                var offset = new Vector2(UnityEngine.Random.Range(-0.5f, 0.5f), UnityEngine.Random.Range(-0.5f, 0.5f));
                _fog[i] = (copy, copy.Element("FOG_IMAGE"), offset, UnityEngine.Random.value,
                    UnityEngine.Random.Range(-FogSpin, FogSpin));
                host.Add(copy.Root);
            }
        }

        protected override void OnArrange()
        {
            foreach (var fog in _fog)
            {
                if (fog.View == null) continue;
                fog.View.Arrange(StageWidth, ReferenceHeight);
                fog.View.Root.style.left = fog.Offset.x * StageWidth;
                fog.View.Root.style.top = fog.Offset.y * ReferenceHeight;
            }
        }

        protected override void OnOpen()
        {
            _openedAt = Time.unscaledTime;
            ApplyReveal(0f);
            SetKey(_yesKey, ButtonKey(true));
            SetKey(_noKey, ButtonKey(false));
            base.OnOpen();
        }

        protected override void OnTick()
        {
            ApplyReveal(Time.unscaledTime - _openedAt);
            SetKey(_yesKey, ButtonKey(true));
            SetKey(_noKey, ButtonKey(false));
        }

        private void ApplyReveal(float elapsed)
        {
            var fogAlpha = Mathf.Clamp01(elapsed / FogSeconds);
            foreach (var fog in _fog)
            {
                if (fog.Image == null) continue;
                fog.Image.style.rotate = new Rotate(new Angle((fog.Angle + fog.Speed * elapsed) * Mathf.Rad2Deg, AngleUnit.Degree));
                fog.Image.style.opacity = fogAlpha;
            }

            _canChoose = elapsed >= FogSeconds;
            if (View == null) return;
            View.Root.style.display = _canChoose ? DisplayStyle.Flex : DisplayStyle.None;
            View.Root.style.opacity = Mathf.Clamp01((elapsed - FogSeconds) / PromptSeconds);
        }
    }
}
