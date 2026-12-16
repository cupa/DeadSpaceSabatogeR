using System;
using DeadSpace.UI.Layouts;
using UnityEngine;
using UnityEngine.UIElements;

namespace DeadSpace.UI.Hud
{
    /// <summary>
    /// Things the player did this frame that a touch tutorial waits for (GameObjectPlayable's tutorial flags, which
    /// TutorialAnim::startTutorial clears when the tutorial opens).
    /// </summary>
    [Flags]
    public enum TutorialActions
    {
        None = 0,
        /// <summary>Turned the view with the look pad (flag 1, onEvent 5).</summary>
        Looked = 1 << 0,
        /// <summary>Fired a weapon (flag 0x80).</summary>
        Fired = 1 << 1,
        /// <summary>Switched the weapon's alternate fire (flag 0x10, onEvent 7).</summary>
        AltFired = 1 << 2,
        /// <summary>Fired stasis (flag 0x20).</summary>
        Stasis = 1 << 3,
        /// <summary>Threw or let go of something held with kinesis (flag 4, fire/abortTelekinesis).</summary>
        Kinesis = 1 << 4,
        /// <summary>Turned round (flag 0x1000, onEvent 8).</summary>
        QuickTurned = 1 << 5,
        /// <summary>Jumped in zero-G (flag 8, tryJump2).</summary>
        Jumped = 1 << 6,
        /// <summary>Called up the locator line (flag 0x400, doLocatorMeshAnim).</summary>
        LocatorUsed = 1 << 7,
    }

    /// <summary>What the player is doing, for the touch tutorials that end once he has done it.</summary>
    public struct TutorialProgress
    {
        /// <summary>GameObjectPlayable::isMoving.</summary>
        public bool Moving;
        /// <summary>Weapon raised (flag 0x40, setAiming).</summary>
        public bool Aiming;
        /// <summary>The RIG buttons are open (flag 0x800, set by the Hud's RIG button, cleared on closing).</summary>
        public bool RigOpen;
        /// <summary>This frame's actions; the tutorial keeps them from the moment it opened.</summary>
        public TutorialActions Done;
    }

    /// <summary>
    /// The touch game's animated tutorials (TutorialAnim): a HUD_TUTORIAL_* layout showing the gesture, with its own
    /// text panel (TUTORIAL_TEXT). Every one opens and closes the same way (onStartCommonLayouts /
    /// onEndCommonLayouts): the whole layout fades in over 400 ms, the panel's arms slide in from 0.3 of its width
    /// and its lines and text fade in between 400 and 800 ms; at the end the text fades in 600 ms and the arms slide
    /// back out by 1000. In between, the tutorial's own tracks play (state 1), then loop (state 2) until the player
    /// has done what it shows.
    /// </summary>
    public sealed class TutorialGestureView
    {
        private const float LayoutFadeMs = 400f;
        // onStartCommonLayouts: 0.2 on tier 2 (tablets).
        private const float ArmsOut = 0.3f;

        private enum Phase { Off, Intro, Loop, Outro }

        private readonly LayoutView _view;
        private readonly LayoutView _panel, _arms;
        private readonly TutorialTrack _armLeft = new(), _armRight = new(), _lines = new(), _text = new();
        private GestureAnim _anim;
        private Phase _phase;
        private float _layoutTime;
        private TutorialActions _done;

        public string GestureId { get; }
        public bool Active => _phase != Phase.Off;

        public TutorialGestureView(string gestureId, LayoutView view)
        {
            GestureId = gestureId;
            _view = view;
            _panel = view.Child("TUTORIAL_TEXT");
            _arms = _panel?.Child("ARMS");
            view.Root.pickingMode = PickingMode.Ignore;
            view.Root.style.display = DisplayStyle.None;
        }

        /// <summary>Whether this port animates the tutorial <paramref name="tutorialId"/> (TutorialAnim::startTutorial).</summary>
        public static bool Knows(string tutorialId) => GestureAnim.Knows(tutorialId);

