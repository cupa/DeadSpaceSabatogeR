using System.Collections;
using DeadSpace.UI.Layouts;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Screens
{
    /// <summary>
    /// The closing credits at the end of the game (LayerCredits, UI_CLOSING_CREDITS): the credits backdrop with the
    /// list (TEXT_CREDITS, credits_list) rolling up through its window under the gradient and the two lines. It
    /// comes in from black over a second, rolls the list from just below the window until the last line has gone
    /// off its top, and goes back to black over a second (LayerCredits::stateTransition 0, 1, 2). Nothing stops it.
    /// Spoken lines' subtitles stay on top of it (LayerCredits::onDraw renders the Hud's subtitle last).
    /// </summary>
    public sealed class EndCredits
    {
        public const string LayoutId = "UI_CLOSING_CREDITS";
        private const string TextEntity = "TEXT_CREDITS";
        private const float FadeSeconds = 1f;
        // AbstractText::update for a vertical roll: the text's place, in heights of its window, falls by 0.1 per
        // unit it is moved, and LayerCredits moves it 0.0015 a millisecond: 0.15 window heights a second.
        private const float WindowsPerSecond = 0.15f;

        private readonly LayoutOverlay _overlay;
        private readonly VisualElement _template;
        private readonly VisualElement _window;
        private readonly Label _text;
        private readonly VisualElement _cover;

        public EndCredits(LayoutContext layouts, VisualElement parent)
        {
            _overlay = new LayoutOverlay(layouts, parent, LayoutId, Color.black);
            _template = _overlay.View?.Find(TextEntity);
            if (_template != null)
            {
                // The layout's own text box only says where the window is; the list rolls in a clipped copy of it.
                _template.style.visibility = Visibility.Hidden;
                _window = new VisualElement { name = "credits-window", pickingMode = PickingMode.Ignore };
                _window.style.position = Position.Absolute;
                _window.style.overflow = Overflow.Hidden;
                _text = new Label { name = "credits-text", pickingMode = PickingMode.Ignore, enableRichText = false };
                _text.style.position = Position.Absolute;
                _text.style.left = 0;
                _text.style.right = 0;
                _text.style.whiteSpace = WhiteSpace.Normal;
                _window.Add(_text);
                var siblings = _template.parent;
                siblings.Insert(siblings.IndexOf(_template) + 1, _window);
            }
            _cover = new VisualElement { name = "credits-fade", pickingMode = PickingMode.Ignore };
            _cover.style.position = Position.Absolute;
            _cover.style.left = _cover.style.right = _cover.style.top = _cover.style.bottom = 0;
            _cover.style.backgroundColor = Color.black;
            _overlay.Root.Add(_cover);
        }

        public VisualElement Root => _overlay.Root;
        public bool IsRolling { get; private set; }

        /// <summary>Rolls the credits once, ending on black; <see cref="Hide"/> takes them away.</summary>
        public IEnumerator Roll()
        {
            IsRolling = true;
            // Whoever rolls them puts them in front of the game, and the subtitles in front of them.
            _overlay.Show(true);
            _cover.style.opacity = 1f;
            CopyTemplate();
            // A frame for the window and the list to be laid out.
            yield return null;
            CopyTemplate();

            // In from black, the list waiting just below the window.
            var place = 1f;
            for (var t = 0f; t < FadeSeconds; t += Step())
            {
                _cover.style.opacity = 1f - t / FadeSeconds;
                PlaceText(place);
                yield return null;
            }
            _cover.style.opacity = 0f;

            // Up until the whole list has passed the top of the window.
            while (true)
            {
                CopyTemplate();
                var window = _window != null ? _window.resolvedStyle.height : 0f;
                var height = _text != null ? _text.resolvedStyle.height : 0f;
                if (window <= 0f || float.IsNaN(height) || window * place < -height) break;
                PlaceText(place);
                yield return null;
                place -= WindowsPerSecond * Step();
            }

            for (var t = 0f; t < FadeSeconds; t += Step())
            {
                _cover.style.opacity = t / FadeSeconds;
                yield return null;
            }
            _cover.style.opacity = 1f;
            IsRolling = false;
        }

        public void Hide()
        {
            IsRolling = false;
            _overlay.Show(false);
        }

        // The IronMonkey logo (the layout's one unnamed entity, credits_logo) is placed from the left edge where it
        // sits centred on the original's 480-wide screen; on a wider one it is moved over by half the extra width.
        private const string LogoEntity = "";
        private const float ReferenceWidth = 480f;

        private void CenterLogo()
        {
            var view = _overlay.View;
            if (view == null || view.Width <= ReferenceWidth) return;
            view.Shift(LogoEntity, (view.Width - ReferenceWidth) * 0.5f / view.Width, 0f, 0f);
        }

        // Steps are capped as the game's fades are, so a slow frame doesn't jump the roll.
        private static float Step() => Mathf.Min(Time.unscaledDeltaTime, 1f / 30f);

        private void PlaceText(float place)
        {
            if (_window == null) return;
            var top = _window.resolvedStyle.height * place;
            // On whole screen pixels: the layout's units are several pixels each, and text between pixels is
            // resampled each frame, so the roll shimmered and looked soft.
            var scale = _window.layout.height > 0f ? _window.worldBound.height / _window.layout.height : 1f;
            if (scale > 0f && !float.IsNaN(scale))
            {
                var windowY = _window.worldBound.y;
                top = (Mathf.Round(windowY + top * scale) - windowY) / scale;
            }
            _text.style.top = top;
        }

        /// <summary>The window takes the layout's text box, and the list its text and look.</summary>
        private void CopyTemplate()
        {
            CenterLogo();
            if (_template == null) return;
            var from = _template.style;
            _window.style.left = from.left;
            _window.style.top = from.top;
            _window.style.width = from.width;
            _window.style.height = from.height;
            if (_template is not Label label) return;
            if (_text.text != label.text) _text.text = label.text;
            _text.style.unityFontDefinition = label.style.unityFontDefinition;
            _text.style.fontSize = label.style.fontSize;
            _text.style.color = label.style.color;
            _text.style.unityTextAlign = TextAnchor.UpperCenter;
            _text.style.letterSpacing = label.style.letterSpacing;
            _text.style.unityParagraphSpacing = label.style.unityParagraphSpacing;
        }
    }
}
