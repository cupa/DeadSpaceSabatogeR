using System.Collections.Generic;
using DeadSpace.Gameplay.Level;
using DeadSpace.Gameplay.Navigation;
using DeadSpace.World;
using UnityEngine;

namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>
    /// Runs the level's spawn zones (DSSpawnComponent) and spawns what they ask for. Which zones are active is
    /// up to the zones themselves (free zones) or to scripts and waves (see <see cref="SpawnZone"/>). Locked
    /// zones wait for their unlock event. Uber variants spawn the standard model with the uber zone values; zones of enemy types that don't exist yet finish at once so their scripts don't stall.
    /// Zones with a vent spawn mode bring their enemy out of a vent of that kind (the vent props'
    /// locator_vent_side / locator_vent_above / locator_vent_floor, whose hatch opens), as
    /// GameObjectSpawnZone::spawnOnLocator does: of the vents within the zone's FromZoneRange, the one nearest the
    /// player. Slashers the level places as corpses (slasher_play_dead) are
    /// spawned with the level, lying still.
    /// </summary>
    public sealed class EnemySpawner : MonoBehaviour
    {
        [SerializeField] private float spawnInterval = 1.5f;

        private const string VentSide = "vent_side";
        private const string VentAbove = "vent_above";
        private const string VentFloor = "vent_floor";
        private const string VentBelow = "vent_below";
        // Onto the tram from over its side (the tram rides: GameObjectSpawnZone's climb_over mode).
        private const string ClimbOver = "climb_over";
        // GameObjectSlasher::initPostSpawn mode 1: stands idle once (AC_STANDING_IDLE) before it decides what to do.
        private const string FrozenIdle = "frozen_idle";
        // How far a lurker looks for the surface it clings to when it appears (GameWorld::getNearestSurface).
        private const float SurfaceSearchRange = 3f;
        // Slashers placed in the level lying as corpses until the player comes close (GameObject type
        // slasher_play_dead, ai::ActionPlayDead).
        private const string PlayDeadType = "slasher_play_dead";
        // The vent clips carry the body out of the wall (FRONT starts it 2.04 m behind the slasher, LEFT/RIGHT
        // 1.78 m to its side) and end it at its root, which is the vent's locator (spawnOnLocator takes the
        // locator's place): the locator stands about a metre out, so the clips begin inside the vent.
        // Within this angle of straight out of the vent the slasher comes out facing the player (FRONT), else it
        // turns out sideways (LEFT/RIGHT), GameObjectSlasher::initPostSpawn's ±45°.
        private const float VentFrontAngle = 45f;

        private readonly List<Transform> _sideVents = new();
        private readonly List<Transform> _ceilingVents = new();
        private readonly List<Transform> _floorVents = new();
        // Where climb_over enemies come up over an edge (GameObjectSpawnZone mode 2 spawns on locator kind 2:
        // GameWorld::addVisualNode files every "locator_rail_climb..." node).
        private readonly List<Transform> _railClimbs = new();
        // Where each spawn locator stood as the level loaded: GameWorld::addVisualNode files a copy of the
        // locator's transform, and spawnOnLocator measures against that copy. A gondola's rail-climb locators ride
        // with it, but the zones that use them (05_tube_01's Q01, around its starting stop) still find them where
        // the gondola set off, and the creature climbs over its rail wherever it now is.
        private readonly Dictionary<Transform, Vector3> _filedAt = new();
        private readonly List<Transform> _bruteLocators = new();
        private readonly List<(ActorDefinition Actor, SlasherBrain Enemy)> _placed = new();
        // The play-dead slashers' bodies: the keep counts leave them out (they are their own object type in the
        // original, which getSpawnKeepCount and getSpawnKeepAliveCount skip, woken or not).
        private readonly HashSet<NecromorphBody> _placedBodies = new();

        private readonly List<SpawnZone> _zones = new();
        private readonly List<float> _timers = new();
        private readonly List<LockState> _locks = new();
        private EnemyFactory _factory;
        private Transform _player;
        private bool _tram;

        public IReadOnlyList<SpawnZone> Zones => _zones;

        /// <summary>The level's enemy factory (the debug panel spawns with it).</summary>
        public EnemyFactory Factory => _factory;

        /// <summary>Enemies the level places itself (the play-dead slashers), with the object that placed them.</summary>
        public IReadOnlyList<(ActorDefinition Actor, SlasherBrain Enemy)> Placed => _placed;

        public void Initialize(LoadedLevel level, EnemyFactory factory, Transform player, LevelEvents events = null)
        {
            _factory = factory;
            _factory.SharedParent = transform;
            _player = player;
            _tram = DeadSpace.Gameplay.Encounters.TramRide.IsTramLevel(level.Root.transform);
            foreach (var node in level.Root.GetComponentsInChildren<Transform>(includeInactive: true))
            {
                if (node.name == "locator_vent_side") _sideVents.Add(node);
                else if (node.name == "locator_vent_above") _ceilingVents.Add(node);
                else if (node.name.StartsWith("locator_vent_floor", System.StringComparison.Ordinal)) _floorVents.Add(node);
                else if (node.name.StartsWith("locator_rail_climb", System.StringComparison.Ordinal)) _railClimbs.Add(node);
                else if (node.name == BruteRig.IntroLocator) _bruteLocators.Add(node);
                else continue;
                _filedAt[node] = node.position;
            }
            foreach (var actor in level.Root.GetComponentsInChildren<ActorDefinition>(includeInactive: true))
            {
                if (ObjectType(actor) == PlayDeadType)
                {
                    var corpse = SpawnSlasher(actor.transform.position, SceneFacing.Of(actor.transform));
                    corpse.PlayDead();
                    if (events != null && actor.HasComponentData("DSLockComponent"))
                    {
                        var corpseLock = new LockState(actor, events);
                        _locks.Add(corpseLock);
                        corpse.WakeLocked = () => corpseLock.IsLocked;
                    }
                    // The live slasher is the corpse: the scene's own copy of its model is not drawn.
                    foreach (var r in actor.GetComponentsInChildren<Renderer>(includeInactive: true)) r.enabled = false;
                    _placed.Add((actor, corpse));
                    _placedBodies.Add(corpse.GetComponent<NecromorphBody>());
                    continue;
                }
                if (!actor.HasComponentData("DSSpawnComponent")) continue;
                LockState lockState = null;
                if (events != null && (actor.HasComponentData("DSLockComponent") || actor.HasComponentData("DSUnlockComponent")))
                {
                    lockState = new LockState(actor, events);
                    _locks.Add(lockState);
                }
                _zones.Add(new SpawnZone(actor, lockState));
                _timers.Add(0f);
            }
            foreach (var zone in _zones)
                if (GondolaFor(zone) is { } gondola) zone.RideWith(gondola);
        }

        /// <summary>
        /// The gondola carrying the rail-climb points within the zone's range, if any. The original measures its zones
        /// and their locators where the level put them, but players see the lockdown on 05_tube_01's gondola fought on
        /// the moving car; its zones, left at the stop, would fall out of their 100 m range a few seconds in and the
        /// wave would stall after its first two creatures.
        /// </summary>
        private Transform GondolaFor(SpawnZone zone)
        {
            if (zone.VentRange <= 0f) return null;
            var rangeSq = zone.VentRange * zone.VentRange;
            foreach (var rail in _railClimbs)
            {
                if ((_filedAt[rail] - zone.Point.position).sqrMagnitude > rangeSq) continue;
                for (var node = rail.parent; node != null; node = node.parent)
                    if (node.TryGetComponent<ActorDefinition>(out var actor) && actor.Prefab != null &&
                        actor.Prefab.EndsWith("/" + DeadSpace.Gameplay.Level.LiftBuilder.GondolaPrefab, System.StringComparison.Ordinal))
                        return node;
            }
            return null;
        }

        private void OnDestroy()
        {
            foreach (var l in _locks) l.Dispose();
        }

        private void Update()
        {
            if (_player == null) return;
            var dt = Time.deltaTime;
            var player = _player.position;
            // KeepCountAlive counts the living; KeepCount every enemy in the world, the dead too until the original
            // would have removed them (GameObjectSpawnZone::onUpdate, GameWorld::getSpawnKeepCount, swarms and
            // play-dead slashers left out: 01_gov_02's three would otherwise hold Q00's scare back for good),
            // which paces a fight's later arrivals. A tram ride (GameModeTram) goes by the living alone.
            var alive = 0;
            var inWorld = 0;
            var brutes = 0;
            foreach (var body in NecromorphBody.All)
            {
                if (body == null || body.Kind == EnemyKind.Swarm || _placedBodies.Contains(body)) continue;
                if (!body.IsDead) alive++;
                if (body.InWorld) inWorld++;
                if (!body.IsDead && body.Kind == EnemyKind.Brute && body.GetComponent<BruteBrain>() is { IsUber: false }) brutes++;
            }
            if (_tram) inWorld = alive;
            for (var i = 0; i < _timers.Count; i++) _timers[i] -= dt;
            if (Survival)
            {
                // The zones waiting their turn go first, oldest first.
                for (var q = 0; q < _queue.Count;)
                {
                    var before = _queue.Count;
                    Consider(_zones.IndexOf(_queue[q]), player, ref alive, ref inWorld, brutes);
                    if (_queue.Count == before) q++;
                }
            }
            for (var i = 0; i < _zones.Count; i++) Consider(i, player, ref alive, ref inWorld, brutes);
        }

        /// <summary>
        /// Survival (GameModeSurvival; GameObjectSpawnZone::OnUpdate's game mode 3): the zones' own KeepCount and
        /// KeepCountAlive don't apply. Instead a zone may send its necromorph out while fewer than 6 are alive with
        /// no (regular) brute among them, or fewer than 2 whatever is about (Tweaks 0x1054, 0x1058). One that may not
        /// waits in a queue of up to 20 (0x105c) and goes first when there is room again.
        /// </summary>
        public bool Survival { get; set; }

        private const int SurvivalAlive = 6, SurvivalAliveWithBrute = 2, SurvivalQueue = 20;
        private readonly List<SpawnZone> _queue = new();

        private static bool SurvivalRoom(int alive, int brutes) =>
            (brutes == 0 && alive < SurvivalAlive) || alive < SurvivalAliveWithBrute;

        private void Consider(int i, Vector3 player, ref int alive, ref int inWorld, int brutes)
        {
            if (i < 0) return;
            var zone = _zones[i];
            var wants = Survival ? zone.WantsSpawn(player, 0, 0) : zone.WantsSpawn(player, inWorld, alive);
            if (!wants)
            {
                if (Survival && !zone.IsActive) _queue.Remove(zone);
                return;
            }
            if (_timers[i] > 0f) return;
            if (Survival)
            {
                if (!SurvivalRoom(alive, brutes))
                {
                    if (!_queue.Contains(zone) && _queue.Count < SurvivalQueue) _queue.Add(zone);
                    return;
                }
                _queue.Remove(zone);
            }
            {

                if (!IsSupported(zone.SpawnType))
                {
                    zone.Skip();
                    return;
                }
                if (IsLurker(zone.SpawnType))
                {
                    zone.OnSpawned(SpawnLurker(zone, player).GetComponent<NecromorphBody>());
                }
                else if (zone.SpawnType is "brute" or "brute_uber")
                {
                    zone.OnSpawned(SpawnBrute(zone, player).GetComponent<NecromorphBody>());
                }
                else if (zone.SpawnType is "pregnant" or "pregnant_uber")
                {
                    zone.OnSpawned(SpawnPregnant(zone, player).GetComponent<NecromorphBody>());
                }
                else if (zone.SpawnType == "swarm")
                {
                    zone.OnSpawned(SpawnSwarm(zone, player).GetComponent<NecromorphBody>());
                }
                else if (IsExploder(zone.SpawnType))
                {
                    zone.OnSpawned(SpawnExploder(zone, player).GetComponent<NecromorphBody>());
                }
                else
                {
                    var clips = Entrance(zone, player, out var position, out var rotation, out var hatch);
                    var brain = SpawnSlasher(position, rotation, uber: zone.SpawnType == "slasher_uber");
                    if (clips != null) brain.PlaySpawn(clips);
                    brain.Scream();
                    if (hatch != null) hatch.Open();
                    zone.OnSpawned(brain.GetComponent<NecromorphBody>());
                }
                _timers[i] = spawnInterval;
                alive++;
                inWorld++;
            }
        }

        /// <summary>A slasher's bare body on <paramref name="parent"/> (see <see cref="EnemyFactory.BuildSlasherPuppet"/>).</summary>
        public (GameObject Root, DeadSpace.Animation.CharacterAnimator Animator) BuildSlasherPuppet(Transform parent) =>
            _factory.BuildSlasherPuppet(parent);

        /// <summary>
        /// ScriptCullEnemies::onTrigger: every live necromorph is taken out of the level at once (the fight left
        /// behind), except the one a hallucination turned real.
        /// </summary>
        public int CullAll()
        {
            var culled = 0;
            foreach (var body in GetComponentsInChildren<NecromorphBody>())
            {
                if (body.IsDead) continue;
                Destroy(body.gameObject);
                culled++;
            }
            return culled;
        }

        /// <summary>Any zone's enemy still alive.</summary>
        public bool AnyAlive
        {
            get
            {
                foreach (var zone in _zones)
                    if (zone.HasLiveEnemy) return true;
                return false;
            }
        }

        /// <summary>A slasher outside any spawn zone (a hallucination turning real), kept with the level's enemies.</summary>
        public SlasherBrain SpawnSlasher(Vector3 position, Quaternion rotation, bool uber = false)
        {
            var brain = _factory.SpawnSlasher(position, rotation, uber);
            brain.transform.SetParent(transform, worldPositionStays: true);
            return brain;
        }

        /// <summary>
        /// A zone's brute, starting its entrance (GameObjectBrute::initPostSpawn: modes 6 and 7 burst in through a
        /// blocker, 8 roars in place). Survival shows neither as a cutscene: Isaac keeps his camera and controls.
        /// </summary>
        public BruteBrain SpawnBrute(SpawnZone zone, Vector3 player)
        {
            var toPlayer = player - zone.Position;
            var brute = _factory.SpawnBrute(zone.Position, Facing(toPlayer, zone.Point.rotation), zone.SpawnType == "brute_uber");
            brute.transform.SetParent(transform, worldPositionStays: true);
            if (zone.SpawnMode == "brute_intro") brute.PlayIntro(Nearest(_bruteLocators, zone.Position), cutscene: !Survival);
            else if (zone.SpawnMode is "brute" or "brute_apparition") brute.PlaySpawnSequence(zone.SpawnMode == "brute_apparition", cutscene: !Survival);
            return brute;
        }

        /// <summary>
        /// A zone's lurker (GameObjectSpawnZone::spawnOnLocator, GameObjectLurker::initPostSpawn). A vent zone uses the
        /// vent of its kind within the zone's FromZoneRange: a floor vent's lurker starts between the vent's two
        /// locators and its hatch opens. Out of range, it starts at the zone. Either way it clings to the surface
        /// nearest where it starts and, for a vent entrance, stands 1 m ahead so that AC_SPAWN_VENT brings it up out
        /// of the opening behind it.
        /// </summary>
        public LurkerBrain SpawnLurker(SpawnZone zone, Vector3 player)
        {
            var position = zone.Position;
            var facing = SceneFacing.Of(zone.Point) * Vector3.forward;
            VentHatch hatch = null;
            var fromVent = zone.SpawnMode is VentFloor or VentBelow or VentSide or VentAbove;
            var vent = PickVent(zone, player);
            if (vent != null)
            {
                position = vent.position;
                facing = SceneFacing.Of(vent) * Vector3.forward;
                if (zone.SpawnMode is VentFloor or VentBelow)
                {
                    var pair = NearestOther(_floorVents, vent);
                    if (pair != null) position = (vent.position + pair.position) * 0.5f;
                    hatch = vent.GetComponentInParent<VentHatch>();
                }
            }

            // The surface by where it starts (the vent, when there is one), not by the zone: a zone point by a wall
            // with its vent in the floor had the lurker lying sideways in the floor.
            if (!CrawlNetwork.NearestSurface(position, SurfaceSearchRange, GameLayers.EnemyObstacleMask, out var surface, out var up))
            {
                surface = position;
                up = Vector3.up;
            }
            position -= up * Vector3.Dot(position - surface, up);
            var forward = Vector3.ProjectOnPlane(facing, up);
            if (forward.sqrMagnitude > 1e-6f && fromVent) position += forward.normalized * LurkerRig.Tuning.SpawnForward;

            var lurker = _factory.SpawnLurker(position, up, forward, uber: zone.SpawnType == "lurker_uber");
            lurker.transform.SetParent(transform, worldPositionStays: true);
            if (zone.SpawnMode == ClimbOver) lurker.PlaySpawn(LurkerRig.Clips.SpawnTram);
            else if (fromVent) lurker.PlaySpawn(LurkerRig.Clips.SpawnVent);
            if (hatch != null) hatch.Open();
            return lurker;
        }

        /// <summary>The wall or ceiling vent locator nearest <paramref name="point"/> within <paramref name="radius"/>, or null.</summary>
        public Transform NearestVent(Vector3 point, float radius)
        {
            Transform best = null;
            var bestDistance = radius;
            foreach (var vents in new[] { _sideVents, _ceilingVents })
                foreach (var vent in vents)
                {
                    var distance = Vector3.Distance(vent.position, point);
                    if (distance >= bestDistance) continue;
                    best = vent;
                    bestDistance = distance;
                }
            return best;
        }

        /// <summary>Where the enemy appears and the clips that bring it in (null: it is simply there).</summary>
        private string[] Entrance(SpawnZone zone, Vector3 player, out Vector3 position, out Quaternion rotation, out VentHatch hatch)
        {
            position = zone.Position;
            rotation = SceneFacing.Of(zone.Point);
            hatch = null;
            if (zone.SpawnMode == FrozenIdle) return new[] { SlasherRig.Clips.StandingIdle };
            if (zone.SpawnMode == ClimbOver)
            {
                // Climbs up over the edge at the rail-climb locator within the zone's range nearest the player
                // (spawnOnLocator), as that locator faces; with none, at the zone as the zone faces
                // (spawnOnTransform). A climb zone sits at the edge facing in, the drop behind it: turned to Isaac
                // instead, the clip came up out of the floor beside or in front of the rail (the final boss's
                // platform has no rail locators at all).
                var rail = PickVent(zone, player);
                if (rail != null)
                {
                    position = rail.position;
                    rotation = SceneFacing.Of(rail);
                }
                return new[] { SlasherRig.Clips.ClamberOverRails };
            }
            // No vent in range: it starts at the zone itself (GameObjectSpawnZone::spawnOnTransform). A ceiling zone
            // without a vent still drops in from above (the tram's roofless rides).
            var vent = PickVent(zone, player);
            if (vent == null && zone.SpawnMode == VentAbove)
            {
                rotation = Facing(player - position, rotation);
                return new[] { SlasherRig.Clips.VentAboveFalling, SlasherRig.Clips.VentAboveLand };
            }
            if (vent == null) return null;
            switch (zone.SpawnMode)
            {
                case VentFloor:
                case VentBelow:
                {
                    // The slasher takes the locator's place and climbs out (AC_SPAWN_VENT_FLOOR) as the hatch swings open.
                    position = vent.position;
                    rotation = SceneFacing.Of(vent);
                    hatch = vent.GetComponentInParent<VentHatch>();
                    return new[] { SlasherRig.Clips.VentFloor };
                }
                case VentAbove:
                {
                    // Drops from the ceiling vent onto the floor below it, facing the player.
                    position = Physics.Raycast(vent.position, Vector3.down, out var floor, 10f, GameLayers.EnemyObstacleMask,
                        QueryTriggerInteraction.Ignore) ? floor.point : zone.Position;
                    rotation = Facing(player - position, rotation);
                    return new[] { SlasherRig.Clips.VentAboveFalling, SlasherRig.Clips.VentAboveLand };
                }
                case VentSide:
                {
                    var outward = SceneFacing.Of(vent) * Vector3.forward;
                    position = vent.position;
                    var toPlayer = player - vent.position;
                    toPlayer.y = 0f;
                    var angle = Vector3.SignedAngle(outward, toPlayer, Vector3.up);
                    if (Mathf.Abs(angle) <= VentFrontAngle)
                    {
                        rotation = Quaternion.LookRotation(outward);
                        return new[] { SlasherRig.Clips.VentSideFront };
                    }
                    // The side clips come out of a vent on the slasher's left (or right) and end facing along the
                    // wall, towards the player: turning right leaves the vent on its right.
                    var turnRight = angle > 0f;
                    rotation = Quaternion.LookRotation(Quaternion.Euler(0f, turnRight ? 90f : -90f, 0f) * outward);
                    return new[] { turnRight ? SlasherRig.Clips.VentSideRight : SlasherRig.Clips.VentSideLeft };
                }
                default:
                    return null;
            }
        }

        /// <summary>
        /// GameObjectSpawnZone::spawnOnLocator: of the vents of the zone's kind within its FromZoneRange, the one
        /// nearest the player; a floor vent must also face the player. Null when there is none (or the zone has no
        /// range): the enemy then starts at the zone itself.
        /// </summary>
        private Transform PickVent(SpawnZone zone, Vector3 player)
        {
            var vents = zone.SpawnMode switch
            {
                VentFloor or VentBelow => _floorVents,
                VentSide => _sideVents,
                VentAbove => _ceilingVents,
                ClimbOver => _railClimbs,
                _ => null,
            };
            if (vents == null || zone.VentRange <= 0f) return null;
            var rangeSq = zone.VentRange * zone.VentRange;
            Transform best = null;
            var bestDistance = float.MaxValue;
            foreach (var vent in vents)
            {
                var filed = _filedAt.TryGetValue(vent, out var at) ? at : vent.position;
                if ((filed - zone.Point.position).sqrMagnitude > rangeSq) continue;
                var toPlayer = player - vent.position;
                if (vents == _floorVents && Vector3.Dot(SceneFacing.Of(vent) * Vector3.forward, toPlayer) < 0f) continue;
                var d = toPlayer.sqrMagnitude;
                if (d >= bestDistance) continue;
                best = vent;
                bestDistance = d;
            }
            return best;
        }

        /// <summary>
        /// A zone placed in a lift's shaft puts its creature in the car, wherever the car is now: 03_water_02's SC02
        /// scare spawns a pregnant in the lift Isaac has just called up, to arrive with it. (The original spawns it
        /// at the zone a quarter second after the call, while the car is still there closing its doors.)
        /// </summary>
        private static Vector3 OnLiftFloor(Vector3 point)
        {
            foreach (var lift in DeadSpace.Gameplay.Level.Lift.All)
                if (lift.InShaft(point)) return new Vector3(point.x, lift.FloorHeight, point.z);
            return point;
        }

        private static string ObjectType(ActorDefinition actor) =>
            actor.TryGetComponentData("ObjectTypeComponent", out var t) ? t["ExportObjectID"].AsString() : string.Empty;

        private static Quaternion Facing(Vector3 direction, Quaternion fallback)
        {
            direction.y = 0f;
            return direction.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(direction) : fallback;
        }

        /// <summary>The other floor-vent locator nearest <paramref name="vent"/> (GameWorld::findClosestLocator).</summary>
        private static Transform NearestOther(List<Transform> vents, Transform vent)
        {
            Transform best = null;
            var bestDistance = float.MaxValue;
            foreach (var other in vents)
            {
                if (other == vent) continue;
                var d = (other.position - vent.position).sqrMagnitude;
                if (d >= bestDistance) continue;
                best = other;
                bestDistance = d;
            }
            return best;
        }

        private static bool IsSupported(string type) =>
            type == "slasher" || type == "slasher_uber" || type == "swarm" || type == "pregnant" || type == "pregnant_uber" ||
            type == "brute" || type == "brute_uber" ||
            IsLurker(type) || IsExploder(type);

        /// <summary>
        /// A zone's pregnant (GameObjectPregnant::initPostSpawn): down from the ceiling vent nearest the player within the
        /// zone's range (SPAWN_VENT_ABOVE_FALLING, _LAND), landing on the floor below it, or at the zone.
        /// </summary>
        private PregnantBrain SpawnPregnant(SpawnZone zone, Vector3 player)
        {
            var vent = zone.SpawnMode == VentAbove ? PickVent(zone, player) : null;
            var position = OnLiftFloor(zone.Position);
            if (vent != null && Physics.Raycast(vent.position, Vector3.down, out var floor, 10f, GameLayers.EnemyObstacleMask,
                    QueryTriggerInteraction.Ignore)) position = floor.point;
            else vent = null;
            var facing = Facing(player - position, zone.Point.rotation);
            var rail = zone.SpawnMode == ClimbOver ? PickVent(zone, player) : null;
            if (rail != null)
            {
                position = rail.position;
                facing = SceneFacing.Of(rail);
            }
            // Over the edge as the zone faces when there is no rail locator (see Entrance).
            else if (zone.SpawnMode == ClimbOver) facing = SceneFacing.Of(zone.Point);
            var brain = _factory.SpawnPregnant(position, facing, zone.SpawnType == "pregnant_uber");
            brain.transform.SetParent(transform, worldPositionStays: true);
            if (zone.SpawnMode == ClimbOver) brain.PlaySpawn(PregnantRig.Clips.SpawnTram);
            else if (vent != null || zone.SpawnMode == VentAbove) brain.PlaySpawn(PregnantRig.Clips.VentAboveFalling, PregnantRig.Clips.VentAboveLand);
            return brain;
        }

        /// <summary>
        /// A zone's swarm creature (GameObjectSwarm::initPostSpawn): it drops from the ceiling vent nearest the player
        /// within the zone's range (SPAWN_ROOF), landing on the floor below it, or starts at the zone.
        /// </summary>
        private SwarmBrain SpawnSwarm(SpawnZone zone, Vector3 player)
        {
            var vent = zone.SpawnMode == VentAbove ? PickVent(zone, player) : null;
            var from = vent != null ? vent.position : zone.Position;
            var position = Physics.Raycast(from, Vector3.down, out var floor, 10f, GameLayers.EnemyObstacleMask,
                QueryTriggerInteraction.Ignore) ? floor.point : from;
            // A little scatter, so a burst of them doesn't stack up in one place.
            var scatter = Random.insideUnitCircle * 0.5f;
            position += new Vector3(scatter.x, 0f, scatter.y);
            var brain = _factory.SpawnSwarm(position, Facing(player - position, zone.Point.rotation));
            brain.transform.SetParent(transform, worldPositionStays: true);
            if (vent != null) brain.PlaySpawn();
            // A zone lets out one at a time: each is a group of its own.
            var group = new SwarmGroup();
            group.Add(brain);
            group.Close();
            return brain;
        }

        private static bool IsExploder(string type) => type == "exploder" || type == "exploder_uber";

        /// <summary>
        /// A zone's exploder (GameObjectExploder::initPostSpawn): out of the floor vent nearest the player within the
        /// zone's range (SPAWN_FLOOR, its hatch opening), else at the zone itself. It has no side or ceiling entrance.
        /// </summary>
        private ExploderBrain SpawnExploder(SpawnZone zone, Vector3 player)
        {
            var uber = zone.SpawnType == "exploder_uber";
            var vent = zone.SpawnMode is VentFloor or VentBelow ? PickVent(zone, player) : null;
            var rail = zone.SpawnMode == ClimbOver ? PickVent(zone, player) : null;
            var position = vent != null ? vent.position : rail != null ? rail.position : zone.Position;
            var toPlayer = player - position;
            toPlayer.y = 0f;
            var rotation = vent != null ? SceneFacing.Of(vent) : rail != null ? SceneFacing.Of(rail)
                : zone.SpawnMode == ClimbOver ? SceneFacing.Of(zone.Point) // over the edge as the zone faces (see Entrance)
                : toPlayer.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(toPlayer) : zone.Point.rotation;
            var brain = _factory.SpawnExploder(position, rotation, uber);
            brain.transform.SetParent(transform, worldPositionStays: true);
            if (vent != null)
            {
                brain.PlaySpawn(ExploderRig.Clips.SpawnFloor);
                vent.GetComponentInParent<VentHatch>()?.Open();
            }
            else if (zone.SpawnMode == ClimbOver) brain.PlaySpawn(ExploderRig.Clips.SpawnTram);
            return brain;
        }

        private static bool IsLurker(string type) => type == "lurker" || type == "lurker_uber";

        private static Transform Nearest(List<Transform> nodes, Vector3 to)
        {
            Transform best = null;
            var bestDistance = float.MaxValue;
            foreach (var node in nodes)
            {
                if (node == null) continue;
                var distance = (node.position - to).sqrMagnitude;
                if (distance < bestDistance) (best, bestDistance) = (node, distance);
            }
            return best;
        }
    }
}