        /// <param name="rig">The Hud's own RIG buttons, which the locator tutorial dims.</param>
        /// <param name="remembered">Actions done before that count as done for this tutorial too.</param>
        public void Start(string tutorialId, string title, string text, TouchRigView rig = null,
            TutorialActions remembered = TutorialActions.None)
        {
            _anim?.Stop();
            _panel?.SetText("TEXT_TITLE", title);
            _panel?.SetText("TEXT", text);
            _armLeft.Play(0, ArmsOut, 400, ArmsOut, 800, 0);
            _armRight.Play(0, -ArmsOut, 400, -ArmsOut, 800, 0);
            _lines.Play(0, 0, 400, 0, 800, 1);
            _text.Play(0, 0, 400, 0, 800, 1);
            _anim = GestureAnim.For(tutorialId, _view, rig);
            _anim.StartIntro();
            _done = remembered;
            _layoutTime = 0f;
            _phase = Phase.Intro;
            _view.Root.style.display = DisplayStyle.Flex;
            Apply();
        }

        public void Stop()
        {
            _anim?.Stop();
            _phase = Phase.Off;
            _view.Root.style.display = DisplayStyle.None;
        }

        /// <summary>Starts the closing animation (another tutorial is taking over, or play stopped).</summary>
        public void End()
        {
            if (_phase is Phase.Off or Phase.Outro) return;
            _armLeft.Play(0, 0, 600, 0, 1000, ArmsOut);
            _armRight.Play(0, 0, 600, 0, 1000, -ArmsOut);
            _lines.Play(0, 1, 600, 1, 1000, 0);
            _text.Play(0, 1, 600, 0);
            _layoutTime = 0f;
            _phase = Phase.Outro;
        }

        public void Update(float deltaSeconds, in TutorialProgress progress)
        {
            if (_phase == Phase.Off) return;
            var ms = deltaSeconds * 1000f;
            _layoutTime += ms;
            _armLeft.Update(ms);
            _armRight.Update(ms);
            _lines.Update(ms);
            _text.Update(ms);
            // The player's flags count from the moment the tutorial opened.
            _done |= progress.Done;
            var state = progress;
            state.Done = _done;
            switch (_phase)
            {
                case Phase.Intro:
                    if (_anim.UpdateIntro(ms) && _armLeft.Finished && _text.Finished)
                    {
                        _anim.StartLoop();
                        _phase = Phase.Loop;
                    }
                    break;
                case Phase.Loop:
                    if (_anim.UpdateLoop(ms, state)) End();
                    break;
                case Phase.Outro:
                    if (_armLeft.Finished && _lines.Finished)
                    {
                        Stop();
                        return;
                    }
                    break;
            }
            Apply();
        }

        private void Apply()
        {
            // TutorialAnim::onUpdateLayoutAlpha: the layout fades in over 400 ms, and out with the closing.
            var fade = Mathf.Clamp01(_layoutTime / LayoutFadeMs);
            _view.Root.style.opacity = _phase == Phase.Outro ? 1f - Mathf.Clamp01((_layoutTime - 600f) / LayoutFadeMs) : fade;
            if (_arms != null)
            {
                _arms.ShiftVertices("ARM_LEFT", _armLeft.Value, _armLeft.Value, 0f, 0f);
                _arms.ShiftVertices("ARM_RIGHT", _armRight.Value, _armRight.Value, 0f, 0f);
                Alpha(_arms.Element("BG_LINES_LEFT"), _lines.Value);
                Alpha(_arms.Element("BG_LINES_RIGHT"), _lines.Value);
            }
            if (_panel != null)
            {
                Alpha(_panel.Text("TEXT"), _text.Value);
                Alpha(_panel.Text("TEXT_TITLE"), _text.Value);
            }
        }

        internal static void Alpha(VisualElement element, float alpha)
        {
            if (element != null) element.style.opacity = Mathf.Clamp01(alpha);
        }

        internal static void Scale(VisualElement element, float scale)
        {
            if (element == null) return;
            element.style.transformOrigin = new TransformOrigin(Length.Percent(50), Length.Percent(50), 0);
            element.style.scale = new Scale(new Vector3(scale, scale, 1f));
        }

        internal static void Rotate(VisualElement element, float degrees)
        {
            if (element == null) return;
            element.style.transformOrigin = new TransformOrigin(Length.Percent(50), Length.Percent(50), 0);
            element.style.rotate = new Rotate(Angle.Degrees(degrees));
        }
    }

    /// <summary>One tutorial's own tracks (TutorialAnim::onStart*Tutorial / onUpdate*Tutorial).</summary>
    internal abstract class GestureAnim
    {
        protected readonly LayoutView View;

