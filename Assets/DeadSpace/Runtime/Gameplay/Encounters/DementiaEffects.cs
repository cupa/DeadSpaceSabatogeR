using DeadSpace.Audio;
using DeadSpace.Animation;
using DeadSpace.Gameplay.Enemies;
using DeadSpace.Gameplay.Level;
using DeadSpace.World;
using UnityEngine;

namespace DeadSpace.Gameplay.Encounters
{
    /// <summary>
    /// The field-of-view hallucination (DementiaFov): "dementia_begin_fov" throws Isaac's view wide open while he runs,
    /// "dementia_end_fov" puts it back (GameObjectPlayable::setDementiaFOV).
    /// </summary>
    public sealed class DementiaFovScript : DementiaScript
    {
        public const string BeginType = "dementia_begin_fov";
        public const string EndType = "dementia_end_fov";

        public DementiaFovScript(ActorDefinition actor, LevelTriggers triggers, DementiaContext context) : base(actor, triggers, context) { }

        protected override void OnStart()
        {
            var camera = Context.Player != null ? Context.Player.ViewCamera : null;
            if (camera != null) camera.DementiaFov = EventType == BeginType;
            Finish();
        }

        public override void Update(float dt) { }
    }

    /// <summary>
    /// The fog hallucination (DementiaFog, objects of type dementia_fog): "enter" closes a black fog in from 1 m
    /// to 10 m around Isaac (GameWorld::setFogOverride, Tweaks 0x380 / 0x384) until "exit" (or its
    /// DeactivateDelay) lifts it.
    /// </summary>
    public sealed class DementiaFogScript : DementiaScript
    {
        public const string EnterType = "enter";
        public const string ExitType = "exit";
        private const float Near = 1f, Far = 10f;
        private float _left;

        public DementiaFogScript(ActorDefinition actor, LevelTriggers triggers, DementiaContext context) : base(actor, triggers, context) { }

        protected override void OnStart()
        {
            if (EventType == ExitType)
            {
                WorldFog.Clear();
                Finish();
                return;
            }
            WorldFog.Set(Near, Far, Color.black);
            _left = DeactivateDelayMs / 1000f;
            if (_left <= 0f) Finish();
        }

        public override void Update(float dt)
        {
            if ((_left -= dt) > 0f) return;
            WorldFog.Clear();
            Finish();
        }
    }

    /// <summary>
    /// A face over the screen (DementiaOverlay / FSDEOverlay): "dementia_overlay" shows dementia_face,
    /// "dementia_overlay2" dementia_face_02, fitted to the screen. It comes in to half strength at once, holds,
    /// and goes from 5 s (Tweaks 0xf18-0xf2c).
    /// </summary>
    public sealed class DementiaOverlayScript : DementiaScript
    {
        public const string Type = "dementia_overlay";
        public const string FirstFace = "dementia_faces/dementia_face.tif";
        public const string SecondFace = "dementia_faces/dementia_face_02.tif";
        private const float Strength = 0.5f, FadeRate = 5f, Hold = 5f;
        private float _time;

        public DementiaOverlayScript(ActorDefinition actor, LevelTriggers triggers, DementiaContext context) : base(actor, triggers, context) { }

        protected override void OnStart()
        {
            _time = 0f;
            ScreenEffects.Picture = EventType.EndsWith("2") ? SecondFace : FirstFace;
            ScreenEffects.PictureAlpha = 0f;
        }

        public override void Update(float dt)
        {
            _time += dt;
            var target = _time < Hold ? Strength : 0f;
            ScreenEffects.PictureAlpha = Mathf.MoveTowards(ScreenEffects.PictureAlpha, target, FadeRate * Strength * dt);
            if (_time < Hold || ScreenEffects.PictureAlpha > 0f) return;
            ScreenEffects.Picture = null;
            Finish();
        }
    }

    /// <summary>
    /// The phone dying (DementiaBattery / FSDELowBattery): the low-battery icon flashes for 7 s (Tweaks 0xec4), on
    /// and off every 200 ms (0xecc) with a beep each time, drawn additively; the game stops and the screen switches
    /// off like an old television, closing to a line and then a dot (2000 px/s, 0xedc / 0xee0) and holding black for
    /// a second (0xed0); then 2.5 s of static (0xed8) with its hiss, which stops with it, the script's triggers fire,
    /// and play goes on as if nothing happened.
    /// </summary>
    public sealed class DementiaBatteryScript : DementiaScript
    {
        public const string Type = "dementia_battery";
        public const string BatteryIcon = "hud/dementia_battery_01.tif";
        private const string StaticSound = "deadspace/horror/static_oneshot";
        private const string BeepSound = "deadspace/ui/fail";
        private const float IconSeconds = 7f, BlinkSeconds = 0.2f;
        // The original closes at 2000 px/s on a 320-high screen: a screen height in about 0.16 s.
        private const float CollapseRate = 6f, BlackSeconds = 1f, StaticSeconds = 2.5f;

        private enum Phase { Icon, Collapse, Black, Static }
        private Phase _phase;
        private float _time;
        private Vector2 _size;
        private int _beeps;
        private SoundHandle _static;

