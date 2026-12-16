using System;
using System.Collections.Generic;
using DeadSpace.Audio;
using DeadSpace.Gameplay.Enemies;
using DeadSpace.Gameplay.Level;
using DeadSpace.Gameplay.Player;
using DeadSpace.World;
using UnityEngine;

namespace DeadSpace.Gameplay.Encounters
{
    /// <summary>What the hallucination scripts act on.</summary>
    public sealed class DementiaContext
    {
        public SoundPlayer Sounds;
        public PlayerController Player;
        public EnemySpawner Enemies;
        public DementiaNodes Nodes;
        public LevelTeams Teams;
    }

    /// <summary>
    /// A hallucination script (a DSScriptControllerComponent whose EventType starts "dementia_"). Like every
    /// Script it starts once, when its name is broadcast; its member doors are what it locks.
    /// </summary>
    public abstract class DementiaScript : ICheckpointState
    {
        public string CheckpointKey { get; }

        /// <summary>Only a finished one is kept: one cut short by the checkpoint plays again when it is next set off.</summary>
        public string SaveState() => IsDone ? "done" : null;

        public void RestoreState(string state)
        {
            if (state != "done") return;
            IsStarted = true;
            IsDone = true;
            Context.Teams?.Leave(_team, _actor);
        }
        private const string Prefix = "dementia_";

        private readonly List<Door> _doors = new();
        private readonly ActorDefinition _actor;
        private readonly string _team;
        private bool _musicOn;

        protected readonly DementiaContext Context;
        protected readonly LevelTriggers Triggers;
        protected readonly string MusicCue;
        protected readonly string AnimId;
        protected readonly float DeactivateDelayMs;

        public string Name { get; }
        public string EventType { get; }
        public bool IsStarted { get; private set; }
        public bool IsDone { get; private set; }
        public Transform Transform => _actor.transform;

        /// <summary>Whether this script controller is a hallucination this class handles (the fog's are "enter" / "exit").</summary>
        public static bool Handles(string eventType) => eventType != null &&
            (eventType.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) || eventType == DementiaFogScript.EnterType || eventType == DementiaFogScript.ExitType);

        /// <summary>The script for <paramref name="actor"/>'s event type, or null for kinds not built yet.</summary>
        public static DementiaScript Create(ActorDefinition actor, LevelTriggers triggers, DementiaContext context)
        {
            actor.TryGetComponentData("DSScriptControllerComponent", out var script);
            var eventType = script["EventType"].AsString();
            if (eventType.StartsWith(DementiaBloodroom.Type, StringComparison.OrdinalIgnoreCase))
                return new DementiaBloodroom(actor, triggers, context);
            if (eventType.StartsWith(DementiaDoppelganger.Type, StringComparison.OrdinalIgnoreCase))
                return new DementiaDoppelganger(actor, triggers, context);
            if (eventType.StartsWith(DementiaAmbush.Type, StringComparison.OrdinalIgnoreCase))
                return new DementiaAmbush(actor, triggers, context);
            if (eventType is DementiaFovScript.BeginType or DementiaFovScript.EndType)
                return new DementiaFovScript(actor, triggers, context);
            if (eventType is DementiaFogScript.EnterType or DementiaFogScript.ExitType)
                return new DementiaFogScript(actor, triggers, context);
            if (eventType.StartsWith(DementiaOverlayScript.Type, StringComparison.OrdinalIgnoreCase))
                return new DementiaOverlayScript(actor, triggers, context);
            if (eventType == DementiaBatteryScript.Type) return new DementiaBatteryScript(actor, triggers, context);
            if (eventType == DementiaIdentityScript.Type) return new DementiaIdentityScript(actor, triggers, context);
            return null;
        }

        protected DementiaScript(ActorDefinition actor, LevelTriggers triggers, DementiaContext context)
        {
            _actor = actor;
            CheckpointKey = CheckpointKeys.Of(actor.transform, "dementia");
            Triggers = triggers;
            Context = context;
            actor.TryGetComponentData("DSScriptControllerComponent", out var script);
            Name = script["Name"].AsString();
            EventType = script["EventType"].AsString();
            DeactivateDelayMs = script["DeactivateDelay"].AsInt();
            MusicCue = script["MusicCue"].AsString();
            AnimId = script["AnimId"].AsString();
            _team = actor.TryGetComponentData("DSTeamComponent", out var team) ? team["Name"].AsString() : string.Empty;
        }