        protected GestureAnim(LayoutView view) => View = view;

        /// <summary>The tutorials TutorialAnim::startTutorial animates, by TutorialID.</summary>
        public static bool Knows(string tutorialId) => tutorialId switch
        {
            "TUTORIAL_MOVE" or "TUTORIAL_LOOK" or "TUTORIAL_SHOOT" or "TUTORIAL_ROTATE" or "TUTORIAL_QUICKTURN" or
                "TUTORIAL_STASIS" or "TUTORIAL_TELEKINESIS" or "TUTORIAL_SHAKE" or "TUTORIAL_LOCATOR" or
                "TUTORIAL_WEAPONSELECT" => true,
            _ => false,
        };

        public static GestureAnim For(string tutorialId, LayoutView view, TouchRigView rig = null) => tutorialId switch
        {
            "TUTORIAL_MOVE" => new MoveGesture(view),
            "TUTORIAL_LOOK" => new LookGesture(view),
            "TUTORIAL_SHOOT" => new ShootGesture(view),
            "TUTORIAL_ROTATE" => new RotateGesture(view),
            "TUTORIAL_QUICKTURN" => new QuickTurnGesture(view),
            "TUTORIAL_STASIS" => new PulseGesture(view, "STASIS_ON", "STASIS_OFF", TutorialActions.Stasis),
            "TUTORIAL_TELEKINESIS" => new PulseGesture(view.Child("BUTTON") ?? view, "TELEKINESIS_ON", "TELEKINESIS_OFF",
                TutorialActions.Kinesis),
            "TUTORIAL_SHAKE" => new ShakeGesture(view),
            "TUTORIAL_LOCATOR" => new RigGesture(view, rig, locator: true),
            "TUTORIAL_WEAPONSELECT" => new RigGesture(view, rig, locator: false),
            _ => new StillGesture(view),
        };

        public abstract void StartIntro();

        /// <summary>State 1; true once its tracks are done.</summary>
        public abstract bool UpdateIntro(float ms);

        public abstract void StartLoop();

        /// <summary>State 2; true once the player has done it and the tutorial closes.</summary>
        public abstract bool UpdateLoop(float ms, in TutorialProgress progress);

        /// <summary>The tutorial has gone: give back anything of the Hud's it was holding.</summary>
        public virtual void Stop() { }

        /// <summary>The blink most intros give their arrows: off at 400 ms, then on and off every 200 ms, ending on.</summary>
        protected static void PlayBlink(TutorialTrack track) => track.Play(0, 0, 400, 1, 600, 0, 800, 1, 1000, 0, 1200, 1);
    }

    /// <summary>The thumb button most tutorials draw (a _BUTTON sub-layout of ICON, INNER and OUTER).</summary>
    internal sealed class TutorialButton
    {
        public readonly LayoutView Layout;
        public readonly VisualElement Icon, Inner, Outer;

        public TutorialButton(LayoutView layout)
        {
            Layout = layout;
            Icon = layout?.Element("ICON");
            Inner = layout?.Element("INNER");
            Outer = layout?.Element("OUTER");
        }

        /// <summary>ICON and INNER scaled together (the press), OUTER the ring flashing out.</summary>
        public void Press(float scale, float ringAlpha, float ringScale)
        {
            TutorialGestureView.Scale(Icon, scale);
            TutorialGestureView.Scale(Inner, scale);
            TutorialGestureView.Scale(Outer, ringScale);
            TutorialGestureView.Alpha(Outer, ringAlpha);
        }

        public void Alpha(float icon, float inner, float outer)
        {
            TutorialGestureView.Alpha(Icon, icon);
            TutorialGestureView.Alpha(Inner, inner);
            TutorialGestureView.Alpha(Outer, outer);
        }

        /// <summary>Entity::setAnchorOffset on all three: the thumb slides by fractions of the button's box.</summary>
        public void Offset(float x, float y)
        {
            if (Layout == null) return;
            Layout.ShiftVertices("ICON", x, x, y, y);
            Layout.ShiftVertices("INNER", x, x, y, y);
            Layout.ShiftVertices("OUTER", x, x, y, y);
        }
    }

