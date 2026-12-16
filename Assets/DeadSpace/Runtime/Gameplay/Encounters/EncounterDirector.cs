using System.Collections.Generic;
using DeadSpace.Audio;
using DeadSpace.Gameplay.Enemies;
using DeadSpace.Gameplay.Level;
using DeadSpace.World;
using UnityEngine;

namespace DeadSpace.Gameplay.Encounters
{
    /// <summary>
    /// The level's scripted fights: script controllers (quarantines, scurries), enemy waves and their spawn
    /// zones, driven by the level's broadcasts. Zones that belong to a team leave it when they run dry.
    /// Destroy it with the level.
    /// </summary>
    public sealed class EncounterDirector : MonoBehaviour
    {
        private const string MarkerType = "locator_marker";
        // A scurry runs for the vent nearest its marker (GameObjectSlasher::scurryTo), if there is one this close.
        private const float ScurryVentRadius = 3f;

        private readonly List<LevelScript> _scripts = new();
        private readonly List<Wave> _waves = new();
        private readonly List<DementiaScript> _dementia = new();
        private readonly List<DementiaTeleport> _teleports = new();
        private readonly List<CullEnemiesScript> _culls = new();
        private LevelEvents _events;
        private QuarantineNodes _alarmLights;
        private DementiaNodes _dementiaNodes;

        public IReadOnlyList<LevelScript> Scripts => _scripts;
        public IReadOnlyList<Wave> Waves => _waves;
        public IReadOnlyList<DementiaScript> Hallucinations => _dementia;
        public DementiaNodes DementiaNodes => _dementiaNodes;

        private EnemySpawner _enemies;

        /// <summary>The final boss, if this level has it (its phase is part of a checkpoint).</summary>
        public BossBrain Boss { get; set; }

        private int _nextBossWave;

        /// <summary>Whether one of the boss's waves is under way (GameObjectBoss::gotActiveSpawnWaves).</summary>
        public bool BossWavesActive
        {
            get
            {
                foreach (var wave in _waves)
                    if (wave.IsBossWave && wave.IsRunning) return true;
                return false;
            }
        }

        /// <summary>
        /// The boss calls up its next wave (GameObjectBoss::activateNextSpawnWave): they come in name order and
        /// round again.
        /// </summary>
        public void StartNextBossWave()
        {
            var bossWaves = new List<Wave>();
            foreach (var wave in _waves)
                if (wave.IsBossWave) bossWaves.Add(wave);
            if (bossWaves.Count == 0 || BossWavesActive) return;
            bossWaves.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            var next = bossWaves[_nextBossWave % bossWaves.Count];
            _nextBossWave++;
            next.Rearm();
            next.Start();
        }

        /// <summary>
        /// After a checkpoint is put back: a hallucination that had been set off but not played out when it was saved
        /// (an objective completed in the middle of it) starts over. A checkpoint keeps only finished ones, and the
        /// trigger that set it off is kept as fired, so nothing would ever set it off again.
        /// </summary>
        public void ResumeInterrupted(ICollection<string> restoredEvents)
        {
            if (restoredEvents == null) return;
            foreach (var hallucination in _dementia)
            {
                if (hallucination.IsStarted || hallucination.IsDone || string.IsNullOrEmpty(hallucination.Name)) continue;
                if (!restoredEvents.Contains(hallucination.Name)) continue;
                Debug.Log($"[Dementia] {hallucination.Name} was cut short by the checkpoint: playing it again");
                hallucination.OnBroadcast(hallucination.Name);
            }
        }

        /// <summary>Everything here a checkpoint keeps: scripts, waves, hallucinations, culls and spawn zones.</summary>
        public IEnumerable<ICheckpointState> CheckpointStates()
        {
            foreach (var s in _scripts) yield return s;
            foreach (var w in _waves) yield return w;
            foreach (var d in _dementia) yield return d;
            foreach (var c in _culls) yield return c;
            if (Boss != null) yield return Boss;
            if (_enemies == null) yield break;
            foreach (var z in _enemies.Zones) yield return z;
        }

