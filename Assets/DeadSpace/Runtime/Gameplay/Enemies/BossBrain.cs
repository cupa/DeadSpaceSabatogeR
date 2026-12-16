using System.Linq;
using System;
using System.Collections;
using System.Collections.Generic;
using DeadSpace.Animation;
using DeadSpace.Audio;
using DeadSpace.Gameplay.Combat;
using DeadSpace.Gameplay.Level;
using DeadSpace.Gameplay.Player;
using DeadSpace.Import;
using UnityEngine;
using Random = UnityEngine.Random;

namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>
    /// The final boss (GameObjectBoss and its ai::ActionBoss* moves). It sleeps until the level sends "boss", then
    /// fights in four phases, each opening with its own cutscene and saving a checkpoint (setPhase):
    /// <list type="number">
    /// <item>Tongue sweeps and needle volleys, then the slam: its wind-up is slowed to give Isaac time to shoot
    /// out the four neck weak points, which stuns it and opens the torso for 15 s. Destroying it ends the phase.</item>
    /// <item>The same, with stabs and waves of enemies it calls up; the stun opens the two shoulder tethers for
    /// 10 s, and losing both ends the phase.</item>
    /// <item>Acid spit and tongue lashes. Shooting off a spitting arm uncovers the reactor's control panel for
    /// 5 s; using it starts the drill.</item>
    /// <item>The drill has the final weak point out for 15 s. Destroying it wins (CINEMATIC_SUCCESS and the
    /// credits); running out of time loses (CINEMATIC_FAILURE).</item>
    /// </list>
    /// It turns its torso after Isaac where its clips say to (yaw_trackplayer windows, 45°/s), and its tongue
    /// hurts what it sweeps through while a clip's attack window is open (updateHit).
    /// </summary>
    public sealed class BossBrain : MonoBehaviour, ICheckpointState
    {
        private enum Move { None, Anim, Idle, Sweep, Needles, Slam, Stab, Spit, Lash, Spawn, Panel, Finale }

        // How the tongue hurts in each of its attack windows (GameObjectBoss::onUpdate's window kinds 1-5).
        private static readonly (string Window, float Damage)[] TongueWindows =
        {
            ("tongue_slam", BossRig.Tuning.SlamDamage),
            ("tongue_sweep_left", BossRig.Tuning.SweepDamage),
            ("tongue_sweep_right", BossRig.Tuning.SweepDamage),
            ("tongue_stab", BossRig.Tuning.StabDamage),
            ("tongue_attack", BossRig.Tuning.LashDamage),
        };
        // The knockdown each window's blow gives (its knock flag 4 / 8 / 0x10 → stateTransitionKnockDown 0 / 1 / 2).
        private static readonly int[] TongueKnock = { 0, 1, 2, 0, 0 };
        private const float PlayerRadius = 0.45f;
        private const float ChestHeight = 1.1f;
        // In phase 3 Isaac's melee lands on a spitting arm he stands at (Tweaks range, here 3.5 m).
        private const float ArmMeleeRange = 3.5f;

        private CharacterAnimator _animator;
        private BossBody _body;
        private ModelInstance _model;
        private IReadOnlyList<string> _submeshes;
        private PlayerController _player;
        private PlayerHealth _health;
        private SoundPlayer _sounds;
        private BossReactor _reactor;
        private Transform _torsoYaw, _needleYaw;
        private Transform[] _tongue;
        private Transform _cutsceneCamera, _deathCamera, _isaacSnap;
        private Func<bool> _wavesActive;
        private Action _nextWave;
        private Action<string> _broadcast;
        private Action<string, Vector3, Vector3, float> _fire;

        private int _phase;
        private Move _move;
        private int _step;
        private float _timer;
        private int _count;
        private bool _flag;
        private int _pattern;
        private float _idleSeconds;
        private string _clip;
        private bool _clipEnded;
        private float _yaw, _yawTarget;
        private bool _counterYaw;
        private int _window = -1;
        private bool _windowHit;
        private bool _cutscene;
        private bool _wasInvulnerable;
        private bool _finaleCamera;
        private bool _panelUsed;
        private bool _ending;

        /// <summary>A phase began (the original saves a checkpoint there).</summary>
        public event Action<int> PhaseStarted;

        /// <summary>A cutscene took the camera (true) or gave it back (false): the HUD goes away meanwhile.</summary>
        public event Action<bool> CutsceneChanged;

        /// <summary>
        /// The ending reached its credits (Isaac's "credits" trigger, LayerGameWorld::fadeToCredits). Whoever rolls
        /// them calls <see cref="FinishAfterCredits"/> when they are done; with no one to roll them the game is won
        /// there and then.
        /// </summary>
        public event Action CreditsDue;

        /// <summary>The final weak point fell and the ending, credits and all, is over.</summary>
        public event Action Won;

        /// <summary>Phase 4 ran out: the failure ending is over and Isaac is dead.</summary>
        public event Action Lost;

        /// <summary>Takes Isaac's helmet off for the ending (switch_to_carrie_head in his clip).</summary>
        public Action<PlayerController> HeadSwap { get; set; }

        public bool IsActive => _phase > 0;
        public int Phase => _phase;

        public string CheckpointKey => "boss";

        public string SaveState() => _phase > 0 ? _phase.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;

        /// <summary>Back at a checkpoint: the phase it had reached starts over (GameObjectBoss::initPostCheckpoint).</summary>
        public void RestoreState(string state)
        {
            if (!int.TryParse(state, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var phase)) return;
            _phase = Mathf.Clamp(phase, 1, 4);
            RestartPhase();
        }

        public void Initialize(CharacterAnimator animator, BossBody body, ModelInstance model, IReadOnlyList<string> submeshes,
            PlayerController player, SoundPlayer sounds, BossReactor reactor, Func<bool> wavesActive, Action nextWave,
            Action<string> broadcast, Action<string, Vector3, Vector3, float> fire)
        {
            _animator = animator;
            _body = body;
            _model = model;
            _submeshes = submeshes;
            _player = player;
            _health = player != null ? player.Health : null;
            _sounds = sounds;
            _reactor = reactor;
            _wavesActive = wavesActive;
            _nextWave = nextWave;
            _broadcast = broadcast;
            _fire = fire;
            _torsoYaw = InsertYawNode(model.Find(BossRig.TorsoController));
            _needleYaw = InsertYawNode(model.Find(BossRig.NeedleArmController));
            _tongue = Array.ConvertAll(BossRig.Tongue, model.Find);
            _cutsceneCamera = model.Find(BossRig.CutsceneCamera);
            _deathCamera = model.Find(BossRig.DeathCamera);
            _isaacSnap = model.Find(BossRig.IsaacSnap);
            for (var suit = 1; suit <= 4; suit++) ShowNode(string.Format(BossRig.HelmetFormat, suit), false);
            _animator.Triggered += OnTrigger;
            _body.Destroyed += OnZoneDestroyed;
            _body.Damaged += OnZoneDamaged;
            _body.RedirectMelee = RedirectMelee;
            if (_reactor != null) _reactor.Used += OnPanelUsed;
            // Asleep in the pose it rises from.
            _animator.Scrub(BossRig.Clips.Intro, 0f, 0f);
            _body.Enable(false, AllZones);
        }

        /// <summary>The level sent "boss" (GameObjectBoss::onTrigger): the fight starts.</summary>
        public void Activate()
        {
            if (_phase > 0) return;
            _phase = 1;
            RestartPhase();
        }

        private static readonly BossZone[] AllZones = (BossZone[])Enum.GetValues(typeof(BossZone));
        private static readonly BossZone[] Necks = { BossZone.Neck1, BossZone.Neck2, BossZone.Neck3, BossZone.Neck4 };
        private static readonly BossZone[] Tethers = { BossZone.ShoulderLeft, BossZone.ShoulderRight };
        private static readonly BossZone[] Arms = { BossZone.ArmLeft, BossZone.ArmRight };

        /// <summary>
        /// Sets the body up for the phase and plays its opening (GameObjectBoss::restartPhase, then the phase's
        /// startIntroToPhaseN).
        /// </summary>
        private void RestartPhase()
        {
            _body.Enable(false, AllZones);
            _body.Restore(Necks);
            if (_phase < 2) _body.Restore(BossZone.Torso);
            else _body.Remove(BossZone.Torso);
            SetTethersShown(_phase < 4);
            if (_phase < 3) _body.Restore(Tethers);
            else _body.Remove(Tethers);
            _body.Restore(Arms);
            _body.Restore(BossZone.Final);
            _body.Enable(_phase == 3, Arms);
            _body.Enable(_phase == 4, BossZone.Final);
            _reactor?.ResetPanel();
            if (_phase >= 3) _reactor?.Activate();
            _panelUsed = false;
            StartPhase();
        }

        private void StartPhase()
        {
            PhaseStarted?.Invoke(_phase);
            switch (_phase)
            {
                case 1:
                    PlayAnim(BossRig.Clips.Intro);
                    break;
                case 2:
                    PlayAnim(BossRig.Clips.ToPhase2);
                    break;
                case 3:
                    _sounds?.Play2D(BossRig.Sounds.PanelBlocked);
                    PlayAnim(BossRig.Clips.ToPhase3);
                    break;
                case 4:
                    _sounds?.Play(BossRig.Sounds.Drill, transform.position);
                    PlayAnim(BossRig.Clips.ToPhase4);
                    break;
            }
        }

        /// <summary>A phase was won: on to the next (ai::ActionDecideBoss::resume).</summary>
        private void AdvancePhase()
        {
            if (_phase >= 4) return;
            _phase++;
            _broadcast?.Invoke("phase" + _phase);
            _body.Enable(_phase == 3, Arms);
            _body.Enable(_phase == 4, BossZone.Final);
            StartPhase();
        }

        private void Update()
        {
            if (_phase == 0) return;
            var dt = Time.deltaTime;
            if (_clip != null && !_clipEnded && _animator.CurrentClip == _clip && _animator.IsFinished)
            {
                _clipEnded = true;
                OnClipEnd();
            }
            UpdateMove(dt);
            UpdateYaw(dt);
            UpdateTongue();
            UpdateFieldOfView();
        }

        // ---- a clip's "fov:from:to" window sets the camera's field of view (ai::ActionBoss::onAnimWindow*) ----

        private const string FovWindow = "fov:";
        private bool _fovSet;

        private void UpdateFieldOfView()
        {
            var camera = _player != null ? _player.ViewCamera : null;
            if (camera == null) return;
            float? fov = null;
            var clip = _animator.Set.IndexOf(_animator.CurrentClip);
            var definition = clip >= 0 ? _animator.Set.DefinitionOf(clip) : null;
            var time = _animator.ClipTime;
            if (definition != null)
                foreach (var window in definition.Windows)
                {
                    if (!window.Id.StartsWith(FovWindow, StringComparison.Ordinal) || !window.Contains(time)) continue;
                    var values = window.Id.Substring(FovWindow.Length).Split(':');
                    if (values.Length == 0 || !float.TryParse(values[0], System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out var from)) continue;
                    var to = values.Length > 1 && float.TryParse(values[1], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var end) ? end : from;
                    var length = window.End - window.Start;
                    fov = Mathf.Lerp(from, to, length > 0f ? (time - window.Start) / length : 1f);
                }
            if (fov == null && !_fovSet) return;
            camera.FieldOfViewOverride = fov;
            _fovSet = fov != null;
        }

        // ---- moves ----

        private void Begin(Move move)
        {
            _move = move;
            _step = 0;
            _timer = 0f;
            _count = 0;
            _flag = false;
            switch (move)
            {
                case Move.Sweep:
                    Say(BossRig.Sounds.Roar);
                    Play(Random.value > 0.5f ? BossRig.Clips.SweepLeft : BossRig.Clips.SweepRight);
                    break;
                case Move.Needles:
                    Play(BossRig.Clips.ToNeedles);
                    break;
                case Move.Slam:
                    Say(BossRig.Sounds.Inhale);
                    SlamStep(0);
                    break;
                case Move.Stab:
                    Say(BossRig.Sounds.Roar);
                    Play(BossRig.Clips.ToStab);
                    break;
                case Move.Spit:
                    Play(BossRig.Clips.ToSpit);
                    break;
                case Move.Lash:
                    Play(BossRig.Clips.TongueAttack);
                    break;
                case Move.Spawn:
                    Say(BossRig.Sounds.Roar);
                    Play(BossRig.Clips.SpawnEnemies);
                    break;
                case Move.Panel:
                    _sounds?.Play2D(BossRig.Sounds.PanelUnblocked);
                    Play(BossRig.Clips.ToPanel);
                    break;
            }
        }

        private void PlayAnim(string clip)
        {
            Begin(Move.Anim);
            Play(clip);
        }

        private void StartIdle(float seconds)
        {
            Begin(Move.Idle);
            _idleSeconds = seconds;
            Say(BossRig.Sounds.Idle);
            var clip = string.Format(BossRig.Clips.IdleFormat, _phase);
            if (_animator.CurrentClip != clip) Play(clip, 0.2f);
        }

        private void Play(string clip, float fade = 0f, float speed = 1f)
        {
            _clip = clip;
            _clipEnded = false;
            _animator.Speed = speed;
            _animator.Play(clip, fade, restart: true);
        }

        private string PhaseClip(string format) => string.Format(format, _phase);

        private void UpdateMove(float dt)
        {
            _timer += dt;
            switch (_move)
            {
                case Move.Idle:
                    if (_timer >= _idleSeconds) End(false);
                    break;
                case Move.Needles:
                    if (_step == 1 && _timer >= (_phase == 1 ? BossRig.Tuning.NeedleGapPhase1 : BossRig.Tuning.NeedleGapPhase2))
                    {
                        if (_count < BossRig.Tuning.NeedleVolleys) NeedleStep(2);
                        else NeedleStep(3);
                    }
                    break;
                case Move.Stab:
                    if (_step == 1 && _timer >= BossRig.Tuning.StabGap)
                    {
                        if (_count < BossRig.Tuning.Stabs) RepeatStep(2, BossRig.Clips.StabAttack);
                        else RepeatStep(3, BossRig.Clips.FromStab);
                    }
                    break;
                case Move.Spit:
                    if (_step == 1 && _timer >= BossRig.Tuning.SpitGap)
                    {
                        if (_count < BossRig.Tuning.Spits) RepeatStep(2, BossRig.Clips.SpitAttack);
                        else RepeatStep(3, BossRig.Clips.FromSpit);
                    }
                    break;
                case Move.Slam:
                    if (_step == 4 && _timer >= (_phase == 1 ? BossRig.Tuning.ExposedPhase1 : BossRig.Tuning.ExposedPhase2))
                        SlamStep(5);
                    break;
                case Move.Panel:
                    if (_step == 1 && _timer >= BossRig.Tuning.PanelOpen) PanelStep(2);
                    break;
            }
        }

        private void OnClipEnd()
        {
            switch (_move)
            {
                case Move.Anim:
                case Move.Sweep:
                case Move.Lash:
                case Move.Spawn:
                    End(false);
                    break;
                case Move.Needles:
                    if (_step == 0 || _step == 2) NeedleStep(1);
                    else if (_step == 3) End(false);
                    break;
                case Move.Stab:
                    if (_step == 0 || _step == 2) RepeatStep(1, BossRig.Clips.StabIdle);
                    else if (_step == 3) End(false);
                    break;
                case Move.Spit:
                    if (_step == 0 || _step == 2) RepeatStep(1, BossRig.Clips.SpitIdle);
                    else if (_step == 3) End(false);
                    break;
                case Move.Slam:
                    switch (_step)
                    {
                        case 0: SlamStep(_flag ? 2 : 1); break;
                        case 3: SlamStep(4); break;
                        case 1: case 2: case 5: case 6: case 7: End(false); break;
                    }
                    break;
                case Move.Panel:
                    if (_step == 0) PanelStep(1);
                    else if (_step == 2) End(false);
                    break;
                case Move.Finale:
                    Play(_flag ? BossRig.Clips.SuccessLoop : BossRig.Clips.FailureLoop);
                    break;
            }
        }

        private void NeedleStep(int step)
        {
            _step = step;
            _timer = 0f;
            switch (step)
            {
                case 1: Play(BossRig.Clips.NeedleIdle); break;
                case 2: _count++; Play(BossRig.Clips.NeedleAttack); break;
                case 3: Play(BossRig.Clips.FromNeedles); break;
            }
        }

        private void RepeatStep(int step, string clip)
        {
            _step = step;
            _timer = 0f;
            if (step == 2) _count++;
            Play(clip);
        }

        /// <summary>The slam (ai::ActionBossAttackSlam::stateTransition).</summary>
        private void SlamStep(int step)
        {
            if (_step == 0 && step != 0) _body.Enable(false, Necks);
            if (_step == 4 && step != 4)
            {
                if (_phase == 1) _body.Enable(false, BossZone.Torso);
                else _body.Enable(false, Tethers);
            }
            _step = step;
            _timer = 0f;
            switch (step)
            {
                case 0:
                    _body.Enable(true, Necks);
                    Play(BossRig.Clips.SlamWindup, 0.2f, _phase == 2 ? BossRig.Tuning.WindupSpeedPhase2 : BossRig.Tuning.WindupSpeedPhase1);
                    break;
                case 1:
                    Play(BossRig.Clips.SlamAttack);
                    break;
                case 2:
                    Play(BossRig.Clips.SlamRecover);
                    break;
                case 3:
                    Play(PhaseClip(BossRig.Clips.SlamDamageFormat));
                    break;
                case 4:
                    _body.Restore(Necks);
                    Say(BossRig.Sounds.Stun);
                    if (_phase == 1) _body.Enable(true, BossZone.Torso);
                    else _body.Enable(true, Tethers);
                    Play(PhaseClip(BossRig.Clips.ExposedFormat));
                    break;
                case 5:
                    Play(PhaseClip(BossRig.Clips.UnexposeFormat));
                    break;
                case 6:
                    Play(PhaseClip(BossRig.Clips.LeftDestroyedFormat));
                    break;
                case 7:
                    Play(PhaseClip(BossRig.Clips.RightDestroyedFormat));
                    break;
            }
        }

        /// <summary>The reactor panel uncovered (ai::ActionBossExposePanel::stateTransition).</summary>
        private void PanelStep(int step)
        {
            _step = step;
            _timer = 0f;
            if (step == 1) Play(BossRig.Clips.PanelIdle);
            else if (step == 2)
            {
                _sounds?.Play2D(BossRig.Sounds.PanelReblocked);
                _body.Restore(Arms);
                Play(BossRig.Clips.FromPanel);
            }
        }

        /// <summary>A move finished; <paramref name="advance"/> when it won the phase (Transition type 4).</summary>
        private void End(bool advance)
        {
            var finished = _move;
            _move = Move.None;
            _animator.Speed = 1f;
            if (advance)
            {
                AdvancePhase();
                return;
            }
            switch (_phase)
            {
                case 1: ResumePhase1(finished); break;
                case 2: ResumePhase2(finished); break;
                case 3: ResumePhase3(finished); break;
                case 4: ResumePhase4(finished); break;
            }
        }

        // ai::ActionPhase1Boss::resume: tongue sweep, needles, slam, a rest, and round again.
        private void ResumePhase1(Move finished)
        {
            switch (finished)
            {
                case Move.Anim: StartIdle(BossRig.Tuning.IntroIdle); break;
                case Move.Idle: Begin(Move.Sweep); break;
                case Move.Sweep: Begin(Move.Needles); break;
                case Move.Needles: Begin(Move.Slam); break;
                default: StartIdle(BossRig.Tuning.Idle[0]); break;
            }
        }

        // ai::ActionPhase2Boss::resume: enemies called up while none are about, stabs, sweeps or needles, then the
        // slam; with a tether gone the order changes at random.
        private void ResumePhase2(Move finished)
        {
            if (finished == Move.Anim)
            {
                StartIdle(BossRig.Tuning.IntroIdle);
                return;
            }
            if (finished == Move.Slam) _pattern = TetherMissing ? Random.Range(0, 3) : 0;
            var waves = _wavesActive != null && _wavesActive();
            switch (finished)
            {
                case Move.Idle:
                case Move.Spawn:
                    if (!waves) Begin(Move.Spawn);
                    else Begin(_pattern == 1 ? Move.Sweep : Move.Stab);
                    break;
                case Move.Stab:
                    Begin(_pattern == 2 ? Move.Sweep : Move.Needles);
                    break;
                case Move.Sweep:
                    Begin(_pattern == 1 ? Move.Needles : Move.Slam);
                    break;
                case Move.Needles:
                    Begin(Move.Slam);
                    break;
                default:
                    StartIdle(BossRig.Tuning.Idle[1]);
                    break;
            }
        }

        // ai::ActionPhase3Boss::resume: acid spit, a tongue lash, a rest.
        private void ResumePhase3(Move finished)
        {
            switch (finished)
            {
                case Move.Anim: StartIdle(BossRig.Tuning.IntroIdle); break;
                case Move.Idle: Begin(Move.Spit); break;
                case Move.Spit: Begin(Move.Lash); break;
                default: StartIdle(BossRig.Tuning.Idle[2]); break;
            }
        }

        // ai::ActionPhase4Boss::resume: after the drill, 15 s to destroy the final weak point.
        private void ResumePhase4(Move finished)
        {
            if (_ending) return;
            if (finished == Move.Anim) StartIdle(BossRig.Tuning.FinalWindow);
            else StartFinale(false);
        }

        private bool TetherMissing => !_body.IsPresent(BossZone.ShoulderLeft) || !_body.IsPresent(BossZone.ShoulderRight);

        // ---- damage ----

        private void OnZoneDamaged(BossZone zone, float amount)
        {
            if (_body.IsPresent(zone)) Say(BossRig.Sounds.Pain);
        }

        // GameObject::playSound(…, 1): the boss's cries, growls and attack sounds share its one sound slot; a new
        // one stops the last before it starts, so a cry on a hit takes the voice of whatever the boss was saying
        // instead of being dropped when the effect voices are full.
        private SoundHandle _voice;

        private void Say(string sound)
        {
            if (_sounds == null) return;
            _sounds.Stop(_voice);
            _voice = _sounds.Play(sound, transform.position);
        }

        private void OnZoneDestroyed(BossZone zone)
        {
            switch (_move)
            {
                // ai::ActionBossAttackSlam::onDamageInterrupt
                case Move.Slam when _step == 0:
                    if (_body.IsPresent(BossZone.Neck1) || _body.IsPresent(BossZone.Neck2) ||
                        _body.IsPresent(BossZone.Neck3) || _body.IsPresent(BossZone.Neck4)) return;
                    _sounds?.Play(BossRig.Sounds.Explode, transform.position);
                    _flag = true;
                    SlamStep(3);
                    return;
                case Move.Slam when _step == 4:
                    _sounds?.Play(BossRig.Sounds.Explode, transform.position);
                    if (_phase == 1)
                    {
                        _body.Enable(false, BossZone.Torso);
                        End(true);
                        return;
                    }
                    if (_body.IsPresent(BossZone.ShoulderLeft) || _body.IsPresent(BossZone.ShoulderRight))
                    {
                        Say(BossRig.Sounds.Scream);
                        _broadcast?.Invoke("phase2b");
                        SlamStep(zone == BossZone.ShoulderLeft ? 6 : 7);
                        return;
                    }
                    _body.Enable(false, Tethers);
                    End(true);
                    return;
            }
            // ai::ActionBoss::onDamageInterrupt: a spitting arm off in phase 3 uncovers the panel; the final weak
            // point in phase 4 wins.
            if (_phase == 3 && (zone == BossZone.ArmLeft || zone == BossZone.ArmRight) && _move != Move.Panel)
            {
                _animator.Speed = 1f;
                Begin(Move.Panel);
                return;
            }
            if (_phase == 4 && zone == BossZone.Final && !_ending)
            {
                _sounds?.Play(BossRig.Sounds.Explode, transform.position);
                StartFinale(true);
            }
        }

        /// <summary>Phase 3: a saw swing or stomp at a spitting arm Isaac faces lands on it.</summary>
        private BossZone? RedirectMelee(HitInfo hit)
        {
            if (_phase != 3 || _player == null) return null;
            foreach (var arm in Arms)
            {
                var at = _body.PositionOf(arm);
                if (at == null || !_body.IsPresent(arm)) continue;
                if (Vector3.Distance(at.Value, _player.transform.position) <= ArmMeleeRange) return arm;
            }
            return null;
        }

        private void OnPanelUsed()
        {
            // ai::ActionBossExposePanel::onEvent takes the panel's event in any of its states: the panel is open
            // from the uncovering clip's panel_enable (0.08 s in) until the covering clip's panel_disable.
            if (_phase != 3 || _move != Move.Panel || _panelUsed) return;
            _panelUsed = true;
            End(true);
        }

        // ---- clip triggers (ai::ActionBoss::onAnimTrigger and the moves' own) ----

        private void OnTrigger(string id)
        {
            // Asleep, held at the start of its intro: GameObjectBoss::onUpdate does nothing until "boss" has
            // activated it, so the intro's camera_boss_snap at 0 s must not take the camera at the chapter's start.
            if (_phase == 0) return;
            switch (id)
            {
                case "activate_spawns": _nextWave?.Invoke(); break;
                case "break_tethers": SetTethersShown(false); break;
                case "camera_boss_snap": CameraToBoss(0f); break;
                case "camera_boss_interp": CameraToBoss(BossRig.Tuning.CameraBlend); break;
                case "camera_player_snap": CameraToPlayer(0f); break;
                case "camera_player_interp": CameraToPlayer(BossRig.Tuning.CameraBlend); break;
                case "panel_clearplayer": _reactor?.ClearPlayer(); break;
                case "panel_activate": _reactor?.Activate(); break;
                case "panel_enable": _reactor?.Enable(); break;
                case "panel_disable": _reactor?.Disable(); break;
                case "turn_on_helmet": ShowHelmet(); break;
                case "sfx_slam": Say(BossRig.Sounds.Slam); break;
                case "sfx_scream": Say(BossRig.Sounds.Scream); break;
                case "sfx_stab": Say(BossRig.Sounds.Stab); break;
                case "sfx_spit": Say(BossRig.Sounds.Spit); break;
                case "fire_needles":
                    FireFrom(BossRig.SpitterRight, BossRig.NeedleFile, BossRig.Tuning.NeedleDamage);
                    FireFrom(BossRig.SpitterLeft, BossRig.NeedleFile, BossRig.Tuning.NeedleDamage);
                    Say(BossRig.Sounds.Spit);
                    break;
                case "fire_acid":
                    FireFrom(BossRig.Mouth, BossRig.SpikeballFile, BossRig.Tuning.SpikeballDamage);
                    break;
            }
        }

        private void FireFrom(string node, string file, float damage)
        {
            var from = _model.Find(node);
            if (from == null || _player == null || _fire == null) return;
            _fire(file, from.position, _player.transform.position + Vector3.up * ChestHeight, damage);
        }

        // ---- the torso following Isaac (updateYawTrackPlayer / applyYaw) ----

        /// <summary>
        /// A node between <paramref name="controller"/> and its children carrying the turn, so the clips' own
        /// pose of the controller is left as it is (m3g's setTransform on top of the animated orientation).
        /// </summary>
        private static Transform InsertYawNode(Transform controller)
        {
            if (controller == null) return null;
            var yaw = new GameObject(controller.name + "_yaw").transform;
            yaw.SetParent(controller, worldPositionStays: false);
            var children = new List<Transform>();
            foreach (Transform child in controller) if (child != yaw) children.Add(child);
            foreach (var child in children) child.SetParent(yaw, worldPositionStays: false);
            return yaw;
        }

        private void UpdateYaw(float dt)
        {
            if (_torsoYaw == null) return;
            if (_animator.IsInWindow("yaw_trackplayer") || _animator.IsInWindow("yaw_trackplayer_counter"))
            {
                _counterYaw = _animator.IsInWindow("yaw_trackplayer_counter");
                _yawTarget = AngleToPlayer();
            }
            else if (_animator.IsInWindow("yaw_revert") || _animator.IsInWindow("yaw_revert_counter"))
            {
                _counterYaw = _animator.IsInWindow("yaw_revert_counter");
                _yawTarget = 0f;
            }
            _yaw = Mathf.MoveTowards(_yaw, _yawTarget, BossRig.Tuning.YawSpeed * dt);
            var turn = Quaternion.AngleAxis(_yaw, Vector3.up);
            _torsoYaw.localRotation = turn;
            // GameObjectBoss::applyYaw: the torso turns by the yaw; in a counter window the arm controller under it
            // turns back by as much (vnmul), so the spitting arms hold where the clip puts them (the one on the
            // panel stays on it); otherwise it is left alone and turns with the torso.
            if (_needleYaw != null) _needleYaw.localRotation = _counterYaw ? Quaternion.Inverse(turn) : Quaternion.identity;
        }

        /// <summary>Isaac's bearing from the torso, in the torso controller's own frame (degrees about its up).</summary>
        private float AngleToPlayer()
        {
            if (_player == null) return _yawTarget;
            var controller = _torsoYaw.parent;
            var local = controller.InverseTransformDirection(_player.transform.position - controller.position);
            var rest = controller.InverseTransformDirection(transform.forward);
            local.y = rest.y = 0f;
            if (local.sqrMagnitude < 1e-4f || rest.sqrMagnitude < 1e-4f) return _yawTarget;
            return Vector3.SignedAngle(rest, local, Vector3.up);
        }

        // ---- the tongue's blows (GameObjectBoss::updateHit) ----

        private void UpdateTongue()
        {
            var window = -1;
            for (var i = 0; i < TongueWindows.Length; i++)
                if (_animator.IsInWindow(TongueWindows[i].Window)) window = i;
            if (window != _window)
            {
                _window = window;
                _windowHit = false;
            }
            if (window < 0 || _windowHit || _health == null || _health.IsDead || _tongue == null) return;
            var chest = _player.transform.position + Vector3.up * ChestHeight;
            for (var i = 0; i + 1 < _tongue.Length; i++)
            {
                if (_tongue[i] == null || _tongue[i + 1] == null) continue;
                var a = _tongue[i].position;
                var b = _tongue[i + 1].position;
                var reach = BossRig.TongueRadius + PlayerRadius;
                if (DistanceToSegment(chest, a, b) > reach && DistanceToSegment(_player.transform.position + Vector3.up * 0.3f, a, b) > reach)
                    continue;
                _windowHit = true;
                var direction = (chest - transform.position);
                direction.y = 0f;
                direction = direction.sqrMagnitude > 1e-4f ? direction.normalized : -transform.forward;
                _health.TakeHit(new HitInfo(TongueWindows[window].Damage, chest, -direction, direction, null, Vector3.zero));
                // Every blow is a knock (HitEvent::initKnock): flag 4 for the slam, stab and lash, 8 and 0x10 for
                // the left and right sweeps, which knock him down sideways (knockdown states 1 and 2).
                if (!_health.IsDead) _player.GetComponent<PlayerKnockdown>()?.KnockedByBoss(transform.position, TongueKnock[window]);
                return;
            }
        }

        private static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            var ab = b - a;
            var t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            return Vector3.Distance(p, a + ab * t);
        }

        // ---- cutscenes (GameObjectBoss::stateTransitionCamera) ----

        private void CameraToBoss(float seconds)
        {
            var anchor = _finaleCamera ? _deathCamera : _cutsceneCamera;
            if (anchor == null || _player == null) return;
            SetCutscene(true);
            _player.ViewCamera?.BlendTo(anchor, seconds);
        }

        private void CameraToPlayer(float seconds)
        {
            if (_player == null) return;
            _player.ViewCamera?.BlendTo(null, seconds);
            _player.ViewCamera?.SnapBehindTarget();
            SetCutscene(false);
        }

        private void SetCutscene(bool on)
        {
            if (_cutscene == on || _player == null) return;
            _cutscene = on;
            _player.Frozen = on;
            if (_health != null)
            {
                if (on) _wasInvulnerable = _health.Invulnerable;
                _health.Invulnerable = on || _wasInvulnerable;
            }
            CutsceneChanged?.Invoke(on);
        }

        // ---- the ending (ai::ActionBoss::startFinale*) ----

        /// <summary>
        /// The ending plays on an empty platform: every other necromorph, alive or dead, and every severed limb is
        /// taken away as it begins.
        /// </summary>
        private static void ClearTheArena()
        {
            foreach (var body in NecromorphBody.All.ToArray())
                if (body != null) Destroy(body.gameObject);
            foreach (var limb in FindObjectsByType<SeveredLimb>())
                if (limb != null) Destroy(limb.gameObject);
        }

        private void StartFinale(bool success)
        {
            if (_ending) return;
            _ending = true;
            _body.Enable(false, AllZones);
            ClearTheArena();
            Begin(Move.Finale);
            _flag = success;
            if (success)
            {
                _sounds?.StopMusic();
                _sounds?.Play2D(BossRig.Sounds.Win);
            }
            else _sounds?.Play(BossRig.Sounds.Lose, transform.position);

            _finaleCamera = true;
            CameraToBoss(0f);
            if (_health != null) _health.Invulnerable = true;
            if (_player != null && _isaacSnap != null)
            {
                // He stands on the locator facing along it (the original's half turn there undoes its model's own,
                // which the port's model already has).
                var forward = Vector3.ProjectOnPlane(_isaacSnap.forward, Vector3.up);
                _player.Teleport(_isaacSnap.position, forward.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(forward) : (Quaternion?)null);
                CameraToBoss(0f);
                var isaac = _player.GetComponentInChildren<CharacterAnimator>();
                if (isaac != null)
                {
                    isaac.Triggered -= OnIsaacTrigger;
                    isaac.Triggered += OnIsaacTrigger;
                }
                _player.TryPlayFullBody(success ? BossRig.IsaacClips.Success : BossRig.IsaacClips.Failure);
            }
            Play(success ? BossRig.Clips.Success : BossRig.Clips.Failure);
        }

        /// <summary>Isaac's ending clip (GameObjectPlayable::onAnimTrigger).</summary>
        private void OnIsaacTrigger(string id)
        {
            switch (id)
            {
                case "switch_to_carrie_head":
                    HeadSwap?.Invoke(_player);
                    break;
                case "credits_karrie":
                    _sounds?.Play2D(BossRig.Sounds.CreditsKarrie);
                    break;
                case "credits":
                    if (CreditsDue != null) CreditsDue.Invoke();
                    else Won?.Invoke();
                    break;
                case "endlevel":
                    if (_flag) break;
                    // GameObjectPlayable::onAnimTrigger "endlevel" just ends the level: Isaac, eaten, has no death
                    // of his own to play, and the death screen fades in over what is left of him.
                    if (_player != null) _player.DeathAlreadyShown = true;
                    if (_health != null)
                    {
                        _health.Invulnerable = false;
                        _health.Kill();
                    }
                    Lost?.Invoke();
                    break;
            }
        }

        /// <summary>
        /// After the credits (GameObjectPlayable::returnFromCredits): Isaac is gone from the scene and the last line
        /// (credits_tyler) plays where he stood; once it has finished, or after ten seconds at most, the level ends
        /// (onUpdate in state 0x1f, GameWorld::endLevel) and the game is won.
        /// </summary>
        public IEnumerator FinishAfterCredits()
        {
            if (_player != null)
                foreach (var renderer in _player.GetComponentsInChildren<Renderer>(includeInactive: true)) renderer.enabled = false;
            var line = _sounds != null && _player != null ? _sounds.Play(BossRig.Sounds.CreditsTyler, _player.transform.position) : default;
            for (var t = 0f; t < AfterCreditsMaxSeconds; t += Time.deltaTime)
            {
                if (_sounds == null || !_sounds.IsPlaying(line)) break;
                yield return null;
            }
            Won?.Invoke();
        }

        private const float AfterCreditsMaxSeconds = 10f;

        /// <summary>Isaac's own helmet in the boss's hand for the ending (GameObjectBoss::showHelmet).</summary>
        private void ShowHelmet()
        {
            var suit = _player != null && _player.Outfit != null ? Mathf.Clamp(_player.Outfit.Suit, 1, 4) : 1;
            for (var i = 1; i <= 4; i++) ShowNode(string.Format(BossRig.HelmetFormat, i), i == suit);
        }

        private void ShowNode(string name, bool shown)
        {
            var node = _model.Find(name);
            if (node != null) node.gameObject.SetActive(shown);
        }

        private void SetTethersShown(bool shown)
        {
            _body.SetSubmeshVisible(BossRig.TetherLeft, _submeshes, shown);
            _body.SetSubmeshVisible(BossRig.TetherRight, _submeshes, shown);
        }
    }
}