    /// <summary>A layout shown as it is, for the time the tutorial gives (onUpdateTimeoutTutorial).</summary>
    internal sealed class StillGesture : GestureAnim
    {
        private const float TimeoutMs = 9000f;
        private float _time;

        public StillGesture(LayoutView view) : base(view) { }
        public override void StartIntro() => _time = 0f;
        public override bool UpdateIntro(float ms) => true;
        public override void StartLoop() => _time = 0f;

        public override bool UpdateLoop(float ms, in TutorialProgress progress)
        {
            _time += ms;
            return _time >= TimeoutMs;
        }
    }

    /// <summary>
    /// TUTORIAL_MOVE (onStartMoveTutorial / onUpdateMoveTutorial). The thumb button pops in (ICON and INNER scale
    /// from 2 to 1 in 400 ms, OUTER flashes out from 0.5 to 1.25) while the arrows blink; then the button slides up,
    /// down, left and right in turn, each arrow flashing as it goes, over 10.5 s and again, until Isaac has been
    /// moving for 5 s (Tweaks 0xf60).
    /// </summary>
    internal sealed class MoveGesture : GestureAnim
    {
        private const float DoneMovingMs = 5000f;

        private readonly TutorialButton _button;
        private readonly LayoutView _arrows;
        private readonly VisualElement _up, _down, _left, _right;
        private readonly TutorialTrack _x = new(), _y = new(), _pop = new(), _fade = new(), _ring = new(), _ringScale = new();
        private readonly TutorialTrack _blink = new(), _upFlash = new(), _downFlash = new(), _leftFlash = new(), _rightFlash = new();
        private readonly TutorialTrack[] _loop;
        private float _moving;

        public MoveGesture(LayoutView view) : base(view)
        {
            _button = new TutorialButton(view.Child("BUTTON"));
            _arrows = view.Child("ARROWS");
            _up = _arrows?.Element("UP");
            _down = _arrows?.Element("DOWN");
            _left = _arrows?.Element("LEFT");
            _right = _arrows?.Element("RIGHT");
            _loop = new[] { _x, _y, _fade, _upFlash, _downFlash, _leftFlash, _rightFlash };
        }

        public override void StartIntro()
        {
            _moving = 0f;
            _pop.Play(0, 2, 400, 1);
            _ring.Play(0, 0, 400, 0, 700, 1, 1000, 0);
            _ringScale.Play(0, 0.5f, 400, 0.5f, 1000, 1.25f);
            PlayBlink(_blink);
            View.ShiftVertices("BUTTON", 0f, 0f, 0f, 0f);
            Apply(intro: true);
        }

        public override bool UpdateIntro(float ms)
        {
            _pop.Update(ms);
            _ring.Update(ms);
            _ringScale.Update(ms);
            _blink.Update(ms);
            Apply(intro: true);
            return _pop.Finished && _ring.Finished && _ringScale.Finished && _blink.Finished;
        }

        public override void StartLoop()
        {
            _x.Play(0, 0, 2000, 0, 6500, 0, 7500, -0.1f, 8000, -0.1f, 9000, 0.1f, 10000, 0.1f, 10500, 0);
            _y.Play(0, 0, 2000, 0, 3000, -0.2f, 3500, -0.2f, 4500, 0.2f, 5500, 0.2f, 6000, 0, 10500, 0);
            _fade.Play(0, 1, 5000, 1, 5500, 0, 6000, 0, 6500, 1, 9500, 1, 10000, 0, 10500, 0);
            _upFlash.Play(0, 1, 3000, 1, 3100, 0, 3250, 1, 3400, 0, 3500, 1, 10500, 1);
            _downFlash.Play(0, 1, 4500, 1, 4600, 0, 4750, 1, 4900, 0, 5000, 1, 10500, 1);
            _leftFlash.Play(0, 1, 7500, 1, 7600, 0, 7750, 1, 7950, 0, 8000, 1, 10500, 1);
            _rightFlash.Play(0, 1, 9000, 1, 9100, 0, 9250, 1, 9400, 0, 9500, 1, 10500, 1);
            Apply(intro: false);
        }

        public override bool UpdateLoop(float ms, in TutorialProgress progress)
        {
            var finished = true;
            foreach (var track in _loop)
            {
                track.Update(ms);
                finished &= track.Finished;
            }
            if (finished)
                foreach (var track in _loop) track.Restart();
            Apply(intro: false);
            // Moving time counts up only while he moves (it starts again from nothing when he stops).
            _moving = progress.Moving ? _moving + ms : 0f;
            return _moving > DoneMovingMs;
        }

