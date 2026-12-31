using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.Utilities;

namespace DeadSpace.Input
{
    /// <summary>Which pad's button names to show (the last pad used).</summary>
    public enum GamepadStyle
    {
        Xbox,
        PlayStation,
    }

    /// <summary>The kind of device the player is currently using; drives control prompts.</summary>
    public enum ControlDevice
    {
        KeyboardMouse,
        Gamepad,
        Touch,
    }

    /// <summary>
    /// One rebindable control (the options' Controls pages): an action, or one direction of the keyboard's WASD
    /// move, with the binding it uses on keyboard/mouse and on a gamepad (-1 where it has none there).
    /// </summary>
    public sealed class RebindSlot
    {
        public string Label { get; internal set; }
        public string Action { get; internal set; }
        public int KeyboardBinding { get; internal set; } = -1;
        public int GamepadBinding { get; internal set; } = -1;

        /// <summary>What the gamepad side shows when it can't be rebound (the move stick).</summary>
        public string GamepadFixed { get; internal set; }
    }

    /// <summary>
    /// The game's view of player input. Gameplay polls intents (Move, IsAiming, FirePressed...) from here and
    /// never touches devices or bindings directly, so controls can be rebound or replaced (e.g. touch) freely.
    /// All bindings live in the DeadSpaceControls input actions asset.
    /// </summary>
    public sealed class GameInput : IDisposable
    {
        private readonly InputActionMap _gameplay;
        private readonly InputAction _move, _lookDelta, _lookRate, _aim, _fire, _altFire, _reload, _stasis,
            _kinesis, _interact, _stomp, _jump, _run, _weaponScroll, _nextWeapon, _previousWeapon, _locator, _quickTurn, _heal,
            _inventory, _pause, _shoulderSwap;
        private readonly InputAction[] _weaponSlots;

        // Menus (store, bench, RIG): built here rather than in the asset, so they stay fixed whatever the player
        // rebinds for play.
        private readonly InputActionMap _menu;
        private readonly InputAction _menuUp, _menuDown, _menuLeft, _menuRight, _menuSubmit, _menuBack, _menuTab;

        /// <summary>A phone is played by touch until something else is picked up; a PC by keyboard and mouse.</summary>
        public ControlDevice CurrentDevice { get; private set; } =
            Application.isMobilePlatform ? ControlDevice.Touch : ControlDevice.KeyboardMouse;

        /// <summary>Android's Back button, which comes as Escape: it opens and closes menus without being a keyboard in use.</summary>
        private static bool PhoneBackPressed => Application.isMobilePlatform && Keyboard.current?.escapeKey.wasPressedThisFrame == true;

        /// <summary>Whose button names the gamepad prompts use: the last pad pressed (Xbox until one is).</summary>
        public GamepadStyle PadStyle { get; private set; } = GamepadStyle.Xbox;

        /// <summary>Raised when the player switches between keyboard/mouse, gamepad and touch, or to another kind of pad.</summary>
        public event Action<ControlDevice> DeviceChanged;

        public GameInput(InputActionAsset actions)
        {
            _gameplay = actions.FindActionMap("Gameplay", throwIfNotFound: true);
            _move = Find("Move");
            _lookDelta = Find("LookDelta");
            _lookRate = Find("LookRate");
            _aim = Find("Aim");
            _fire = Find("Fire");
            _altFire = Find("AltFire");
            _reload = Find("Reload");
            _stasis = Find("Stasis");
            _kinesis = Find("Kinesis");
            _interact = Find("Interact");
            _stomp = Find("Stomp");
            _jump = Find("Jump");
            _run = Find("Run");
            _weaponScroll = Find("WeaponScroll");
            _nextWeapon = Find("NextWeapon");
            _previousWeapon = Find("PreviousWeapon");
            _locator = Find("Locator");
            _shoulderSwap = Find("ShoulderSwap");
            _quickTurn = Find("QuickTurn");
            _heal = Find("Heal");
            _inventory = Find("Inventory");
            _pause = Find("Pause");
            _weaponSlots = new[] { Find("Weapon1"), Find("Weapon2"), Find("Weapon3"), Find("Weapon4"), Find("Weapon5") };

            _gameplay.actionTriggered += OnActionTriggered;
            // Any button at all (in menus too, and ones bound to nothing) says what is being played with.
            _anyButton = InputSystem.onAnyButtonPress.Call(control => NoteDevice(control?.device));

            _menu = new InputActionMap("Menu");
            _menuUp = MenuButton("Up", "<Keyboard>/w", "<Keyboard>/upArrow", "<Gamepad>/dpad/up", "<Gamepad>/leftStick/up");
            _menuDown = MenuButton("Down", "<Keyboard>/s", "<Keyboard>/downArrow", "<Gamepad>/dpad/down", "<Gamepad>/leftStick/down");
            _menuLeft = MenuButton("Left", "<Keyboard>/a", "<Keyboard>/leftArrow", "<Gamepad>/dpad/left", "<Gamepad>/leftStick/left");
            _menuRight = MenuButton("Right", "<Keyboard>/d", "<Keyboard>/rightArrow", "<Gamepad>/dpad/right", "<Gamepad>/leftStick/right");
            _menuSubmit = _menu.AddAction("Submit", InputActionType.Button);
            _menuSubmit.AddBinding("<Keyboard>/enter");
            _menuSubmit.AddBinding("<Keyboard>/space");
            _menuSubmit.AddBinding("<Keyboard>/e");
            _menuSubmit.AddBinding("<Gamepad>/buttonSouth");
            _menuBack = _menu.AddAction("Back", InputActionType.Button);
            _menuBack.AddBinding("<Keyboard>/escape");
            _menuBack.AddBinding("<Keyboard>/backspace");
            _menuBack.AddBinding("<Gamepad>/buttonEast");
            _menuBack.AddBinding("<Mouse>/rightButton");
            _menuTab = _menu.AddAction("Tab", InputActionType.Value);
            _menuTab.AddCompositeBinding("1DAxis").With("Negative", "<Keyboard>/q").With("Positive", "<Keyboard>/tab");
            _menuTab.AddCompositeBinding("1DAxis").With("Negative", "<Gamepad>/leftShoulder").With("Positive", "<Gamepad>/rightShoulder");
            _menu.actionTriggered += OnActionTriggered;

            _asset = actions;
            BuildRebindSlots();
            LoadBindingOverrides();
        }

