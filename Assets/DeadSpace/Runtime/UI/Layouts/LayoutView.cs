using System.Collections.Generic;
using DeadSpace.Formats.Ui;
using DeadSpace.Input;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Layouts
{
    /// <summary>
    /// One of the original game's UI layouts drawn with UI Toolkit: images and stretched images from the UI
    /// atlases, text in the game's fonts, and sub-layouts, each placed by its anchored vertices. Sizes are in
    /// the layouts' reference pixels (480x320 screen); <see cref="Arrange"/> lays everything out for a parent
    /// of a given size, so anchors spread over wider screens the way they did across phones.
    /// Two-vertex images whose corners are given right-to-left (or bottom-to-top) are mirrored, which is how
    /// the layouts reuse one half of a frame for both sides.
    /// </summary>
    public sealed class LayoutView
    {
        private readonly List<Node> _nodes = new();
        private readonly Dictionary<string, Label> _texts = new();
        private readonly Dictionary<string, VisualElement> _elements = new();
        private readonly LayoutContext _context;
        private float _width, _height;

        public VisualElement Root { get; }
        public Layout Layout { get; }

        public LayoutView(Layout layout, LayoutContext context)
        {
            Layout = layout;
            _context = context;
            Root = new VisualElement { name = layout.Id, pickingMode = PickingMode.Ignore };
            Root.style.position = Position.Absolute;

            foreach (var entity in layout.Entities)
            {
                var node = Create(entity);
                if (node == null) continue;
                _nodes.Add(node);
                Root.Add(node.Element);
                _elements[entity.Name] = node.Element;
                node.Element.style.display = entity.IsVisible ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        /// <summary>Whether any of this layout's entities is placed by a fraction of its width (or height).</summary>
        private bool AnchoredAcross(bool x)
        {
            foreach (var entity in Layout.Entities)
            foreach (var vertex in entity.Vertices)
                if ((x ? vertex.AnchorX : vertex.AnchorY) != 0f) return true;
            return false;
        }

        /// <summary>Positions everything for a parent of the given size (reference pixels).</summary>
        public void Arrange(float width, float height)
        {
            _width = width;
            _height = height;
            Root.style.width = width;
            Root.style.height = height;
            foreach (var node in _nodes) Place(node, width, height);
        }

        /// <summary>Sets a text entity (searching sub-layouts too), applying its font's casing.</summary>
        public bool SetText(string entityName, string text)
        {
            if (_texts.TryGetValue(entityName, out var label))
            {
                label.text = label.userData is true ? (text == null ? null : PadIcons.Upper(text)) : text;
                return true;
            }
            foreach (var node in _nodes)
                if (node.Child != null && node.Child.SetText(entityName, text)) return true;
            return false;
        }

        /// <summary>The label drawing one of this layout's (or a sub-layout's) text entities, or null.</summary>
        public Label Text(string entityName)
        {
            if (entityName != null && _texts.TryGetValue(entityName, out var label)) return label;
            foreach (var node in _nodes)
                if (node.Child?.Text(entityName) is { } found) return found;
            return null;
        }

        /// <summary>The element drawing one of this layout's own entities, or null.</summary>
        public VisualElement Element(string entityName) =>
            entityName != null && _elements.TryGetValue(entityName, out var element) ? element : null;

        /// <summary>
        /// Moves one of this layout's own entities by fractions of the layout's size, the way the original's UI
        /// animators do: <paramref name="firstX"/> and <paramref name="secondX"/> shift its two vertices across
        /// (a vertex's extra anchor), <paramref name="down"/> moves the whole entity (Entity::setAnchorOffset).
        /// </summary>
        public void Shift(string entityName, float firstX, float secondX, float down)
        {
            foreach (var node in _nodes)
            {
                if (node.Entity.Name != entityName) continue;
                node.ShiftFirstX = firstX;
                node.ShiftSecondX = secondX;
                node.ShiftDown = down;
                if (_width > 0f && _height > 0f) Place(node, _width, _height);
            }
        }

        /// <summary>
        /// Moves each of an entity's two vertices by fractions of this layout's size (their extra anchors), as
        /// SmallScrollbar::updateVertices does to size and place a scroll bar's handle.
        /// </summary>
        public void ShiftVertices(string entityName, float firstX, float secondX, float firstY, float secondY)
        {
            foreach (var node in _nodes)
            {
                if (node.Entity.Name != entityName) continue;
                node.ShiftFirstX = firstX;
                node.ShiftSecondX = secondX;
                node.ShiftFirstY = firstY;
                node.ShiftSecondY = secondY;
                if (_width > 0f && _height > 0f) Place(node, _width, _height);
            }
        }

        /// <summary>The size this layout was last arranged for (reference pixels).</summary>
        public float Width => _width;
        public float Height => _height;

        /// <summary>The layout placed by a sub-layout entity of this layout (e.g. one of two buttons), or null.</summary>
        public LayoutView Child(string entityName)
        {
            foreach (var node in _nodes)
                if (node.Child != null && node.Entity.Name == entityName) return node.Child;
            return null;
        }

        /// <summary>Shows only the entities of this layout (not its sub-layouts) whose names are listed among those starting with a prefix.</summary>
        public void ShowOnly(string prefix, params string[] visible)
        {
            foreach (var node in _nodes)
            {
                var name = node.Entity.Name;
                if (string.IsNullOrEmpty(name) || !name.StartsWith(prefix, System.StringComparison.Ordinal)) continue;
                node.Element.style.display = System.Array.IndexOf(visible, name) >= 0 ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        /// <summary>Shows or hides one of this layout's own entities (not its sub-layouts').</summary>
        public void SetVisible(string entityName, bool visible)
        {
            foreach (var node in _nodes)
                if (node.Entity.Name == entityName)
                    node.Element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>
        /// Shows the entities of this layout (not its sub-layouts) that <paramref name="visible"/> picks, hiding
        /// the rest, among those it has an opinion on (non-null).
        /// </summary>
        public void SetVisible(System.Func<string, bool?> visible)
        {
            foreach (var node in _nodes)
            {
                var show = visible(node.Entity.Name ?? string.Empty);
                if (show.HasValue) node.Element.style.display = show.Value ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        /// <summary>Shows or hides the entities drawing <paramref name="image"/> (unnamed ones too), here and in sub-layouts.</summary>
        public void SetImageVisible(string image, bool visible)
        {
            foreach (var node in _nodes)
            {
                if (node.Entity.Image == image) node.Element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
                node.Child?.SetImageVisible(image, visible);
            }
        }

        /// <summary>An entity's element (searching sub-layouts), or null.</summary>
        public VisualElement Find(string entityName)
        {
            if (_elements.TryGetValue(entityName, out var element)) return element;
            foreach (var node in _nodes)
            {
                var found = node.Child?.Find(entityName);
                if (found != null) return found;
            }
            return null;
        }

        private Node Create(LayoutEntity entity)
        {
            switch (entity.Type)
            {
                case LayoutEntityType.SubLayout:
                    if (!_context.Document.TryGetLayout(entity.SubLayout, out var sub)) return null;
                    var child = new LayoutView(sub, _context);
                    return new Node(entity, child.Root, child);

                case LayoutEntityType.Image:
                case LayoutEntityType.Stretch:
                    var image = new VisualElement { name = entity.Name, pickingMode = PickingMode.Ignore };
                    image.style.position = Position.Absolute;
                    var sprite = _context.Sprites.Get(entity.Image);
                    if (sprite != null) image.style.backgroundImage = new StyleBackground(sprite);
                    image.style.unityBackgroundImageTintColor = _context.Color(entity.ColorId);
                    // The packs keep only an image's opaque part: the box stands for the whole original image, and
                    // the kept part goes where it was in it (the frames' middle strips lost rows above or below
                    // their lines, which then missed the corners' lines).
                    var trim = new Rect(0f, 0f, 1f, 1f);
                    if (sprite != null && _context.Sprites.TryGetInfo(entity.Image, out var info, out _) &&
                        info.SourceWidth > 0 && info.SourceHeight > 0)
                    {
                        var r = info.SourceRect;
                        trim = new Rect((float)r.X / info.SourceWidth, (float)r.Y / info.SourceHeight,
                            (float)r.Width / info.SourceWidth, (float)r.Height / info.SourceHeight);
                    }
                    return new Node(entity, image, null) { Trim = trim };

                case LayoutEntityType.Text:
                case LayoutEntityType.WrapText:
                case LayoutEntityType.MutableText:
                case LayoutEntityType.MutableWrapText:
                    var label = MakeLabel(entity);
                    _texts[entity.Name] = label;
                    if (!string.IsNullOrEmpty(entity.StringId)) SetText(entity.Name, _context.Localize(entity.StringId));
                    return new Node(entity, label, null);

                case LayoutEntityType.HelperRect:
                case LayoutEntityType.HelperPoint:
                    var helper = new VisualElement { name = entity.Name, pickingMode = PickingMode.Ignore };
                    helper.style.position = Position.Absolute;
                    return new Node(entity, helper, null);

                default:
                    return null;
            }
        }

        private Label MakeLabel(LayoutEntity entity)
        {
            var style = _context.Text(entity.Font);
            var label = new Label { name = entity.Name, pickingMode = PickingMode.Ignore, enableRichText = true };
            // AbstractText::applyCaseTransform: the text's own casing wins over its font's unless it is NONE (the main
            // menu's labels are MIXEDCASE in an UPPERCASE font: "Play", not "PLAY").
            label.userData = entity.CaseTransformOverride switch
            {
                "UPPERCASE" => true,
                "MIXEDCASE" or "LOWERCASE" => false,
                _ => style.UpperCase,
            };
            label.style.position = Position.Absolute;
            label.style.unityFontDefinition = style.Font;
            label.style.fontSize = style.Size;
            label.style.color = string.IsNullOrEmpty(entity.ColorId) ? style.Color : _context.Color(entity.ColorId);
            label.style.paddingLeft = label.style.paddingRight = label.style.paddingTop = label.style.paddingBottom = 0;
            label.style.marginLeft = label.style.marginRight = label.style.marginTop = label.style.marginBottom = 0;
            // A top-aligned line sits by the font's win ascent in the original, a little lower than here.
            if ((entity.Align & LayoutAlign.Top) != 0) label.style.paddingTop = style.TopDrop;
            var wraps = entity.Type is LayoutEntityType.WrapText or LayoutEntityType.MutableWrapText;
            label.style.whiteSpace = wraps ? WhiteSpace.Normal : WhiteSpace.NoWrap;
            label.style.unityTextAlign = TextAnchorFor(entity.Align);
            return label;
        }

        private static void Place(Node node, float width, float height)
        {
            var entity = node.Entity;
            var e = node.Element.style;
            var vertices = entity.Vertices;
            float w, h;
            if (vertices.Count >= 2)
            {
                var (x0, y0) = vertices[0].Resolve(width, height);
                var (x1, y1) = vertices[1].Resolve(width, height);
                var shifted = node.ShiftFirstX != 0f || node.ShiftSecondX != 0f;
                x0 += node.ShiftFirstX * width;
                x1 += node.ShiftSecondX * width;
                y0 += (node.ShiftDown + node.ShiftFirstY) * height;
                y1 += (node.ShiftDown + node.ShiftSecondY) * height;
                w = Mathf.Abs(x1 - x0);
                h = Mathf.Abs(y1 - y0);
                // A sub-layout sits at its first vertex; its second only sizes it, and is sometimes left stale
                // behind it (the bench grids' buttons), which must not drag it there. One squeezed by an animation
                // can pass its own middle, and spans between its vertices then (Entity::getRect). So does one
                // whose second vertex comes before its first while its contents are anchored across it: the
                // original measures it from the first vertex with a negative size, which lands centred contents
                // (the RIG menu's play button, over the HUD's pause button) between the two.
                var spanX = shifted || (x1 < x0 && node.Child != null && node.Child.AnchoredAcross(x: true));
                var spanY = node.ShiftFirstY != 0f || node.ShiftSecondY != 0f
                    || (y1 < y0 && node.Child != null && node.Child.AnchoredAcross(x: false));
                if (node.Child != null) SetRect(e, spanX ? Mathf.Min(x0, x1) : x0, spanY ? Mathf.Min(y0, y1) : y0, w, h);
                var flipX = x1 < x0 && node.Child == null && entity.Type == LayoutEntityType.Stretch;
                var flipY = y1 < y0 && node.Child == null && entity.Type == LayoutEntityType.Stretch;
                if (node.Child == null) SetTrimmed(e, node.Trim, Mathf.Min(x0, x1), Mathf.Min(y0, y1), w, h, flipX, flipY);
                e.scale = new Scale(new Vector3(flipX ? -1f : 1f, flipY ? -1f : 1f, 1f));
            }
            else if (vertices.Count == 1)
            {
                var (x, y) = vertices[0].Resolve(width, height);
                if (entity.Type is LayoutEntityType.Image or LayoutEntityType.Stretch)
                {
                    // A shift moves the image's one point (Entity::setAnchorOffset).
                    x += node.ShiftFirstX * width;
                    y += (node.ShiftDown + node.ShiftFirstY) * height;
                    w = entity.Width;
                    h = entity.Height;
                    SetTrimmed(e, node.Trim, x, y, w, h, false, false);
                }
                else
                {
                    // A text point: a box around the point, aligned to it by the entity's alignment.
                    const float box = 480f, line = 24f;
                    var left = (entity.Align & LayoutAlign.Right) != 0 ? x - box
                        : (entity.Align & LayoutAlign.HCenter) != 0 ? x - box * 0.5f : x;
                    // With no vertical alignment the point is the text's baseline (the menus' button labels): the
                    // line is centred a little above it.
                    var baseline = entity.Align != LayoutAlign.None &&
                                   (entity.Align & (LayoutAlign.Top | LayoutAlign.Bottom | LayoutAlign.VCenter)) == 0;
                    var size = node.Element is Label text ? text.style.fontSize.value.value : 12f;
                    var top = (entity.Align & LayoutAlign.Bottom) != 0 ? y - line
                        : (entity.Align & LayoutAlign.VCenter) != 0 ? y - line * 0.5f
                        : baseline ? y - line * 0.5f - size * 0.35f : y;
                    w = box;
                    h = line;
                    SetRect(e, left, top, w, h);
                }
            }
            else
            {
                w = width;
                h = height;
                SetRect(e, 0, 0, w, h);
            }

            if (node.Child != null) node.Child.Arrange(w, h);
        }

        /// <summary>The kept part of an image in its box (mirrored with the image when it is drawn flipped).</summary>
        private static void SetTrimmed(IStyle style, Rect trim, float left, float top, float width, float height, bool flipX, bool flipY)
        {
            var tx = flipX ? 1f - trim.xMax : trim.x;
            var ty = flipY ? 1f - trim.yMax : trim.y;
            SetRect(style, left + tx * width, top + ty * height, trim.width * width, trim.height * height);
        }

        private static void SetRect(IStyle style, float left, float top, float width, float height)
        {
            style.left = left;
            style.top = top;
            style.width = width;
            style.height = height;
        }

        private static TextAnchor TextAnchorFor(LayoutAlign align)
        {
            var row = (align & LayoutAlign.Top) != 0 ? 0 : (align & LayoutAlign.Bottom) != 0 ? 2 : 1;
            var column = (align & LayoutAlign.Left) != 0 ? 0 : (align & LayoutAlign.Right) != 0 ? 2 : 1;
            if (align == LayoutAlign.None) { row = 0; column = 0; }
            return (TextAnchor)(row * 3 + column);
        }

        private sealed class Node
        {
            public readonly LayoutEntity Entity;
            public readonly VisualElement Element;
            public readonly LayoutView Child;
            public Rect Trim = new(0f, 0f, 1f, 1f);
            public float ShiftFirstX, ShiftSecondX, ShiftDown, ShiftFirstY, ShiftSecondY;

            public Node(LayoutEntity entity, VisualElement element, LayoutView child)
            {
                Entity = entity;
                Element = element;
                Child = child;
            }
        }
    }
}
