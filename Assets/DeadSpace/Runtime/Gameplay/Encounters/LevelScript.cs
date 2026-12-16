using System;
using System.Collections.Generic;
using DeadSpace.Audio;
using DeadSpace.Gameplay.Enemies;
using DeadSpace.Gameplay.Level;
using DeadSpace.World;
using UnityEngine;

namespace DeadSpace.Gameplay.Encounters
{
    /// <summary>
    /// A scripted encounter (DSScriptControllerComponent). It starts when its name is broadcast and releases
    /// the spawn zones that list it as their script.
    /// <list type="bullet">
    /// <item>Quarantine (a script_quarantine object): locks its member doors down, waits ActivateDelay, releases
    /// its zones, and once they are all done (or, for "…_triggered", when "&lt;name&gt;_end" is broadcast) waits
    /// DeactivateDelay, fires its "kill" triggers, lifts the lockdown and fires its "destroy" triggers. When its
    /// EventType names a quarantine (or strobe) the lights go down to alarm red (<see cref="QuarantineLighting"/>),
    /// the alarm lights turn and the suit announces it; other event types ("scare") do all this silently
    /// (ScriptQuarantine::init's flag 0x1ac).</item>
    /// <item>Scurry ("script_scurry"): its enemies run to the vent by the script's marker and dive in.</item>
    /// <item>Scurry out ("script_scurry_out"): its enemies climb out of that vent and run to the script's own
    /// position, then hunt (ScriptScurry::onSpawnCallbackTriggered, GameObjectSlasher::scurryOutTo).</item>
    /// <item>Anything else just releases its zones.</item>
    /// </list>
    /// </summary>
    public sealed class LevelScript : ICheckpointState
    {
        // Taken when the script is made: its level object can be destroyed later (a "destroy" trigger), and a
        // checkpoint after that still has to name it.
        public string CheckpointKey { get; }

        public string SaveState() => _phase switch
        {
            // Lifting: the fight is won; a checkpoint now must not bring the quarantine back.
            Phase.Done or Phase.Lifting => "done",
            Phase.Idle => null,
            _ => "running",
        };

        /// <summary>A finished script stays finished; one that was under way starts over (its zones remember what spawned).</summary>
        public void RestoreState(string state)
        {
            if (state == "done")
            {
                _phase = Phase.Done;
                _teams?.Leave(_team, _actor);
            }
            else if (state == "running" && _phase == Phase.Idle) Start();
        }
        private const string QuarantineType = "script_quarantine";
        private const string QuarantineTag = "quarantine";
        private const string TriggeredTag = "_triggered";
        private const string StrobeTag = "strobe";
        private const string ScurryType = "script_scurry";
        private const string ScurryOutType = "script_scurry_out";
        private const string EndSuffix = "_end";
        private const string QuarantineStartedSound = "deadspace/suit/quarantine/initiated";
        private const string QuarantineLiftedSound = "deadspace/suit/quarantine/lifted";

        private enum Kind { Generic, Quarantine, Scurry, ScurryOut }
        private enum Phase { Idle, Starting, Running, Ending, Lifting, Done }

        private readonly List<SpawnZone> _zones = new();
        private readonly List<Door> _doors = new();
        private readonly List<Lift> _lifts = new();
        private readonly ActorDefinition _actor;
        private readonly LevelTriggers _triggers;
        private readonly LevelTeams _teams;
        private readonly SoundPlayer _sounds;
        private readonly string _team;
        private readonly Kind _kind;
        private readonly bool _endsOnEvent;
        private readonly bool _alarm;
        private readonly float _activateDelay;
        private readonly float _deactivateDelay;
        private readonly string _musicCue;
        private readonly QuarantineLighting _lighting;
        private bool _musicOn;
        private Transform _marker;
        private Phase _phase;
        private float _timer;

        public string Name { get; }
        public string EventType { get; }
        public bool IsRunning => _phase is Phase.Starting or Phase.Running or Phase.Ending;
        public bool IsDone => _phase == Phase.Done;

        /// <summary>A quarantine's alarm went on (true) or off (false): for the level's alarm lights.</summary>
        public event Action<LevelScript, bool> AlarmChanged;

