using System;
using System.Collections.Generic;
using DeadSpace.Gameplay.Enemies;
using DeadSpace.Gameplay.Level;
using DeadSpace.World;
using UnityEngine;

namespace DeadSpace.Gameplay.Encounters
{
    /// <summary>
    /// An enemy wave (DSWaveComponent / ScriptWave). It only gates: the spawn zones naming it spawn only while it
    /// runs, but it is their script that activates them (zones without a script are woken when it starts). A
    /// wave without a preceding wave runs from the start (ScriptWave::init); the others run when their preceding
    /// wave has finished, or when their name is broadcast. Its zones spawn in their Priority order
    /// (ScriptWave::canSpawn / findLowestPriority): only zones up to the lowest priority not yet spawned may
    /// spawn, so a level's lower-numbered zones come first and the rest follow as each comes in (each still
    /// within its own keep counts). When a spawn moves the order on to the next priority, or while priority-0
    /// zones are still to come, it holds for PostSpawnDelay (signalSpawn, state 3). When all its zones are done it fires its "kill" triggers and,
    /// after PostWaveDelay, hands over. Two waves of the same name: each zone follows the last one
    /// (attachToWave).
    /// </summary>
    public sealed class Wave : ICheckpointState
    {
        public string CheckpointKey { get; }

        public string SaveState() => _phase switch
        {
            Phase.Done => "done",
            Phase.Waiting => null,
            _ => "running",
        };

        public void RestoreState(string state)
        {
            if (state == "done")
            {
                _phase = Phase.Done;
                _teams?.Leave(_team, _actor);
            }
            else if (state == "running" && _phase == Phase.Waiting) _phase = Phase.Running;
        }
        private enum Phase { Waiting, Holding, Running, Finishing, Done }

        private readonly List<SpawnZone> _zones = new();
        private readonly ActorDefinition _actor;
        private readonly LevelTriggers _triggers;
        private readonly LevelTeams _teams;
        private readonly string _team;
        private readonly float _postSpawnDelay;
        private readonly float _postWaveDelay;
        private Phase _phase;
        private float _timer;
        // The priority its zones have reached (ScriptWave 0x184).
        private int _priority = int.MaxValue;

        public string Name { get; }

        /// <summary>
        /// One of the boss's waves (ScriptWave::isBossWave, named "boss..."): it never follows on by itself, the
        /// boss calls it up (activateManually), and it can come round again.
        /// </summary>
        public bool IsBossWave => Name.StartsWith("boss", StringComparison.OrdinalIgnoreCase);
        public string Preceding { get; }
        public bool IsRunning => _phase is Phase.Holding or Phase.Running or Phase.Finishing;
        public bool IsDone => _phase == Phase.Done;
        public IReadOnlyList<SpawnZone> Zones => _zones;

        public event Action<Wave> Finished;

        public Wave(ActorDefinition actor, LevelTriggers triggers, LevelTeams teams)
        {
            _actor = actor;
            CheckpointKey = CheckpointKeys.Of(actor.transform, "wave");
            _triggers = triggers;
            _teams = teams;
            actor.TryGetComponentData("DSWaveComponent", out var wave);
            Name = wave["WaveName"].AsString();
            Preceding = wave["PrecedingWave"].AsString();
            _postSpawnDelay = wave["PostSpawnDelay"].AsInt() / 1000f;
            _postWaveDelay = wave["PostWaveDelay"].AsInt() / 1000f;
            _team = actor.TryGetComponentData("DSTeamComponent", out var team) ? team["Name"].AsString() : string.Empty;
            _phase = Preceding.Length == 0 && !IsBossWave ? Phase.Running : Phase.Waiting;
        }

        public void Bind(SpawnZone zone)
        {
            _zones.Add(zone);
            zone.Wave = this;
            zone.Gate = () => _phase == Phase.Running && zone.Priority <= CurrentPriority();
            zone.SpawnedEnemy += (_, _) => OnSpawn(zone);
        }

        /// <summary>A boss wave that has run is ready to be called up again, its zones with it.</summary>
        public void Rearm()
        {
            if (_phase != Phase.Done) return;
            foreach (var zone in _zones) zone.Rearm();
            _phase = Phase.Waiting;
        }

        /// <summary>Its name was broadcast, or its preceding wave finished.</summary>
        public void Start()
        {
            if (_phase == Phase.Waiting) Begin();
        }

        public void Update(float dt)
        {
            switch (_phase)
            {
                case Phase.Holding:
                    _timer -= dt;
                    if (_timer <= 0f) _phase = Phase.Running;
                    break;
                case Phase.Running:
                    if (_zones.Count == 0) return;
                    foreach (var zone in _zones)
                        if (!zone.HasEnded) return;
                    _triggers?.Fire(TriggerKind.Kill);
                    _phase = Phase.Finishing;
                    _timer = _postWaveDelay;
                    break;
                case Phase.Finishing:
                    _timer -= dt;
                    if (_timer > 0f) break;
                    _phase = Phase.Done;
                    _teams?.Leave(_team, _actor);
                    Finished?.Invoke(this);
                    break;
            }
        }

        /// <summary>
        /// ScriptWave::findLowestPriority: the lowest priority among the zones following this wave that haven't
        /// spawned yet (any priority when none are left).
        /// </summary>
        private int CurrentPriority()
        {
            var lowest = int.MaxValue;
            foreach (var zone in _zones)
                if (zone.Wave == this && zone.Spawned == 0 && !zone.HasEnded && zone.Priority < lowest)
                    lowest = zone.Priority;
            return lowest;
        }

        private void OnSpawn(SpawnZone zone)
        {
            // Only the wave the zone follows (the last of that name) moves on and holds back.
            if (zone.Wave != this) return;
            var previous = _priority;
            var next = CurrentPriority();
            _priority = next;
            // ScriptWave::signalSpawn goes on without a pause only when the lowest priority left isn't 0 and either
            // hasn't changed or there is no delay. So a wave whose zones are all priority 0 (the boss's waves) lets
            // its enemies out one at a time, PostSpawnDelay apart, rather than all together.
            var lowestLeft = next == int.MaxValue ? -1 : next;
            if (lowestLeft != 0 && (next == previous || _postSpawnDelay < 0.001f)) return;
            if (_phase != Phase.Running) return;
            _phase = Phase.Holding;
            _timer = _postSpawnDelay;
        }

        private void Begin()
        {
            _phase = Phase.Running;
            _priority = CurrentPriority();
            foreach (var zone in _zones)
                if (zone.Scripts.Count == 0) zone.Activate();
            Debug.Log($"[Encounters] Wave {Name} started ({_zones.Count} zones)");
        }
    }
}
