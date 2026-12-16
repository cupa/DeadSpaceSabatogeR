using DeadSpace.Animation;
using DeadSpace.Audio;
using DeadSpace.Gameplay.Enemies;
using DeadSpace.Input;
using UnityEngine;

namespace DeadSpace.Gameplay.Player
{
    /// <summary>Which enemy has hold of Isaac: each grapple plays out differently.</summary>
    public enum GrappleKind { Slasher, Lurker }

    /// <summary>What the HUD shows during a grapple (GameObjectPlayable::renderGrapple).</summary>
    public enum GrapplePrompt { None, Swipe, Tap }

    /// <summary>An enemy that can grab Isaac. Isaac's side tells it how the struggle goes.</summary>
    public interface IGrappler
    {
        Transform transform { get; }
        GrappleKind GrappleKind { get; }
        bool IsUber { get; }
        CharacterAnimator Animator { get; }

        /// <summary>Its lunge or leap onto Isaac has finished; the struggle can start.</summary>
        bool GrappleLeadInDone { get; }

        /// <summary>Where the swipe arrow goes: half way between its two swipe locators.</summary>
        Vector3 SwipePoint { get; }

        /// <summary>The swipe's direction on screen, radians from screen right, y down (getGrappleSwipeAngleRad).</summary>
        float SwipeAngle { get; }

        /// <summary>The struggle has begun (AI event 3): it takes its grip.</summary>
        void OnGrappleStruggle();

        /// <summary>Isaac won a round (AI event 4). A lurker hears this twice: pushed back, then killed.</summary>
        void OnGrappleWon();

        /// <summary>Isaac lost (AI event 5): its finishing move.</summary>
        void OnGrappleLost();

        /// <summary>The grapple is over for Isaac (endGrapple).</summary>
        void OnGrappleEnded();
    }

    /// <summary>
    /// Isaac's side of being grabbed (GameObjectPlayable::startGrapple / updateGrapple / stateTransitionGrapple /
    /// endGrapple). The original wants a swipe on the touch screen; here the Interact control does it directly
    /// (as GameObjectPlayable::emulateGrappleGestureEvent does), and the HUD still shows the swipe arrow or the tap
    /// prompt where the original drew them.
    /// <list type="bullet">
    /// <item>Slasher (states 0-3): Isaac turns to it as it grabs him (AC_MELEE_SLASHER_INTO_GRAPPLE on both), then
    /// struggles: both hold a pose blended from GRAPPLE_POSE_A towards POSE_B as the time runs out (2 s, 1 s for an
    /// uber; tweaks 0xb9c / 0xba0), shaken by four random oscillators. The swipe throws it off and cuts off its left
    /// arm (SUCCEED_LEFT_ARM); running out of time kills Isaac (FAIL_PLAYERDEATH).</item>
    /// <item>Lurker (states 4-9): it leaps onto him (INTO_GRAPPLE), then a tug of war: each tap pushes for 250 ms
    /// (200 ms against an uber; 0xbc0 / 0xbc4), otherwise it gains at the same rate; both scrub
    /// TOWARDS_SUCCESS / TOWARDS_FAILURE. Past 95% Isaac holds it off (SUCCESS_IDLE) and must swipe while the
    /// clip's "show_swipe" window is open to kill it (SUCCEED_LURKER_DEATH); below 5%, or missing the window,
    /// it kills him (FAIL_PLAYERDEATH).</item>
    /// </list>
    /// Throughout, the struggle drains 10 health a second (20 against an uber; 0xba4 / 0xba8, lurker 0xbc8 / 0xbcc).
    /// </summary>
    public sealed class PlayerGrapple : MonoBehaviour
    {
        private enum Phase
        {
            None = -1,
            SlasherGrab = 0, SlasherStruggle = 1, SlasherFail = 2, SlasherWin = 3,
            LurkerGrab = 4, LurkerTug = 5, LurkerFail = 6, LurkerHoldOff = 7, LurkerFailLate = 8, LurkerKill = 9,
        }