        /// <summary>A menu screen is open (menu controls on, gameplay off).</summary>
        public bool IsMenuMode { get; private set; }

        /// <summary>
        /// The screen is being touched (during play or in a menu); <paramref name="takeOver"/>: a finger just came
        /// down, so touch becomes the device in use.
        /// </summary>
        public void ReportTouch(bool takeOver = true)
        {
            LastTouchTime = Time.unscaledTime;
            if (takeOver && TouchEnabled) SetDevice(ControlDevice.Touch, cause: "a finger");
        }

        private bool _touchEnabled = true;

        /// <summary>
        /// Touches play the game (the options' Touch controls). Off, the screen never becomes the device in use: a
        /// touch still works the menus, and in play it does nothing (its mouse echo is ignored as before), so a Steam
        /// Deck's screen can't take over from its controls.
        /// </summary>
        public bool TouchEnabled
        {
            get => _touchEnabled;
            set
            {
                _touchEnabled = value;
                if (!value && CurrentDevice == ControlDevice.Touch) SetDevice(ControlDevice.KeyboardMouse);
            }
        }

        /// <summary>When the screen was last touched (unscaled seconds).</summary>
        public float LastTouchTime { get; private set; } = float.NegativeInfinity;

        /// <summary>What the touch controls ask for this frame (see <see cref="TouchControls"/>).</summary>
        public TouchIntents Touch { get; } = new();

        // Windows turns touches into mouse input as well; mouse that comes with or just after a touch is the touch.
        private const float TouchMouseEcho = 0.5f;

        // While touch is in use the bound controls are left alone: a tap's mouse echo would otherwise fire, aim or
        // turn. Any real key, button or stick switches the device back first.
        private bool TouchOnly => CurrentDevice == ControlDevice.Touch;

        private int _changesLogged;

        private void SetDevice(ControlDevice device, GamepadStyle? style = null, string cause = null)
        {
            var newStyle = style ?? PadStyle;
            if (device == CurrentDevice && newStyle == PadStyle) return;
            // Which device took over and why, for reports of the controls not switching (the first few dozen).
            if (_changesLogged < 60)
            {
                _changesLogged++;
                Debug.Log($"[GameInput] {CurrentDevice} -> {device} ({cause ?? "?"}) at {Time.unscaledTime:0.0} s");
            }
            CurrentDevice = device;
            PadStyle = newStyle;
            DeviceChanged?.Invoke(device);
        }

        private IDisposable _anyButton;

        public void EnableGameplay() => _gameplay.Enable();
        public void DisableGameplay() => _gameplay.Disable();

        // ---- menus ----
        /// <summary>Gameplay off and menu controls on (a menu screen is open), or back.</summary>
        public void SetMenuMode(bool menu)
        {
            IsMenuMode = menu;
            if (menu)
            {
                _gameplay.Disable();
                _sprintLatched = false;
                _menu.Enable();
            }
            else
            {
                _menu.Disable();
                _gameplay.Enable();
            }
        }

        /// <summary>The menu direction held (up is +y), one axis at a time.</summary>
        public Vector2Int MenuDirection =>
            _menuUp.IsPressed() ? Vector2Int.up : _menuDown.IsPressed() ? Vector2Int.down
            : _menuLeft.IsPressed() ? Vector2Int.left : _menuRight.IsPressed() ? Vector2Int.right : Vector2Int.zero;

        /// <summary>A menu direction pressed this frame (not held over), or zero.</summary>
        public Vector2Int MenuDirectionPressed =>
            _menuUp.WasPressedThisFrame() ? Vector2Int.up : _menuDown.WasPressedThisFrame() ? Vector2Int.down
            : _menuLeft.WasPressedThisFrame() ? Vector2Int.left : _menuRight.WasPressedThisFrame() ? Vector2Int.right : Vector2Int.zero;

        private InputAction MenuButton(string name, params string[] paths)
        {
            var action = _menu.AddAction(name, InputActionType.Button);
            foreach (var path in paths) action.AddBinding(path);
            return action;
        }
        public bool MenuSubmitPressed => _menuSubmit.WasPressedThisFrame();
        public bool MenuBackPressed => _menuBack.WasPressedThisFrame();

        /// <summary>
        /// The left mouse button went down this frame, where (screen pixels, origin bottom-left), for screens that
        /// go on at a click anywhere. A finger's echo on the mouse doesn't count.
        /// </summary>
        public bool MenuClicked(out Vector2 position)
        {
            var mouse = Mouse.current;
            position = mouse?.position.ReadValue() ?? Vector2.zero;
            return mouse != null && mouse.leftButton.wasPressedThisFrame && !FingerDown;
        }

        /// <summary>-1 previous tab, +1 next tab, 0 none, this frame.</summary>
        public int MenuTabPressed => _menuTab.WasPressedThisFrame() ? (_menuTab.ReadValue<float>() < 0f ? -1 : 1) : 0;

        // ---- movement & camera ----
        public Vector2 Move => MoveOverride ?? (TouchOnly ? Touch.Move : LegacySticks(out var move, out _) ? move : _move.ReadValue<Vector2>());

