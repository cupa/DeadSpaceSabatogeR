using System;
using DeadSpace.UI.Layouts;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Screens
{
    /// <summary>
    /// A question or notice over the game on its own (the original's Popup on a game object, e.g. the power node
    /// lock): the screen is only the popup, and it closes once answered.
    /// </summary>
    public sealed class PromptScreen : MenuScreen
    {
        public PromptScreen(LayoutContext layouts, VisualElement parent) : base(layouts, parent, "PROMPT")
        {
            Root.style.backgroundColor = new Color(0f, 0f, 0f, 0.4f);
        }

        protected override string OpenSound => null;
        protected override string CloseSound => null;

        /// <summary>Asks a yes/no question; <paramref name="onYes"/> runs on yes.</summary>
        public void Ask(string textKey, Action onYes)
        {
            Open();
            Confirm(textKey, onYes);
        }

        /// <summary>Shows a notice with an OK button.</summary>
        public void Tell(string textKey)
        {
            Open();
            Notify(textKey);
        }

        protected override void OnPopupAnswered(bool yes) => Close();

        protected override void OnBack() => Close();
    }
}
