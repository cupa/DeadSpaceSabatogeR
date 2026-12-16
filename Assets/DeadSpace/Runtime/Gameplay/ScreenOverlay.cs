using UnityEngine;

namespace DeadSpace.Gameplay
{
    /// <summary>
    /// A colour laid over the whole game view (LayerGameWorld::setFade), e.g. the white flash when a hallucination
    /// turns into a monster. Clear (alpha 0) is nothing. Gameplay sets it; the app draws it above the world, under
    /// its own black level-change fade.
    /// </summary>
    public static class ScreenOverlay
    {
        public static Color Color { get; set; } = Color.clear;

        public static void Clear() => Color = Color.clear;
    }
}
