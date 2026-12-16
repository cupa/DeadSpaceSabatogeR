using System;
using DeadSpace.UI.Layouts;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Screens
{
    /// <summary>
    /// Select Difficulty, before a new game: UI_DIFFICULTY2 (Easy, Normal) until the game has been finished once,
    /// then UI_DIFFICULTY (Easy, Normal, Hard, Nightmare). A press picks a difficulty (the button stays lit);
    /// pressing the picked one again, or OK, starts the game. OK is greyed out until one is picked.
    /// From Select Profile (LayerMainMenu state 10) Back returns there and Nightmare has no handler, so it is left
    /// out; before the first game (LayerDifficulty, over black) there is no going back.
    /// Difficulties are SaveGame::Difficulty's numbers: 0 Normal, 1 Hard, 2 Easy, 3 Nightmare.
    /// </summary>
    public sealed class DifficultyScreen : FrontEndScreen
    {
        public const int None = -1, Normal = 0, Hard = 1, Easy = 2, Nightmare = 3;
        private const float DisabledOpacity = 0.35f;

        private readonly MenuButton[] _choices = new MenuButton[4];
        private readonly MenuButton _ok, _back;
        private int _picked = None;

        /// <summary>A difficulty was settled on: the game starts with it.</summary>
        public event Action<int> DifficultyChosen;

        public DifficultyScreen(LayoutContext layouts, VisualElement parent, bool full, bool fromProfiles)
            : base(layouts, parent, full ? "UI_DIFFICULTY" : "UI_DIFFICULTY2", "UI_DIFFICULTY")
        {
            if (View == null) return;
            _choices[Easy] = Choice("BTN_EASY", "EASY", Easy);
            _choices[Normal] = Choice("BTN_NORMAL", "NORMAL", Normal);
            _choices[Hard] = Choice("BTN_HARD", "HARD", Hard);
            _choices[Nightmare] = fromProfiles ? null : Choice("BTN_NIGHTMARE", "DIFF_NIGHT", Nightmare);
            if (fromProfiles) View.Child("BTN_NIGHTMARE")?.Root.SetDisplay(false);
            _ok = Add(View.Child("BTN_OK"), "OK", Start);
            _back = Buttons.Find(b => b.Icon == "BACK");
            if (!fromProfiles && _back != null) Remove(_back);
            if (!fromProfiles) Root.style.backgroundColor = Color.black;
        }

        protected override MenuButton FirstFocus => _choices[Easy] ?? _choices[Normal];

        protected override void OnOpen()
        {
            _picked = None;
            base.OnOpen();
            ShowPicked();
        }

        protected override void OnFocusChanged(MenuButton button) => ShowPicked();

        /// <summary>A UI_BUTTON_STRETCH with its label on both halves.</summary>
        private MenuButton Choice(string entity, string label, int difficulty)
        {
            var view = View.Child(entity);
            if (view == null) return null;
            view.SetVisible("BTN_NONE", false);
            view.Child("BTN_ON")?.SetText("BTN_TEXT", Text(label));
            view.Child("BTN_OFF")?.SetText("BTN_TEXT", Text(label));
            return Add(view, null, () => Pick(difficulty));
        }

        /// <summary>LayerMainMenu::setDifficulty: the first press picks it, a second press goes on.</summary>
        private void Pick(int difficulty)
        {
            if (_picked == difficulty)
            {
                Start();
                return;
            }
            _picked = difficulty;
            ShowPicked();
        }

        private void Start()
        {
            if (_picked == None) return;
            DifficultyChosen?.Invoke(_picked);
        }

        /// <summary>The picked difficulty stays lit (LayoutButton::setSelected); OK is usable once there is one.</summary>
        private void ShowPicked()
        {
            for (var i = 0; i < _choices.Length; i++)
                _choices[i]?.SetLit(i == _picked || _choices[i] == Focus);
            if (_ok != null) _ok.View.Root.style.opacity = _picked == None ? DisabledOpacity : 1f;
        }
    }
}