        public LevelScript(ActorDefinition actor, LevelTriggers triggers, LevelTeams teams, SoundPlayer sounds)
        {
            _actor = actor;
            CheckpointKey = CheckpointKeys.Of(actor.transform, "script");
            _triggers = triggers;
            _teams = teams;
            _sounds = sounds;
            actor.TryGetComponentData("DSScriptControllerComponent", out var script);
            Name = script["Name"].AsString();
            EventType = script["EventType"].AsString();
            _activateDelay = script["ActivateDelay"].AsInt() / 1000f;
            _deactivateDelay = script["DeactivateDelay"].AsInt() / 1000f;
            _musicCue = script["MusicCue"].AsString();
            _team = actor.TryGetComponentData("DSTeamComponent", out var team) ? team["Name"].AsString() : string.Empty;

            var objectType = actor.TryGetComponentData("ObjectTypeComponent", out var type) ? type["ExportObjectID"].AsString() : string.Empty;
            _alarm = EventType.StartsWith(QuarantineTag, StringComparison.OrdinalIgnoreCase)
                     || EventType.StartsWith(StrobeTag, StringComparison.OrdinalIgnoreCase);
            if (_alarm || string.Equals(objectType, QuarantineType, StringComparison.OrdinalIgnoreCase)) _kind = Kind.Quarantine;
            else if (string.Equals(EventType, ScurryType, StringComparison.OrdinalIgnoreCase)) _kind = Kind.Scurry;
            else if (string.Equals(EventType, ScurryOutType, StringComparison.OrdinalIgnoreCase)) _kind = Kind.ScurryOut;
            _endsOnEvent = EventType.IndexOf(TriggeredTag, StringComparison.OrdinalIgnoreCase) >= 0;
            if (_kind == Kind.Quarantine && _alarm)
                _lighting = new QuarantineLighting(EventType.IndexOf(StrobeTag, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        public void AddZone(SpawnZone zone)
        {
            _zones.Add(zone);
            if (_kind == Kind.Scurry)
                zone.SpawnedEnemy += (_, enemy) =>
                {
                    if (_marker != null && enemy.TryGetComponent<SlasherBrain>(out var slasher)) slasher.Scurry(_marker.position);
                };
            else if (_kind == Kind.ScurryOut)
                zone.SpawnedEnemy += (_, enemy) =>
                {
                    if (_marker != null && enemy.TryGetComponent<SlasherBrain>(out var slasher)) slasher.ScurryOut(_marker, _actor.transform.position);
                };
        }

        public void AddDoor(Door door) => _doors.Add(door);

        public void AddLift(Lift lift) => _lifts.Add(lift);

        /// <summary>Where scurrying enemies run to (the vent by the script's locator_marker member).</summary>
        public void SetMarker(Transform marker) => _marker = marker;

        public void OnBroadcast(string name)
        {
            if (_phase == Phase.Idle && string.Equals(name, Name, StringComparison.OrdinalIgnoreCase))
            {
                Start();
                return;
            }
            if (_endsOnEvent && _phase == Phase.Running && string.Equals(name, Name + EndSuffix, StringComparison.OrdinalIgnoreCase))
                BeginEnding();
        }

        public void Update(float dt)
        {
            _lighting?.Update(dt);
            switch (_phase)
            {
                case Phase.Starting:
                    _timer -= dt;
                    if (_timer > 0f) break;
                    _phase = Phase.Running;
                    foreach (var zone in _zones) zone.Activate();
                    break;
                case Phase.Running:
                    if (!_endsOnEvent && !AnyZoneActive()) BeginEnding();
                    break;
                case Phase.Ending:
                    _timer -= dt;
                    if (_timer <= 0f) Finish();
                    break;
                case Phase.Lifting:
                    if (_lighting == null || !_lighting.IsActive) Lift();
                    break;
            }
        }

        private void Start()
        {
            _phase = Phase.Starting;
            _timer = _activateDelay;
            if (_kind == Kind.Quarantine)
            {
                foreach (var door in _doors) door.SetLockdown(true);
                foreach (var lift in _lifts) lift.SetLockdown(true);
                if (_alarm)
                {
                    _sounds?.Play2D(QuarantineStartedSound);
                    _lighting?.Start();
                    AlarmChanged?.Invoke(this, true);
                }
            }
            if (_sounds != null && !string.IsNullOrEmpty(_musicCue)) { _sounds.StartOverrideMusic(_musicCue); _musicOn = true; }
            Debug.Log($"[Encounters] Script {Name} ({EventType}) started: {_zones.Count} zones, {_doors.Count} doors");
        }

        private void BeginEnding()
        {
            _phase = Phase.Ending;
            _timer = _kind == Kind.Quarantine ? _deactivateDelay : 0f;
        }

        /// <summary>
        /// ScriptQuarantine state 4: the "kill" triggers, the alarm off and the lights coming back up. The doors stay
        /// locked until the lights are all the way up (state 5 waits for the tint animation to finish).
        /// </summary>
        private void Finish()
        {
            if (_kind == Kind.Quarantine)
            {
                _triggers?.Fire(TriggerKind.Kill);
                if (_alarm)
                {
                    _sounds?.Play2D(QuarantineLiftedSound);
                    _lighting?.LightsUp();
                    AlarmChanged?.Invoke(this, false);
                }
            }
            if (_musicOn) _sounds?.EndOverrideMusic();
            _musicOn = false;
            _phase = Phase.Lifting;
            if (_lighting == null || !_lighting.IsActive) Lift();
        }

        /// <summary>ScriptQuarantine state 5: the doors unlock and the "destroy" triggers fire.</summary>
        private void Lift()
        {
            _phase = Phase.Done;
            if (_kind == Kind.Quarantine)
            {
                foreach (var door in _doors) door.SetLockdown(false);
                foreach (var lift in _lifts) lift.SetLockdown(false);
                _triggers?.Fire(TriggerKind.Destroy);
            }
            _teams?.Leave(_team, _actor);
            Debug.Log($"[Encounters] Script {Name} finished");
        }

        private bool AnyZoneActive()
        {
            foreach (var zone in _zones)
                if (zone.IsActive) return true;
            return false;
        }
    }
}