        /// <summary>Development: move as if the stick were held this way (for walking Isaac from scripts).</summary>
        public static Vector2? MoveOverride { get; set; }
        /// <summary>
        /// Running: held on a key or bumper (Shift, L1 / LB); a click of a stick (L3 / LS) latches it like a modern
        /// third-person game, so he runs on without anything held until the stick comes back to the middle, is pushed
        /// back against the way he's running, he aims, or the stick is clicked again.
        /// </summary>
        public bool IsRunning
        {
            get
            {
                if (TouchOnly) return Touch.Running;
                // The buttons are read directly here, which a menu's switching the gameplay controls off doesn't stop.
                if (!_gameplay.enabled) return _sprintLatched = false;
                UpdateSprintLatch();
                if (_sprintLatched) return true;
                foreach (var control in _run.controls)
                    if (!IsStickClick(control) && control is ButtonControl button && button.isPressed) return true;
                return false;
            }
        }

        // The stick must be pushed at least this far to start or keep a latched run; it may dip under the release
        // threshold this long (a flick across the middle) before the run ends.
        private const float SprintStartDeflection = 0.3f, SprintReleaseDeflection = 0.2f, SprintReleaseSeconds = 0.15f;
        // Pushed back further round than this from the way he is running (cosine: about 120 degrees) ends it.
        private const float SprintReverseDot = -0.5f;
        // How quickly the run's heading follows the stick, so steering round a corner keeps the run.
        private const float SprintHeadingFollow = 6f;

        private bool _sprintLatched;
        private int _sprintFrame = -1;
        private Vector2 _sprintHeading;
        private float _sprintIdle;

        private static bool IsStickClick(InputControl control) =>
            control != null && control.name.IndexOf("stickpress", StringComparison.OrdinalIgnoreCase) >= 0;

        private void UpdateSprintLatch()
        {
            if (_sprintFrame == Time.frameCount) return;
            _sprintFrame = Time.frameCount;
            var clicked = false;
            foreach (var control in _run.controls)
                if (IsStickClick(control) && control is ButtonControl { wasPressedThisFrame: true }) clicked = true;

            var move = Move;
            if (clicked)
            {
                if (_sprintLatched) _sprintLatched = false;
                else if (move.magnitude >= SprintStartDeflection)
                {
                    _sprintLatched = true;
                    _sprintHeading = move.normalized;
                    _sprintIdle = 0f;
                }
                return;
            }
            if (!_sprintLatched) return;
            if (IsAiming)
            {
                _sprintLatched = false;
                return;
            }
            if (move.magnitude < SprintReleaseDeflection)
            {
                _sprintIdle += Time.unscaledDeltaTime;
                if (_sprintIdle >= SprintReleaseSeconds) _sprintLatched = false;
                return;
            }
            _sprintIdle = 0f;
            var direction = move.normalized;
            if (Vector2.Dot(direction, _sprintHeading) < SprintReverseDot)
            {
                _sprintLatched = false;
                return;
            }
            _sprintHeading = Vector2.Lerp(_sprintHeading, direction, 1f - Mathf.Exp(-SprintHeadingFollow * Time.unscaledDeltaTime)).normalized;
        }

        /// <summary>Mouse movement this frame, in pixels.</summary>
        public Vector2 LookDelta => TouchOnly || FingerDown ? Vector2.zero : _lookDelta.ReadValue<Vector2>();

        /// <summary>
        /// A finger is on the screen, or just was: the pointer moving now is the touch's own echo (gamescope warps the
        /// mouse to every finger in Game Mode), not a mouse to look with, which spun the camera.
        /// </summary>
        private bool FingerDown =>
            Time.unscaledTime - LastTouchTime < TouchMouseEcho ||
            (Touchscreen.current != null && Touchscreen.current.primaryTouch.press.isPressed);

        /// <summary>Stick deflection (-1..1); multiply by a turn rate and deltaTime.</summary>
        public Vector2 LookRate => TouchOnly ? Vector2.zero : LegacySticks(out _, out var look) ? look : _lookRate.ReadValue<Vector2>();

        /// <summary>
        /// The legacy stick layouts mix the sticks' axes (a pad in use only): legacy has the left stick move forward and
        /// back and turn, the right look up and down and strafe; legacy southpaw the mirror of that.
        /// </summary>
        private bool LegacySticks(out Vector2 move, out Vector2 look)
        {
            move = look = default;
            if (!_gameplay.enabled || StickLayout < PadLayout.Legacy || CurrentDevice != ControlDevice.Gamepad || Gamepad.current is not { } pad) return false;
            var left = pad.leftStick.ReadValue();
            var right = pad.rightStick.ReadValue();
            if (StickLayout == PadLayout.Legacy)
            {
                move = new Vector2(right.x, left.y);
                look = new Vector2(left.x, right.y);
            }
            else
            {
                move = new Vector2(left.x, right.y);
                look = new Vector2(right.x, left.y);
            }
            return true;
        }

        /// <summary>Accessibility > Stick layout (<see cref="PadLayout"/>: default, southpaw, legacy, legacy southpaw).</summary>
        public int StickLayout { get; private set; }

        /// <summary>Accessibility > Swap triggers and bumpers.</summary>
        public bool SwapTriggers { get; private set; }

        /// <summary>A new pad layout: the bindings the player made stay theirs, the layout is laid over them.</summary>
        public void SetPadLayout(int stickLayout, bool swapTriggers)
        {
            stickLayout = Mathf.Clamp(stickLayout, 0, PadLayout.LegacySouthpaw);
            if (stickLayout == StickLayout && swapTriggers == SwapTriggers) return;
            CaptureUserBindings(layoutApplied: true);
            StickLayout = stickLayout;
            SwapTriggers = swapTriggers;
            ApplyPadLayout();
            BindingsChanged?.Invoke();
        }