        public void AddDoor(Door door) => _doors.Add(door);

        public void OnBroadcast(string name)
        {
            if (IsStarted || !string.Equals(name, Name, StringComparison.OrdinalIgnoreCase)) return;
            IsStarted = true;
            Debug.Log($"[Dementia] {Name} ({EventType}) started");
            OnStart();
        }

        public abstract void Update(float dt);

        protected abstract void OnStart();

        /// <summary>Script::lockDoors: member doors are held shut (true) or released (false).</summary>
        protected void LockDoors(bool locked)
        {
            foreach (var door in _doors) door.SetLockdown(locked);
        }

        protected void StartMusic()
        {
            if (string.IsNullOrEmpty(MusicCue) || Context.Sounds == null) return;
            Context.Sounds.StartOverrideMusic(MusicCue);
            _musicOn = true;
        }

        protected void EndMusic()
        {
            if (_musicOn) Context.Sounds?.EndOverrideMusic();
            _musicOn = false;
        }

        /// <summary>The script is spent (setActorRecordDestroyed): it never runs again and leaves its team.</summary>
        protected void Finish()
        {
            IsDone = true;
            Context.Teams?.Leave(_team, _actor);
            Debug.Log($"[Dementia] {Name} finished");
        }

        /// <summary>A colour animation over a time (Script::startTintAnim / startFadeAnim with AnimTimer).</summary>
        protected struct ColorAnim
        {
            private Color _from, _to;
            private float _duration, _time;
            private bool _smooth;

            public bool Running { get; private set; }

            public void Start(float durationMs, Color from, Color to, bool smooth = false)
            {
                _from = from;
                _to = to;
                _duration = Mathf.Max(0f, durationMs / 1000f);
                _smooth = smooth;
                _time = 0f;
                Running = true;
            }

            /// <summary>Advances the animation; returns its colour and whether it just ended.</summary>
            public Color Step(float dt, out bool ended)
            {
                ended = false;
                if (!Running) return _to;
                _time += dt;
                var t = _duration > 0f ? Mathf.Clamp01(_time / _duration) : 1f;
                if (t >= 1f)
                {
                    Running = false;
                    ended = true;
                }
                return Color.Lerp(_from, _to, _smooth ? Mathf.SmoothStep(0f, 1f, t) : t);
            }
        }

        protected static Color Argb(uint argb) =>
            new Color32((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, (byte)(argb >> 24));
    }

    /// <summary>
    /// The blood room (DementiaBloodroom): the world fades to black, the hallucination props appear (or vanish, for
    /// the "_inv" kind), the world comes back in a dull grey (#A0A0A0), holds for DeactivateDelay, fades to black
    /// again, the props go back, the world returns to normal and Isaac shakes it off (the script's AnimId). Doors
    /// that are members stay locked and the script's music plays until then. Steps: 250 ms to black, 250 ms
    /// black, 500 ms to grey, DeactivateDelay, 250 ms to black, 250 ms black, 500 ms back.
    /// "_turnon" / "_turnoff" kinds switch the props and stop at the grey.
    /// </summary>
    public sealed class DementiaBloodroom : DementiaScript
    {
        public const string Type = "dementia_bloodroom";

        private enum Mode { Normal, Inverse, TurnOn, TurnOff }

        private static readonly Color Normal = Color.white;
        private static readonly Color Black = Color.black;
        private static readonly Color Grey = Argb(0xffa0a0a0);

        private readonly Mode _mode;
        private ColorAnim _tint;
        private int _state;

        public DementiaBloodroom(ActorDefinition actor, LevelTriggers triggers, DementiaContext context) : base(actor, triggers, context)
        {
            _mode = EventType.ToLowerInvariant() switch
            {
                "dementia_bloodroom_inv" => Mode.Inverse,
                "dementia_bloodroom_turnon" => Mode.TurnOn,
                "dementia_bloodroom_turnoff" => Mode.TurnOff,
                _ => Mode.Normal,
            };
            // The inverse and turn-off kinds start with the props showing.
            if (_mode is Mode.Inverse or Mode.TurnOff) context.Nodes?.Show(true);
        }

