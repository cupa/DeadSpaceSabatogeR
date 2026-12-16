using System;
using DeadSpace.UI.Layouts;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Screens
{
    /// <summary>
    /// Info (UI_HELP&amp;INFO): About and Help side by side, then the End User Licence Agreement, Privacy Policy and
    /// Terms of Service, which open EA's pages (LayerMainMenu::onStringIdEvent: openURL of END_USER_URL,
    /// PRIVACY_POLICY_URL and TERMS_SERVICE_URL; labels license_01, privacy and terms from
    /// LayoutWidget::getLayoutWidget). Usage Sharing (EA's opt-in to collect play data) is left out: the port
    /// sends nothing.
    /// </summary>
    public sealed class InfoScreen : FrontEndScreen
    {
        private readonly MenuButton _about;

        public event Action HelpChosen, AboutChosen;

        public InfoScreen(LayoutContext layouts, VisualElement parent) : base(layouts, parent, "UI_HELP&INFO", "UI_INFO")
        {
            if (View == null) return;
            _about = ListButton("BTN_ABOUT", "BTN_ABOUT", () => AboutChosen?.Invoke());
            ListButton("BTN_HELP", "BTN_HELP", () => HelpChosen?.Invoke());
            ListButton("BTN_END_USER_LICENCE_AGREEMENT", "license_01", () => Open("END_USER_URL"));
            ListButton("BTN_PRIVACY_POLICY", "privacy", () => Open("PRIVACY_POLICY_URL"));
            ListButton("BTN_TERMS_OF_SERVICE", "terms", () => Open("TERMS_SERVICE_URL"));
            View.Child("BTN_USAGE_SHARING")?.Root.SetDisplay(false);
        }

        /// <summary>LayerMainMenu::openURL: the page the string names, in the browser.</summary>
        private void Open(string urlKey)
        {
            var url = Text(urlKey);
            if (!string.IsNullOrEmpty(url) && url != urlKey) Application.OpenURL(url);
        }

        protected override MenuButton FirstFocus => _about;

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