        /// <summary>The touch look pad's turn this frame, in degrees (zero unless touch is in use).</summary>
        public Vector2 TouchLookDegrees => TouchOnly ? Touch.LookDegrees : Vector2.zero;

        /// <summary>The device's own turn this frame as the raised weapon's aim, in degrees (<see cref="GyroAim"/>).</summary>
        public Vector2 GyroLookDegrees { get; set; }

        // ---- combat: aiming is held, firing is a press while aiming ----
        public bool IsAiming => (TouchOnly ? Touch.Aiming : _aim.IsPressed()) || HoldAim;

        /// <summary>Development: aim as if the aim control were held (for checking the aimed view from scripts).</summary>
        public static bool HoldAim { get; set; }
        public bool FirePressed => TouchOnly ? Touch.FirePressed : _fire.WasPressedThisFrame();
        public bool FireHeld => TouchOnly ? Touch.FireHeld : _fire.IsPressed();
        /// <summary>
        /// Alt fire this frame. Sharing its key with Stomp (Space, as the 2023 remake), it is alt fire only while
        /// aiming; with the weapon down the key stomps.
        /// </summary>
        public bool AltFirePressed => TouchOnly ? Touch.AltFirePressed
            : TiltAltFire || _altFire.WasPressedThisFrame() && (IsAiming || !PressedOnShared(_altFire, _stomp));

        /// <summary>
        /// Tilted to switch the alt fire while aiming on a pad (a Steam Deck's own sensor, or a tablet's), as the
        /// touch game does; set each frame by <see cref="TouchControls"/>, and only while Touch controls is on.
        /// </summary>
        public bool TiltAltFire { get; set; }
        public bool ReloadPressed => TouchOnly ? Touch.ReloadPressed : _reload.WasPressedThisFrame();
        public bool StasisPressed => TouchOnly ? Touch.StasisPressed : _stasis.WasPressedThisFrame();
        /// <summary>
        /// Kinesis this frame. Sharing its key with Heal (F, as the 2023 remake), it is kinesis while aiming or
        /// holding something (to let it go); otherwise the key heals.
        /// </summary>
        public bool KinesisPressed => TouchOnly ? Touch.KinesisPressed
            : _kinesis.WasPressedThisFrame() && (IsAiming || KinesisHolding() || !PressedOnShared(_kinesis, _heal));

        /// <summary>Whether kinesis holds something now (set by the player; F then lets go rather than heals).</summary>
        public Func<bool> KinesisHolding { get; set; } = () => false;
        public bool KinesisHeld => !TouchOnly && _kinesis.IsPressed();
        /// <summary>
        /// Stomp this frame. On a pad it shares the right trigger with Fire (as in Dead Space, 2023): while aiming
        /// that trigger fires, so it only stomps with the weapon down.
        /// </summary>
        public bool StompPressed => TouchOnly ? Touch.StompPressed : _stomp.WasPressedThisFrame() &&
            !(IsAiming && _fire.WasPressedThisFrame() && _stomp.activeControl != null && _stomp.activeControl == _fire.activeControl) &&
            !(IsAiming && PressedOnShared(_stomp, _altFire));

        /// <summary>
        /// The zero-G jump: Left Ctrl, or A / Cross. A shares Use there: aiming it jumps (the 2008 game's aim-then-jump);
        /// with the weapon down it jumps only when there is nothing to use (see <see cref="UseInReach"/>).
        /// </summary>
        public bool JumpPressed => TouchOnly ? Touch.JumpPressed : _jump.WasPressedThisFrame() &&
            !(!IsAiming && UseInReach() && PressedOnShared(_jump, _interact));

        /// <summary>
        /// Whether Use has something to do now (set by the game: an object in reach, the saw's target, a creature
        /// holding Isaac or clinging to him). In zero gravity a control bound to both Use and Jump uses it then,
        /// unless he aims.
        /// </summary>
        public Func<bool> UseInReach { get; set; } = () => false;

        /// <summary>Whether Isaac is in zero gravity now (set by the game; Use and Jump share A there).</summary>
        public Func<bool> InZeroG { get; set; } = () => false;

        /// <summary>
        /// The quick turn: touch's double tap on the character; Q, or D-pad down, on the PC's controls (the phone's
        /// own move, which neither the 2008 game nor the remake has a button for).
        /// </summary>
        public bool QuickTurnPressed => TouchOnly ? Touch.QuickTurnPressed : _quickTurn.WasPressedThisFrame();

        /// <summary>
        /// Jump and Stomp are on the same control (Space by default on the keyboard). In zero gravity that control
        /// then jumps while aiming and stomps with the weapon down, so both stay reachable.
        /// </summary>
        public bool JumpSharesStomp
        {
            get
            {
                foreach (var jump in _jump.controls)
                foreach (var stomp in _stomp.controls)
                    if (jump == stomp) return true;
                return false;
            }
        }

        // ---- interaction & menus ----
        public bool InteractPressed => TouchOnly ? Touch.InteractPressed : _interact.WasPressedThisFrame() &&
            !(InZeroG() && (IsAiming || !UseInReach()) && PressedOnShared(_interact, _jump));
        public bool LocatorPressed => TouchOnly ? Touch.LocatorPressed : _locator.WasPressedThisFrame();

        /// <summary>The camera to his other shoulder (D-pad up, or V), when Accessibility > Camera shoulder leaves it to the button.</summary>
        public bool ShoulderSwapPressed => !TouchOnly && _shoulderSwap.WasPressedThisFrame();
        public bool HealPressed => !TouchOnly && _heal.WasPressedThisFrame() &&
            !((IsAiming || KinesisHolding()) && PressedOnShared(_heal, _kinesis));