        protected override void OnStart() => Go(1);

        public override void Update(float dt)
        {
            if (_state == 0 || !_tint.Running) return;
            WorldTint.Set(_tint.Step(dt, out var ended));
            if (ended) Go(_state + 1);
        }

        private void Go(int state)
        {
            _state = state;
            var flipsOff = _mode is Mode.Inverse or Mode.TurnOff;
            switch (state)
            {
                case 1:
                    StartMusic();
                    LockDoors(true);
                    _tint.Start(250, Normal, Black);
                    break;
                case 2:
                    Context.Nodes?.Show(!flipsOff);
                    _tint.Start(250, Black, Black);
                    break;
                case 3:
                    _tint.Start(500, Black, Grey);
                    break;
                case 4:
                    if (_mode is Mode.TurnOn or Mode.TurnOff)
                    {
                        Go(8);
                        return;
                    }
                    _tint.Start(DeactivateDelayMs, Grey, Grey);
                    break;
                case 5:
                    _tint.Start(250, Grey, Black);
                    break;
                case 6:
                    Context.Nodes?.Show(flipsOff);
                    _tint.Start(250, Black, Black);
                    break;
                case 7:
                    _tint.Start(500, Black, Normal);
                    break;
                case 8:
                    if (_mode is Mode.Normal or Mode.Inverse) WorldTint.Clear();
                    if (!string.IsNullOrEmpty(AnimId)) Context.Player?.TryPlayFullBody("AC_" + AnimId);
                    LockDoors(false);
                    EndMusic();
                    Finish();
                    break;
            }
        }
    }

    /// <summary>
    /// The ambush (DementiaAmbush): Isaac can walk as the world goes black; the script's spawn zones put their
    /// monsters round him, the world comes back grey, they lunge for DeactivateDelay, the world goes black again and
    /// they are gone (Script::destroySpawns: they were never there). The flinch plays during the ambush; other
    /// shake-off clips play afterward. Member doors stay
    /// locked and the script's music plays meanwhile; he can't be hurt by what isn't there. Steps: 250 ms to black,
    /// 250 ms black (spawns), 500 ms to grey, DeactivateDelay, 250 ms to black, 250 ms black (gone), 500 ms back.
    /// </summary>
    public sealed class DementiaAmbush : DementiaScript
    {
        public const string Type = "dementia_ambush";
        private const string AmbushFlinch = "SHAKEOFF_DEMENTIA4";

        private static readonly Color Normal = Color.white;
        private static readonly Color Black = Color.black;
        private static readonly Color Grey = Argb(0xffa0a0a0);

        private readonly List<SpawnZone> _zones = new();
        private readonly List<NecromorphBody> _spawned = new();
        private ColorAnim _tint;
        private int _state;

        public DementiaAmbush(ActorDefinition actor, LevelTriggers triggers, DementiaContext context) : base(actor, triggers, context) { }

        protected override void OnStart()
        {
            if (Context.Enemies != null)
                foreach (var zone in Context.Enemies.Zones)
                    if (zone.IsMemberOf(Name))
                    {
                        _zones.Add(zone);
                        zone.SpawnedEnemy += OnSpawned;
                    }
            Go(1);
        }

        private void OnSpawned(SpawnZone zone, NecromorphBody enemy)
        {
            enemy.IsHallucination = true;
            _spawned.Add(enemy);
        }

        public override void Update(float dt)
        {
            if (_state == 0 || !_tint.Running) return;
            WorldTint.Set(_tint.Step(dt, out var ended));
            if (ended) Go(_state + 1);
        }

