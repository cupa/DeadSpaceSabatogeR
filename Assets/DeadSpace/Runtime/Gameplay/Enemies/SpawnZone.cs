using System;
using System.Collections.Generic;
using DeadSpace.Gameplay.Level;
using DeadSpace.World;
using UnityEngine;

namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>
    /// One spawn zone (DSSpawnComponent). Once activated it spawns one enemy, and ends when that enemy is gone
    /// (GameObjectSpawnZone). KeepCount and
    /// KeepCountAlive don't count this zone's spawns: they hold it back while the level already has that many
    /// enemies (alive ones, for KeepCountAlive); 0 means no limit. Free zones activate themselves when the player comes within ActiveRange; zones that
    /// belong to a script or a wave wait for it. A wave can also hold back spawning through <see cref="Gate"/>.
    /// </summary>
    public sealed class SpawnZone : ICheckpointState
    {
        public string CheckpointKey => CheckpointKeys.Of(Point, "zone");

        /// <summary>A zone whose enemy has come and gone doesn't spawn again (one still alive isn't kept either).</summary>
        public string SaveState() => HasEnded || Spawned > 0 ? "ended" : null;

        public void RestoreState(string state)
        {
            if (state != "ended" || HasEnded) return;
            IsActivated = true;
            Spawned = Math.Max(1, Spawned);
            End();
        }
        private NecromorphBody _enemy;

        public ActorDefinition Actor { get; }
        public Transform Point { get; }
        public string SpawnType { get; }
        public string SpawnMode { get; }
        public string WaveName { get; }
        public string Team { get; }
        public IReadOnlyList<string> Scripts { get; }
        public LockState Lock { get; }

        public float ActiveRange { get; }

        /// <summary>
        /// GameObjectSpawnZone::onUpdate state 1: a zone given an ActiveRange spawns only with the player that close,
        /// scripted or not (a quarantine's lurkers came out of their vents while Isaac was still in the next room).
        /// 0: no limit.
        /// </summary>
        public float SpawnRange { get; }
        public float MinPlayerDistance { get; }
        public float MaxPlayerDistance { get; }
        public int KeepCount { get; }
        public int KeepCountAlive { get; }

        public int Spawned { get; private set; }
        public bool IsActivated { get; private set; }
        public bool HasEnded { get; private set; }

        /// <summary>Activated and not yet finished (what a script waits on).</summary>
        public bool IsActive => IsActivated && !HasEnded;

        /// <summary>
        /// Activates by player proximity rather than by a script. A wave's zone does too: the wave only decides when
        /// it may spawn (ScriptWave::canSpawn), so the first wave of a level (the tram rides) gets going on its own.
        /// </summary>
        public bool IsFree => Scripts.Count == 0;

        /// <summary>Extra condition for spawning, e.g. the zone's wave being under way.</summary>
        public Func<bool> Gate { get; set; }

        /// <summary>Its place in its wave's order (DSSpawnComponent Priority): lower ones spawn first.</summary>
        public int Priority { get; }

        /// <summary>The wave it follows (the last of its name to take it, ScriptWave::attachToWave).</summary>
        public object Wave { get; set; }

        /// <summary>This zone's enemy is still around.</summary>
        public bool HasLiveEnemy => _enemy != null && !_enemy.IsDead;

        public event Action<SpawnZone> Activated;
        public event Action<SpawnZone> Ended;
        public event Action<SpawnZone, NecromorphBody> SpawnedEnemy;

        /// <summary>How far from the zone its vent may be (FromZoneRange, GameObjectSpawnZone::spawnOnLocator).</summary>
        public float VentRange { get; }

        public SpawnZone(ActorDefinition actor, LockState lockState)
        {
            Actor = actor;
            Point = actor.transform;
            Lock = lockState;
            actor.TryGetComponentData("DSSpawnComponent", out var spawn);
            SpawnType = spawn["SpawnType"].AsString();
            SpawnMode = spawn["SpawnMode"].AsString();
            WaveName = spawn["WaveName"].AsString();
            ActiveRange = spawn["ActiveRange"].AsFloat(10f);
            SpawnRange = spawn["ActiveRange"].AsFloat(0f);
            MinPlayerDistance = spawn["FromPlayerRangeMin"].AsFloat(0f);
            MaxPlayerDistance = spawn["FromPlayerRangeMax"].AsFloat(0f);
            KeepCount = spawn["KeepCount"].AsInt(0);
            KeepCountAlive = spawn["KeepCountAlive"].AsInt(0);
            Priority = spawn["Priority"].AsInt(0);
            VentRange = spawn["FromZoneRange"].AsFloat(0f);
            Team = actor.TryGetComponentData("DSTeamComponent", out var team) ? team["Name"].AsString() : string.Empty;
            Scripts = ScriptMembers.Of(actor);
        }

        public void Activate()
        {
            if (IsActivated || HasEnded) return;
            IsActivated = true;
            Activated?.Invoke(this);
        }

        public bool IsMemberOf(string script) => ScriptMembers.Contains(Scripts, script);

        /// <summary>Whether the zone wants an enemy now (the spawner does the spawning).</summary>
        /// <param name="enemies">Enemies in the level now.</param>
        /// <param name="alive">Of those, the ones still alive.</param>
        internal bool WantsSpawn(Vector3 player, int enemies, int alive)
        {
            if (IsFree && !IsActivated && !IsLocked && Distance(player) <= ActiveRange) Activate();
            if (!IsActive) return false;

            if (Spawned > 0)
            {
                if (IsGone(_enemy)) End();
                return false;
            }
            if (IsLocked || (Gate != null && !Gate())) return false;
            if (SpawnRange > 0f && Distance(player) > SpawnRange) return false;
            // FromPlayerRangeMin/Max are read but never used by the original (GameObjectSpawnZone::onUpdate checks
            // only ActiveRange, spawnOnLocator only FromZoneRange): a zone the player can't get 10 m from, on a
            // tram, would otherwise never spawn and hold its wave up for good.
            return (KeepCount <= 0 || enemies < KeepCount) && (KeepCountAlive <= 0 || alive < KeepCountAlive);
        }

        internal void OnSpawned(NecromorphBody enemy)
        {
            Spawned++;
            _enemy = enemy;
            SpawnedEnemy?.Invoke(this, enemy);
        }

        /// <summary>Ready to spawn again (a boss wave coming round once more).</summary>
        public void Rearm()
        {
            HasEnded = false;
            IsActivated = false;
            Spawned = 0;
            _enemy = null;
        }

        /// <summary>
        /// Script::destroySpawns: the zone's creature and the zone itself are taken out of the level, so it never
        /// spawns again (a hallucination's zones once it is over).
        /// </summary>
        public void Remove()
        {
            if (_enemy != null && !_enemy.IsDead) UnityEngine.Object.Destroy(_enemy.gameObject);
            _enemy = null;
            End();
        }

        /// <summary>Enemy types without an implementation yet: count the zone as done so scripts can move on.</summary>
        internal void Skip()
        {
            Spawned = 1;
            End();
        }

        private bool IsLocked => Lock != null && Lock.IsLocked;

        private float Distance(Vector3 player) => Vector3.Distance(Position, player);

        private Transform _carrier;
        private Vector3 _carrierStart;

        /// <summary>
        /// Where the zone is now: its own place, or, for one riding a gondola, that place moved on as far as the car
        /// has travelled.
        /// </summary>
        public Vector3 Position => _carrier != null ? Point.position + (_carrier.position - _carrierStart) : Point.position;

        /// <summary>
        /// The zone rides with <paramref name="carrier"/>: its climb-over points are on that gondola, so the fight it
        /// is part of happens on the car (05_tube_01's Q01 lockdown, whose zones sit by the stop the car set off from).
        /// </summary>
        internal void RideWith(Transform carrier)
        {
            _carrier = carrier;
            _carrierStart = carrier.position;
        }

        private void End()
        {
            if (HasEnded) return;
            HasEnded = true;
            Ended?.Invoke(this);
        }

        private static bool IsGone(NecromorphBody body) => body == null || body.IsDead;
    }
}
