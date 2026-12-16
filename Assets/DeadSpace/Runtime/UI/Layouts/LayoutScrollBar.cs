using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Layouts
{
    /// <summary>
    /// A menu's scroll bar (UI_BUTTON_SCROLL2 down the side, UI_BUTTON_SCROLL3 along the bottom). Its handle
    /// (BTN_SCROLL) is placed the way ScrollingWindow::updateScrollbars and SmallScrollbar::updateVertices place
    /// it: as long as the share of the content the window shows (all of the bar when everything fits) and as far
    /// along as the content is scrolled, by moving its two vertices in from the ends of the bar.
    /// The mouse can take hold of the handle and drag it; pressing elsewhere on the bar brings the handle there.
    /// </summary>
    public sealed class LayoutScrollBar
    {
        private const string Handle = "BTN_SCROLL";

        private readonly LayoutView _bar;
        private readonly bool _vertical;
        private readonly Func<float> _window, _content, _offset;
        private readonly Action<float> _scrollTo;
        private readonly Func<bool> _enabled;
        private float _share = 1f, _along;
        private float _grab = -1f;
        private int _pointer = -1;

        /// <param name="bar">The scroll bar's layout.</param>
        /// <param name="window">How much of the content the window shows (its height, or width along the bottom).</param>
        /// <param name="content">How long the content is.</param>
        /// <param name="offset">How far it is scrolled.</param>
        /// <param name="scrollTo">Scrolls it (0 to content − window).</param>
        /// <param name="enabled">Whether the bar takes the mouse now (not under a popup, say); null for always.</param>
        public LayoutScrollBar(LayoutView bar, bool vertical, Func<float> window, Func<float> content, Func<float> offset,
            Action<float> scrollTo, Func<bool> enabled = null)
        {
            _bar = bar;
            _vertical = vertical;
            _window = window;
            _content = content;
            _offset = offset;
            _scrollTo = scrollTo;
            _enabled = enabled;
            if (_bar == null) return;
            var root = _bar.Root;
            root.pickingMode = PickingMode.Position;
            root.RegisterCallback<PointerDownEvent>(OnDown);
            root.RegisterCallback<PointerMoveEvent>(OnMove);
            root.RegisterCallback<PointerUpEvent>(OnUp);
            root.RegisterCallback<PointerCaptureOutEvent>(_ => _pointer = -1);
        }

        /// <summary>
        /// A bar for a UI Toolkit scroll view: it follows the view however it is scrolled (keys, wheel, a chosen
        /// line brought into view) and dragging it scrolls the view.
        /// </summary>
        public static LayoutScrollBar ForScrollView(LayoutView bar, ScrollView view, bool vertical, Func<bool> enabled = null)
        {
            if (bar == null || view == null) return null;
            LayoutScrollBar scrollBar = null;
            scrollBar = new LayoutScrollBar(bar, vertical,
                () => vertical ? view.contentViewport.layout.height : view.contentViewport.layout.width,
                () => vertical ? view.contentContainer.layout.height : view.contentContainer.layout.width,
                () => vertical ? view.scrollOffset.y : view.scrollOffset.x,
                offset => view.scrollOffset = vertical ? new Vector2(view.scrollOffset.x, offset) : new Vector2(offset, view.scrollOffset.y),
                enabled);
            (vertical ? view.verticalScroller : view.horizontalScroller).valueChanged += _ => scrollBar.Refresh();
            view.contentContainer.RegisterCallback<GeometryChangedEvent>(_ => scrollBar.Refresh());
            view.contentViewport.RegisterCallback<GeometryChangedEvent>(_ => scrollBar.Refresh());
            bar.Root.RegisterCallback<GeometryChangedEvent>(_ => scrollBar.Refresh());
            return scrollBar;
        }

        /// <summary>Sizes and places the handle for how the content is scrolled now.</summary>
        public void Refresh()
        {
            if (_bar == null) return;
            var window = _window();
            var content = _content();
            // updateScrollbars: the share shown, at most all of it, and how far along, 0 when it all fits.
            _share = content > 0f ? Mathf.Clamp01(window / content) : 1f;
            _along = content > window ? Mathf.Clamp01(_offset() / (content - window)) : 0f;
            // The ends move in by shares of the track between the arrows (not of the whole bar, which would carry
            // the handle out past an arrow when the content is long), so it always stays on the track.
            var slack = (1f - _share) * TrackShare();
            var first = slack * _along;
            var second = -slack * (1f - _along);
            if (_vertical) _bar.ShiftVertices(Handle, 0f, 0f, first, second);
            else _bar.ShiftVertices(Handle, first, second, 0f, 0f);
        }

        /// <summary>The bar's track along its length: where the handle runs from, and how far.</summary>
        private bool Track(out float start, out float length)
        {
            start = length = 0f;
            var entity = _bar.Layout.Find(Handle);
            if (entity == null || entity.Vertices.Count < 2 || _bar.Width <= 0f || _bar.Height <= 0f) return false;
            var (x0, y0) = entity.Vertices[0].Resolve(_bar.Width, _bar.Height);
            var (x1, y1) = entity.Vertices[1].Resolve(_bar.Width, _bar.Height);
            start = _vertical ? Mathf.Min(y0, y1) : Mathf.Min(x0, x1);
            length = _vertical ? Mathf.Abs(y1 - y0) : Mathf.Abs(x1 - x0);
            return length > 0f;
        }

        private float Along(Vector3 local) => _vertical ? local.y : local.x;

        private void OnDown(PointerDownEvent e)
        {
            if (e.button != 0 || (_enabled != null && !_enabled()) || !Track(out var start, out var length)) return;
            Refresh();
            var room = Room();
            var handle = length - room;
            var from = start + room * _along;
            var at = Along(e.localPosition);
            // On the handle it is taken where it was pressed; elsewhere it comes to the pointer, by its middle.
            _grab = at >= from && at <= from + handle ? at - from : handle * 0.5f;
            _pointer = e.pointerId;
            _bar.Root.CapturePointer(e.pointerId);
            DragTo(at, start);
            e.StopPropagation();
        }

        private void OnMove(PointerMoveEvent e)
        {
            if (e.pointerId != _pointer || !_bar.Root.HasPointerCapture(e.pointerId)) return;
            if (!Track(out var start, out _)) return;
            DragTo(Along(e.localPosition), start);
            e.StopPropagation();
        }

        private void OnUp(PointerUpEvent e)
        {
            if (e.pointerId != _pointer) return;
            _pointer = -1;
            if (_bar.Root.HasPointerCapture(e.pointerId)) _bar.Root.ReleasePointer(e.pointerId);
            e.StopPropagation();
        }

        /// <summary>
        /// How far the handle travels: Refresh moves its ends in by (1 − share) of the track's length (the vertex
        /// anchors are shares of the bar, scaled to the track), so that is its travel and the rest is the handle.
        /// </summary>
        private float Room() => (1f - _share) * TrackShare() * (_vertical ? _bar.Height : _bar.Width);

        /// <summary>The track's length as a share of the bar's.</summary>
        private float TrackShare()
        {
            var size = _vertical ? _bar.Height : _bar.Width;
            return size > 0f && Track(out _, out var length) ? Mathf.Clamp01(length / size) : 1f;
        }

        private void DragTo(float at, float start)
        {
            var room = Room();
            var excess = _content() - _window();
            if (room <= 0f || excess <= 0f) return;
            var along = Mathf.Clamp01((at - _grab - start) / room);
            _scrollTo(along * excess);
            Refresh();
        }
    }
}