        /// <summary>The game is stopped (the phone is "off").</summary>
        public static bool Stopped { get; private set; }

        public DementiaBatteryScript(ActorDefinition actor, LevelTriggers triggers, DementiaContext context) : base(actor, triggers, context) { }

        protected override void OnStart()
        {
            _phase = Phase.Icon;
            _time = 0f;
            _beeps = 0;
        }

        // Runs on real time: the world stands still from the collapse on.
        public override void Update(float dt)
        {
            // Stopped by a menu (the pause menu while the icon flashes): wait for it, or the phone switched off and
            // back on behind the menu and set the game going again under it.
            if (!Stopped && Time.timeScale == 0f) return;
            dt = Time.unscaledDeltaTime;
            _time += dt;
            switch (_phase)
            {
                case Phase.Icon:
                    // FSDELowBattery state 0's countdown: 200 ms off, 200 ms on, a beep as each flash ends.
                    var on = Mathf.FloorToInt(_time / BlinkSeconds) % 2 == 1;
                    ScreenEffects.Icon = on ? BatteryIcon : null;
                    var flashes = Mathf.FloorToInt(_time / (BlinkSeconds * 2f));
                    if (flashes > _beeps)
                    {
                        _beeps = flashes;
                        Context.Sounds?.PlayUI(BeepSound);
                    }
                    if (_time < IconSeconds) return;
                    ScreenEffects.Icon = null;
                    // The phone is off: what the world was playing ends here rather than picking up again after the
                    // static, wherever the hallucination has put Isaac by then (a line gun mine went on charging).
                    Context.Sounds?.StopEffects();
                    Stop(true);
                    _size = Vector2.one;
                    Next(Phase.Collapse);
                    break;
                case Phase.Collapse:
                    // Height first, down to a line; then the line's width, down to a dot.
                    if (_size.y > 0.006f) _size.y = Mathf.Max(0.006f, _size.y - CollapseRate * dt);
                    else _size.x = Mathf.Max(0f, _size.x - CollapseRate * dt);
                    ScreenEffects.Collapse = _size;
                    if (_size.x > 0f) return;
                    Next(Phase.Black);
                    break;
                case Phase.Black:
                    ScreenEffects.Collapse = Vector2.zero;
                    if (_time < BlackSeconds) return;
                    ScreenEffects.Collapse = new Vector2(-1f, -1f);
                    ScreenEffects.Static = true;
                    // Its sound loops; state 3 stops it as the static ends.
                    _static = Context.Sounds?.PlayUI(StaticSound) ?? default;
                    Triggers?.Fire(TriggerKind.Other);
                    Next(Phase.Static);
                    break;
                case Phase.Static:
                    if (_time < StaticSeconds) return;
                    ScreenEffects.Static = false;
                    Context.Sounds?.Stop(_static);
                    Stop(false);
                    Finish();
                    break;
            }
        }

        private void Next(Phase phase)
        {
            _phase = phase;
            _time = 0f;
        }

        /// <summary>The level is going while the game is stopped: let it run again.</summary>
        public static void Release()
        {
            if (Stopped) Stop(false);
        }

        private static void Stop(bool stopped)
        {
            Stopped = stopped;
            Time.timeScale = stopped ? 0f : 1f;
            AudioListener.pause = stopped;
        }
    }

    /// <summary>
    /// Isaac sees himself as a slasher (DementiaIdentity, 02_mines_01). The screen goes black (250 ms), he wakes in a
    /// slasher's body, flickering between the two as the picture comes back (six swaps, each shorter), and walks
    /// about as the slasher, able to do nothing else, for the script's DeactivateDelay. Then black again, the same
    /// flicker back to Isaac, and he shakes it off (the script's AnimId). Its doors stay locked and its music
    /// plays meanwhile.
    /// </summary>
    public sealed class DementiaIdentityScript : DementiaScript
    {
        public const string Type = "dementia_identity";
        private const float FadeOut = 0.25f, HoldBlack = 1f, FadeIn = 0.45f;
        private const int Swaps = 6;

        private enum Phase { ToBlack, Black, Flicker, Slasher, ToBlackAgain, BlackAgain, FlickerBack, Done }
        private Phase _phase;
        private float _time, _swapAt;
        private int _swaps;
        private GameObject _puppet;
        private CharacterAnimator _puppetAnimator;
        private Renderer[] _isaac;

        public DementiaIdentityScript(ActorDefinition actor, LevelTriggers triggers, DementiaContext context) : base(actor, triggers, context) { }

        protected override void OnStart()
        {
            LockDoors(true);
            StartMusic();
            if (Context.Player != null) Context.Player.Frozen = true;
            Go(Phase.ToBlack);
        }