        private void Apply(bool intro)
        {
            if (intro)
            {
                _button.Press(_pop.Value, _ring.Value, _ringScale.Value);
                if (_arrows != null) _arrows.Root.style.opacity = _blink.Value;
                return;
            }
            View.ShiftVertices("BUTTON", _x.Value, _x.Value, _y.Value, _y.Value);
            TutorialGestureView.Alpha(_button.Icon, _fade.Value);
            TutorialGestureView.Alpha(_button.Inner, _fade.Value);
            TutorialGestureView.Alpha(_up, _upFlash.Value);
            TutorialGestureView.Alpha(_down, _downFlash.Value);
            TutorialGestureView.Alpha(_left, _leftFlash.Value);
            TutorialGestureView.Alpha(_right, _rightFlash.Value);
        }
    }

    /// <summary>
    /// TUTORIAL_LOOK (onStartLookTutorial / onUpdateLookTutorial). The thumb button on the right pops in as the move
    /// one does, then wanders in a figure of eight (across sin(2t) x 0.12, down sin(t) x 0.3 of the screen, t the
    /// tutorial's time x 0.0004 per ms) until 5 s after the player first turns the view (Tweaks 0xf60).
    /// </summary>
    internal sealed class LookGesture : GestureAnim
    {
        private const float DoneLookingMs = 5000f;
        private const float Rate = 0.0004f, Across = 0.12f, Down = 0.3f;

        private readonly TutorialButton _button;
        private readonly TutorialTrack _pop = new(), _ring = new(), _ringScale = new();
        private float _time, _looking;

        public LookGesture(LayoutView view) : base(view) => _button = new TutorialButton(view.Child("BUTTON"));

        public override void StartIntro()
        {
            _time = 0f;
            _looking = 0f;
            _pop.Play(0, 2, 400, 1);
            _ring.Play(0, 0, 400, 0, 700, 1, 1000, 0);
            _ringScale.Play(0, 0.5f, 400, 0.5f, 1000, 1.25f);
            View.ShiftVertices("BUTTON", 0f, 0f, 0f, 0f);
            _button.Press(_pop.Value, _ring.Value, _ringScale.Value);
        }

        public override bool UpdateIntro(float ms)
        {
            _time += ms;
            _pop.Update(ms);
            _ring.Update(ms);
            _ringScale.Update(ms);
            _button.Press(_pop.Value, _ring.Value, _ringScale.Value);
            return _pop.Finished && _ring.Finished && _ringScale.Finished;
        }

        public override void StartLoop() { }

        public override bool UpdateLoop(float ms, in TutorialProgress progress)
        {
            _time += ms;
            var t = _time * Rate;
            var x = Mathf.Sin(t + t) * Across;
            var y = Mathf.Sin(t) * Down;
            View.ShiftVertices("BUTTON", x, x, y, y);
            if ((progress.Done & TutorialActions.Looked) != 0) _looking += ms;
            return _looking > DoneLookingMs;
        }
    }

    /// <summary>
    /// TUTORIAL_SHOOT (onStartShootTutorial, onStartShootTutorial2, addFireKeyframes, onUpdateShootTutorial). The
    /// button stays hidden through the opening, then taps (ICON and INNER jump to twice their size and shrink back in
    /// 400 ms while the ring flashes out) every 2.4 s on the right of the screen: tap to raise the weapon. Once the
    /// weapon is up, at the end of a round it changes to aiming: the thumb slides to four places in turn (2 s each)
    /// and taps at each. Lowering the weapon goes back to the single tap; firing ends it.
    /// </summary>
    internal sealed class ShootGesture : GestureAnim
    {
        private const float SlideMs = 2000f;

        private readonly TutorialButton _button;
        private readonly TutorialTrack _pop = new(), _ring = new(), _ringScale = new(), _x = new(), _y = new();
        private readonly TutorialTrack[] _all;
        private bool _raised;

        public ShootGesture(LayoutView view) : base(view)
        {
            _button = new TutorialButton(view.Child("BUTTON"));
            _all = new[] { _pop, _ring, _ringScale, _x, _y };
        }