        private static class Clips
        {
            public const string SlasherInto = "AC_MELEE_SLASHER_INTO_GRAPPLE";
            public const string SlasherPoseA = "AC_MELEE_SLASHER_GRAPPLE_POSE_A";
            public const string SlasherPoseB = "AC_MELEE_SLASHER_GRAPPLE_POSE_B";
            public const string SlasherFail = "AC_MELEE_SLASHER_FAIL_PLAYERDEATH";
            public const string SlasherDead = "AC_MELEE_SLASHER_FAIL_PLAYERDEAD";
            public const string SlasherWin = "AC_MELEE_SLASHER_SUCCEED_LEFT_ARM";
            public const string LurkerInto = "AC_MELEE_LURKER_INTO_GRAPPLE";
            public const string LurkerTowardsSuccess = "AC_MELEE_LURKER_GRAPPLE_TOWARDS_SUCCESS";
            public const string LurkerTowardsFailure = "AC_MELEE_LURKER_GRAPPLE_TOWARDS_FAILURE";
            public const string LurkerHoldOff = "AC_MELEE_LURKER_GRAPPLE_SUCCESS_IDLE";
            public const string LurkerFail = "AC_MELEE_LURKER_FAIL_PLAYERDEATH";
            public const string LurkerDead = "AC_MELEE_LURKER_FAIL_PLAYERDEAD";
            public const string LurkerKill = "AC_MELEE_LURKER_SUCCEED_LURKER_DEATH";
            /// <summary>The window in SUCCESS_IDLE in which the killing swipe counts.</summary>
            public const string SwipeWindow = "show_swipe";
        }

        private static class Sounds
        {
            public const string Grabbed = "deadspace/player/damage/normal";
            public const string Struggle = "deadspace/player/attack/struggle";
            public const string Swipe = "deadspace/ui/swipe";
        }

        // Tuning (Tweaks 0xb9c-0xbcc).
        private const float SlasherStruggleMs = 2000f, UberSlasherStruggleMs = 1000f;
        private const float DrainPerSecond = 10f, UberDrainPerSecond = 20f;
        private const float TapPushMs = 250f, UberTapPushMs = 200f;
        // The tug's outcome thresholds (updateGrapple literals 0x1a7fac / 0x1a7fb0).
        private const float TugWon = 0.95f, TugLost = 0.05f;
        private const float TurnSpeed = 540f;

        // The struggle pose's shake: four oscillators of random period, weights 0.1, 0.075, 0.05625, 0.0421875.
        private static readonly Vector2[] NoisePeriodMs = { new(500, 2000), new(250, 1000), new(125, 500), new(62, 250) };
        private static readonly float[] NoiseAmplitude = { 0.1f, 0.075f, 0.05625f, 0.0421875f };
        private readonly float[] _noiseTime = new float[4];
        private readonly float[] _noisePeriod = new float[4];

        private GameInput _input;
        private CharacterAnimator _animator;
        private PlayerHealth _health;
        private SoundPlayer _sounds;
        private IGrappler _enemy;
        private Phase _phase = Phase.None;

        // GameObjectPlayable::stateTransitionGrapple: a grab cuts the view over 250 ms to a camera on Isaac's model,
        // CameraController mode 4 (locator_camera_position_melee_slasher) for a slasher, mode 5
        // (locator_camera_position_knockback) for a lurker; it goes back behind him over 500 ms when it ends.
        private const string SlasherCamera = "locator_camera_position_melee_slasher";
        private const string LurkerCamera = "locator_camera_position_knockback";
        private const float CameraInSeconds = 0.25f, CameraOutSeconds = 0.5f;
        private bool _cameraMoved;
        private float _phaseMs;
        private float _speedBeforeLeadIn;
        private float _tugMs;
        private float _pushMs;

        public bool IsActive => _phase != Phase.None;
        public IGrappler Enemy => _enemy;