        public void Initialize(LoadedLevel level, LevelScripting scripting, EnemySpawner enemies, SoundPlayer sounds,
            DeadSpace.Gameplay.Player.PlayerController player)
        {
            _events = scripting.Events;
            _enemies = enemies;
            var teams = scripting.Teams;
            var markers = new List<ActorDefinition>();
            var doors = new List<Door>();
            var lifts = new List<Lift>();
            _dementiaNodes = new DementiaNodes(level.Root.transform);
            var dementia = new DementiaContext { Sounds = sounds, Player = player, Enemies = enemies, Nodes = _dementiaNodes, Teams = teams };

            foreach (var actor in level.Root.GetComponentsInChildren<ActorDefinition>(includeInactive: true))
            {
                var triggers = actor.GetComponent<LevelTriggers>();
                if (actor.TryGetComponentData("DSScriptControllerComponent", out var controller))
                {
                    var eventType = controller["EventType"].AsString();
                    if (eventType == CullEnemiesScript.Type) _culls.Add(new CullEnemiesScript(actor, enemies));
                    else if (!DementiaScript.Handles(eventType)) _scripts.Add(new LevelScript(actor, triggers, teams, sounds));
                    else if (DementiaScript.Create(actor, triggers, dementia) is { } hallucination) _dementia.Add(hallucination);
                }
                if (actor.HasComponentData("DSTeleportComponent")) _teleports.Add(new DementiaTeleport(actor, player));
                if (actor.HasComponentData("DSWaveComponent")) _waves.Add(new Wave(actor, triggers, teams));
                if (ObjectType(actor) == MarkerType) markers.Add(actor);
                var door = actor.GetComponent<Door>();
                if (door != null) doors.Add(door);
                var lift = actor.GetComponent<Lift>();
                if (lift != null) lifts.Add(lift);
            }

            foreach (var zone in enemies.Zones)
            {
                foreach (var script in _scripts)
                    if (zone.IsMemberOf(script.Name)) script.AddZone(zone);
                foreach (var wave in _waves)
                    if (string.Equals(zone.WaveName, wave.Name, System.StringComparison.OrdinalIgnoreCase)) wave.Bind(zone);
                if (zone.Team.Length > 0)
                {
                    var actor = zone.Actor;
                    zone.Ended += z => teams.Leave(z.Team, actor);
                }
            }

            foreach (var script in _scripts)
            {
                foreach (var marker in markers)
                    if (ScriptMembers.Contains(ScriptMembers.Of(marker), script.Name)) script.SetMarker(enemies.NearestVent(marker.transform.position, ScurryVentRadius) ?? marker.transform);
                foreach (var door in doors)
                    if (ScriptMembers.Contains(ScriptMembers.Of(door.GetComponent<ActorDefinition>()), script.Name)) script.AddDoor(door);
                foreach (var lift in lifts)
                    if (ScriptMembers.Contains(ScriptMembers.Of(lift.GetComponent<ActorDefinition>()), script.Name)) script.AddLift(lift);
            }
            foreach (var hallucination in _dementia)
                foreach (var door in doors)
                    if (ScriptMembers.Contains(ScriptMembers.Of(door.GetComponent<ActorDefinition>()), hallucination.Name)) hallucination.AddDoor(door);

            // Placed enemies (play-dead slashers) leave their team when they die (GameObjectNecromorph::onDeath).
            foreach (var (actor, enemy) in enemies.Placed)
            {
                if (!actor.TryGetComponentData("DSTeamComponent", out var team)) continue;
                var name = team["Name"].AsString();
                enemy.Died += _ => teams.Leave(name, actor);
            }

            _alarmLights = new QuarantineNodes(level.Root.transform);
            foreach (var script in _scripts)
                script.AlarmChanged += (_, on) =>
                {
                    _alarmLights.SetAlarm(on);
                    if (LevelEnvironment.Current != null) LevelEnvironment.Current.AlarmLights = _alarmLights.On;
                };

            foreach (var wave in _waves) wave.Finished += OnWaveFinished;
            _events.Broadcast += OnBroadcast;
            _events.BroadcastFrom += OnBroadcastFrom;
            Debug.Log($"[Encounters] {_scripts.Count} scripts, {_waves.Count} waves, {enemies.Zones.Count} spawn zones, {teams.Count} teams, " +
                      $"{_alarmLights.Count} alarm lights, {_dementia.Count} hallucinations, {_teleports.Count} teleports, " +
                      $"{_dementiaNodes.Count} hallucination props, {enemies.Placed.Count} placed enemies");
        }

        private void OnDestroy()
        {
            if (_events != null)
            {
                _events.Broadcast -= OnBroadcast;
                _events.BroadcastFrom -= OnBroadcastFrom;
            }
            WorldTint.Clear();
            ScreenOverlay.Clear();
            ScreenEffects.Clear();
            WorldFog.Clear();
            DementiaBatteryScript.Release();
        }

        private void Update()
        {
            var dt = Time.deltaTime;
            for (var i = 0; i < _scripts.Count; i++) _scripts[i].Update(dt);
            for (var i = 0; i < _waves.Count; i++) _waves[i].Update(dt);
            for (var i = 0; i < _dementia.Count; i++)
                if (_dementia[i].IsStarted && !_dementia[i].IsDone) _dementia[i].Update(dt);
        }

        private void OnBroadcastFrom(string name, Transform sender)
        {
            foreach (var teleport in _teleports) teleport.OnBroadcast(name, sender);
        }

        private void OnBroadcast(string name)
        {
            foreach (var hallucination in _dementia) hallucination.OnBroadcast(name);
            foreach (var cull in _culls) cull.OnBroadcast(name);
            foreach (var script in _scripts) script.OnBroadcast(name);
            foreach (var wave in _waves)
                if (string.Equals(wave.Name, name, System.StringComparison.OrdinalIgnoreCase)) wave.Start();
        }

        private void OnWaveFinished(Wave finished)
        {
            // The boss's waves only come when it calls them.
            if (finished.IsBossWave) return;
            foreach (var wave in _waves)
                if (string.Equals(wave.Preceding, finished.Name, System.StringComparison.OrdinalIgnoreCase)) wave.Start();
        }

        private static string ObjectType(ActorDefinition actor) =>
            actor.TryGetComponentData("ObjectTypeComponent", out var t) ? t["ExportObjectID"].AsString() : string.Empty;
    }
}