        /// <summary>The control that just pressed <paramref name="action"/> is also bound to <paramref name="other"/>.</summary>
        private static bool PressedOnShared(InputAction action, InputAction other)
        {
            var control = action.activeControl;
            if (control == null) return false;
            foreach (var c in other.controls)
                if (c == control) return true;
            return false;
        }
        public bool InventoryPressed => !TouchOnly && _inventory.WasPressedThisFrame();
        public bool PausePressed => TouchOnly ? PhoneBackPressed : _pause.WasPressedThisFrame();

        /// <summary>-1 previous, +1 next, 0 none (mouse wheel or d-pad).</summary>
        public int WeaponCycle
        {
            get
            {
                if (TouchOnly) return 0;
                if (_nextWeapon.WasPressedThisFrame()) return 1;
                if (_previousWeapon.WasPressedThisFrame()) return -1;
                // Wheel down (towards you) is the next slot, wheel up the previous.
                var scroll = _weaponScroll.ReadValue<float>();
                return scroll < -0.1f ? 1 : scroll > 0.1f ? -1 : 0;
            }
        }

        /// <summary>Index of a weapon slot key pressed this frame (0-3), or -1.</summary>
        public int WeaponSlotPressed
        {
            get
            {
                if (TouchOnly) return Touch.WeaponSlot;
                for (var i = 0; i < _weaponSlots.Length; i++)
                    if (_weaponSlots[i].WasPressedThisFrame()) return i;
                return -1;
            }
        }

        public void Dispose()
        {
            _rebind?.Cancel();
            _anyButton?.Dispose();
            _gameplay.actionTriggered -= OnActionTriggered;
            _gameplay.Disable();
            _menu.actionTriggered -= OnActionTriggered;
            _menu.Disable();
            _menu.Dispose();
        }

