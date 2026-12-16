using System;
using DeadSpace.UI.Layouts;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Screens
{
    /// <summary>
    /// Extras (UI_EXTRAS): Achievements and Wallpapers. Register Game (the phone version's EA account sign-up) is
    /// left out; the game files are changed from Options.
    /// </summary>
    public sealed class ExtrasScreen : FrontEndScreen
    {
        private readonly MenuButton _achievements;

        public event Action AchievementsChosen, WallpapersChosen;

        public ExtrasScreen(LayoutContext layouts, VisualElement parent) : base(layouts, parent, "UI_EXTRAS", "UI_EXTRAS")
        {
            if (View == null) return;
            _achievements = ListButton("BTN_ACHIEVEMENTS", "BTN_ACHIEVEMENTS", () => AchievementsChosen?.Invoke());
            ListButton("BTN_WALLPAPER", "BTN_WALLPAPERS", () => WallpapersChosen?.Invoke());
            View.Child("BTN_REGISTER_GAME")?.Root.SetDisplay(false);
        }

        protected override MenuButton FirstFocus => _achievements;

        /// <summary>A UI_BUTTON_STRETCH with its label on both halves.</summary>
        private MenuButton ListButton(string entity, string label, Action press)
        {
            var view = View.Child(entity);
            if (view == null) return null;
            view.SetVisible("BTN_NONE", false);
            view.Child("BTN_ON")?.SetText("BTN_TEXT", Text(label));
            view.Child("BTN_OFF")?.SetText("BTN_TEXT", Text(label));
            return Add(view, null, press);
        }
    }
}