        public override void StartIntro()
        {
            _button.Alpha(0f, 0f, 0f);
            PlayTap();
        }

        public override bool UpdateIntro(float ms) => true;

        public override void StartLoop() => Apply();

        public override bool UpdateLoop(float ms, in TutorialProgress progress)
        {
            var finished = true;
            foreach (var track in _all)
            {
                track.Update(ms);
                finished &= track.Finished;
            }
            Apply();
            if (finished)
                foreach (var track in _all) track.Restart();
            if ((progress.Done & TutorialActions.Fired) != 0) return true;
            if (progress.Aiming)
            {
                _raised = true;
                if (finished) PlaySlide();
            }
            else if (_raised) PlayTap();
            return false;
        }

        private void Apply()
        {
            _button.Press(_pop.Value, _ring.Value, _ringScale.Value);
            _button.Alpha(1f, 1f, _ring.Value);
            _button.Offset(_x.Value, _y.Value);
        }

        /// <summary>onStartShootTutorial: one tap where the thumb rests, then a pause to 2.4 s.</summary>
        private void PlayTap()
        {
            _raised = false;
            foreach (var track in _all) track.Clear();
            AddTap(0f, 0f, 0f);
            _pop.Key(2400, 1);
            foreach (var track in _all) track.Restart();
        }

        /// <summary>onStartShootTutorial2: slide and tap at four places.</summary>
        private void PlaySlide()
        {
            foreach (var track in _all) track.Clear();
            _x.Key(0, 0);
            _y.Key(0, 0);
            var t = 0f;
            Slide(ref t, 0.3f, -0.4f);
            Slide(ref t, -0.3f, -0.2f);
            Slide(ref t, 0.3f, 0.6f);
            Slide(ref t, -0.4f, 0.4f);
            foreach (var track in _all) track.Restart();
        }

        private void Slide(ref float t, float x, float y)
        {
            t += SlideMs;
            _x.Key(t, x);
            _y.Key(t, y);
            t = AddTap(t, x, y);
        }

        /// <summary>addFireKeyframes: one tap starting at <paramref name="t"/>, the thumb held at (x, y); returns its end.</summary>
        private float AddTap(float t, float x, float y)
        {
            _pop.Key(t, 1).Key(t + 1, 2).Key(t + 400, 1).Key(t + 1400, 1);
            _ring.Key(t, 0).Key(t + 400, 0).Key(t + 700, 1).Key(t + 1000, 0);
            _ringScale.Key(t, 0.5f).Key(t + 400, 0.5f).Key(t + 1000, 1.25f);
            _x.Key(t, x).Key(t + 1400, x);
            _y.Key(t, y).Key(t + 1400, y);
            return t + 1400;
        }
    }

    /// <summary>
    /// TUTORIAL_ROTATE (onStartRotateTutorial / onUpdateRotateTutorial). The phone picture's arrows blink in; then the
    /// phone tilts 30 degrees and back every 2.4 s, and after each tilt the plasma cutter icon on it turns between
    /// upright and on its side, until the player switches the alternate fire.
    /// </summary>
    internal sealed class RotateGesture : GestureAnim
    {
        private readonly LayoutView _main, _arrows;
        private readonly VisualElement _vertical, _horizontal;
        private readonly TutorialTrack _blink = new(), _tilt = new();
        private bool _upright;

        public RotateGesture(LayoutView view) : base(view)
        {
            _main = view.Child("MAIN_ROTATE");
            _arrows = _main?.Child("ARROWS");
            var crosshair = _main?.Child("CROSSHAIR");
            _vertical = crosshair?.Element("PLASMA_VERT");
            _horizontal = crosshair?.Element("PLASMA_HORIZ");
        }

        public override void StartIntro()
        {
            PlayBlink(_blink);
            _upright = true;
            TutorialGestureView.Rotate(_main?.Root, 0f);
            ShowIcon();
            if (_arrows != null) _arrows.Root.style.opacity = _blink.Value;
        }

        public override bool UpdateIntro(float ms)
        {
            _blink.Update(ms);
            if (_arrows != null) _arrows.Root.style.opacity = _blink.Value;
            return _blink.Finished;
        }

        public override void StartLoop() => _tilt.Play(0, 0, 1600, 0, 2000, 30, 2400, 0);

