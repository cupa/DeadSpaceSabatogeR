using DeadSpace.UI.Layouts;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Screens
{
    /// <summary>
    /// One of the original's layouts drawn over the whole screen without taking input (the opening titles, the
    /// splash screens): the layout's 480x320 stage scaled to the screen height, as the menus are.
    /// </summary>
    public sealed class LayoutOverlay
    {
        private const float ReferenceHeight = 320f;
        private readonly VisualElement _stage;

        public VisualElement Root { get; }
        public LayoutView View { get; }

        public LayoutOverlay(LayoutContext layouts, VisualElement parent, string layoutId, Color background)
        {
            Root = new VisualElement { name = layoutId.ToLowerInvariant(), pickingMode = PickingMode.Ignore };
            Root.style.position = Position.Absolute;
            Root.style.left = Root.style.right = Root.style.top = Root.style.bottom = 0;
            Root.style.backgroundColor = background;
            Root.style.display = DisplayStyle.None;
            _stage = new VisualElement { name = "overlay-stage", pickingMode = PickingMode.Ignore };
            _stage.style.position = Position.Absolute;
            _stage.style.transformOrigin = new TransformOrigin(0, 0, 0);
            Root.Add(_stage);
            if (layouts.Document.TryGetLayout(layoutId, out var layout))
            {
                View = new LayoutView(layout, layouts);
                View.Root.pickingMode = PickingMode.Ignore;
                _stage.Add(View.Root);
            }
            Root.RegisterCallback<GeometryChangedEvent>(_ => Arrange());
            parent.Add(Root);
        }

        public bool IsShown => Root.style.display == DisplayStyle.Flex;

        /// <summary>
        /// Where the layout's origin goes on the original's 480x320 screen, that screen centred on a wider one (a
        /// piece of a bigger layout, e.g. Survival's clock at HUD_RIG_SURVIVAL's TIME_BASE). Null: the whole stage.
        /// </summary>
        public Vector2? ReferencePosition { get; set; }

        private const float ReferenceWidth = 480f;

        public void Show(bool shown)
        {
            Root.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
            if (shown) Arrange();
        }

        /// <summary>The whole overlay's opacity (a splash fading in and out).</summary>
        public void SetAlpha(float alpha) => Root.style.opacity = Mathf.Clamp01(alpha);

        /// <summary>One entity's opacity; it is hidden at 0.</summary>
        public void SetEntityAlpha(string entityName, float alpha)
        {
            var element = View?.Find(entityName);
            if (element == null) return;
            element.style.opacity = Mathf.Clamp01(alpha);
            element.style.visibility = alpha > 0f ? Visibility.Visible : Visibility.Hidden;
        }

        private void Arrange()
        {
            var width = Root.resolvedStyle.width;
            var height = Root.resolvedStyle.height;
            if (width <= 0f || height <= 0f || float.IsNaN(width) || View == null) return;
            var scale = height / ReferenceHeight;
            var stageWidth = width / scale;
            _stage.style.width = stageWidth;
            _stage.style.height = ReferenceHeight;
            _stage.style.scale = new Scale(new Vector3(scale, scale, 1f));
            if (ReferencePosition is { } at)
            {
                View.Root.style.left = (stageWidth - ReferenceWidth) * 0.5f + at.x;
                View.Root.style.top = at.y;
                View.Arrange(ReferenceWidth, ReferenceHeight);
                return;
            }
            View.Root.style.left = View.Root.style.top = 0;
            View.Arrange(stageWidth, ReferenceHeight);
        }
    }
}
