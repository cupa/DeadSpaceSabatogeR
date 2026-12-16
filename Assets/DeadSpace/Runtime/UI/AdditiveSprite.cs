using UnityEngine;

namespace DeadSpace.UI
{
    /// <summary>
    /// Some HUD art (the interaction ring) is opaque on black and was drawn additively by the original. UI
    /// Toolkit blends with alpha only, so this turns brightness into alpha: black becomes see-through and the
    /// bright parts keep their colour, which looks the same over the game's dark scenes.
    /// </summary>
    public static class AdditiveSprite
    {
        /// <param name="ignoreAlpha">
        /// The original's plain add (blending 0x45) adds the colour whatever the image's alpha: the low-battery icon
        /// has a soft alpha that would halve it again.
        /// </param>
        public static Sprite FromAdditive(Sprite source, bool ignoreAlpha = false)
        {
            if (source == null || !source.texture.isReadable) return source;
            var rect = source.textureRect;
            var width = (int)rect.width;
            var height = (int)rect.height;
            var pixels = source.texture.GetPixels((int)rect.x, (int)rect.y, width, height);
            for (var i = 0; i < pixels.Length; i++)
            {
                var c = pixels[i];
                var brightness = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                pixels[i] = brightness > 0f
                    ? new Color(c.r / brightness, c.g / brightness, c.b / brightness, ignoreAlpha ? brightness : brightness * c.a)
                    : Color.clear;
            }
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { name = source.name + " (additive)" };
            texture.SetPixels(pixels);
            texture.Apply(false, true);
            return Sprite.Create(texture, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), source.pixelsPerUnit);
        }
    }
}