        private void Go(int state)
        {
            _state = state;
            var player = Context.Player;
            switch (state)
            {
                case 1:
                    LockDoors(true);
                    LockPlayer(player, true);
                    StartMusic();
                    _tint.Start(250, Normal, Black, smooth: true);
                    break;
                case 2:
                    foreach (var zone in _zones) zone.Activate();
                    _tint.Start(250, Black, Black);
                    break;
                case 3:
                    _tint.Start(500, Black, Grey, smooth: true);
                    break;
                case 4:
                    if (AnimId == AmbushFlinch) player?.TryPlayFullBody("AC_" + AnimId);
                    _tint.Start(DeactivateDelayMs, Grey, Grey);
                    break;
                case 5:
                    _tint.Start(250, Grey, Black, smooth: true);
                    break;
                case 6:
                    // Script::destroySpawns takes the zones away with their creatures: one held back by its KeepCount
                    // during the ambush would otherwise come out afterwards as a real one (chapter 3's locker room lurker,
                    // shut in behind the corridor wall, kept S01's slasher from spawning).
                    foreach (var zone in _zones)
                    {
                        zone.SpawnedEnemy -= OnSpawned;
                        zone.Remove();
                    }
                    foreach (var enemy in _spawned)
                        if (enemy != null) UnityEngine.Object.Destroy(enemy.gameObject);
                    _spawned.Clear();
                    _tint.Start(250, Black, Black);
                    break;
                case 7:
                    LockPlayer(player, false);
                    _tint.Start(500, Black, Normal, smooth: true);
                    break;
                case 8:
                    WorldTint.Clear();
                    if (AnimId != AmbushFlinch && !string.IsNullOrEmpty(AnimId)) player?.TryPlayFullBody("AC_" + AnimId);
                    LockDoors(false);
                    EndMusic();
                    Finish();
                    break;
            }
        }

        private static void LockPlayer(PlayerController player, bool locked)
        {
            if (player == null) return;
            // The original locks actions during the fades (freeze flags 0x1c). The flinch holds his feet still.
            player.ActionsLocked = locked;
            player.Health.Invulnerable = locked;
        }
    }

    /// <summary>
    /// The doppelganger (DementiaDoppleganger): a copy of Isaac appears, mirrored through the script's spot (always
    /// opposite him, facing him) and moving exactly as he does. Doors lock and the music plays. When Isaac comes
    /// within 2 m of it, or after DeactivateDelay if set, the screen flashes white (150 ms in, 150 ms out) and it
    /// becomes a slasher; once that is dead the script fires its "kill" triggers. The "_shootable" kind (a target
    /// that turns when shot) is not built yet.
    /// </summary>
    public sealed class DementiaDoppelganger : DementiaScript
    {
        public const string Type = "dementia_doppleganger";
        private const float TurnRange = 2f;
        private const float FlashMs = 150f;

        private readonly Vector3 _centre;
        private DoppelgangerMirror _mirror;
        private SlasherBrain _monster;
        private ColorAnim _flash;
        private float _timeMs;
        private int _state;

        public DementiaDoppelganger(ActorDefinition actor, LevelTriggers triggers, DementiaContext context) : base(actor, triggers, context)
        {
            _centre = actor.transform.position;
        }

        protected override void OnStart()
        {
            var player = Context.Player;
            if (player == null)
            {
                Finish();
                return;
            }
            _mirror = DoppelgangerMirror.Create(player, _centre);
            StartMusic();
            LockDoors(true);
            _state = 1;
        }

        public override void Update(float dt)
        {
            switch (_state)
            {
                case 1:
                    _timeMs += dt * 1000f;
                    var player = Context.Player;
                    var timedOut = DeactivateDelayMs > 0 && _timeMs > DeactivateDelayMs;
                    if (timedOut || (player != null && _mirror != null &&
                                     Vector3.Distance(player.transform.position, _mirror.transform.position) < TurnRange))
                    {
                        _state = 2;
                        _flash.Start(FlashMs, Color.clear, Color.white);
                    }
                    break;
                case 2:
                    ScreenOverlay.Color = _flash.Step(dt, out var flashed);
                    if (flashed) BecomeMonster();
                    break;
                case 3:
                    ScreenOverlay.Color = _flash.Step(dt, out var cleared);
                    if (cleared)
                    {
                        ScreenOverlay.Clear();
                        _state = 4;
                    }
                    if (MonsterGone) Kill();
                    break;
                case 4:
                    if (MonsterGone) Kill();
                    break;
            }
        }

        private bool MonsterGone => _monster == null || _monster.IsDead;