        public override bool UpdateLoop(float ms, in TutorialProgress progress)
        {
            _tilt.Update(ms);
            TutorialGestureView.Rotate(_main?.Root, _tilt.Value);
            if (_tilt.Finished)
            {
                _tilt.Restart();
                _upright = !_upright;
                ShowIcon();
            }
            return (progress.Done & TutorialActions.AltFired) != 0;
        }

        private void ShowIcon()
        {
            TutorialGestureView.Alpha(_vertical, _upright ? 1f : 0f);
            TutorialGestureView.Alpha(_horizontal, _upright ? 0f : 1f);
        }
    }

    /// <summary>
    /// TUTORIAL_QUICKTURN (onStartQuickTurnTutorial / onUpdateQuickTurnTutorial). Over the character, a double tap
    /// every 3.1 s: the button shows for 800 ms twice in a row, the ring flashing out in each, until the player turns
    /// round.
    /// </summary>
    internal sealed class QuickTurnGesture : GestureAnim
    {
        private readonly TutorialButton _button;
        private readonly TutorialTrack _show = new(), _ring = new(), _ringScale = new();

        public QuickTurnGesture(LayoutView view) : base(view) => _button = new TutorialButton(view.Child("BUTTON"));

        public override void StartIntro() => _button.Alpha(0f, 0f, 0f);
        public override bool UpdateIntro(float ms) => true;

        public override void StartLoop()
        {
            _show.Play(0, 0, 0, 0, 1, 1, 700, 1, 800, 0, 800, 0, 801, 1, 1500, 1, 1600, 0, 3100, 0);
            _ring.Play(0, 0, 400, 0, 550, 1, 700, 0, 800, 0, 800, 0, 1200, 0, 1350, 1, 1500, 0, 1600, 0, 3100, 0);
            _ringScale.Play(0, 0, 1, 0.5f, 400, 0.5f, 700, 1.25f, 800, 1.25f, 800, 0, 801, 0.5f, 1200, 0.5f, 1500, 1.25f,
                1600, 1.25f, 3100, 1.25f);
            Apply();
        }

        public override bool UpdateLoop(float ms, in TutorialProgress progress)
        {
            _show.Update(ms);
            _ring.Update(ms);
            _ringScale.Update(ms);
            Apply();
            if (_show.Finished && _ring.Finished && _ringScale.Finished)
            {
                _show.Restart();
                _ring.Restart();
                _ringScale.Restart();
            }
            return (progress.Done & TutorialActions.QuickTurned) != 0;
        }

        private void Apply()
        {
            _button.Alpha(_show.Value, _show.Value, _ring.Value);
            TutorialGestureView.Scale(_button.Outer, _ringScale.Value);
        }
    }

    /// <summary>
    /// TUTORIAL_STASIS and TUTORIAL_TELEKINESIS (onStart/onUpdateStasisTutorial, ...KinesisTutorial): the button's lit
    /// picture fades in and out over the unlit one every 2 s until the player uses it.
    /// </summary>
    internal sealed class PulseGesture : GestureAnim
    {
        private readonly VisualElement _on, _off;
        private readonly TutorialActions _until;
        private readonly TutorialTrack _pulse = new();

        public PulseGesture(LayoutView view, string on, string off, TutorialActions until) : base(view)
        {
            _on = view.Element(on);
            _off = view.Element(off);
            _until = until;
        }

        public override void StartIntro()
        {
            TutorialGestureView.Alpha(_on, 0f);
            TutorialGestureView.Alpha(_off, 1f);
        }

        public override bool UpdateIntro(float ms) => true;
        public override void StartLoop() => _pulse.Play(0, 0, 1000, 1, 2000, 0);

        public override bool UpdateLoop(float ms, in TutorialProgress progress)
        {
            _pulse.Update(ms);
            TutorialGestureView.Alpha(_on, _pulse.Value);
            TutorialGestureView.Alpha(_off, 1f - _pulse.Value);
            if (_pulse.Finished) _pulse.Restart();
            return (progress.Done & _until) != 0;
        }
    }

    /// <summary>
    /// TUTORIAL_SHAKE (onStartShakeTutorial / onUpdateShakeTutorial): the phone picture blinks in, then shakes from
    /// side to side (0.08 of the screen) every 3.5 s until the player jumps.
    /// </summary>
    internal sealed class ShakeGesture : GestureAnim
    {
        private readonly LayoutView _main;
        private readonly TutorialTrack _blink = new(), _shake = new();

