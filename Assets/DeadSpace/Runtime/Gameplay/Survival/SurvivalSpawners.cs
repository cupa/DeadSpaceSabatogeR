using System.Collections.Generic;
using DeadSpace.Gameplay.Enemies;
using DeadSpace.World;
using UnityEngine;

namespace DeadSpace.Gameplay.Survival
{
    /// <summary>
    /// The Survival maps' spawners (ScriptSurvival, one per DSSurvivalComponent actor, "script_survival"). Each owns
    /// the spawn zones of its team (DSTeamComponent): after ActivateDelay it waits InitialSpawnDelay, then sends a
    /// necromorph out of one of them at random, and the wait shrinks by SpawnTimeDecay after each, down to
    /// MinSpawnTime (all in ms). How many may be about is the Survival cap's (<see cref="EnemySpawner.Survival"/>), not
    /// the zones' own KeepCount and KeepCountAlive.
    /// The spawners also tell the session about every hit, severed limb and kill of what they sent out.
    /// </summary>
    public sealed class SurvivalSpawners : MonoBehaviour
    {
        private sealed class Spawner
        {
            public string Name;
            public float Wait;          // ActivateDelay, then the time to the next spawn
            public bool Started;
            public float Interval;
            public float Decay;
            public float MinInterval;
            public readonly List<SpawnZone> Zones = new();
        }

        private readonly List<Spawner> _spawners = new();
        private SurvivalSession _session;

        public int SpawnerCount => _spawners.Count;

        public void Initialize(LoadedLevel level, EnemySpawner enemies, SurvivalSession session)
        {
            _session = session;
            foreach (var actor in level.Root.GetComponentsInChildren<ActorDefinition>(includeInactive: true))
            {
                if (!actor.TryGetComponentData("DSSurvivalComponent", out var data)) continue;
                var team = actor.TryGetComponentData("DSTeamComponent", out var t) ? t["Name"].AsString() : string.Empty;
                var spawner = new Spawner
                {
                    Name = data["SpawnerName"].AsString(),
                    Wait = data["ActivateDelay"].AsInt(0) / 1000f,
                    Interval = data["InitialSpawnDelay"].AsInt(5000) / 1000f,
                    Decay = data["SpawnTimeDecay"].AsInt(0) / 1000f,
                    MinInterval = data["MinSpawnTime"].AsInt(1000) / 1000f,
                };
                foreach (var zone in enemies.Zones)
                    if (!string.IsNullOrEmpty(team) && zone.Team == team) spawner.Zones.Add(zone);
                if (spawner.Zones.Count > 0) _spawners.Add(spawner);
            }
            enemies.Survival = true;
            foreach (var zone in enemies.Zones) zone.SpawnedEnemy += OnSpawned;
            Debug.Log($"[Survival] {_spawners.Count} spawners over {enemies.Zones.Count} zones");
        }

        private void OnSpawned(SpawnZone zone, NecromorphBody body)
        {
            if (body == null || _session == null) return;
            var uber = zone.SpawnType != null && zone.SpawnType.EndsWith("_uber");
            body.Damaged += (_, _) => _session.RegisterHit();
            body.Severed += _ => _session.RegisterLimb();
            body.Died += () => _session.RegisterKill(body.Kind, uber);
        }

        private void Update()
        {
            if (_session == null || _session.HasEnded) return;
            var dt = Time.deltaTime;
            foreach (var s in _spawners)
            {
                s.Wait -= dt;
                if (s.Wait > 0f) continue;
                if (!s.Started)
                {
                    // ScriptSurvival::onUpdate state 0 -> 1: the first spawn waits the initial delay.
                    s.Started = true;
                    s.Wait = s.Interval;
                    continue;
                }
                Spawn(s);
                s.Interval = Mathf.Max(s.MinInterval, s.Interval - s.Decay);
                s.Wait = s.Interval;
            }
        }

        /// <summary>
        /// ScriptSurvival::DoSpawn: a random zone of the spawner's is activated. One still busy with its last
        /// necromorph ignores it (GameObjectSpawnZone::Activate acts only on an idle zone), and the turn is lost; one
        /// whose necromorph is gone is idle again (a Survival zone's EndSpawning resets it rather than retiring it).
        /// </summary>
        private static void Spawn(Spawner s)
        {
            var pick = s.Zones[Random.Range(0, s.Zones.Count)];
            if (pick.IsActive) return;
            if (pick.HasEnded || pick.Spawned > 0) pick.Rearm();
            pick.Activate();
        }
    }
}
