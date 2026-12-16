using System.Collections.Generic;
using DeadSpace.UI.Layouts;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Screens
{
    /// <summary>
    /// OpenFadeRiseUIAnimator for screens outside the front end (StoreUIAnimator, BenchUIAnimator, 1100 ms): the
    /// header's top and bottom borders slide in from the middle over the first 40%, the scanlines (BG_LINES) and the
    /// rest fade in after, and the bottom buttons rise into place; closing runs it backwards.
    /// </summary>
    public sealed class FadeRiseFrame
    {
        public const float Seconds = 1.1f;
        private const float BorderShare = 0.4f;

        private readonly VisualElement _top, _bottom, _scanlines;
        private readonly List<VisualElement> _footer = new();
        private readonly List<VisualElement> _contents = new();
        private readonly float _height;

        public bool IsValid => _top != null && _bottom != null;

        /// <param name="fadeContents">Fade everything else in the layout too (the bench fades its own panels).</param>
        public FadeRiseFrame(LayoutView view, float referenceHeight, bool fadeContents, params string[] footer)
        {
            _height = referenceHeight;
            if (view == null) return;
            var header = view.Child("HEADER_MAIN");
            _top = header?.Element("HEADER_TOP");
            _bottom = header?.Element("HEADER_BOTTOM");
            _scanlines = view.Element("BG_LINES");
            foreach (var name in footer)
                if (view.Element(name) is { } button) _footer.Add(button);
            if (!fadeContents) return;
            var vignette = view.Element("BG_VIGNETTE");
            // A header without separate borders to slide (the store's UI_HEADER_STORE2) fades with the rest.
            var keepHeader = IsValid ? header?.Root : null;
            foreach (var element in view.Root.Children())
                if (element != keepHeader && element != _scanlines && element != vignette && !_footer.Contains(element))
                    _contents.Add(element);
        }

        /// <summary>The share of the way the contents are in (0 while the borders slide), for anything else to follow.</summary>
        public float Apply(float t, bool opening)
        {
            var progress = opening ? t : 1f - t;
            // With no borders to slide the rest has the whole time.
            var share = IsValid ? BorderShare : 0f;
            var border = share > 0f ? Mathf.Clamp01(progress / share) : 1f;
            var content = Mathf.Clamp01((progress - share) / (1f - share));
            if (IsValid)
            {
                var offset = (1f - border) * _height * 0.35f;
                _top.style.translate = new Translate(0f, offset);
                _bottom.style.translate = new Translate(0f, -offset);
                _top.style.opacity = _bottom.style.opacity = opening ? border : Mathf.Clamp01(border * 2f);
            }
            if (_scanlines != null) _scanlines.style.opacity = Mathf.Clamp01(content * 6.6f);
            foreach (var element in _contents) element.style.opacity = content;
            var footerOffset = (1f - content) * _height * 0.3f;
            foreach (var button in _footer) button.style.translate = new Translate(0f, footerOffset);
            return content;
        }
    }
}
