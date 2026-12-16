using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI
{
    /// <summary>
    /// A background image's scale mode, set through the background-size / -position / -repeat properties that
    /// replace the deprecated unityBackgroundScaleMode.
    /// </summary>
    public static class BackgroundScale
    {
        public static void SetBackgroundScale(this VisualElement element, ScaleMode mode)
        {
            var style = element.style;
            style.backgroundSize = BackgroundPropertyHelper.ConvertScaleModeToBackgroundSize(mode);
            style.backgroundPositionX = BackgroundPropertyHelper.ConvertScaleModeToBackgroundPosition(mode);
            style.backgroundPositionY = BackgroundPropertyHelper.ConvertScaleModeToBackgroundPosition(mode);
            style.backgroundRepeat = BackgroundPropertyHelper.ConvertScaleModeToBackgroundRepeat(mode);
        }
    }
}
