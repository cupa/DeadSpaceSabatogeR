using DeadSpace.UI;
using DeadSpace.Gameplay;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.App
{
    /// <summary>
    /// Draws the hallucinations' full-screen effects (<see cref="ScreenEffects"/>) over the game: a face fitted to
    /// the screen, the blinking low-battery icon, the screen switching off and static.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        private const int StaticWidth = 160, StaticHeight = 90;
        // The static is redrawn this often (it is meant to flicker, not to cost every frame).
        private const float StaticInterval = 1f / 30f;
        // FSDELowBattery::onDraw draws the low-battery icon (109 x 44) at its own size (Tweaks 0xec0, 1.0) at the
        // screen's top-left corner: on the original's 480 x 320 screen, 44 / 320 of its height.
        private const float BatteryIconHeight = 44f / 320f, BatteryIconAspect = 109f / 44f;

        private VisualElement _screenLayer, _picture, _icon, _blackout, _screenLine, _static;
        private Texture2D _staticTexture;
        private Color32[] _staticPixels;
        private float _staticNext;
        private string _pictureShown, _iconShown;

        private readonly System.Collections.Generic.Dictionary<string, Sprite> _additivePictures = new();

        private void UpdateScreenEffects()
        {
            if (!ScreenEffects.Any)
            {
                if (_screenLayer != null) _screenLayer.style.display = DisplayStyle.None;
                return;
            }
            if (_screenLayer == null || _screenLayer.panel == null) BuildScreenEffects();
            _screenLayer.style.display = DisplayStyle.Flex;
            _fade?.BringToFront();

            var picture = ScreenEffects.Picture;
            if (picture != _pictureShown)
            {
                _pictureShown = picture;
                // FSDEOverlay::onDraw draws the face additively (blending 0x45, its colour the fade on every channel):
                // the black around it adds nothing, so no edge shows. UI Toolkit blends by alpha, so the picture's
                // brightness becomes its alpha (AdditiveSprite), which looks the same over the game.
                Sprite sprite = null;
                if (picture != null && !_additivePictures.TryGetValue(picture, out sprite))
                    _additivePictures[picture] = sprite = AdditiveSprite.FromAdditive(_uiSprites.Get(picture));
                _picture.style.backgroundImage = sprite != null ? new StyleBackground(sprite) : StyleKeyword.None;
            }
            _picture.style.display = picture != null ? DisplayStyle.Flex : DisplayStyle.None;
            _picture.style.opacity = ScreenEffects.PictureAlpha;

            var icon = ScreenEffects.Icon;
            if (icon != _iconShown)
            {
                _iconShown = icon;
                // FSDELowBattery::onDraw adds it to the picture (blending 0x45), like the faces.
                Sprite sprite = null;
                if (icon != null && !_additivePictures.TryGetValue(icon, out sprite))
                    _additivePictures[icon] = sprite = AdditiveSprite.FromAdditive(_uiSprites.Get(icon), ignoreAlpha: true);
                _icon.style.backgroundImage = sprite != null ? new StyleBackground(sprite) : StyleKeyword.None;
            }
            _icon.style.display = icon != null ? DisplayStyle.Flex : DisplayStyle.None;

            var collapse = ScreenEffects.Collapse;
            _blackout.style.display = collapse.x >= 0f ? DisplayStyle.Flex : DisplayStyle.None;
            if (collapse.x >= 0f)
            {
                _screenLine.style.width = Length.Percent(collapse.x * 100f);
                _screenLine.style.height = Length.Percent(collapse.y * 100f);
                _screenLine.style.left = Length.Percent((1f - collapse.x) * 50f);
                _screenLine.style.top = Length.Percent((1f - collapse.y) * 50f);
            }

            _static.style.display = ScreenEffects.Static ? DisplayStyle.Flex : DisplayStyle.None;
            if (ScreenEffects.Static && Time.unscaledTime >= _staticNext)
            {
                _staticNext = Time.unscaledTime + StaticInterval;
                DrawStatic();
            }
        }

        private void BuildScreenEffects()
        {
            _screenLayer = Layer("ScreenEffects");
            _document.rootVisualElement.Add(_screenLayer);

            _picture = Layer("dementia-picture");
            _picture.SetBackgroundScale(ScaleMode.ScaleToFit);
            _screenLayer.Add(_picture);

            _blackout = Layer("screen-off");
            _blackout.style.backgroundColor = Color.black;
            _screenLine = new VisualElement { pickingMode = PickingMode.Ignore };
            _screenLine.style.position = Position.Absolute;
            _screenLine.style.backgroundColor = Color.white;
            _blackout.Add(_screenLine);
            _screenLayer.Add(_blackout);

            _staticTexture = new Texture2D(StaticWidth, StaticHeight, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, name = "static" };
            _staticPixels = new Color32[StaticWidth * StaticHeight];
            _static = Layer("static");
            _static.style.backgroundImage = new StyleBackground(_staticTexture);
            _static.SetBackgroundScale(ScaleMode.StretchToFill);
            _screenLayer.Add(_static);

            // Top-left, sized to the screen's height (the original's screen held it at its own pixel size).
            _icon = new VisualElement { name = "battery", pickingMode = PickingMode.Ignore };
            _icon.style.position = Position.Absolute;
            _icon.style.left = 0;
            _icon.style.top = 0;
            _icon.SetBackgroundScale(ScaleMode.ScaleToFit);
            _screenLayer.Add(_icon);
            _screenLayer.RegisterCallback<GeometryChangedEvent>(_ => SizeBatteryIcon());
        }

        private void SizeBatteryIcon()
        {
            var height = _screenLayer.resolvedStyle.height * BatteryIconHeight;
            if (float.IsNaN(height) || height <= 0f) return;
            _icon.style.height = height;
            _icon.style.width = height * BatteryIconAspect;
        }

        private static VisualElement Layer(string name)
        {
            var layer = new VisualElement { name = name, pickingMode = PickingMode.Ignore };
            var s = layer.style;
            s.position = Position.Absolute;
            s.left = s.top = s.right = s.bottom = 0;
            return layer;
        }

        /// <summary>Grey snow with a brighter band rolling down it.</summary>
        private void DrawStatic()
        {
            var band = Mathf.Repeat(Time.unscaledTime * 0.7f, 1f) * StaticHeight;
            for (var y = 0; y < StaticHeight; y++)
            {
                var lift = Mathf.Abs(y - band) < 6f ? 60 : 0;
                for (var x = 0; x < StaticWidth; x++)
                {
                    var v = (byte)Mathf.Min(255, Random.Range(20, 200) + lift);
                    _staticPixels[y * StaticWidth + x] = new Color32(v, v, v, 255);
                }
            }
            _staticTexture.SetPixels32(_staticPixels);
            _staticTexture.Apply(false);
        }
    }
}
