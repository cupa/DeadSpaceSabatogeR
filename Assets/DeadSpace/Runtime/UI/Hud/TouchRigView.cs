using System;
using System.Collections.Generic;
using DeadSpace.Input;
using DeadSpace.UI.Layouts;
using DeadSpace.UI.Screens;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Hud
{
    /// <summary>
    /// The RIG buttons the phone keeps on screen during play (Hud states 0 and 1, HUD_RIG):
    /// <list type="bullet">
    /// <item>Closed, only the RIG button in the top right corner (setButtons 1).</item>
    /// <item>Tapped, the RIG opens without stopping play (state 1, setButtons 0xf): the weapons Isaac carries with their
    /// ammo, the pause button, the locator button (BTN_MARKER) in the bottom left and the power node count. A weapon
    /// takes it in hand, the marker shows the way, pause stops the game on the pause list, and the RIG button closes
    /// it again (OnStringIdEvent).</item>
    /// </list>
    /// It shows while touch is in use, fading in with a touch and away once the screen hasn't been touched for a while.
    /// </summary>
    public sealed class TouchRigView : ITouchSpotSource
    {
        private static readonly string[] WeaponButtons = { "BTN_PLASMA", "BTN_RIPPER", "BTN_LINEGUN", "BTN_CORER", "BTN_BURST" };
        private const int SpotRig = 0, SpotPause = 1, SpotMarker = 2, SpotWeapon = 10;
        // A little more than the drawn button, for a fingertip, in reference pixels.
        private const float SpotPadding = 6f;
        private const float FadeInSeconds = 0.2f, FadeOutSeconds = 0.6f;

        private readonly LayoutView _view;
        private readonly IRig _rig;
        private readonly List<(int Id, VisualElement Region)> _regions = new();
        private float _opacity;

        /// <summary>The RIG is open (state 1).</summary>
        public bool IsOpen { get; private set; }

        /// <summary>
        /// The pause list opened from the pause button is up (state 2): the RIG button (back to the weapons, state 1)
        /// and the play button (resume, state 0) stay on screen beside it.
        /// </summary>
        public bool Paused { get; set; }

        /// <summary>Pause was tapped: the pause list should open (state 2).</summary>
        public event Action PauseTapped;
        /// <summary>Play was tapped on the pause list: play resumes (state 0).</summary>
        public event Action ResumeTapped;
        /// <summary>The RIG button was tapped on the pause list: play resumes with the RIG open (state 1).</summary>
        public event Action RigFromPauseTapped;
        /// <summary>The locator button was tapped.</summary>
        public event Action MarkerTapped;
        /// <summary>A UI sound to play (deadspace/ui/select...).</summary>
        public event Action<string> Sound;
        /// <summary>Whether the locator can be used now (its icon dims otherwise, ICON_NO).</summary>
        public Func<bool> CanUseLocator { get; set; }

        internal TouchRigView(LayoutView view, IRig rig)
        {
            _view = view;
            _rig = rig;
            if (_view == null) return;
            _view.Root.pickingMode = PickingMode.Ignore;
            _view.Root.style.opacity = 0f;
            foreach (var part in _view.Root.Children()) part.style.display = DisplayStyle.None;
        }

        /// <summary>
        /// Each frame: <paramref name="shown"/> is whether the touch buttons belong on screen now (touch in use,
        /// recently touched, play going on).
        /// </summary>
        public void Update(bool shown, float deltaTime)
        {
            if (_view == null) return;
            if (!shown && IsOpen && _opacity <= 0f) IsOpen = false;
            var target = shown ? 1f : 0f;
            var rate = deltaTime / (shown ? FadeInSeconds : FadeOutSeconds);
            _opacity = Mathf.MoveTowards(_opacity, target, rate);
            _view.Root.style.opacity = _opacity;
            _view.Root.style.display = _opacity > 0f ? DisplayStyle.Flex : DisplayStyle.None;
            if (_opacity > 0f)
            {
                Refresh();
                PlaceSides();
            }
        }

        /// <summary>The touch layout is swapped: each button moves to the other side, as in a mirror (not flipped).</summary>
        public bool Mirrored { get; set; }

        private void PlaceSides()
        {
            var width = _view.Root.layout.width;
            if (float.IsNaN(width) || width <= 0f) return;
            foreach (var part in _view.Root.Children())
            {
                var box = part.layout;
                if (float.IsNaN(box.width)) continue;
                var across = Mirrored ? width - 2f * box.x - box.width : 0f;
                // Keeps any shift down the column (the Burst button's).
                var down = part.style.translate.value.y.value;
                if (Mathf.Approximately(part.resolvedStyle.translate.x, across)) continue;
                part.style.translate = new Translate(across, down);
            }
        }

        /// <summary>
        /// The locator tutorial's hold on the Hud's own buttons (TutorialAnim::onUpdateLocatorTutorial): the unlit
        /// RIG and locator buttons (ICON_OFF, BTN_OFF) at these alphas, and the locator's "can't" icon (ICON_NO)
        /// hidden or not. 1, 1, false gives them back.
        /// </summary>
        public void SetTutorialDimming(float rigOff, float markerOff, bool hideNoIcon)
        {
            if (_view == null) return;
            Dim(_view.Child("BTN_RIG"), rigOff, false);
            Dim(_view.Child("BTN_MARKER"), markerOff, hideNoIcon);
        }

        private static readonly string[] Unlit = { "ICON_OFF", "BTN_OFF" };

        private static void Dim(LayoutView button, float alpha, bool hideNoIcon)
        {
            if (button == null) return;
            foreach (var name in Unlit)
            {
                var element = button.Element(name);
                if (element != null) element.style.opacity = Mathf.Clamp01(alpha);
            }
            var no = button.Element("ICON_NO");
            if (no != null) no.style.opacity = hideNoIcon ? 0f : 1f;
        }

        /// <summary>Closes the RIG (play resumed from the pause list, a scene started).</summary>
        public void Close() => IsOpen = false;

        /// <summary>Opens the RIG (back from the pause list with the RIG button: state 1).</summary>
        public void Open() => IsOpen = true;

        /// <summary>
        /// The iOS release moves the add-on rifle's button up into an empty place (Hud::ShowRigWeapons, after
        /// BTN_BURST): with the ripper but no corer it takes the corer's place, with neither it takes the ripper's,
        /// right under the RIG button; otherwise it stays at the bottom of the right-hand column.
        /// </summary>
        public static void PlaceBurstButton(LayoutView view, IRig rig)
        {
            var burst = view?.Child("BTN_BURST");
            if (burst == null) return;
            // The rifle hangs under the ripper and the corer, down the right side (the plasma cutter and line gun
            // run along the top), and moves up that column only.
            var ripper = rig.Owns(1);
            var corer = rig.Owns(3);
            var into = ripper && !corer ? view.Child("BTN_CORER") : !ripper && !corer ? view.Child("BTN_RIPPER") : null;
            var shift = 0f;
            if (into != null)
            {
                // The places the layout gives them (style.top), which hidden buttons keep too.
                var from = burst.Root.style.top.value.value;
                var to = into.Root.style.top.value.value;
                shift = to - from;
            }
            // Any shift across (Mirror menus, the mirrored touch layout) stays.
            burst.Root.style.translate = new Translate(burst.Root.style.translate.value.x, shift);
        }

        private void Refresh()
        {
            _regions.Clear();
            Show("BTN_RIG", true, lit: IsOpen, icon: null);
            Register(SpotRig, "BTN_RIG");
            if (Paused)
            {
                // Hud::SetButtons for states 2/3: RIG and PLAY_PAUSE only, with the play icon (ShowPauseMenu).
                Show("BTN_PLAY_PAUSE", true, lit: false, icon: "PLAY");
                Show("BTN_MARKER", false, lit: false, icon: null);
                var hidden = _view.Child("NODES");
                if (hidden != null) hidden.Root.style.display = DisplayStyle.None;
                foreach (var name in WeaponButtons)
                {
                    var button = _view.Child(name);
                    if (button != null) button.Root.style.display = DisplayStyle.None;
                }
                Register(SpotPause, "BTN_PLAY_PAUSE");
                return;
            }
            Show("BTN_PLAY_PAUSE", IsOpen, lit: false, icon: "PAUSE");
            Show("BTN_MARKER", IsOpen, lit: false, icon: CanUseLocator == null || CanUseLocator() ? null : "NO");
            var nodes = _view.Child("NODES");
            if (nodes != null)
            {
                nodes.Root.style.display = IsOpen ? DisplayStyle.Flex : DisplayStyle.None;
                if (IsOpen) nodes.SetText("NODE_AMMOUNT", _rig.Nodes.ToString());
            }
            for (var slot = 0; slot < WeaponButtons.Length; slot++)
            {
                var button = _view.Child(WeaponButtons[slot]);
                if (button == null) continue;
                var owned = IsOpen && _rig.Owns(slot);
                button.Root.style.display = owned ? DisplayStyle.Flex : DisplayStyle.None;
                if (!owned) continue;
                button.ShowOnly("BTN_", slot == _rig.CurrentSlot ? "BTN_ON" : "BTN_OFF", "BTN_REGION", "BTN_LIST_SEP");
                button.SetText("AMMO_AMOUNT", _rig.Ammo(slot).ToString());
                Register(SpotWeapon + slot, WeaponButtons[slot]);
            }
            if (IsOpen) PlaceBurstButton(_view, _rig);
            if (!IsOpen) return;
            Register(SpotPause, "BTN_PLAY_PAUSE");
            Register(SpotMarker, "BTN_MARKER");
        }

        /// <summary>A round RIG button, its circle lit or not and its icon (ICON_ON / ICON_OFF, or a named one).</summary>
        private void Show(string entity, bool shown, bool lit, string icon)
        {
            var button = _view.Child(entity);
            if (button == null) return;
            button.Root.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
            if (!shown) return;
            var state = lit ? "_ON" : "_OFF";
            button.SetVisible(name =>
            {
                if (name == "BTN_ON" || name == "BTN_OFF") return name == "BTN" + state;
                if (!name.StartsWith("ICON_", StringComparison.Ordinal)) return null;
                return icon == null ? name == "ICON" + state
                    : icon == "NO" ? name == "ICON_NO"
                    : name == "ICON_" + icon + state;
            });
        }

        private void Register(int id, string entity)
        {
            var button = _view.Child(entity);
            if (button == null || button.Root.resolvedStyle.display == DisplayStyle.None) return;
            _regions.Add((id, button.Element("BTN_REGION") ?? button.Root));
        }

        public void AddSpots(List<TouchSpot> spots)
        {
            if (_view == null || _opacity <= 0f || _view.Root.panel == null) return;
            var panel = _view.Root.panel.visualTree.worldBound;
            if (panel.width <= 0f || panel.height <= 0f) return;
            var sx = Screen.width / panel.width;
            var sy = Screen.height / panel.height;
            var pad = SpotPadding * Screen.height / TouchScheme.ReferenceHeight;
            foreach (var (id, region) in _regions)
            {
                var bound = region.worldBound;
                if (bound.width <= 0f || bound.height <= 0f) continue;
                var centre = new Vector2((bound.center.x - panel.x) * sx, Screen.height - (bound.center.y - panel.y) * sy);
                var radius = Mathf.Max(bound.width * sx, bound.height * sy) * 0.5f + pad;
                spots.Add(new TouchSpot(id, centre, radius));
            }
        }

        public void OnSpotTapped(int id)
        {
            if (Paused)
            {
                // Hud::OnStringIdEvent while paused: BTN_PLAY_PAUSE -> state 0, BTN_RIG -> state 1.
                if (id == SpotPause)
                {
                    Sound?.Invoke("deadspace/ui/back");
                    ResumeTapped?.Invoke();
                }
                else if (id == SpotRig)
                {
                    Sound?.Invoke("deadspace/ui/select");
                    RigFromPauseTapped?.Invoke();
                    IsOpen = true;
                }
                return;
            }
            switch (id)
            {
                case SpotRig:
                    IsOpen = !IsOpen;
                    Sound?.Invoke(IsOpen ? "deadspace/ui/select" : "deadspace/ui/back");
                    break;
                case SpotPause:
                    Sound?.Invoke("deadspace/ui/pause_menu_open");
                    PauseTapped?.Invoke();
                    break;
                case SpotMarker:
                    if (CanUseLocator != null && !CanUseLocator())
                    {
                        Sound?.Invoke("deadspace/ui/fail");
                        break;
                    }
                    IsOpen = false;
                    MarkerTapped?.Invoke();
                    break;
                default:
                    var slot = id - SpotWeapon;
                    if (slot < 0 || slot >= WeaponButtons.Length || !_rig.Owns(slot)) break;
                    Sound?.Invoke("deadspace/ui/select");
                    _rig.Equip(slot);
                    IsOpen = false;
                    break;
            }
        }
    }
}