        public override void Update(float dt)
        {
            _time += dt;
            switch (_phase)
            {
                case Phase.ToBlack:
                case Phase.ToBlackAgain:
                    ScreenOverlay.Color = new Color(0f, 0f, 0f, Mathf.Clamp01(_time / FadeOut));
                    if (_time < FadeOut) return;
                    if (_phase == Phase.ToBlack) BuildPuppet();
                    Go(_phase == Phase.ToBlack ? Phase.Black : Phase.BlackAgain);
                    break;
                case Phase.Black:
                case Phase.BlackAgain:
                    ScreenOverlay.Color = Color.black;
                    SetSlasher(_phase == Phase.Black);
                    if (_time < HoldBlack) return;
                    _swaps = 0;
                    _swapAt = SwapSeconds(0);
                    Go(_phase == Phase.Black ? Phase.Flicker : Phase.FlickerBack);
                    break;
                case Phase.Flicker:
                case Phase.FlickerBack:
                    ScreenOverlay.Color = new Color(0f, 0f, 0f, 1f - Mathf.Clamp01(_time / FadeIn));
                    // DementiaIdentity::onFadeAnimFinished: the bodies swap six times, faster each time.
                    if (_swaps < Swaps && _time >= _swapAt)
                    {
                        _swaps++;
                        var slasher = (_swaps & 1) == 0;
                        SetSlasher(_phase == Phase.Flicker ? slasher : !slasher);
                        _swapAt += SwapSeconds(_swaps);
                    }
                    if (_swaps < Swaps || _time < FadeIn) return;
                    ScreenOverlay.Clear();
                    if (_phase == Phase.Flicker)
                    {
                        SetSlasher(true);
                        // Walking only.
                        if (Context.Player != null)
                        {
                            Context.Player.Frozen = false;
                            Context.Player.ActionsLocked = true;
                        }
                        Go(Phase.Slasher);
                    }
                    else End();
                    break;
                case Phase.Slasher:
                    Animate();
                    if (_time < DeactivateDelayMs / 1000f) return;
                    if (Context.Player != null) Context.Player.Frozen = true;
                    Go(Phase.ToBlackAgain);
                    break;
            }
        }

        // (6 - n) * 50 + 150 ms.
        private static float SwapSeconds(int n) => ((Swaps - n) * 50 + 150) / 1000f;

        private void Go(Phase phase)
        {
            _phase = phase;
            _time = 0f;
        }

        private void BuildPuppet()
        {
            if (_puppet != null || Context.Player == null || Context.Enemies == null) return;
            (_puppet, _puppetAnimator) = Context.Enemies.BuildSlasherPuppet(Context.Player.transform);
            var model = Context.Player.transform.Find("Model");
            _isaac = model != null ? model.GetComponentsInChildren<Renderer>() : new Renderer[0];
            _puppet.SetActive(false);
        }

        /// <summary>DementiaIdentity::setPlayerSlasher: one body or the other is drawn.</summary>
        private void SetSlasher(bool slasher)
        {
            if (_puppet == null) return;
            _puppet.SetActive(slasher);
            foreach (var r in _isaac)
                if (r != null) r.forceRenderingOff = slasher;
        }

        /// <summary>The slasher walks when Isaac does, forwards or backwards as he goes (DementiaIdentity::onUpdate).</summary>
        private void Animate()
        {
            if (_puppetAnimator == null || Context.Player == null) return;
            var player = Context.Player;
            if (!player.IsMoving)
            {
                _puppetAnimator.Play(SlasherRig.Clips.Idle, 0.2f);
                return;
            }
            var forwards = Vector3.Dot(player.Velocity, player.transform.forward) >= 0f;
            if (forwards) _puppetAnimator.Play(SlasherRig.Clips.Walk, 0.2f);
            else _puppetAnimator.PlayReversed(SlasherRig.Clips.Walk, 0.2f);
        }

        private void End()
        {
            SetSlasher(false);
            if (_puppet != null) Object.Destroy(_puppet);
            _puppet = null;
            if (Context.Player != null)
            {
                Context.Player.Frozen = false;
                Context.Player.ActionsLocked = false;
                if (!string.IsNullOrEmpty(AnimId)) Context.Player.TryPlayFullBody("AC_" + AnimId);
            }
            LockDoors(false);
            EndMusic();
            Go(Phase.Done);
            Finish();
        }
    }

    /// <summary>
    /// ScriptCullEnemies: when its name is broadcast, every necromorph still about is taken away (the fight behind
    /// Isaac ends with him leaving it).
    /// </summary>
    public sealed class CullEnemiesScript : ICheckpointState
    {
        public string CheckpointKey { get; }

        public string SaveState() => _done ? "done" : null;

        public void RestoreState(string state) => _done |= state == "done";
        public const string Type = "script_cullenemies";
        private readonly EnemySpawner _enemies;
        private bool _done;

        public string Name { get; }

        public CullEnemiesScript(ActorDefinition actor, EnemySpawner enemies)
        {
            actor.TryGetComponentData("DSScriptControllerComponent", out var script);
            Name = script["Name"].AsString();
            _enemies = enemies;
            CheckpointKey = CheckpointKeys.Of(actor.transform, "cull");
        }

        public void OnBroadcast(string name)
        {
            if (_done || !string.Equals(name, Name, System.StringComparison.OrdinalIgnoreCase)) return;
            _done = true;
            var culled = _enemies != null ? _enemies.CullAll() : 0;
            Debug.Log($"[Encounters] {Name} culled {culled} enemies");
        }
    }
}
