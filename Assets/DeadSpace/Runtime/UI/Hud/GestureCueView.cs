using DeadSpace.UI.Layouts;
using DeadSpace.Input;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Hud
{
    /// <summary>
    /// The original's gesture cues, kept on PC with the key to press in place of the gesture word:
    /// <list type="bullet">
    /// <item>The swipe arrow (Hud::renderHUDSwipe / renderHUDStompSlashSwipe: buttons/btn_hud_arrow_vert, pulsing,
    /// tinted interaction cyan by tweaks 0xb90 / 0xcac) at a point on screen, pointing the way of the swipe, kept 75
    /// reference pixels inside the screen edge (tweak 0xb94). Grapples, stomps and saw cuts use it.</item>
    /// <item>The tap prompt (Hud::renderHUDTap: layout HUD_MINIGAME_TAP, its inner ring pulsing) for a lurker's tug
    /// of war.</item>
    /// </list>
    /// </summary>
    public sealed class GestureCueView
    {
        private const string ArrowSprite = "buttons/btn_hud_arrow_vert.tif";
        private const string TapLayout = "HUD_MINIGAME_TAP";
        private const string TapRing = "INNER_CIRCLE_TAP";
        private const string TapText = "TEXT";
        // The sprite's proportions (53 x 129 atlas pixels), at about the interaction icon's scale.
        private const float ArrowWidth = 26f, ArrowHeight = 64f;
        private const float EdgeMargin = 75f;
        // The touch game draws the sprite at its own size, and the word in the default font (12).
        private const float TouchArrowWidth = 53f, TouchArrowHeight = 129f;
        private const float WordWidth = 120f, WordHeight = 20f, WordFontSize = 12f;
        private readonly float _keyFontSize;
        // Hud's AnimTimer at 0x200 (Hud::update): 500 ms looping, type 10 = sin(pi t), so each half second the cue
        // fades up from nothing to full and back out.
        private const float PulseSeconds = 0.5f;
        // The key (or button icon) under the tap ring pulses with it (renderHUDTap fades the ring and its text
        // together), but never quite out, so it can still be read.
        private const float KeyMinAlpha = 0.3f;
        private static readonly Color Cyan = new Color32(0x6E, 0xE1, 0xE1, 0xFF);

        private readonly VisualElement _arrow;
        private readonly Label _arrowKey;
        private readonly LayoutView _tap;
        private readonly VisualElement _stage;
        private readonly VisualElement _tapRing;
        private readonly VisualElement _tapKey;
        private string _arrowKeyText, _tapKeyText;

        public GestureCueView(LayoutContext layouts, VisualElement stage, LayoutView tap)
        {
            _arrow = new VisualElement { name = "swipe-arrow", pickingMode = PickingMode.Ignore };
            var s = _arrow.style;
            s.position = Position.Absolute;
            s.width = ArrowWidth;
            s.height = ArrowHeight;
            s.transformOrigin = new TransformOrigin(Length.Percent(50), Length.Percent(50), 0);
            var sprite = AdditiveSprite.FromAdditive(layouts.Sprites.Get(ArrowSprite));
            if (sprite != null) s.backgroundImage = new StyleBackground(sprite);
            s.unityBackgroundImageTintColor = Cyan;
            s.display = DisplayStyle.None;
            stage.Add(_arrow);

            var keyStyle = layouts.Text("FONT_LARGE_WHITE");
            _arrowKey = new Label { name = "swipe-key", pickingMode = PickingMode.Ignore };
            _arrowKey.style.position = Position.Absolute;
            _arrowKey.style.width = 120f;
            _arrowKey.style.unityTextAlign = TextAnchor.UpperCenter;
            _arrowKey.style.unityFontDefinition = keyStyle.Font;
            _arrowKey.style.fontSize = keyStyle.Size;
            _keyFontSize = keyStyle.Size;
            _arrowKey.style.transformOrigin = new TransformOrigin(Length.Percent(50), Length.Percent(50), 0);
            _arrowKey.style.color = keyStyle.Color;
            _arrowKey.style.display = DisplayStyle.None;
            stage.Add(_arrowKey);

            _tap = tap;
            _stage = stage;
            _tapRing = tap?.Find(TapRing);
            _tapKey = tap?.Find(TapText);
            if (_tap != null) _tap.Root.style.display = DisplayStyle.None;
        }

        /// <summary>
        /// The arrow at <paramref name="stagePoint"/> (stage pixels) pointing <paramref name="angleRadians"/> from screen
        /// right, y down, with <paramref name="key"/> under it. <paramref name="stageSize"/> keeps it inside the edges.
        /// </summary>
        public void ShowSwipe(Vector2 stagePoint, Vector2 stageSize, float angleRadians, string key)
        {
            HideTap();
            var x = Mathf.Clamp(stagePoint.x, EdgeMargin, Mathf.Max(EdgeMargin, stageSize.x - EdgeMargin));
            var y = Mathf.Clamp(stagePoint.y, EdgeMargin, Mathf.Max(EdgeMargin, stageSize.y - EdgeMargin));
            SetArrowSize(ArrowWidth, ArrowHeight);
            _arrow.style.left = x - ArrowWidth * 0.5f;
            _arrow.style.top = y - ArrowHeight * 0.5f;
            // renderHUDSwipe turns the upright sprite by the angle itself, counter-clockwise on screen: the Lurker's
            // -90° lays it flat across the tentacles, the Slasher's 45° tilts it down its arm.
            _arrow.style.rotate = new Rotate(new Angle(-angleRadians * Mathf.Rad2Deg, AngleUnit.Degree));
            _arrow.style.opacity = Pulse();
            _arrow.style.display = DisplayStyle.Flex;

            if (!ReferenceEquals(key, _arrowKeyText))
            {
                _arrowKeyText = key;
                _arrowKey.text = string.IsNullOrEmpty(key) ? string.Empty : PadIcons.Upper(key);
            }
            _arrowKey.style.left = x - 60f;
            _arrowKey.style.top = y + ArrowHeight * 0.5f;
            _arrowKey.style.height = StyleKeyword.Auto;
            _arrowKey.style.rotate = StyleKeyword.Null;
            _arrowKey.style.color = StyleKeyword.Null;
            _arrowKey.style.fontSize = _keyFontSize;
            _arrowKey.style.unityTextAlign = TextAnchor.UpperCenter;
            _arrowKey.style.opacity = 1f;
            _arrowKey.style.display = DisplayStyle.Flex;
        }

        /// <summary>
        /// The arrow as the touch game draws it (Hud::renderHUDSwipe): its full size (53 x 129), centred on
        /// <paramref name="stagePoint"/>, kept inside the edges only when <paramref name="clamp"/> (grapples, not the
        /// stomp / saw box), with <paramref name="word"/> ("SWIPE") written along its shaft in the arrow's pulsing cyan.
        /// </summary>
        public void ShowTouchSwipe(Vector2 stagePoint, Vector2 stageSize, float angleRadians, string word, bool clamp)
        {
            HideTap();
            var x = stagePoint.x;
            var y = stagePoint.y;
            if (clamp)
            {
                x = Mathf.Clamp(x, EdgeMargin, Mathf.Max(EdgeMargin, stageSize.x - EdgeMargin));
                y = Mathf.Clamp(y, EdgeMargin, Mathf.Max(EdgeMargin, stageSize.y - EdgeMargin));
            }
            SetArrowSize(TouchArrowWidth, TouchArrowHeight);
            _arrow.style.left = x - TouchArrowWidth * 0.5f;
            _arrow.style.top = y - TouchArrowHeight * 0.5f;
            _arrow.style.rotate = new Rotate(new Angle(-angleRadians * Mathf.Rad2Deg, AngleUnit.Degree));
            var pulse = Pulse();
            _arrow.style.opacity = pulse;
            _arrow.style.display = DisplayStyle.Flex;

            if (!ReferenceEquals(word, _arrowKeyText))
            {
                _arrowKeyText = word;
                _arrowKey.text = word ?? string.Empty;
            }
            // After the arrow it turns a quarter back (clockwise for angles from 0 up, else anticlockwise), so the
            // word reads along the shaft the way the swipe goes, and draws it centred (TextAlignment 1, 2).
            var text = angleRadians + (angleRadians >= 0f ? -Mathf.PI * 0.5f : Mathf.PI * 0.5f);
            _arrowKey.style.left = x - WordWidth * 0.5f;
            _arrowKey.style.top = y - WordHeight * 0.5f;
            _arrowKey.style.height = WordHeight;
            _arrowKey.style.unityTextAlign = TextAnchor.MiddleCenter;
            _arrowKey.style.rotate = new Rotate(new Angle(-text * Mathf.Rad2Deg, AngleUnit.Degree));
            _arrowKey.style.color = Cyan;
            _arrowKey.style.fontSize = WordFontSize;
            _arrowKey.style.opacity = pulse;
            _arrowKey.style.display = DisplayStyle.Flex;
        }

        private void SetArrowSize(float width, float height)
        {
            _arrow.style.width = width;
            _arrow.style.height = height;
        }

        /// <summary>
        /// The tap prompt, its text replaced by <paramref name="key"/>: where its layout puts it, or with its ring
        /// centred <see cref="SwarmLift"/> above <paramref name="stagePoint"/> (stage pixels), as renderGrapple draws it
        /// over the swarm creature to tear off.
        /// </summary>
        public void ShowTap(string key, Vector2? stagePoint = null)
        {
            HideSwipe();
            if (_tap == null) return;
            PlaceTap(stagePoint);
            if (!ReferenceEquals(key, _tapKeyText))
            {
                _tapKeyText = key;
                _tap.SetText(TapText, string.IsNullOrEmpty(key) ? string.Empty : PadIcons.Upper(key));
            }
            var pulse = Pulse();
            if (_tapRing != null) _tapRing.style.opacity = pulse;
            if (_tapKey != null) _tapKey.style.opacity = Mathf.Lerp(KeyMinAlpha, 1f, pulse);
            // The HUD fades its layouts out at start; this one is shown by display alone.
            _tap.Root.style.opacity = 1f;
            _tap.Root.style.display = DisplayStyle.Flex;
        }

        public void Hide()
        {
            HideSwipe();
            HideTap();
        }

        private void HideSwipe()
        {
            _arrow.style.display = DisplayStyle.None;
            _arrowKey.style.display = DisplayStyle.None;
        }

        private void HideTap()
        {
            if (_tap != null) _tap.Root.style.display = DisplayStyle.None;
        }

        // GameObjectPlayable::renderGrapple draws the swarm's tap layout 10 reference pixels above the creature.
        private const float SwarmLift = 10f;
        private Vector2 _tapShift;

        private void PlaceTap(Vector2? stagePoint)
        {
            var shift = Vector2.zero;
            var anchor = _tapRing ?? _tap.Root;
            if (stagePoint.HasValue && _stage != null && !float.IsNaN(anchor.worldBound.width))
            {
                // The ring's centre where the layout alone would put it (the shift applied now taken back out).
                var centre = (Vector2)_stage.WorldToLocal(anchor.worldBound.center) - _tapShift;
                shift = stagePoint.Value + new Vector2(0f, -SwarmLift) - centre;
            }
            if (shift == _tapShift) return;
            _tapShift = shift;
            _tap.Root.style.translate = new Translate(shift.x, shift.y);
        }

        private static float Pulse() => Mathf.Sin(Mathf.Repeat(Time.unscaledTime / PulseSeconds, 1f) * Mathf.PI);
    }
}
