using System.Collections.Generic;
using DeadSpace.UI.Layouts;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Hud
{
    /// <summary>What a pickup card shows (GameObjectPickup::renderQuad).</summary>
    public readonly struct PickupCard
    {
        /// <summary>HUD_PICKUPS1 (ammo), HUD_PICKUPS2 (credits, nodes) or HUD_PICKUPS3 (weapons and modules).</summary>
        public readonly string Layout;
        /// <summary>The item picture entity (ITM_*) and, for credits and nodes, the small icon (ICON_*).</summary>
        public readonly string Picture, Icon;
        /// <summary>The item's name (string id) and the amount ("{0}" filled in), or null.</summary>
        public readonly string NameId;
        public readonly string Amount;

        public PickupCard(string layout, string picture, string icon, string nameId, string amount)
        {
            Layout = layout;
            Picture = picture;
            Icon = icon;
            NameId = nameId;
            Amount = amount;
        }

        public bool IsValid => Layout != null;
    }

    /// <summary>
    /// The card that floats over an item in reach: the item's picture in the pickup frame with "PICKUP" and its
    /// name. The original draws it into a 256x256 texture (PickupQuad, a DynamicTexture) shown on a camera-facing
    /// quad at the item; here it is drawn on the HUD at the item's screen position and sized as that quad would be.
    /// Its grain is a second texture on that quad (GameObjectPickup::setItem): texture_hud_pickup_scanlines, a fine
    /// grid of light cells, added over the card (FUNC_ADD), repeated twice down it and scrolled with the pickup's
    /// age (onUpdatePostCamera: -0.0001, 0.0002 texture widths per millisecond). The card is drawn into a texture of
    /// the same size, and that is copied with the scanlines added each frame it shows.
    /// </summary>
    internal sealed class PickupCardView
    {
        private const int TextureSize = 256;
        // The card layouts fit in this many reference pixels (the frame is 137 high).
        private const float CardSize = 137f;
        private static readonly Vector2 ScanlineRepeat = new(1f, 2f);
        // Texture widths per second; v is negated against the original's, whose texture rows run top to bottom.
        private static readonly Vector2 ScanlineScroll = new(-0.1f, -0.2f);
        private const string ShaderName = "DeadSpacePickupCard";
        private const string Header = "TEXT_HEADER";
        private const string Name = "TEXT_PICKUP";
        private const string AmmoAmount = "TEXT_AMMO_AMOUNT";
        private const string Amount = "TEXT_AMOUNT";
        // Clear space kept between a text and the ends of its bar (reference pixels).
        private const float TextPadding = 6f;
        // The name sits in the bottom bar to the right of its small icon: this much room (reference pixels).
        private const float NameRoom = 78f - 2f * TextPadding;
        // The header sits in the top bar (119 wide, a little inset).
        private const float HeaderRoom = 104f - 2f * TextPadding;

        private readonly Dictionary<string, LayoutView> _views = new();
        private readonly LayoutContext _layouts;
        private readonly VisualElement _canvas;
        private readonly VisualElement _display;
        private readonly RenderTexture _drawn;
        private readonly RenderTexture _shownTexture;
        private readonly Material _look;
        private LayoutView _shown;
        private PickupCard _card;

        public VisualElement Current => _shown != null ? _display : null;

        public PickupCardView(LayoutContext layouts, VisualElement parent, ThemeStyleSheet theme, Texture scanlines)
        {
            _layouts = layouts;

            // The card's own panel, drawn into its texture (CardSize reference pixels across).
            _drawn = new RenderTexture(TextureSize, TextureSize, 0, RenderTextureFormat.ARGB32) { name = "pickup_card" };
            _drawn.Create();
            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.name = _drawn.name;
            settings.themeStyleSheet = theme;
            settings.targetTexture = _drawn;
            settings.scaleMode = PanelScaleMode.ConstantPixelSize;
            settings.scale = TextureSize / CardSize;
            settings.clearColor = true;
            settings.colorClearValue = Color.clear;
            var host = new GameObject(_drawn.name);
            Object.DontDestroyOnLoad(host);
            var document = host.AddComponent<UIDocument>();
            document.panelSettings = settings;
            _canvas = document.rootVisualElement;
            _canvas.style.width = _canvas.style.height = CardSize;

            // With the scanline texture (and the shader that adds it) the card shows through its own copy;
            // without, the plain drawing.
            var shader = scanlines != null ? Resources.Load<Shader>(ShaderName) : null;
            if (shader != null)
            {
                scanlines.wrapMode = TextureWrapMode.Repeat;
                scanlines.filterMode = FilterMode.Bilinear;
                _look = new Material(shader) { name = "pickup_card" };
                _look.SetTexture("_Scanlines", scanlines);
                _shownTexture = new RenderTexture(TextureSize, TextureSize, 0, RenderTextureFormat.ARGB32) { name = "pickup_card_shown" };
                _shownTexture.Create();
            }

            _display = new VisualElement { name = "pickup-card", pickingMode = PickingMode.Ignore };
            _display.style.position = Position.Absolute;
            _display.style.width = _display.style.height = CardSize;
            _display.style.transformOrigin = new TransformOrigin(0, 0, 0);
            _display.style.display = DisplayStyle.None;
            _display.style.backgroundImage = Background.FromRenderTexture(_shownTexture != null ? _shownTexture : _drawn);
            parent.Add(_display);
            if (_look != null) _display.schedule.Execute(UpdateTexture).Every(0);
        }

        /// <summary>
        /// Shows <paramref name="card"/> centred on <paramref name="stagePosition"/> (stage pixels), drawn
        /// <paramref name="scale"/> times its layout size.
        /// </summary>
        public VisualElement Show(PickupCard card, Vector2 stagePosition, float scale)
        {
            var view = Get(card.Layout);
            if (view == null) return null;
            if (_shown != view && _shown != null) _shown.Root.style.display = DisplayStyle.None;
            var changed = _shown != view || !Same(card, _card);
            _shown = view;
            view.Root.style.display = DisplayStyle.Flex;
            _card = card;
            if (changed) Fill(view, card);
            _display.style.display = DisplayStyle.Flex;
            _display.style.left = stagePosition.x - CardSize * 0.5f * scale;
            _display.style.top = stagePosition.y - CardSize * 0.5f * scale;
            _display.style.scale = new Scale(new Vector3(scale, scale, 1f));
            return _display;
        }

        /// <summary>Copies the drawn card into the shown texture with the scanlines added at their current scroll.</summary>
        private void UpdateTexture()
        {
            if (_shown == null || _display.resolvedStyle.display == DisplayStyle.None) return;
            var offset = ScanlineScroll * Time.time;
            _look.SetTextureScale("_Scanlines", ScanlineRepeat);
            _look.SetTextureOffset("_Scanlines", new Vector2(offset.x - Mathf.Floor(offset.x), offset.y - Mathf.Floor(offset.y)));
            Graphics.Blit(_drawn, _shownTexture, _look);
        }

        private LayoutView Get(string layoutId)
        {
            if (layoutId == null) return null;
            if (_views.TryGetValue(layoutId, out var view)) return view;
            if (!_layouts.Document.TryGetLayout(layoutId, out var layout)) return _views[layoutId] = null;
            view = new LayoutView(layout, _layouts);
            // The layouts are drawn around their centre: a zero-sized root in the middle of the card's texture.
            view.Arrange(0f, 0f);
            view.Root.style.transformOrigin = new TransformOrigin(0, 0, 0);
            view.Root.style.position = Position.Absolute;
            view.Root.style.left = view.Root.style.top = CardSize * 0.5f;
            view.Root.style.display = DisplayStyle.None;
            _canvas.Add(view.Root);
            return _views[layoutId] = view;
        }

        private void Fill(LayoutView view, PickupCard card)
        {
            view.ShowOnly("ITM_", card.Picture);
            if (card.Icon != null) view.ShowOnly("ICON_", card.Icon);
            view.SetText(Header, _layouts.Localize("PICKUP"));
            if (view.Find(Header) is Label header) FitWidth(header, HeaderRoom);
            view.SetText(Name, card.NameId != null ? _layouts.Localize(card.NameId) : string.Empty);
            if (view.Find(Name) is Label name) FitWidth(name, NameRoom);
            var amount = card.Amount ?? string.Empty;
            view.SetText(AmmoAmount, amount);
            view.SetText(Amount, amount);
        }

        /// <summary>Squeezes a centred text that is wider than <paramref name="room"/>, as the card's text scaling does.</summary>
        private static void FitWidth(Label label, float room)
        {
            var width = TextWidth(label);
            var scale = width > room ? room / width : 1f;
            label.style.transformOrigin = new TransformOrigin(Length.Percent(50), Length.Percent(50), 0);
            label.style.scale = new Scale(new Vector3(scale, scale, 1f));
        }

        /// <summary>
        /// The label's text width from its font's glyph advances: available straight away, unlike UI Toolkit's own
        /// measurement, which needs a layout pass first.
        /// </summary>
        internal static float TextWidth(Label label) => TextWidth(label, label.text);

        /// <summary>The width <paramref name="text"/> would take in <paramref name="label"/>'s font and size.</summary>
        internal static float TextWidth(Label label, string text)
        {
            var font = label.style.unityFontDefinition.value.fontAsset;
            if (font == null || string.IsNullOrEmpty(text)) return 0f;
            var size = label.style.fontSize.value.value;
            var scale = size / Mathf.Max(1f, font.faceInfo.pointSize);
            float width = 0f;
            foreach (var c in text)
            {
                if (font.characterLookupTable.TryGetValue(c, out var character) ||
                    font.TryAddCharacters(c.ToString()) && font.characterLookupTable.TryGetValue(c, out character))
                    width += character.glyph.metrics.horizontalAdvance * scale;
                else
                    width += size * 0.5f;
            }
            return width;
        }

        private static bool Same(PickupCard a, PickupCard b) =>
            a.Layout == b.Layout && a.Picture == b.Picture && a.Icon == b.Icon && a.NameId == b.NameId && a.Amount == b.Amount;
    }
}