        /// <summary>The HUD prompt the struggle wants now.</summary>
        public GrapplePrompt Prompt { get; private set; }

        /// <summary>Raised when a grapple starts and ends (for the HUD and other prompts).</summary>
        public event System.Action<bool> ActiveChanged;

        /// <summary>Isaac won a lurker's tug of war (stateTransitionGrapple 7, which counts in Survival's combo).</summary>
        public event System.Action TugOfWarWon;

        public void Initialize(GameInput input, CharacterAnimator animator, PlayerHealth health, SoundPlayer sounds)
        {
            _input = input;
            _animator = animator;
            _health = health;
            _sounds = sounds;
            _sounds?.Preload(Sounds.Grabbed);
            _sounds?.Preload(SlasherRig.Sounds.Grab);
            _sounds?.Preload(LurkerRig.Sounds.Grapple);
        }

        /// <summary>
        /// <paramref name="enemy"/> wants to grab Isaac (GameObjectPlayable::startGrapple). Only one grapple at a
        /// time (EnemyManager's grapple slot), and not while Isaac is busy or dead.
        /// </summary>
        public bool TryStart(IGrappler enemy, bool playerFree, float leadInSeconds)
        {
            if (IsActive || enemy == null || _health == null || _health.IsDead || !playerFree) return false;
            _enemy = enemy;
            _sounds?.PlayAttached(Sounds.Grabbed, transform);
            var slasher = enemy.GrappleKind == GrappleKind.Slasher;
            var clip = slasher ? Clips.SlasherInto : Clips.LurkerInto;
            Go(slasher ? Phase.SlasherGrab : Phase.LurkerGrab);
            _animator.StopUpperBody(0.05f);
            _animator.Play(clip, 0.1f, restart: true);
            // Match Isaac's clip to the attacker's lead-in (GameObjectPlayable::startGrapple).
            // The play-dead Slasher attack is shorter than the standing grab.
            _speedBeforeLeadIn = _animator.Speed;
            var clipSeconds = Length(clip) / 1000f;
            if (clipSeconds > 0f && leadInSeconds > 0f) _animator.Speed = clipSeconds / leadInSeconds;
            CameraTo(slasher ? SlasherCamera : LurkerCamera);
            ActiveChanged?.Invoke(true);
            return true;
        }

        private void CameraTo(string locator)
        {
            var view = GetComponent<PlayerController>()?.ViewCamera;
            var anchor = Find(transform, locator);
            if (view == null || anchor == null) return;
            view.BlendTo(anchor, CameraInSeconds);
            _cameraMoved = true;
        }

        private static Transform Find(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform child in root)
            {
                var found = Find(child, name);
                if (found != null) return found;
            }
            return null;
        }

        private void Update()
        {
            if (!IsActive) return;
            if (_enemy == null || (_enemy as Object) == null)
            {
                End(killed: false);
                return;
            }
            var dt = Time.deltaTime;
            var dtMs = dt * 1000f;
            _phaseMs += dtMs;
            var pressed = _input != null && _input.InteractPressed;
            Prompt = GrapplePrompt.None;

            switch (_phase)
            {
                case Phase.SlasherGrab:
                case Phase.LurkerGrab:
                    // Turn to the enemy while it gets hold; the struggle (and its prompt) starts as its grab
                    // finishes (AI event 3), whether or not the turn is quite done.
                    FaceEnemy(dt);
                    if (_enemy.GrappleLeadInDone)
                    {
                        if (_phase == Phase.SlasherGrab) StartSlasherStruggle();
                        else StartTug();
                    }
                    break;

                case Phase.SlasherStruggle:
                    UpdateSlasherStruggle(dtMs, pressed);
                    break;

                case Phase.LurkerTug:
                    UpdateTug(dtMs, pressed);
                    break;

                case Phase.LurkerHoldOff:
                    Drain(dt);
                    var window = _animator.IsInWindow(Clips.SwipeWindow);
                    if (window) Prompt = GrapplePrompt.Swipe;
                    if (window && pressed)
                    {
                        _sounds?.Play(Sounds.Swipe, transform.position);
                        Go(Phase.LurkerKill);
                        _animator.Play(Clips.LurkerKill, 0.1f, restart: true);
                        _enemy.OnGrappleWon();
                    }
                    else if (_animator.IsFinished) Fail(Phase.LurkerFailLate);
                    break;

                case Phase.SlasherFail:
                case Phase.LurkerFail:
                case Phase.LurkerFailLate:
                    if (_animator.IsFinished) End(killed: true);
                    break;

                case Phase.SlasherWin:
                case Phase.LurkerKill:
                    if (_animator.IsFinished) End(killed: false);
                    break;
            }
        }