        /// <summary>
        /// How the given action is bound on a device, for prompts ("E", "Right Button", "Button South";
        /// composites read "W/A/S/D"). Follows rebinding. Empty if the action has no binding there (touch).
        /// </summary>
        public string BindingText(string actionName, ControlDevice device)
        {
            var action = _gameplay.FindAction(actionName);
            if (action == null || device == ControlDevice.Touch) return string.Empty;
            var scheme = InputBinding.MaskByGroup(device == ControlDevice.Gamepad ? GamepadScheme : KeyboardMouseScheme);
            var bindings = action.bindings;
            // On a pad the stick click names the run (as the stick is the way to move): the shoulder still runs
            // while held, but the prompts show the click.
            if (device == ControlDevice.Gamepad)
                for (var i = 0; i < bindings.Count; i++)
                    if (!bindings[i].isComposite && !bindings[i].isPartOfComposite && scheme.Matches(bindings[i]) &&
                        bindings[i].effectivePath?.IndexOf("stickPress", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        PadLabel(bindings[i].effectivePath) is { } click)
                        return click;
            for (var i = 0; i < bindings.Count; i++)
            {
                // A composite (WASD) carries its scheme on its parts, not on the composite itself.
                var matches = bindings[i].isComposite ? CompositeMatches(bindings, i, scheme)
                    : !bindings[i].isPartOfComposite && scheme.Matches(bindings[i]);
                if (!matches) continue;
                if (device == ControlDevice.Gamepad && PadLabel(bindings[i].effectivePath) is { } pad) return pad;
                return action.GetBindingDisplayString(i, InputBinding.DisplayStringOptions.DontIncludeInteractions);
            }
            return string.Empty;
        }

        /// <summary>Every control the action has on the device, joined ("L1 / L3"), for the help page.</summary>
        public string AllBindingTexts(string actionName, ControlDevice device)
        {
            var action = _gameplay.FindAction(actionName);
            if (action == null || device == ControlDevice.Touch) return string.Empty;
            var scheme = InputBinding.MaskByGroup(device == ControlDevice.Gamepad ? GamepadScheme : KeyboardMouseScheme);
            var bindings = action.bindings;
            var names = new List<string>();
            for (var i = 0; i < bindings.Count; i++)
            {
                var matches = bindings[i].isComposite ? CompositeMatches(bindings, i, scheme)
                    : !bindings[i].isPartOfComposite && scheme.Matches(bindings[i]);
                if (!matches || string.IsNullOrEmpty(bindings[i].effectivePath) && !bindings[i].isComposite) continue;
                // The DualShock / DualSense touchpad means nothing on another pad.
                if (bindings[i].effectivePath.Contains("touchpad") && PadStyle != GamepadStyle.PlayStation) continue;
                var name = device == ControlDevice.Gamepad ? PadLabel(bindings[i].effectivePath) : null;
                name ??= action.GetBindingDisplayString(i, InputBinding.DisplayStringOptions.DontIncludeInteractions);
                if (!string.IsNullOrEmpty(name) && !names.Contains(name)) names.Add(name);
            }
            return string.Join(" / ", names);
        }

        /// <summary>
        /// A pad control's name as the pad itself labels it ("A" / "Cross", "LB" / "L1"), for the last pad used,
        /// or null for a path it doesn't know.
        /// </summary>
        public string PadName(string path) => PadName(path, PadStyle);

        /// <summary>
        /// What a prompt shows for a pad control: its icon (<see cref="PadIcons"/>) once they are in place, otherwise its
        /// name. Null for a path it doesn't know.
        /// </summary>
        public string PadLabel(string path) =>
            UsePadIcons && PadIcons.Ready && PadIcon(path, PadStyle) is { } icon ? PadIcons.Tag(icon) : PadName(path);

        /// <summary>Whether prompts may show pad icons (once they are installed); off, they name the buttons.</summary>
        public bool UsePadIcons { get; set; } = true;

        /// <summary>The <see cref="PadIcons"/> icon for a pad control on the last pad used, or null.</summary>
        public static string PadIcon(string path, GamepadStyle style)
        {
            if (string.IsNullOrEmpty(path)) return null;
            var slash = path.IndexOf('/');
            if (slash < 0) return null;
            var ps = style == GamepadStyle.PlayStation;
            return path.Substring(slash + 1) switch
            {
                "buttonSouth" => ps ? "ps_cross" : "pad_a",
                "buttonEast" => ps ? "ps_circle" : "pad_b",
                "buttonWest" => ps ? "ps_square" : "pad_x",
                "buttonNorth" => ps ? "ps_triangle" : "pad_y",
                "leftShoulder" => ps ? "ps_l1" : "pad_lb",
                "rightShoulder" => ps ? "ps_r1" : "pad_rb",
                "leftTrigger" => ps ? "ps_l2" : "pad_lt",
                "rightTrigger" => ps ? "ps_r2" : "pad_rt",
                "leftStickPress" => ps ? "ps_l3" : "pad_ls",
                "rightStickPress" => ps ? "ps_r3" : "pad_rs",
                "start" => ps ? "ps_options" : "pad_menu",
                "select" => ps ? "ps_create" : "pad_view",
                "touchpadButton" => "ps_touchpad",
                "dpad/up" => "dpad_up",
                "dpad/down" => "dpad_down",
                "dpad/left" => "dpad_left",
                "dpad/right" => "dpad_right",
                "leftStick" => "stick_l",
                "rightStick" => "stick_r",
                _ => null,
            };
        }

        public static string PadName(string path, GamepadStyle style)
        {
            if (string.IsNullOrEmpty(path)) return null;
            var slash = path.IndexOf('/');
            if (slash < 0) return null;
            var control = path.Substring(slash + 1);
            var ps = style == GamepadStyle.PlayStation;
            return control switch
            {
                "buttonSouth" => ps ? "Cross" : "A",
                "buttonEast" => ps ? "Circle" : "B",
                "buttonWest" => ps ? "Square" : "X",
                "buttonNorth" => ps ? "Triangle" : "Y",
                "leftShoulder" => ps ? "L1" : "LB",
                "rightShoulder" => ps ? "R1" : "RB",
                "leftTrigger" => ps ? "L2" : "LT",
                "rightTrigger" => ps ? "R2" : "RT",
                "leftStickPress" => ps ? "L3" : "LS",
                "rightStickPress" => ps ? "R3" : "RS",
                "start" => ps ? "Options" : "Menu",
                "select" => ps ? "Create" : "View",
                "touchpadButton" => "Touchpad",
                "dpad/up" => "D-Pad Up",
                "dpad/down" => "D-Pad Down",
                "dpad/left" => "D-Pad Left",
                "dpad/right" => "D-Pad Right",
                "leftStick" => "Left Stick",
                "rightStick" => "Right Stick",
                _ => null,
            };
        }

        private static bool CompositeMatches(UnityEngine.InputSystem.Utilities.ReadOnlyArray<InputBinding> bindings, int composite, InputBinding scheme)
        {
            for (var i = composite + 1; i < bindings.Count && bindings[i].isPartOfComposite; i++)
                if (scheme.Matches(bindings[i])) return true;
            return false;
        }

        // ---- rebinding ----
        private const string OverridesKey = "DeadSpace.BindingOverrides";
        private const float RebindTimeoutSeconds = 8f;
        private readonly InputActionAsset _asset;
        private readonly List<RebindSlot> _slots = new();
        private InputActionRebindingExtensions.RebindingOperation _rebind;

        /// <summary>The controls that can be rebound, in the order the options list them.</summary>
        public IReadOnlyList<RebindSlot> RebindSlots => _slots;

        /// <summary>The slot and device being listened for, while a rebind is under way.</summary>
        public RebindSlot RebindingSlot { get; private set; }
        public ControlDevice RebindingDevice { get; private set; }

        /// <summary>Bindings changed (a rebind started or finished, or they were reset).</summary>
        public event Action BindingsChanged;

        private void BuildRebindSlots()
        {
            var move = Find("Move");
            foreach (var (part, label) in new[] { ("up", "Move forward"), ("down", "Move back"), ("left", "Move left"), ("right", "Move right") })
                for (var i = 0; i < move.bindings.Count; i++)
                    if (move.bindings[i].isPartOfComposite && move.bindings[i].name == part)
                        _slots.Add(new RebindSlot { Label = label, Action = "Move", KeyboardBinding = i, GamepadFixed = "Left stick" });
            foreach (var (action, label) in new[]
                     {
                         ("Run", "Run"), ("QuickTurn", "Quick turn"), ("Aim", "Aim"), ("Fire", "Fire"), ("AltFire", "Alt fire"), ("Reload", "Reload"),
                         ("Stasis", "Stasis"), ("Kinesis", "Kinesis"), ("Interact", "Use"), ("Stomp", "Stomp"), ("Jump", "Zero-G jump"),
                         ("NextWeapon", "Next weapon"), ("PreviousWeapon", "Previous weapon"),
                         ("Weapon1", "Weapon 1"), ("Weapon2", "Weapon 2"), ("Weapon3", "Weapon 3"), ("Weapon4", "Weapon 4"), ("Weapon5", "Weapon 5"),
                         // No Heal (nothing in the game heals on a button) and no RIG menu: Pause is the RIG.
                         ("Locator", "Locator"), ("ShoulderSwap", "Swap shoulder"), ("Pause", "Pause"),
                     })
            {
                // The mouse wheel's weapon switching and the sticks' look stay as they are.
                var slot = new RebindSlot { Label = label, Action = action };
                if (KeyboardSpares.TryGetValue(action, out var spare)) AddSpareKeyboardBinding(Find(action), spare);
                var bindings = Find(action).bindings;
                for (var i = 0; i < bindings.Count; i++)
                {
                    if (bindings[i].isComposite || bindings[i].isPartOfComposite) continue;
                    if (slot.KeyboardBinding < 0 && InputBinding.MaskByGroup(KeyboardMouseScheme).Matches(bindings[i])) slot.KeyboardBinding = i;
                    if (slot.GamepadBinding < 0 && InputBinding.MaskByGroup(GamepadScheme).Matches(bindings[i])) slot.GamepadBinding = i;
                }
                _slots.Add(slot);
            }
        }

        // Next / previous weapon are on the mouse wheel for keyboard players; an unbound keyboard binding (fixed ids, so
        // saved overrides find it again) lets them put the cycling on keys as well.
        private static readonly Dictionary<string, Guid> KeyboardSpares = new()
        {
            ["NextWeapon"] = new Guid("6a0d1c3e-5b7f-4c62-9a1e-3f2b8d4c7e01"),
            ["PreviousWeapon"] = new Guid("6a0d1c3e-5b7f-4c62-9a1e-3f2b8d4c7e02"),
        };

        private static void AddSpareKeyboardBinding(InputAction action, Guid id)
        {
            foreach (var binding in action.bindings)
                if (binding.id == id) return;
            var enabled = action.enabled;
            if (enabled) action.Disable();
            action.AddBinding(new InputBinding { id = id, path = string.Empty, groups = KeyboardMouseScheme });
            if (enabled) action.Enable();
        }

        /// <summary>A slot's control on a device ("E", "Left Button", "A"), or a dash where it has none.</summary>
        public string SlotText(RebindSlot slot, ControlDevice device)
        {
            if (device == ControlDevice.Gamepad && slot.GamepadFixed != null)
                return UsePadIcons && PadIcons.Ready ? PadIcons.Tag("stick_l") : slot.GamepadFixed;
            var index = device == ControlDevice.Gamepad ? slot.GamepadBinding : slot.KeyboardBinding;
            if (index < 0) return "-";
            var bound = Find(slot.Action);
            if (device == ControlDevice.Gamepad && PadLabel(bound.bindings[index].effectivePath) is { } pad) return pad;
            var text = bound.GetBindingDisplayString(index, InputBinding.DisplayStringOptions.DontIncludeInteractions);
            return string.IsNullOrEmpty(text) ? "-" : text;
        }

        /// <summary>Whether the slot can be rebound on the device.</summary>
        public static bool CanRebind(RebindSlot slot, ControlDevice device) =>
            device == ControlDevice.Gamepad ? slot.GamepadFixed == null && slot.GamepadBinding >= 0 : slot.KeyboardBinding >= 0;

        private int BindingOf(RebindSlot slot, ControlDevice device) =>
            device == ControlDevice.Gamepad ? slot.GamepadBinding : slot.KeyboardBinding;

        /// <summary>
        /// Listens for the next key, mouse button or gamepad button and binds it to the slot. All other controls are
        /// off meanwhile; Escape cancels on the keyboard (except for Pause, which Escape may be bound to). A control
        /// another slot on that device already uses moves over to this slot's old one.
        /// </summary>
        public void Rebind(RebindSlot slot, ControlDevice device)
        {
            if (_rebind != null || !CanRebind(slot, device)) return;
            var action = Find(slot.Action);
            var index = BindingOf(slot, device);
            var oldPath = action.bindings[index].effectivePath;
            var gameplayOn = _gameplay.enabled;
            var menuOn = _menu.enabled;
            _gameplay.Disable();
            _menu.Disable();
            RebindingSlot = slot;
            RebindingDevice = device;

            var op = action.PerformInteractiveRebinding(index)
                .WithExpectedControlType("Button")
                .WithControlsExcluding("<Mouse>/position")
                .WithControlsExcluding("<Mouse>/delta")
                .WithControlsExcluding("<Mouse>/scroll")
                .WithControlsExcluding("<Pointer>/position")
                .OnMatchWaitForAnother(0.1f)
                // Nothing pressed for a while (or no gamepad to press): give up.
                .WithTimeout(RebindTimeoutSeconds);
            if (device == ControlDevice.Gamepad) op.WithControlsHavingToMatchPath("<Gamepad>").WithCancelingThrough("<Keyboard>/escape");
            else
            {
                op.WithControlsHavingToMatchPath("<Keyboard>").WithControlsHavingToMatchPath("<Mouse>");
                if (slot.Action != "Pause") op.WithCancelingThrough("<Keyboard>/escape");
            }

            void Finish(InputActionRebindingExtensions.RebindingOperation done, bool completed)
            {
                done.Dispose();
                _rebind = null;
                RebindingSlot = null;
                if (completed) SwapDuplicate(slot, device, action.bindings[index].effectivePath, oldPath);
                SaveBindingOverrides();
                if (gameplayOn) _gameplay.Enable();
                if (menuOn) _menu.Enable();
                BindingsChanged?.Invoke();
            }

            _rebind = op.OnComplete(done => Finish(done, true)).OnCancel(done => Finish(done, false)).Start();
            BindingsChanged?.Invoke();
        }

        /// <summary>Another slot on the same device had the new control: it takes the old one instead.</summary>
        private void SwapDuplicate(RebindSlot changed, ControlDevice device, string newPath, string oldPath)
        {
            if (string.Equals(newPath, oldPath, StringComparison.OrdinalIgnoreCase)) return;
            foreach (var other in _slots)
            {
                if (other == changed || !CanRebind(other, device)) continue;
                var index = BindingOf(other, device);
                var action = Find(other.Action);
                if (!string.Equals(action.bindings[index].effectivePath, newPath, StringComparison.OrdinalIgnoreCase)) continue;
                action.ApplyBindingOverride(index, oldPath);
            }
        }

        /// <summary>Back to the game's own controls.</summary>
        public void ResetBindings()
        {
            if (_rebind != null) return;
            _asset.RemoveAllBindingOverrides();
            _userBindings.Clear();
            ApplyPadLayout();
            SaveBindingOverrides();
            BindingsChanged?.Invoke();
        }

        // The bindings the player made, as they made them (before the pad layout is laid over them), by action and index.
        private readonly Dictionary<(Guid Action, int Index), string> _userBindings = new();

        /// <summary>Saves the player's own bindings only: the pad layout is a setting of its own.</summary>
        private void SaveBindingOverrides()
        {
            CaptureUserBindings(layoutApplied: true);
            _asset.RemoveAllBindingOverrides();
            foreach (var ((action, index), path) in _userBindings) _asset.FindAction(action)?.ApplyBindingOverride(index, path);
            DeadSpace.Core.Prefs.SetString(OverridesKey, _asset.SaveBindingOverridesAsJson());
            DeadSpace.Core.Prefs.Save();
            ApplyPadLayout();
        }

        private void LoadBindingOverrides()
        {
            var json = DeadSpace.Core.Prefs.GetString(OverridesKey, string.Empty);
            if (string.IsNullOrEmpty(json)) return;
            try
            {
                _asset.LoadBindingOverridesFromJson(json);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[GameInput] Saved controls could not be read; using the defaults. {e.Message}");
            }
            CaptureUserBindings(layoutApplied: false);
            ApplyPadLayout();
        }

        /// <summary>
        /// Notes every binding the player changed, in their terms: a pad binding with the layout taken off again (each
        /// layout swap undoes itself).
        /// </summary>
        private void CaptureUserBindings(bool layoutApplied)
        {
            _userBindings.Clear();
            foreach (var action in _gameplay.actions)
            {
                var bindings = action.bindings;
                for (var i = 0; i < bindings.Count; i++)
                {
                    var binding = bindings[i];
                    if (binding.isComposite) continue;
                    var path = binding.effectivePath;
                    if (layoutApplied && IsPadPath(binding.path)) path = PadLayout.Map(path, StickLayout, SwapTriggers);
                    if (!string.Equals(path, binding.path, StringComparison.OrdinalIgnoreCase)) _userBindings[(action.id, i)] = path;
                }
            }
        }

        /// <summary>Lays the pad layout over the player's bindings (pad bindings only; the keyboard's stay as they are).</summary>
        private void ApplyPadLayout()
        {
            foreach (var action in _gameplay.actions)
            {
                var bindings = action.bindings;
                for (var i = 0; i < bindings.Count; i++)
                {
                    var binding = bindings[i];
                    if (binding.isComposite || !IsPadPath(binding.path)) continue;
                    var user = _userBindings.TryGetValue((action.id, i), out var own) ? own : binding.path;
                    var laid = PadLayout.Map(user, StickLayout, SwapTriggers);
                    if (string.Equals(laid, binding.path, StringComparison.OrdinalIgnoreCase)) action.RemoveBindingOverride(i);
                    else action.ApplyBindingOverride(i, laid);
                }
            }
        }

        private static bool IsPadPath(string path) => path != null && path.StartsWith("<Gamepad>", StringComparison.OrdinalIgnoreCase);

        private const string KeyboardMouseScheme = "KeyboardMouse";
        private const string GamepadScheme = "Gamepad";

        private InputAction Find(string name) => _gameplay.FindAction(name, throwIfNotFound: true);

        private void OnActionTriggered(InputAction.CallbackContext context)
        {
            // A pad's sticks and triggers take over only when pushed well over: a thumb resting on a stick (or its
            // drift) would otherwise keep snatching control from the touchscreen or the keyboard.
            var control = context.control;
            if (control?.device is Gamepad && CurrentDevice != ControlDevice.Gamepad && !(control is ButtonControl { isPressed: true }) &&
                control.EvaluateMagnitude() < PadTakeOver) return;
            NoteDevice(control?.device);
        }

        private const float PadTakeOver = 0.5f;

        private void NoteDevice(InputDevice inputDevice)
        {
            switch (inputDevice)
            {
                case Gamepad pad:
                    SetDevice(ControlDevice.Gamepad, StyleOf(pad), pad.displayName);
                    break;
                case Touchscreen:
                    if (TouchEnabled) SetDevice(ControlDevice.Touch, cause: "touchscreen action");
                    break;
                case Mouse when Time.unscaledTime - LastTouchTime < TouchMouseEcho:
                    break;
                case Keyboard when PhoneBackPressed:
                    break;
                case Keyboard or Mouse:
                    SetDevice(ControlDevice.KeyboardMouse, cause: inputDevice.displayName);
                    break;
            }
        }

        /// <summary>DualShock and DualSense pads (and any pad naming Sony or PlayStation) get PlayStation names.</summary>
        private static GamepadStyle StyleOf(Gamepad pad)
        {
            if (pad is UnityEngine.InputSystem.DualShock.DualShockGamepad) return GamepadStyle.PlayStation;
            var description = pad.description;
            var text = (description.manufacturer + " " + description.product + " " + pad.layout).ToLowerInvariant();
            return text.Contains("sony") || text.Contains("playstation") || text.Contains("dualsense") || text.Contains("dualshock")
                ? GamepadStyle.PlayStation : GamepadStyle.Xbox;
        }
    }
}