        public ShakeGesture(LayoutView view) : base(view) => _main = view.Child("MAIN_SHAKE");

        public override void StartIntro()
        {
            PlayBlink(_blink);
            View.ShiftVertices("MAIN_SHAKE", 0f, 0f, 0f, 0f);
            if (_main != null) _main.Root.style.opacity = _blink.Value;
        }

        public override bool UpdateIntro(float ms)
        {
            _blink.Update(ms);
            if (_main != null) _main.Root.style.opacity = _blink.Value;
            return _blink.Finished;
        }

        public override void StartLoop() => _shake.Play(0, 0, 1000, -0.08f, 1500, 0.08f, 2000, -0.08f, 3000, 0.08f, 3500, 0);

        public override bool UpdateLoop(float ms, in TutorialProgress progress)
        {
            _shake.Update(ms);
            View.ShiftVertices("MAIN_SHAKE", _shake.Value, _shake.Value, 0f, 0f);
            if (_shake.Finished) _shake.Restart();
            return (progress.Done & TutorialActions.Jumped) != 0;
        }
    }

    /// <summary>
    /// TUTORIAL_LOCATOR and TUTORIAL_WEAPONSELECT (HUD_TUTORIAL_RIG; onStart/onUpdateLocatorTutorial,
    /// ...WeaponSelectTutorial): the lit RIG button pulses over the Hud's own every 2 s. Weapon select ends when the
    /// RIG opens (only the debug menu ever starts it). The locator tints its lit buttons green (#79FF79), fades the
    /// Hud's unlit RIG button out as its own fades in and hides the locator button; once the RIG is open it pulses
    /// the locator button the same way over the Hud's (back to the RIG button if it closes), and ends when the
    /// locator is used.
    /// </summary>
    internal sealed class RigGesture : GestureAnim
    {
        private static readonly Color Green = new Color32(0x79, 0xFF, 0x79, 0xFF);

        private readonly TouchRigView _rig;
        private readonly bool _locator;
        private readonly VisualElement _rigIcon, _rigCircle, _markerIcon, _markerCircle;
        private readonly TutorialTrack _pulse = new();

        public RigGesture(LayoutView view, TouchRigView rig, bool locator) : base(view)
        {
            _rig = rig;
            _locator = locator;
            var button = view.Child("BTN_RIG_ON");
            _rigIcon = button?.Element("ICON_ON");
            _rigCircle = button?.Element("CIRCLE_ON");
            _markerIcon = view.Element("ICON_ON");
            _markerCircle = view.Element("CIRCLE_ON");
        }

        public override void StartIntro()
        {
            var tint = _locator ? Green : Color.white;
            foreach (var element in new[] { _rigIcon, _rigCircle, _markerIcon, _markerCircle })
                if (element != null) element.style.unityBackgroundImageTintColor = tint;
            Show(0f, 0f);
        }

        public override bool UpdateIntro(float ms) => true;
        public override void StartLoop() => _pulse.Play(0, 0, 1000, 1, 2000, 0);

        public override bool UpdateLoop(float ms, in TutorialProgress progress)
        {
            _pulse.Update(ms);
            var marker = _locator && progress.RigOpen;
            Show(marker ? 0f : _pulse.Value, marker ? _pulse.Value : 0f);
            if (_locator)
            {
                if (marker) _rig?.SetTutorialDimming(1f, 1f - _pulse.Value, hideNoIcon: true);
                else _rig?.SetTutorialDimming(1f - _pulse.Value, 0f, hideNoIcon: true);
            }
            if (_pulse.Finished) _pulse.Restart();
            return _locator ? (progress.Done & TutorialActions.LocatorUsed) != 0 : progress.RigOpen;
        }

        public override void Stop()
        {
            if (_locator) _rig?.SetTutorialDimming(1f, 1f, hideNoIcon: false);
        }

        private void Show(float rig, float marker)
        {
            TutorialGestureView.Alpha(_rigIcon, rig);
            TutorialGestureView.Alpha(_rigCircle, rig);
            TutorialGestureView.Alpha(_markerIcon, marker);
            TutorialGestureView.Alpha(_markerCircle, marker);
        }
    }
}
