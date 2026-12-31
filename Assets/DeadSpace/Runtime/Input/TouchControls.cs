using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DeadSpace.Input
{
    /// <summary>Something on screen that taps act on (the RIG buttons, the stasis ring, the interaction icon...).</summary>
    public interface ITouchSpotSource
    {
        /// <summary>Adds this frame's spots (ids are the source's own).</summary>
        void AddSpots(List<TouchSpot> spots);

        /// <summary>One of its spots was tapped.</summary>
        void OnSpotTapped(int id);
    }

    /// <summary>
    /// The original's touch controls (see <see cref="TouchScheme"/>), for touch PCs (Steam Deck, touch laptops) and
    /// phones. It reads the fingers early each frame and fills <see cref="GameInput.Touch"/>; while touch is the device
    /// in use, gameplay reads that instead of the bound controls. On top of the scheme it keeps the original's aim
    /// (GameObjectPlayable::onEvent 6): a tap on the look side raises the weapon, the next fires it, and with neither a
    /// shot nor a tap for 3.5 s (Tweaks 0x1bc) it is lowered again; a held weapon (the Heavy Pulse Rifle) fires from
    /// one tap to the next. Holding something with kinesis, a tap throws it.
    /// </summary>
    [DefaultExecutionOrder(-500)]
    public sealed class TouchControls : MonoBehaviour
    {
        /// <summary>Degrees the view turns per reference pixel the look finger moves.</summary>
        public const float LookDegreesPerPixel = 0.45f;
        public const float AutoLowerSeconds = 3.5f;

        private readonly TouchScheme _scheme = new();
        private readonly TiltShake _motion = new();
        // The pad's tilt (its own, so touch letting go doesn't reset it every frame).
        private readonly TiltShake _padMotion = new();
        private readonly TouchGestures _gestures = new();
        private readonly List<TouchPoint> _touches = new();
        private readonly List<TouchSpot> _spots = new();
        // Every spot met, for good: a finger remembers its spot by its place here from landing to lifting, while the
        // spots on screen come, go and change order.
        private readonly List<(ITouchSpotSource Source, int Id)> _spotOwners = new();
        private readonly List<TouchSpot> _gathered = new();
        private readonly List<ITouchSpotSource> _sources = new();
        private GameInput _input;
        private float _idle;
        private bool _wasTouch, _wasMenu;

        /// <summary>The weapon can be raised now (armed, nothing in the way).</summary>
        public Func<bool> CanRaise { get; set; }
        /// <summary>The weapon in hand fires for as long as fire is held (the Heavy Pulse Rifle).</summary>
        public Func<bool> HoldsFire { get; set; }
        /// <summary>Kinesis is holding something (a tap throws it).</summary>
        public Func<bool> HoldingKinesis { get; set; }
        /// <summary>Caught by a creature: its swipe fights it off (see <see cref="GrappleSwipeDegrees"/>).</summary>
        public Func<bool> Grappled { get; set; }
        /// <summary>
        /// While caught, the way the swipe must go now (the creature's getGrappleSwipeAngleRad, in degrees from screen
        /// down towards screen right), or null while no swipe counts.
        /// </summary>
        public Func<float?> GrappleSwipeDegrees { get; set; }
        /// <summary>
        /// Fingers coming down are his struggle now and do nothing else (GameObjectPlayable::onEvent in the grapple
        /// states: swarm creatures on him, or a creature to be pushed off by tapping).
        /// </summary>
        public Func<bool> Struggling { get; set; }
        /// <summary>
        /// A finger came down at this screen point while <see cref="Struggling"/>; true if it counts as a push
        /// (Interact), false if it was dealt with, or did nothing.
        /// </summary>
        public Func<Vector2, bool> StruggleTouch { get; set; }
        /// <summary>Something is in reach of a stomp (Hud::updateHUD: env flag 0xc and canStomp).</summary>
        public Func<bool> CanStomp { get; set; }
        /// <summary>Something is in reach of the saw (env flag 0x10 and canSlash).</summary>
        public Func<bool> CanSlash { get; set; }

        /// <summary>
        /// Where a stomp or saw swipe must start (InputSchemeBasic's InputRegionBox, Tweaks 0xcc0..0xccc at tier 1):
        /// x -5, y -20, 80 by 180 reference pixels from the top-left. The swipe arrow is drawn at its centre.
        /// </summary>
        public static readonly Rect StompSlashBox = new(-5f, -20f, 80f, 180f);
        /// <summary>onGrappleGestureEvent takes a swipe within 33° of the creature's way (12..78°, -123..-57°).</summary>
        public const float GrappleSwipeTolerance = 33f;

        /// <summary>The device can feel tilts and shakes (phones, tablets): the alt fire switches by tilting.</summary>
        public static bool HasTilt => Accelerometer.current != null || DeckMotion.Available;

        /// <summary>Left-handed layout: move on the right, look on the left (<see cref="TouchScheme.Mirrored"/>).</summary>
        public bool Mirrored
        {
            get => _scheme.Mirrored;
            set => _scheme.Mirrored = value;
        }

        /// <summary>The tap or swipe a finger finished this frame (for screens that read the touchscreen themselves).</summary>
        public TouchGesture Gesture => _gestures.Gesture;

        /// <summary>When a finger last touched the screen, in unscaled seconds.</summary>
        public float LastTouchTime { get; private set; } = float.NegativeInfinity;

        /// <summary>The finger on the move pad: where it landed and where it is (screen pixels), or null.</summary>
        public (Vector2 Anchor, Vector2 Position)? MoveFinger => _scheme.MoveFinger;

        public void Initialize(GameInput input)
        {
            _input = input;
            // What the platform gives (a touch PC's screen may come through as a mouse only, as under Proton).
            var names = new List<string>();
            foreach (var device in InputSystem.devices) names.Add($"{device.layout} '{device.displayName}'");
            Debug.Log($"[TouchControls] Input devices: {string.Join(", ", names)}");
            InputSystem.onDeviceChange += (device, change) =>
            {
                if (change == InputDeviceChange.Added) Debug.Log($"[TouchControls] Device added: {device.layout} '{device.displayName}'");
            };
        }

        private bool _touchLogged, _releaseLogged, _freshTouch, _movingTouch;
        // Pixels a finger moves in a frame to count as moving on purpose.
        private const float MovingTouchPixels = 3f;
        private int _gesturesLogged;
        private const double FreshTouchSeconds = 0.5;

        public void AddSource(ITouchSpotSource source)
        {
            if (source != null && !_sources.Contains(source)) _sources.Add(source);
        }

        public void RemoveSource(ITouchSpotSource source) => _sources.Remove(source);

        private void Update()
        {
            if (_input == null) return;
            // In the Deck's Game Mode, real touches rather than gamescope's mouse clicks.
            GamescopeTouch.Tick(_input.TouchEnabled && Application.isFocused);
            var intents = _input.Touch;
            intents.ClearPresses();
            _input.TiltAltFire = false;
            var gravity = Vector3.zero;
            var gyro = GyroAim.Scale > 0f && !_input.IsMenuMode && Time.timeScale > 0f && _input.IsAiming;
            var felt = gyro && TryReadMotion(out gravity);
            _input.GyroLookDegrees = GyroAim.Read(gyro, _input.CurrentDevice == ControlDevice.Gamepad, felt, gravity);
            ReadTouches(out var any);
            _gestures.Update(_touches, new Vector2(Screen.width, Screen.height));
            // What a finger did, for reports of taps or swipes not working (the first few dozen).
            if (_gestures.Gesture.Kind != TouchGestureKind.None || _gestures.Gesture.Start != _gestures.Gesture.End)
                if (_gesturesLogged < 40 && (_gestures.Gesture.Start != default || _gestures.Gesture.End != default))
                {
                    _gesturesLogged++;
                    Debug.Log($"[TouchControls] {_gestures.Gesture.Kind}: {_gestures.Gesture.Start} -> {_gestures.Gesture.End} (menu {_input.IsMenuMode})");
                }
            if (any)
            {
                LastTouchTime = Time.unscaledTime;
                // Only a finger coming down takes over: one still resting on the screen (or one the platform never
                // reported lifting) mustn't keep snatching control back from a controller.
                // A finger moving on purpose takes over too (one that was down before another device was picked up).
                _input.ReportTouch((_gestures.NewTouch && _freshTouch) || _movingTouch);
            }
            var touch = _input.CurrentDevice == ControlDevice.Touch;
            var menuChanged = _wasMenu != _input.IsMenuMode;
            _wasMenu = _input.IsMenuMode;
            if (!touch || _input.IsMenuMode)
            {
                // Menus take touches as clicks; another device takes over altogether.
                if (_wasTouch || !touch) Release(intents);
                _wasTouch = touch && !_input.IsMenuMode;
                if (menuChanged) _scheme.SpendFingers();
                // Buttons that stay up over a menu (the RIG and play buttons beside the pause list) still take taps.
                if (touch) TapMenuSpots();
                ReadPadTilt();
                return;
            }
            _wasTouch = true;
            if (menuChanged) _scheme.SpendFingers();

            GatherSpots();
            _scheme.Update(_touches, new Vector2(Screen.width, Screen.height), Time.unscaledTime, _spots, intents.Aiming);
            var frame = _scheme.Frame;
            intents.Move = frame.Move;
            // GameObjectPlayable::onEvent move (1): pushing the pad up into a run while aiming lowers the weapon
            // first, so Isaac runs; other directions keep him aimed.
            if (frame.Run && intents.Aiming)
            {
                intents.Aiming = false;
                intents.FireHeld = false;
                _idle = 0f;
            }
            intents.Running = frame.Run;
            intents.LookDegrees = frame.Look * LookDegreesPerPixel;
            intents.QuickTurnPressed = frame.QuickTurn;
            if (Struggling != null && Struggling())
            {
                foreach (var point in frame.Landings)
                    if (StruggleTouch != null && StruggleTouch(point)) intents.InteractPressed = true;
                UpdateAim(intents, false);
                return;
            }
            ReadSwipe(frame, intents);
            foreach (var index in frame.SpotTaps)
                if (index >= 0 && index < _spotOwners.Count)
                {
                    _idle = 0f;
                    var (source, id) = _spotOwners[index];
                    source.OnSpotTapped(id);
                }
            // A tap on the character lowers the weapon (and stops a held stream), rather than waiting out the
            // auto-lower; a second one turns him round as before.
            if (frame.CharacterTap && intents.Aiming)
            {
                intents.Aiming = false;
                intents.FireHeld = false;
                _idle = 0f;
            }
            UpdateAim(intents, frame.FireTap);
            ReadMotion(intents);
        }

        /// <summary>
        /// On a pad (a Steam Deck held in the hands) tilting switches the alt fire too, while aiming, unless the
        /// options' Touch controls are off. The shake jump stays touch's: the pad has its own button.
        /// </summary>
        private void ReadPadTilt()
        {
            if (_input.CurrentDevice != ControlDevice.Gamepad || !_input.TouchEnabled || _input.IsMenuMode || !_input.IsAiming ||
                !TryReadMotion(out var reading))
            {
                _padMotion.Reset();
                return;
            }
            _padMotion.Update(reading, Time.unscaledDeltaTime);
            if (_padMotion.Tilted) _input.TiltAltFire = true;
        }

        // Phones report 15 times a second unless asked for more: too few to time a flick of the wrist (TiltShake.RollRate).
        private const float SensorHz = 60f;

        private static void Wake(Accelerometer sensor)
        {
            if (sensor.enabled) return;
            InputSystem.EnableDevice(sensor);
            sensor.samplingFrequency = SensorHz;
        }

        private bool TryReadMotion(out Vector3 reading)
        {
            var sensor = Accelerometer.current;
            if (sensor != null)
            {
                Wake(sensor);
                reading = ToScreen(sensor.acceleration.ReadValue());
                return true;
            }
            return DeckMotion.TryRead(out reading);
        }

        /// <summary>Tilting switches the alt fire while aiming (event 7); a shake jumps in zero-G (event 0xc).</summary>
        private void ReadMotion(TouchIntents intents)
        {
            Vector3 reading;
            var sensor = Accelerometer.current;
            if (sensor != null)
            {
                Wake(sensor);
                reading = ToScreen(sensor.acceleration.ReadValue());
            }
            // The Steam Deck's sensor, which Unity doesn't see (already in the screen's frame: the Deck is landscape).
            else if (!DeckMotion.TryRead(out reading)) return;
            _motion.ShakeThreshold = sensor != null ? TiltShake.ShakeG : TiltShake.DeckShakeG;
            _motion.Update(reading, Time.unscaledDeltaTime);
            if (_motion.Tilted && intents.Aiming) intents.AltFirePressed = true;
            if (_motion.Shaken) intents.JumpPressed = true;
        }

        /// <summary>
        /// A reading in the device's own frame (its natural orientation) turned to the screen's. The Input System does
        /// this itself unless its setting is off; turning it again would leave it a quarter turn or more out.
        /// </summary>
        internal static Vector3 ToScreen(Vector3 g) => InputSystem.settings.compensateForScreenOrientation ? g : Screen.orientation switch
        {
            ScreenOrientation.LandscapeLeft => new Vector3(-g.y, g.x, g.z),
            ScreenOrientation.LandscapeRight => new Vector3(g.y, -g.x, g.z),
            ScreenOrientation.PortraitUpsideDown => new Vector3(-g.x, -g.y, g.z),
            _ => g,
        };

        private void ReadSwipe(TouchFrame frame, TouchIntents intents)
        {
            if (!frame.Swiped) return;
            if (Grappled != null && Grappled())
            {
                // GameObjectPlayable::onGrappleGestureEvent: atan2(dx, dy), y down.
                var way = GrappleSwipeDegrees?.Invoke();
                if (way == null) return;
                var angle = Mathf.Atan2(frame.SwipeTravel.x, frame.SwipeTravel.y) * Mathf.Rad2Deg;
                if (Mathf.Abs(Mathf.DeltaAngle(angle, way.Value)) < GrappleSwipeTolerance) intents.InteractPressed = true;
                return;
            }
            // InputForwarderGestureToAction: the swipe starts in the box, and the box is off while nothing is in reach.
            if (!StompSlashBox.Contains(frame.SwipeStart)) return;
            if (frame.SwipeDown && (CanStomp == null || CanStomp())) intents.StompPressed = true;
            if (frame.SwipeUp && (CanSlash == null || CanSlash())) intents.InteractPressed = true;
        }

        private void TapMenuSpots()
        {
            GatherSpots();
            if (_spots.Count == 0)
            {
                _scheme.Reset();
                return;
            }
            _scheme.Update(_touches, new Vector2(Screen.width, Screen.height), Time.unscaledTime, _spots, false);
            foreach (var index in _scheme.Frame.SpotTaps)
                if (index >= 0 && index < _spotOwners.Count)
                {
                    var (source, id) = _spotOwners[index];
                    source.OnSpotTapped(id);
                }
        }

        private void UpdateAim(TouchIntents intents, bool tapped)
        {
            if (tapped)
            {
                _idle = 0f;
                if (HoldingKinesis != null && HoldingKinesis()) intents.FirePressed = true;
                else if (!intents.Aiming)
                {
                    if (CanRaise == null || CanRaise()) intents.Aiming = true;
                }
                else if (HoldsFire != null && HoldsFire())
                {
                    intents.FireHeld = !intents.FireHeld;
                    if (intents.FireHeld) intents.FirePressed = true;
                }
                else intents.FirePressed = true;
            }
            if (!intents.Aiming)
            {
                intents.FireHeld = false;
                return;
            }
            if (intents.FireHeld && (HoldsFire == null || !HoldsFire())) intents.FireHeld = false;
            if (intents.FireHeld)
            {
                _idle = 0f;
                return;
            }
            _idle += Time.deltaTime;
            if (_idle >= AutoLowerSeconds || (CanRaise != null && !CanRaise()))
            {
                intents.Aiming = false;
                _idle = 0f;
            }
        }

        /// <summary>The finger states this frame; <paramref name="any"/> is whether one is on the screen.</summary>
        private void ReadTouches(out bool any)
        {
            _touches.Clear();
            any = false;
            _freshTouch = false;
            _movingTouch = false;
            var now = UnityEngine.InputSystem.LowLevel.InputState.currentTime;
            var screen = Touchscreen.current;
            if (screen == null) return;
            foreach (var touch in screen.touches)
            {
                var phase = touch.phase.ReadValue();
                if (phase == UnityEngine.InputSystem.TouchPhase.None) continue;
                var ended = phase is UnityEngine.InputSystem.TouchPhase.Ended or UnityEngine.InputSystem.TouchPhase.Canceled;
                _touches.Add(new TouchPoint(touch.touchId.ReadValue(), touch.position.ReadValue(),
                    phase == UnityEngine.InputSystem.TouchPhase.Began, ended));
                // Even a tap already over (down and up within the frame) is the screen being used.
                any = true;
                // A finger that really just came down (a stale one the platform reports again started long ago).
                if (now - touch.startTime.ReadValue() < FreshTouchSeconds) _freshTouch = true;
                if (phase == UnityEngine.InputSystem.TouchPhase.Moved && touch.delta.ReadValue().sqrMagnitude > MovingTouchPixels * MovingTouchPixels)
                    _movingTouch = true;
            }
            if (!_releaseLogged && _touchLogged)
                foreach (var t in _touches)
                    if (t.Ended)
                    {
                        _releaseLogged = true;
                        Debug.Log($"[TouchControls] First finger lifted at {t.Position} on a {Screen.width}x{Screen.height} screen.");
                    }
            if (any && !_touchLogged)
            {
                _touchLogged = true;
                Debug.Log($"[TouchControls] First touch from '{screen.displayName}' ({_touches.Count} finger(s)) at {_touches[0].Position}.");
            }
        }

        private void GatherSpots()
        {
            _spots.Clear();
            foreach (var source in _sources)
            {
                _gathered.Clear();
                source.AddSpots(_gathered);
                foreach (var spot in _gathered)
                    _spots.Add(new TouchSpot(OwnerIndex(source, spot.Id), spot.Centre, spot.Radius, spot.Easy));
            }
        }

        private int OwnerIndex(ITouchSpotSource source, int id)
        {
            for (var i = 0; i < _spotOwners.Count; i++)
                if (_spotOwners[i].Id == id && ReferenceEquals(_spotOwners[i].Source, source)) return i;
            _spotOwners.Add((source, id));
            return _spotOwners.Count - 1;
        }

        private void Release(TouchIntents intents)
        {
            _scheme.Reset();
            _motion.Reset();
            intents.Clear();
            _idle = 0f;
        }
    }
}
