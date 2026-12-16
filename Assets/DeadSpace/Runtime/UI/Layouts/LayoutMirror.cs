using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Layouts
{
    /// <summary>
    /// Accessibility > Mirror menus: a layout's parts move across to the other side of the screen, each as in a
    /// mirror (its left edge goes where its right edge was), but nothing is flipped: text and icons read as ever.
    /// Any shift a part already has down the screen (the add-on rifle's button moving up its column) is kept.
    /// </summary>
    public static class LayoutMirror
    {
        private static readonly HashSet<VisualElement> Watched = new();
        private static readonly Dictionary<VisualElement, bool> Mirrored = new();

        /// <summary>Mirrors <paramref name="view"/>'s parts or puts them back, and keeps them so as the layout changes size.</summary>
        public static void Set(LayoutView view, bool mirrored)
        {
            if (view?.Root == null) return;
            var root = view.Root;
            Mirrored[root] = mirrored;
            if (Watched.Add(root)) root.RegisterCallback<GeometryChangedEvent>(_ => Place(root));
            Place(root);
        }

        /// <summary>Places the parts again (after something else moved one, e.g. the rifle's button up its column).</summary>
        public static void Refresh(LayoutView view)
        {
            if (view?.Root != null) Place(view.Root);
        }

        /// <summary>The left and right of everything <paramref name="part"/> draws, in panel space.</summary>
        private static bool DrawnExtent(VisualElement part, out float min, out float max)
        {
            min = float.MaxValue;
            max = float.MinValue;
            var stack = new Stack<VisualElement>();
            stack.Push(part);
            while (stack.Count > 0)
            {
                var e = stack.Pop();
                if (e.resolvedStyle.display == DisplayStyle.None || e.resolvedStyle.visibility == Visibility.Hidden) continue;
                var b = e.worldBound;
                // Its pictures only: a label's box runs far wider than its words (they sit centred in it).
                var draws = e.resolvedStyle.backgroundImage.texture != null || e.resolvedStyle.backgroundImage.sprite != null;
                if (draws && !float.IsNaN(b.width) && b.width > 0f)
                {
                    min = Mathf.Min(min, b.xMin);
                    max = Mathf.Max(max, b.xMax);
                }
                foreach (var child in e.Children()) stack.Push(child);
            }
            if (min <= max) return true;
            var whole = part.worldBound;
            if (float.IsNaN(whole.width)) return false;
            min = whole.xMin;
            max = whole.xMax;
            return true;
        }

        private static void Place(VisualElement root)
        {
            var mirrored = Mirrored.TryGetValue(root, out var on) && on;
            var width = root.layout.width;
            if (float.IsNaN(width) || width <= 0f) return;
            var scale = root.worldBound.width / width;
            if (float.IsNaN(scale) || scale <= 0f) return;
            foreach (var part in root.Children())
            {
                if (float.IsNaN(part.layout.width)) continue;
                var shifted = part.style.translate.value.x.value;
                float across;
                if (!mirrored) across = 0f;
                else
                {
                    // Mirrored by what it draws, not its layout box: a frame's art reaches well past its box (the
                    // pause list's frames ran off the right edge, the bottom weapon off the left).
                    if (!DrawnExtent(part, out var min, out var max)) continue;
                    min = (min - root.worldBound.xMin) / scale - shifted;
                    max = (max - root.worldBound.xMin) / scale - shifted;
                    across = width - min - max;
                }
                var down = part.style.translate.value.y.value;
                if (Mathf.Approximately(shifted, across)) continue;
                part.style.translate = new Translate(across, down);
            }
        }
    }
}
