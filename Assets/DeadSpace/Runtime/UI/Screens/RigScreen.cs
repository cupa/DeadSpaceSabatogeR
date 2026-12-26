using System;
using System.Collections.Generic;
using DeadSpace.UI.Layouts;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Screens
{
    /// <summary>What the RIG menu shows and does, from the player's point of view.</summary>
    public interface IRig
    {
        int Nodes { get; }
        /// <summary>Weapon slots: 0 plasma cutter, 1 ripper, 2 line gun, 3 corer, 4 heavy pulse rifle.</summary>
        bool Owns(int slot);
        int Ammo(int slot);
        int CurrentSlot { get; }
        void Equip(int slot);
        bool HasCheckpoint { get; }
        void Restart(bool checkpoint);
        void Options();
        void Help();
        void Quit();
    }

    /// <summary>
    /// The RIG menu (HUD_RIG), Isaac's in-game menu while play is paused: his weapons with their ammo (choosing one
    /// puts it in his hands), his power nodes, Restart and Quit, both confirmed, and Options and Help between them.
    /// The play button in the top corner (BTN_PLAY_PAUSE showing its play icon) resumes, and the menu opens with it
    /// chosen.
    /// </summary>
    public sealed class RigScreen : MenuScreen
    {
        // HUD_RIG's weapon buttons by slot; the iOS release's has a fifth, the add-on rifle's (HUD_BUTTON_RIG_WEAPON5,
        // its icon over an infinity sign: it has no ammo count).
        private static readonly string[] WeaponButtons = { "BTN_PLASMA", "BTN_RIPPER", "BTN_LINEGUN", "BTN_CORER", "BTN_BURST" };

        private readonly IRig _rig;

        /// <summary>The RIG button was pressed: the menu should close and play go on.</summary>
        public event Action RigChosen;

        /// <summary>
        /// Whether the weapons show as it opens. Touch's pause button opens the pause list on its own (Hud state 2:
        /// HideRigWeapons, ShowPauseMenu); the keys open it with the weapons, there being no RIG on screen to pick
        /// them from.
        /// </summary>
        public bool WeaponsShown { get; set; } = true;

        /// <summary>Accessibility > Mirror menus: the weapons, the list and the corner buttons change sides.</summary>
        public bool MirrorMenus { get; set; }
        private readonly MenuButton[] _weapons = new MenuButton[5];
        private readonly MenuButton _resume, _restart, _options, _help, _quit, _checkpoint, _chapter;
        private bool _restartChoices;
        private readonly List<MenuButton> _all = new();
        private MenuButton _focus;

        public RigScreen(LayoutContext layouts, VisualElement parent, IRig rig) : base(layouts, parent, "HUD_RIG")
        {
            _rig = rig;
            Root.style.backgroundColor = new Color(0f, 0f, 0f, 0.6f);
            if (View == null) return;
            for (var slot = 0; slot < WeaponButtons.Length; slot++)
            {
                var s = slot;
                _weapons[slot] = Button(View.Child(WeaponButtons[slot]), null, () => Choose(s), () => FocusOn(_weapons[s]));
            }
            View.SetVisible("BTN_PLAY_PAUSE", true);
            // The RIG button in the other top corner, lit, as the touch game has it while its RIG is open: the menu
            // opened with the keys or a pad shows the same frame.
            if (View.Child("BTN_RIG") is { } rigButton)
            {
                View.SetVisible("BTN_RIG", true);
                rigButton.ShowOnly("BTN_", "BTN_ON", "BTN_REGION");
                rigButton.ShowOnly("ICON_", "ICON_ON");
                // Tapped, it closes the RIG and play goes on, as the touch game's RIG button does.
                Clickable(rigButton, () =>
                {
                    if (IsOpen && !Popup.IsOpen) RigChosen?.Invoke();
                });
            }
            _resume = Button(View.Child("BTN_PLAY_PAUSE"), "PLAY", Close, () => FocusOn(_resume));
            _restart = ListButton("BTN_RESTART", "BTN_RESTART", ShowRestart);
            _checkpoint = ListButton("BTN_CHECKPOINT", "BTN_CHECKPOINT", () => ConfirmRestart(true));
            _chapter = ListButton("BTN_LEVEL", "BTN_LEVEL", () => ConfirmRestart(false));
            _options = ListButton("BTN_OPTIONS", "BTN_OPTIONS", _rig.Options);
            _help = ListButton("BTN_HELP", "BTN_HELP", _rig.Help);
            _quit = ListButton("BTN_QUIT", "BTN_QUIT", () => Confirm("CONFIRM_QUIT", _rig.Quit));
        }

        private MenuButton ListButton(string entity, string label, Action press)
        {
            var view = View.Child(entity);
            MenuButton button = null;
            button = Button(view, null, press, () => FocusOn(button));
            view?.SetVisible(label, true);
            return button;
        }

        // Hud's RIG animators (FadeUIAnimator): the list and the battery fade in one after another over 275 ms
        // (PauseUIAnimator), the weapons over 137 ms (RigWeaponsUIAnimator), and out in reverse as the menu closes.
        // The corner buttons and the node count stay as they are.
        private static readonly string[] PauseParts =
            { "BTN_LIST_SEP1", "BTN_RESTART", "BTN_LIST_SEP2", "BTN_OPTIONS", "BTN_LIST_SEP3", "BTN_HELP", "BTN_LIST_SEP4", "BTN_QUIT", "HUD_RIG_BATTERY" };
        private static readonly string[] RestartParts = { "BTN_LIST_SEP5", "BTN_CHECKPOINT", "BTN_LEVEL" };
        private const float ListSeconds = 0.275f, WeaponsSeconds = 0.137f;
        private StaggeredFade _pauseFade, _weaponsFade, _restartFade;

        protected override float TransitionSeconds(bool opening) => ListSeconds;

        protected override void ApplyTransition(float t, bool opening)
        {
            Stage.style.opacity = 1f;
            Stage.style.translate = new Translate(0f, 0f);
            _pauseFade ??= new StaggeredFade(View, PauseParts, ListSeconds);
            _weaponsFade ??= new StaggeredFade(View, WeaponButtons, WeaponsSeconds);
            var seconds = t * ListSeconds;
            _pauseFade.Pose(seconds, opening);
            _weaponsFade.Pose(seconds, opening);
        }

        protected override void OnOpen()
        {
            _all.Clear();
            _restartFade ??= new StaggeredFade(View, RestartParts, ListSeconds);
            SetRestartChoices(false, animate: false);
            for (var slot = 0; slot < _weapons.Length; slot++)
            {
                var owned = WeaponsShown && _rig.Owns(slot);
                _weapons[slot]?.View.Root.SetDisplay(owned);
                _weapons[slot]?.View.SetText("AMMO_AMOUNT", owned ? _rig.Ammo(slot).ToString() : string.Empty);
                if (owned && _weapons[slot] != null) _all.Add(_weapons[slot]);
            }
            if (_resume != null) _all.Add(_resume);
            if (_restart != null) _all.Add(_restart);
            if (_options != null) _all.Add(_options);
            if (_help != null) _all.Add(_help);
            if (_quit != null) _all.Add(_quit);
            View.Child("NODES")?.SetText("NODE_AMMOUNT", _rig.Nodes.ToString());
            if (WeaponsShown) DeadSpace.UI.Hud.TouchRigView.PlaceBurstButton(View, _rig);
            DeadSpace.UI.Layouts.LayoutMirror.Set(View, MirrorMenus);
            FocusOn(_resume ?? (_all.Count > 0 ? _all[0] : null));
        }

        // Closing with the restart choices out takes them away too (Hud::hideRestartMenu).
        protected override void OnClose()
        {
            if (_restartChoices) SetRestartChoices(false);
        }

        private void ShowRestart()
        {
            if (!_rig.HasCheckpoint || _checkpoint == null || _chapter == null)
            {
                ConfirmRestart(false);
                return;
            }
            SetRestartChoices(!_restartChoices);
            FocusOn(_restartChoices ? _checkpoint : _restart);
        }

        private void SetRestartChoices(bool visible, bool animate = true)
        {
            var was = _restartChoices;
            _restartChoices = visible;
            // Hud::showRestartMenu / hideRestartMenu: RestartUIAnimator fades the three in one after another, and out
            // in reverse; they leave once faded.
            if (animate && visible != was && _restartFade != null)
            {
                if (visible) ShowRestartParts(true);
                _restartFade.Start(visible, () => { if (!_restartChoices) ShowRestartParts(false); });
            }
            else
            {
                _restartFade?.Stop(visible);
                ShowRestartParts(visible);
            }
            if (visible)
            {
                _all.Add(_checkpoint);
                _all.Add(_chapter);
            }
            else
            {
                _all.Remove(_checkpoint);
                _all.Remove(_chapter);
            }
        }

        private void ShowRestartParts(bool visible)
        {
            _checkpoint?.View.Root.SetDisplay(visible);
            _chapter?.View.Root.SetDisplay(visible);
            View?.SetVisible("BTN_LIST_SEP5", visible);
        }

        private void ConfirmRestart(bool checkpoint) => Confirm("CONFIRM_RESTART", () => _rig.Restart(checkpoint));

        protected override void OnBack()
        {
            if (!_restartChoices)
            {
                base.OnBack();
                return;
            }
            SetRestartChoices(false);
            FocusOn(_restart);
        }

        private void FocusOn(MenuButton button)
        {
            if (button == null) return;
            _focus = button;
            foreach (var b in _all) b.SetLit(b == _focus);
        }

        private void Choose(int slot)
        {
            _rig.Equip(slot);
            Close();
        }

        protected override void OnNavigate(Vector2Int direction) => FocusOn(Nearest(_all, _focus, direction) ?? _focus);

        /// <summary>
        /// FadeUIAnimator: its time split evenly between its elements, each fading in over its share in turn, and
        /// out the same way from the last.
        /// </summary>
        private sealed class StaggeredFade
        {
            private readonly VisualElement[] _parts;
            private readonly float _seconds;
            private IVisualElementScheduledItem _tick;
            private float _start;
            private bool _in;
            private System.Action _done;

            public StaggeredFade(LayoutView view, string[] names, float seconds)
            {
                _parts = new VisualElement[names.Length];
                for (var i = 0; i < names.Length; i++) _parts[i] = view?.Element(names[i]);
                _seconds = seconds;
            }

            /// <summary>Poses every element <paramref name="elapsed"/> seconds into fading in or out.</summary>
            public void Pose(float elapsed, bool fadingIn)
            {
                var n = _parts.Length;
                var slot = _seconds / n;
                for (var i = 0; i < n; i++)
                {
                    if (_parts[i] == null) continue;
                    var turn = fadingIn ? i : n - 1 - i;
                    var progress = Mathf.Clamp01((elapsed - turn * slot) / slot);
                    _parts[i].style.opacity = fadingIn ? progress : 1f - progress;
                }
            }

            /// <summary>Runs the fade on its own (a part of the menu coming or going while it stays open).</summary>
            public void Start(bool fadingIn, System.Action done)
            {
                _in = fadingIn;
                _done = done;
                _start = Time.unscaledTime;
                Pose(0f, fadingIn);
                var root = FirstPart();
                if (root == null)
                {
                    Stop(fadingIn);
                    done?.Invoke();
                    return;
                }
                _tick ??= root.schedule.Execute(Step).Every(16);
                _tick.Resume();
            }

            /// <summary>Ends any fade running, leaving every element shown or gone.</summary>
            public void Stop(bool shown)
            {
                _tick?.Pause();
                _done = null;
                Pose(shown ? _seconds : 0f, true);
            }

            private void Step()
            {
                var elapsed = Time.unscaledTime - _start;
                Pose(elapsed, _in);
                if (elapsed < _seconds) return;
                _tick.Pause();
                var done = _done;
                _done = null;
                done?.Invoke();
            }

            private VisualElement FirstPart()
            {
                foreach (var part in _parts) if (part != null) return part;
                return null;
            }
        }

        protected override void OnSubmit()
        {
            if (_focus == null) return;
            var slot = Array.IndexOf(_weapons, _focus);
            if (slot >= 0) Choose(slot);
            else if (_focus == _resume) Close();
            else if (_focus == _restart) ShowRestart();
            else if (_focus == _checkpoint) ConfirmRestart(true);
            else if (_focus == _chapter) ConfirmRestart(false);
            else if (_focus == _options) _rig.Options();
            else if (_focus == _quit) Confirm("CONFIRM_QUIT", _rig.Quit);
        }
    }
}