        private void StartSlasherStruggle()
        {
            Go(Phase.SlasherStruggle);
            for (var i = 0; i < _noisePeriod.Length; i++) _noisePeriod[i] = 0f;
            _enemy.OnGrappleStruggle();
            UpdateSlasherStruggle(0f, pressed: false);
        }

        /// <summary>stateTransitionGrapple 1 / updateGrapple 1.</summary>
        private void UpdateSlasherStruggle(float dtMs, bool pressed)
        {
            Prompt = GrapplePrompt.Swipe;
            var limit = _enemy.IsUber ? UberSlasherStruggleMs : SlasherStruggleMs;
            if (pressed)
            {
                _sounds?.Play(Sounds.Swipe, transform.position);
                Go(Phase.SlasherWin);
                _sounds?.PlayAttached(Sounds.Struggle, transform);
                _animator.Play(Clips.SlasherWin, 0.1f, restart: true);
                _enemy.OnGrappleWon();
                return;
            }
            if (_phaseMs > limit)
            {
                Fail(Phase.SlasherFail);
                return;
            }
            var weight = Mathf.Clamp01(_phaseMs / limit + Noise(dtMs));
            _animator.PoseBlend(Clips.SlasherPoseA, Clips.SlasherPoseB, weight);
            _enemy.Animator?.PoseBlend(Clips.SlasherPoseA, Clips.SlasherPoseB, weight);
            Drain(dtMs / 1000f);
        }

        private void StartTug()
        {
            Go(Phase.LurkerTug);
            _tugMs = -1f;
            _pushMs = 0f;
            _enemy.OnGrappleStruggle();
            UpdateTug(0f, pressed: false);
        }

        /// <summary>updateGrapple 5: the tug of war, both bodies scrubbed through the same clip.</summary>
        private void UpdateTug(float dtMs, bool pressed)
        {
            Prompt = GrapplePrompt.Tap;
            var success = Length(Clips.LurkerTowardsSuccess);
            var failure = Length(Clips.LurkerTowardsFailure);
            if (_tugMs < 0f) _tugMs = failure;
            if (pressed) _pushMs = _enemy.IsUber ? UberTapPushMs : TapPushMs;
            if (_pushMs > 0f)
            {
                _pushMs -= dtMs;
                _tugMs += dtMs;
            }
            else _tugMs -= dtMs;

            var total = success + failure;
            var progress = total > 0f ? _tugMs / total : 0.5f;
            if (progress > TugWon)
            {
                Go(Phase.LurkerHoldOff);
                _animator.Play(Clips.LurkerHoldOff, 0.1f, restart: true);
                TugOfWarWon?.Invoke();
                _enemy.OnGrappleWon();
                return;
            }
            if (progress < TugLost)
            {
                Fail(Phase.LurkerFail);
                return;
            }
            var at = total * progress;
            var clip = at > failure ? Clips.LurkerTowardsSuccess : Clips.LurkerTowardsFailure;
            var seconds = (at > failure ? at - failure : failure - at) / 1000f;
            _animator.Scrub(clip, seconds);
            _enemy.Animator?.Scrub(clip, seconds);
            Drain(dtMs / 1000f);
        }