        private void BecomeMonster()
        {
            var at = _mirror != null ? _mirror.transform : null;
            var position = at != null ? at.position : _centre;
            var rotation = at != null ? at.rotation : Quaternion.identity;
            if (_mirror != null) UnityEngine.Object.Destroy(_mirror.gameObject);
            _mirror = null;
            _monster = Context.Enemies != null ? Context.Enemies.SpawnSlasher(position, rotation) : null;
            EndMusic();
            LockDoors(false);
            _flash.Start(FlashMs, Color.white, Color.clear);
            _state = 3;
        }

        private void Kill()
        {
            if (_state == 3) ScreenOverlay.Clear();
            _state = 5;
            Triggers?.Fire(TriggerKind.Kill);
            Finish();
        }
    }

    /// <summary>
    /// The doppelganger's body: a copy of Isaac's model that takes on his pose every frame
    /// (GameObjectPlayable::syncAnim) and stands at his reflection through the centre point, facing him
    /// (DementiaDoppleganger::onPlayerSetWorldTransform). It can't be touched or shot.
    /// </summary>
    [DefaultExecutionOrder(200)]
    public sealed class DoppelgangerMirror : MonoBehaviour
    {
        private Transform _player;
        private Vector3 _centre;
        private Transform[] _source;
        private Transform[] _copy;
        private Renderer[] _sourceRenderers;
        private Renderer[] _copyRenderers;

        public static DoppelgangerMirror Create(PlayerController player, Vector3 centre)
        {
            var visual = player.transform.Find("Model");
            var root = new GameObject("Doppelganger");
            var mirror = root.AddComponent<DoppelgangerMirror>();
            mirror._player = player.transform;
            mirror._centre = centre;
            if (visual == null) return mirror;

            // Copied under an inactive parent, so none of Isaac's own behaviours wake up in the copy; only the look is
            // kept: no behaviour, nothing solid.
            root.SetActive(false);
            var copy = Instantiate(visual.gameObject, root.transform, worldPositionStays: false);
            copy.name = visual.name;
            var behaviours = copy.GetComponentsInChildren<MonoBehaviour>(includeInactive: true);
            for (var i = behaviours.Length - 1; i >= 0; i--) DestroyImmediate(behaviours[i]);
            foreach (var collider in copy.GetComponentsInChildren<Collider>(includeInactive: true)) DestroyImmediate(collider);
            foreach (var t in copy.GetComponentsInChildren<Transform>(includeInactive: true)) t.gameObject.layer = 0;
            root.SetActive(true);

            mirror._source = visual.GetComponentsInChildren<Transform>(includeInactive: true);
            mirror._copy = copy.GetComponentsInChildren<Transform>(includeInactive: true);
            mirror._sourceRenderers = visual.GetComponentsInChildren<Renderer>(includeInactive: true);
            mirror._copyRenderers = copy.GetComponentsInChildren<Renderer>(includeInactive: true);
            if (mirror._source.Length != mirror._copy.Length || mirror._sourceRenderers.Length != mirror._copyRenderers.Length)
                Debug.LogWarning("[Dementia] Doppelganger copy does not match Isaac's model");
            mirror.LateUpdate();
            return mirror;
        }

        private void LateUpdate()
        {
            if (_player == null) return;
            var position = 2f * _centre - _player.position;
            var toPlayer = _player.position - position;
            toPlayer.y = 0f;
            var rotation = toPlayer.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(toPlayer) : transform.rotation;
            transform.SetPositionAndRotation(position, rotation);
            if (_source == null) return;

            var count = Mathf.Min(_source.Length, _copy.Length);
            // The model root keeps its own placement under the doppelganger; everything below follows Isaac.
            for (var i = 1; i < count; i++)
            {
                var from = _source[i];
                var to = _copy[i];
                if (from == null || to == null) continue;
                to.SetLocalPositionAndRotation(from.localPosition, from.localRotation);
                to.localScale = from.localScale;
                if (to.gameObject.activeSelf != from.gameObject.activeSelf) to.gameObject.SetActive(from.gameObject.activeSelf);
            }
            var renderers = Mathf.Min(_sourceRenderers.Length, _copyRenderers.Length);
            for (var i = 0; i < renderers; i++)
                if (_sourceRenderers[i] != null && _copyRenderers[i] != null) _copyRenderers[i].enabled = _sourceRenderers[i].enabled;
        }
    }
}