        private void Fail(Phase phase)
        {
            Go(phase);
            _animator.Play(_enemy.GrappleKind == GrappleKind.Slasher ? Clips.SlasherFail : Clips.LurkerFail, 0.1f, restart: true);
            _enemy.OnGrappleLost();
        }

        private void Drain(float seconds)
        {
            _health.Drain((_enemy.IsUber ? UberDrainPerSecond : DrainPerSecond) * seconds);
            // Bled out mid-struggle: the enemy finishes him.
            if (_health.IsDead && _phase is Phase.SlasherStruggle or Phase.LurkerTug or Phase.LurkerHoldOff)
                Fail(_phase == Phase.SlasherStruggle ? Phase.SlasherFail : Phase.LurkerFail);
        }

        /// <summary>endGrapple: a lost struggle kills Isaac once the enemy's finishing move has played.</summary>
        private void End(bool killed)
        {
            var enemy = _enemy;
            if (killed)
            {
                // endGrapple selects the matching corpse clip and keeps the grapple camera.
                _animator.Play(enemy.GrappleKind == GrappleKind.Slasher ? Clips.SlasherDead : Clips.LurkerDead,
                    0f, restart: true);
                _health.Kill();
            }
            Go(Phase.None);
            _enemy = null;
            Prompt = GrapplePrompt.None;
            // Killed, the view stays on the finishing move.
            if (_cameraMoved && !killed) GetComponent<PlayerController>()?.ViewCamera?.BlendTo(null, CameraOutSeconds);
            _cameraMoved = false;
            if (enemy != null && (enemy as Object) != null) enemy.OnGrappleEnded();
            ActiveChanged?.Invoke(false);
        }

        /// <summary>The enemy let go of its own accord (it was killed or removed mid-grapple).</summary>
        public void Release(IGrappler enemy)
        {
            // Once the struggle is decided, Isaac's own clip plays out (and a finishing move still kills him).
            if (!IsActive || enemy != _enemy) return;
            if (_phase is Phase.SlasherGrab or Phase.SlasherStruggle or Phase.LurkerGrab or Phase.LurkerTug or Phase.LurkerHoldOff)
                End(killed: false);
        }

        private void Go(Phase phase)
        {
            if (_phase is Phase.SlasherGrab or Phase.LurkerGrab) _animator.Speed = _speedBeforeLeadIn;
            _phase = phase;
            _phaseMs = 0f;
        }

        private bool FaceEnemy(float dt)
        {
            // About Isaac's own up: on a tilted floor or a zero-G wall a world-up goal is never reached, and the
            // prompt would wait on it.
            var up = transform.up;
            var to = Vector3.ProjectOnPlane(_enemy.transform.position - transform.position, up);
            if (to.sqrMagnitude < 1e-4f) return true;
            var goal = Quaternion.LookRotation(to, up);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, goal, TurnSpeed * dt);
            return Quaternion.Angle(transform.rotation, goal) < 2f;
        }

        /// <summary>Four ping-pong oscillators, each restarted with a random period when it runs out.</summary>
        private float Noise(float dtMs)
        {
            var sum = 0f;
            for (var i = 0; i < _noiseTime.Length; i++)
            {
                _noiseTime[i] += dtMs;
                if (_noisePeriod[i] <= 0f || _noiseTime[i] >= _noisePeriod[i])
                {
                    _noisePeriod[i] = Random.Range(NoisePeriodMs[i].x, NoisePeriodMs[i].y);
                    _noiseTime[i] = 0f;
                }
                sum += Mathf.Sin(Mathf.PI * _noiseTime[i] / _noisePeriod[i]) * NoiseAmplitude[i];
            }
            return sum;
        }

        private float Length(string clip)
        {
            var index = _animator.Set.IndexOf(clip);
            return index >= 0 ? _animator.Set.LengthOf(index) * 1000f : 0f;
        }
    }
}
