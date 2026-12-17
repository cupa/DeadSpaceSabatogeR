using System;
using System.Collections.Generic;
using DeadSpace.Audio;
using DeadSpace.Formats.M3g;
using DeadSpace.Gameplay.Player;
using DeadSpace.Gameplay.Weapons;
using DeadSpace.Import;
using DeadSpace.Input;
using DeadSpace.World;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// Brings a loaded level's scene data to life: one event broadcast for the level, lock states, triggers,
    /// doors, usable objects, placed sounds, pickups and the end point. Destroy it with the level.
    /// </summary>
    public sealed class LevelScripting : MonoBehaviour
    {
        private const string DoorPrefabPrefix = "env_door";
        private const string ClosedDoorSuffix = "_closed";

        private const string CinematicType = "cinematic";
        private const string IntroActor = "cinematic_sprawl";
        private const string PowerBoxPrefix = "intobj_powercable";
        private const string PowerCellDockPrefab = "scnobj_powercell_base";
        private const string WeaponRackPrefix = "intobj_locker_plasma";
        private const string StompBoxPrefab = "intobj_stompbox_col";
        // ActorData tests ".m3g/intobj_stompbox" before the "_ag_col" suffix: the zero-G room's boxes are stomp boxes
        // (liftable and breakable) like any other, not static_unbreakable drifters.
        private const string AntigravStompBoxPrefab = "intobj_stompbox_ag_col";
        private const string ControlPanelPrefab = "intobj_control_panel";
        private const string NodeBoxPrefab = "intobj_powernode_box";
        private const string PowerNodeLockPrefab = "intobj_powernodeRoomSign";
        private const string BrokenStompBoxNode = "intobj_stompbox_broken";
        private const string StompBoxBreakClip = "AC_intobj_stompbox_broken_break";
        private const string PropPrefix = "scnobj_";
        private const string CollisionSuffix = "_col";
        private const string AntigravSuffix = "_ag_col";
        // Props ActorData::load makes "static_telekinesis", the ones kinesis can lift: the corpses ".m3g/scnobj_body_03"
        // (scnobj_body_01 / _02 stay where they lie), the severed hands ".m3g/scnobj_corpse_male_right_hand", a single
        // ".m3g/scnobj_gas_canister" (not the "canisters" clusters) and the crates ".m3g/scnobj_crate_col" /
        // "_b_col". Anything "_dementia" is left out: a hallucination's sequence shows and hides those.
        // intobj_explode_can is "explosive" (GameObjectExplosive).
        private static readonly string[] KinesisPrefabs =
            { "scnobj_body_03", "scnobj_corpse_male_right_hand", "scnobj_crate_col", "scnobj_crate_b_col" };
        private const string GasCanisterPrefab = "scnobj_gas_canister";
        private const string CanisterClusterTag = "canisters";
        private const string DementiaTag = "_dementia";

        private static bool IsKinesisProp(string leaf)
        {
            if (leaf.IndexOf(DementiaTag, StringComparison.OrdinalIgnoreCase) >= 0) return false;
            foreach (var prefab in KinesisPrefabs)
                if (leaf.StartsWith(prefab, StringComparison.OrdinalIgnoreCase)) return true;
            return leaf.StartsWith(GasCanisterPrefab, StringComparison.OrdinalIgnoreCase) &&
                   leaf.IndexOf(CanisterClusterTag, StringComparison.OrdinalIgnoreCase) < 0;
        }
        private const string ExplosivePrefab = "intobj_explode_can";

        /// <summary>The level's particle effects (blasts), set before <see cref="Initialize"/>.</summary>
        public Effects.ParticleEffects Effects { get; set; }

        private readonly List<LockState> _locks = new();
        private readonly List<(Transform Actor, LevelTriggers Triggers)> _cinematics = new();

        /// <summary>Broadcasts a checkpoint had seen, set before <see cref="Initialize"/>.</summary>
        public IEnumerable<string> RestoredEvents { get; set; }

        /// <summary>The level objects with checkpoint state.</summary>
        public IEnumerable<ICheckpointState> CheckpointStates(LoadedLevel level) =>
            level.Root.GetComponentsInChildren<ICheckpointState>(includeInactive: true);

        /// <summary>Play the opening cinematic (a new game) instead of letting it end at once.</summary>
        public bool PlayIntro { get; set; }

        /// <summary>The opening cinematic, while it plays.</summary>
        public IntroCinematic Intro { get; private set; }

        /// <summary>The opening cinematic started.</summary>
        public event Action<IntroCinematic> IntroStarted;

        public LevelEvents Events { get; private set; }

        /// <summary>Gravity and air: the zero-G rooms and the flags airlocks switch.</summary>
        public LevelEnvironment Environment { get; private set; }

        /// <summary>The level's fog and its locator_fog_far zones (set going by the game once it knows the mode).</summary>
        public LevelFog Fog { get; private set; }
        public LevelTeams Teams { get; } = new();
        public ObjectiveTracker Objectives { get; private set; }
        public PlayerInteraction Interaction { get; private set; }

        /// <summary>The player walked into a tutorial hint or the chapter title.</summary>
        public event Action<TutorialInfo> TutorialTriggered;


        /// <summary>The player took an item (weapons start their pickup scene).</summary>
        public event Action<Pickup> ItemCollected;

        /// <summary>The player asked to open a power node room: the game asks whether to spend a node.</summary>
        public event Action<PowerNodeLock> NodeLockRequested;

        /// <summary>The player used a store or a bench.</summary>
        public event Action<ShopTerminal> TerminalUsed;

        // What drops are made with.
        private GameAssets _assets;
        private SoundPlayer _sounds;
        private PlayerController _player;
        private PlayerInventory _inventory;

        /// <summary>The player reached the level's end point.</summary>
        public event Action LevelCompleted;

        /// <summary>Counts for logging and tests.</summary>
        public int DoorCount { get; private set; }
        public int LiftCount { get; private set; }
        private readonly List<Lift> _lifts = new();
        public IReadOnlyList<Lift> Lifts => _lifts;
        public int GateCount { get; private set; }
        public int TriggerCount { get; private set; }
        public int EmitterCount { get; private set; }
        public int PickupCount { get; private set; }
        public int ExitCount { get; private set; }
        public int AmbientCount { get; private set; }
        public int KinesisCount { get; private set; }
        public int SolidPropCount { get; private set; }

        /// <summary>The texture sheet of the level's environment objects (scripted corpses wear it). Set before Initialize.</summary>
        public string ObjectsTexture { get; set; }

        public void Initialize(LoadedLevel level, GameAssets assets, SoundPlayer sounds, GameInput input,
            PlayerController player, PlayerInventory inventory)
        {
            Events = gameObject.AddComponent<LevelEvents>();
            Events.Preload(RestoredEvents);
            Environment = new LevelEnvironment();
            Fog = gameObject.AddComponent<LevelFog>();
            _assets = assets;
            _sounds = sounds;
            _player = player;
            _inventory = inventory;
            var playerTransform = player.transform;
            var usables = new List<IInteractable>();
            var lifts = new List<(ActorDefinition actor, LockState lockState)>();
            var liftStops = new List<ActorDefinition>();
            var gondolas = new List<(ActorDefinition actor, LockState lockState, LevelTriggers triggers)>();
            var gondolaStops = new List<ActorDefinition>();
            var objectives = new List<(ActorDefinition actor, LockState lockState)>();
            var objectsByName = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);
            var placedSounds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var pickups = new List<Pickup>();
            Objectives = new ObjectiveTracker(Events);
            Objectives.ResolveTarget = target => _player != null ? Teams.TargetFor(target, _player.transform.position) : target;
            var walls = new DoorFrameFitter.Walls(level.Root.transform);

            var actors = level.Root.GetComponentsInChildren<ActorDefinition>(includeInactive: true);
            CheckpointKeys.Capture(actors);
            ControlDesk controlDesk = null;
            ActorDefinition controlRoom = null;
            foreach (var actor in actors)
            {
                var lockState = actor.HasComponentData("DSLockComponent") || actor.HasComponentData("DSUnlockComponent")
                    ? Track(new LockState(actor, Events))
                    : null;

                LevelTriggers triggers = null;
                if (actor.HasComponentData("DSTriggerComponent") || actor.HasComponentData("DSTriggerListComponent"))
                {
                    triggers = actor.gameObject.AddComponent<LevelTriggers>();
                    triggers.Initialize(actor, Events, lockState, playerTransform);
                    TriggerCount++;
                }

                if (actor.TryGetComponentData("DSTeamComponent", out var team)) AddToTeam(actor, team["Name"].AsString(), triggers);

                var leaf = PrefabLeaf(actor.Prefab);
                var isDoorFrame = leaf.StartsWith(DoorPrefabPrefix, StringComparison.OrdinalIgnoreCase) && !actor.Prefab.Contains("intobj_lift");
                if (isDoorFrame)
                {
                    DoorFrameFitter.Fit(actor.transform, walls);
                    AddCameraVolume(actor.transform);
                    PullFrameForward(actor.transform);
                }
                if (isDoorFrame && BuildDoor(actor, assets, sounds, playerTransform, lockState, triggers, leaf.EndsWith(ClosedDoorSuffix, StringComparison.OrdinalIgnoreCase)))
                {
                    DoorCount++;
                    usables.Add(actor.GetComponent<Door>());
                }
                else if (isDoorFrame)
                {
                    // A frame without panels (env_door_m archway) never opens, so like GameObjectDoor::onOpen
                    // its "use" triggers never fire.
                }
                // Made from the object type alone, like the original: one with nothing to trigger (the test maps') still works.
                else if (string.Equals(leaf, PowerNodeLockPrefab, StringComparison.OrdinalIgnoreCase))
                {
                    var nodeLock = actor.gameObject.AddComponent<PowerNodeLock>();
                    nodeLock.Initialize(triggers, sounds, inventory);
                    nodeLock.Requested += l => NodeLockRequested?.Invoke(l);
                    usables.Add(nodeLock);
                }
                else if (string.Equals(leaf, PowerCellDockPrefab, StringComparison.OrdinalIgnoreCase))
                {
                    // Used by docking a power cell with kinesis, never by hand.
                    actor.gameObject.AddComponent<PowerCellDock>().Initialize(triggers, player.GetComponent<PlayerKinesis>());
                }
                // A lift stop's use triggers fire from its call panel once the lift is on its way (LiftStop.Triggers).
                else if (triggers != null && triggers.Has(TriggerKind.Use) && !leaf.StartsWith(PowerBoxPrefix, StringComparison.OrdinalIgnoreCase)
                         && !LiftBuilder.IsStop(leaf))
                {
                    usables.Add(triggers);
                }

                if (triggers != null && leaf.StartsWith(PowerBoxPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    var box = actor.gameObject.AddComponent<PowerBox>();
                    box.Initialize(triggers, sounds, player);
                    AddShield(box, actor, assets);
                    usables.Add(box);
                }

                if (string.Equals(leaf, "intobj_store", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(leaf, "intobj_bench", StringComparison.OrdinalIgnoreCase))
                {
                    var terminal = actor.gameObject.AddComponent<ShopTerminal>();
                    var kind = leaf.EndsWith("store", StringComparison.OrdinalIgnoreCase) ? ShopTerminal.Kind.Store : ShopTerminal.Kind.Bench;
                    if (kind == ShopTerminal.Kind.Bench) MakeBenchSolid(actor.transform);
                    terminal.Initialize(kind, FindPart(actor.transform, "locator_interactive") ?? actor.transform, sounds, triggers,
                        player, AnimatedParts(actor, assets), TerminalClips(assets, actor.Prefab));
                    terminal.Used += t => TerminalUsed?.Invoke(t);
                    AddTerminalMaterialTracks(actor, terminal, assets);
                    usables.Add(terminal);
                }

                if (leaf == LiftBuilder.LiftPrefab) lifts.Add((actor, lockState));
                else if (leaf == LiftBuilder.GondolaPrefab) gondolas.Add((actor, lockState, triggers));
                else if (leaf == LiftBuilder.GondolaStopPrefab) gondolaStops.Add(actor);
                else if (LiftBuilder.IsStop(leaf)) liftStops.Add(actor);
                else if (leaf == LiftBuilder.GatePrefab)
                {
                    LiftBuilder.BuildGate(actor, lockState, assets, sounds);
                    GateCount++;
                }

                if (actor.HasComponentData("DSSoundComponent"))
                {
                    actor.gameObject.AddComponent<SoundEmitter>().Initialize(actor, sounds, Events, lockState,
                        playerTransform, restoringCheckpoint: RestoredEvents != null);
                    placedSounds.Add(actor.TryGetComponentData("DSSoundComponent", out var sound) ? sound["Identifier"].AsString() : string.Empty);
                    EmitterCount++;
                }

                Pickup item = null;
                if (actor.TryGetComponentData("DSPickupComponent", out var pickup))
                {
                    var point = FindPart(actor.transform, "locator_pickup");
                    // Weapon racks show the weapon itself; anything else gets the game's pickup glow.
                    var isRack = leaf.StartsWith(WeaponRackPrefix, StringComparison.OrdinalIgnoreCase);
                    var visual = isRack
                        ? DisplayedItem(actor.transform)
                        : BuildPickupVisual(assets, point != null ? point : actor.transform);
                    // A rack is a "_col" model like the other furniture: solid, so the pickup scene's camera stops
                    // short of it (the corer's stands where that scene's camera starts). Not the weapon shown on it.
                    var rackMesh = isRack ? actor.transform.Find("mesh") : null;
                    if (rackMesh != null) MakeSolid(rackMesh);
                    item = actor.gameObject.AddComponent<Pickup>();
                    item.Initialize(pickup["ItemType"].AsString(), lockState, triggers, sounds, playerTransform, inventory,
                        player.Arsenal, visual, point);
                    usables.Add(item);
                    pickups.Add(item);
                    item.Collected += taken => ItemCollected?.Invoke(taken);
                    PickupCount++;
                }

                if (IsLocker(leaf))
                {
                    var locker = BuildLocker(actor, assets, item, triggers, sounds);
                    if (item == null) locker.Opened += FillEmptyLocker;
                    usables.Add(locker);
                }
                else if (string.Equals(leaf, NodeBoxPrefab, StringComparison.OrdinalIgnoreCase))
                    usables.Add(BuildNodeBox(actor, assets, sounds, playerTransform, inventory, player));
                else if (string.Equals(leaf, StompBoxPrefab, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(leaf, AntigravStompBoxPrefab, StringComparison.OrdinalIgnoreCase))
                {
                    var box = BuildStompBox(actor, assets, player, item, triggers, sounds);
                    MakeLiftable(box, sounds);
                    if (item == null) box.Broken += broken => Drop(LootTable.Pick(LootSource.Locker, CarriedAmmo()), broken.Centre, arc: true);
                }
                else if (leaf.StartsWith(BruteBlockerPrefab, StringComparison.OrdinalIgnoreCase))
                    BuildBruteBlocker(actor, assets, sounds);
                else if (string.Equals(leaf, ExplosivePrefab, StringComparison.OrdinalIgnoreCase))
                {
                    if (ExplosiveCan.Make(actor.gameObject, sounds, Effects) != null) KinesisCount++;
                }
                else if (leaf.EndsWith(AntigravSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    // ActorData: a model named "..._ag_col" is a static_unbreakable, solid where it stands but loose
                    // in zero gravity, where it drifts (the antigrav chambers' crates and boxes). Not liftable.
                    foreach (var mesh in actor.GetComponentsInChildren<MeshCollider>()) Destroy(mesh);
                    var prop = KinesisObject.Make(actor.gameObject, canUseKinesis: false);
                    if (prop != null)
                    {
                        prop.Sounds = sounds;
                        prop.OnlyLooseInZeroG = true;
                        SolidPropCount++;
                    }
                }
                else if (IsKinesisProp(leaf) ||
                         string.Equals(leaf, PowerCellDock.CellPrefab, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(leaf, PowerCellDock.DeadCellPrefab, StringComparison.OrdinalIgnoreCase))
                {
                    var prop = KinesisObject.Make(actor.gameObject);
                    if (prop != null)
                    {
                        prop.Sounds = sounds;
                        // GameObjectTelekinesable::isMeat: liftable flesh is collision group 0x200, outside a necromorph's mask.
                        if (leaf.StartsWith("scnobj_body_", StringComparison.OrdinalIgnoreCase) ||
                            leaf.StartsWith("scnobj_corpse_", StringComparison.OrdinalIgnoreCase))
                            EnemyPropCollision.AddProps(actor.gameObject);
                        // A dead cell (object type 0x49) is a power cell too, one its socket won't take power from.
                        if (string.Equals(leaf, PowerCellDock.CellPrefab, StringComparison.OrdinalIgnoreCase)) PowerCellDock.MarkCell(prop);
                        else if (string.Equals(leaf, PowerCellDock.DeadCellPrefab, StringComparison.OrdinalIgnoreCase)) PowerCellDock.MarkCell(prop, dead: true);
                        KinesisCount++;
                    }
                }
                else if (leaf.StartsWith(PropPrefix, StringComparison.OrdinalIgnoreCase) &&
                         leaf.EndsWith(CollisionSuffix, StringComparison.OrdinalIgnoreCase) && MakeSolid(actor.transform))
                {
                    SolidPropCount++;
                }

                if (leaf.StartsWith(FloorVentPrefix, StringComparison.OrdinalIgnoreCase)) BuildVentHatch(actor, assets);
                if (ObjectType(actor) == ZeroGType && SceneShapes.TryGetBox(actor, out var zeroG)) Environment.AddZeroGRoom(zeroG);
                if (ObjectType(actor) is VacuumLocator.EnterType or VacuumLocator.ExitType && SceneShapes.TryGetBox(actor, out var air))
                    actor.gameObject.AddComponent<VacuumLocator>()
                        .Initialize(Environment, player.transform, air, ObjectType(actor) == VacuumLocator.EnterType);
                if (ObjectType(actor) == DimType && SceneShapes.TryGetBox(actor, out var dim)) Environment.AddDimZone(dim);
                if (ObjectType(actor) == FogFarType && SceneShapes.TryGetBox(actor, out var far)) Fog.AddFarZone(far);
                if (string.Equals(leaf, OxygenStationPrefab, StringComparison.OrdinalIgnoreCase))
                {
                    var station = actor.gameObject.AddComponent<OxygenStation>();
                    station.Initialize(FindPart(actor.transform, "locator_interactive"), player.GetComponent<PlayerOxygen>(), triggers);
                    usables.Add(station);
                }
                if (ObjectType(actor) == CollisionType && BuildCollisionBox(actor)) CollisionBoxCount++;
                if (ObjectType(actor) == IslandType) BuildIsland(actor);

                if (actor.HasComponentData("DSObjectiveComponent")) objectives.Add((actor, lockState));
                // GameWorld::getObjectByActorName: a name a model's own parts share too (a door's door_02 leaf)
                // means the placed object, the one with gameplay data of its own.
                if (!objectsByName.TryGetValue(actor.name, out var named) ||
                    (!HasGameplayData(named.GetComponent<ActorDefinition>()) && HasGameplayData(actor)))
                    objectsByName[actor.name] = actor.transform;

                if (actor.HasComponentData("DSTutorialComponent"))
                    actor.gameObject.AddComponent<TutorialZone>().Initialize(actor, lockState, playerTransform, info => TutorialTriggered?.Invoke(info));

                if (triggers != null && ObjectType(actor).StartsWith(CinematicType, StringComparison.OrdinalIgnoreCase))
                    _cinematics.Add((actor.transform, triggers));

                // GameWorld matches ".m3g/intobj_control_panel": every variant (_01.._06) is a control panel. Only
                // _01 was built here, which left 06_titan_01's four _03 panels by the second airlock unusable.
                if (leaf.StartsWith(ControlPanelPrefab, StringComparison.OrdinalIgnoreCase))
                {
                    var panel = actor.gameObject.AddComponent<ControlPanel>();
                    panel.Initialize(triggers, lockState, sounds);
                    if (triggers == null)
                    {
                        usables.Add(panel);
                        if (actor.TryGetComponentData("DSTeamComponent", out var panelTeam))
                        {
                            var teamName = panelTeam["Name"].AsString();
                            panel.Used += () => Teams.Leave(teamName, actor);
                        }
                    }
                }

                // GameObjectCinematic2Desk: a control panel with the control room scene's screens on it.
                if (leaf == ControlDesk.Prefab && actor.HasComponentData("NodeComponent") && controlDesk == null)
                {
                    var panel = actor.gameObject.AddComponent<ControlPanel>();
                    panel.Initialize(triggers, lockState, sounds);
                    if (triggers == null) usables.Add(panel);
                    controlDesk = actor.gameObject.AddComponent<ControlDesk>();
                    controlDesk.Initialize(panel);
                }
                if (leaf == ControlRoomCinematic.Prefab && actor.HasComponentData("NodeComponent") && controlRoom == null)
                    controlRoom = actor;

                if (ObjectType(actor) == "corpse" && actor.TryGetComponentData("DSScriptControllerComponent", out var corpse))
                    CorpseCinematic.Build(actor, corpse["Name"].AsString(), corpse["EventType"].AsString(), assets, Events, ObjectsTexture);

                if (ObjectType(actor) == "locator_endlevel")
                {
                    var radius = actor.TryGetComponentData("DSRadiusComponent", out var r) ? r["Radius"].AsFloat(3f) : 3f;
                    var exit = actor.gameObject.AddComponent<LevelExit>();
                    exit.Initialize(playerTransform, lockState, radius);
                    exit.Reached += () => LevelCompleted?.Invoke();
                    ExitCount++;
                }
            }

            if (controlRoom != null)
                ControlRoomCinematic.Build(controlRoom, controlDesk, assets, Events, player);

            foreach (var item in pickups)
                if (item.AnnouncementSound != null && placedSounds.Contains(item.AnnouncementSound)) item.Announces = false;

            foreach (var (actor, lockState, triggers) in gondolas)
            {
                var gondola = LiftBuilder.BuildGondola(actor, lockState, triggers, gondolaStops, assets, sounds, playerTransform);
                if (gondola == null) continue;
                _lifts.Add(gondola);
                LiftCount++;
            }

            foreach (var (actor, lockState) in lifts)
            {
                var lift = LiftBuilder.BuildLift(actor, lockState, liftStops, assets, sounds, playerTransform);
                if (lift == null) continue;
                usables.AddRange(lift.Buttons);
                _lifts.Add(lift);
                LiftCount++;
            }

            foreach (var (actor, lockState) in objectives) Objectives.Add(actor, lockState, objectsByName);
            BuildAmbientAnimations(level, assets);
            BuildHazards(level, player.GetComponent<PlayerHealth>());
            BuildAirlocks(level, playerTransform);
            KinesisObject.StartDrifting(Environment);

            Interaction = player.gameObject.AddComponent<PlayerInteraction>();
            Interaction.Initialize(input, playerTransform, usables, GameLayers.CameraMask);
            Debug.Log($"[LevelScripting] {DoorCount} doors, {LiftCount} lifts, {GateCount} gates, {TriggerCount} trigger sets, " +
                      $"{usables.Count} usable, {EmitterCount} sound emitters, {PickupCount} pickups, {ExitCount} exits, " +
                      $"{Objectives.Count} objectives, {AmbientCount} animated props, {KinesisCount} kinesis props, " +
                      $"{SolidPropCount} solid props, {CollisionBoxCount} collision boxes, {_locks.Count} locks");
        }

        private const string FloorVentPrefix = "intobj_floor_vent";
        private const string ZeroGType = "locator_zerog";
        // lighting_brightness zones (0x6c) are left out: their screen quad sits on layer -1, under the world, so
        // the original never shows them.
        private const string DimType = "lighting_dim";
        private const string FogFarType = "locator_fog_far";
        private const string IslandType = "dementia_island";

        /// <summary>
        /// DementiaIsland::init: a hallucinated place (06_titan_01's snowy "oasis": skydome, ground, blowing sand,
        /// marker), drawn as authored. The island object only hides its meshes of material "mat_col_door_metal_01"
        /// and makes them its collision; here those are collision-only parts already. The copy a "dementia_island"
        /// script controller owns hides its whole "backplate" node and drops its game object (flag 0x100: no physics
        /// body of its own; GameObject::destroy), the rest of its scenery and collision staying in place. The
        /// backplate (a door slab, wall and floor around the doorway) overlaps the corridor the go_to_oasis teleport
        /// lands in, so it goes with all its parts: drawn, it stood in front of the real door, and its collision
        /// boxed the player in.
        /// </summary>
        private static void BuildIsland(ActorDefinition island)
        {
            var scripted = island.TryGetComponentData("DSScriptControllerComponent", out var controller)
                           && controller["EventType"].AsString() == IslandType;
            if (!scripted) return;
            var backplate = FindDescendant(island.transform, IslandBackplate);
            if (backplate == null) return;
            foreach (var renderer in backplate.GetComponentsInChildren<Renderer>(includeInactive: true)) renderer.enabled = false;
            foreach (var collider in backplate.GetComponentsInChildren<Collider>(includeInactive: true)) collider.enabled = false;
        }
        private const string IslandBackplate = "backplate";
        private const string OxygenStationPrefab = "intobj_o2";

        /// <summary>
        /// Airlocks (ScriptAirlock::initPostLevel): each script's member doors, the one marked "vacuum" being the outer
        /// door. "script_airlock" lets the vacuum in (flag 0x80), "script_zerogairlock" vacuum and zero gravity (0x81),
        /// "script_zeroglock" zero gravity only (1).
        /// </summary>
        private void BuildAirlocks(LoadedLevel level, Transform player)
        {
            var actors = level.Root.GetComponentsInChildren<ActorDefinition>(includeInactive: true);
            foreach (var script in actors)
            {
                if (!script.TryGetComponentData("DSScriptControllerComponent", out var controller)) continue;
                var flags = controller["EventType"].AsString() switch
                {
                    "script_airlock" => EnvironmentFlags.Vacuum,
                    "script_zerogairlock" => EnvironmentFlags.Vacuum | EnvironmentFlags.ZeroGravity,
                    "script_zeroglock" => EnvironmentFlags.ZeroGravity,
                    _ => EnvironmentFlags.None,
                };
                if (flags == EnvironmentFlags.None) continue;
                var name = controller["Name"].AsString();
                Door inner = null, outer = null;
                foreach (var member in actors)
                {
                    var door = member.GetComponent<Door>();
                    if (door == null) continue;
                    var type = MemberType(member, name);
                    if (type == null) continue;
                    if (string.Equals(type, "vacuum", StringComparison.OrdinalIgnoreCase)) outer = door;
                    else inner = door;
                }
                if (inner == null && outer == null) continue;
                script.gameObject.AddComponent<Airlock>().Initialize(inner, outer, flags, Environment, player);
            }
        }

        /// <summary>The Type an actor has as a member of <paramref name="script"/> ("" for none given), or null if it isn't one.</summary>
        private static string MemberType(ActorDefinition actor, string script)
        {
            if (actor.TryGetComponentData("DSScriptMemberComponent", out var member) &&
                string.Equals(member["Name"].AsString(), script, StringComparison.OrdinalIgnoreCase)) return member["Type"].AsString();
            if (actor.TryGetComponentData("DSScriptMemberListComponent", out var list))
                foreach (var value in list["ScriptMembers"].AsArray())
                {
                    var entry = value.AsObject();
                    if (string.Equals(entry["Name"].AsString(), script, StringComparison.OrdinalIgnoreCase)) return entry["Type"].AsString();
                }
            return null;
        }
        private const string FloorVentOpenClip = "AC_intobj_floor_vent_open";
        private const string CollisionType = "collision";

        public int CollisionBoxCount { get; private set; }

        /// <summary>A floor vent's doors, shut until an enemy climbs out of it (see <see cref="VentHatch"/>).</summary>
        private static void BuildVentHatch(ActorDefinition vent, GameAssets assets)
        {
            var doors = new List<NodeTrackPlayer>();
            foreach (var part in vent.GetComponentsInChildren<ActorDefinition>(includeInactive: true))
            {
                if (part == vent || !part.name.StartsWith("door", StringComparison.OrdinalIgnoreCase)
                    || !part.TryGetComponentData("GroupComponent", out var group)) continue;
                var door = NodeTrackPlayer.ForGroup(assets.Models, group["FileName"].AsString(), group["GroupName"].AsString(), part.transform);
                if (door != null) doors.Add(door);
            }
            if (doors.Count == 0) return;
            if (!ModelClips.TryGetRange(assets, vent.Prefab, FloorVentOpenClip, out var fromMs, out var toMs)
                && !ModelClips.TryGetRange(assets, vent.Prefab, ModelClips.Prefix(vent.Prefab) + "_open", out fromMs, out toMs))
            {
                fromMs = 0f;
                foreach (var d in doors) toMs = Mathf.Max(toMs, d.Duration);
            }
            vent.gameObject.AddComponent<VentHatch>().Initialize(doors, fromMs, toMs);
        }

        /// <summary>
        /// An invisible blocker ("collision" objects, a BoxShapeComponent in level space): solid to the player,
        /// enemies, the camera and shots, like the level's own collision meshes.
        /// </summary>
        private static bool BuildCollisionBox(ActorDefinition actor)
        {
            if (!SceneShapes.TryGetBox(actor, out var box) || box.size.sqrMagnitude < 1e-6f) return false;
            var blocker = new GameObject("collision_box").AddComponent<BoxCollider>();
            blocker.transform.SetParent(actor.transform, worldPositionStays: false);
            blocker.transform.SetPositionAndRotation(box.center, Quaternion.identity);
            blocker.transform.localScale = Vector3.one;
            blocker.size = box.size;
            return true;
        }

        /// <summary>
        /// Furniture marked "_col" (chairs, tables, lockers, panels) blocks the player and bullets: its meshes
        /// become its collision, as the game builds shapes from the model.
        /// </summary>
        private static bool MakeSolid(Transform prop)
        {
            var any = false;
            foreach (var filter in prop.GetComponentsInChildren<MeshFilter>(includeInactive: true))
            {
                if (filter.sharedMesh == null || filter.GetComponent<Collider>() != null) continue;
                var collider = filter.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = filter.sharedMesh;
                EnemyPropCollision.AddProp(collider);
                any = true;
            }
            return any;
        }

        // The bench's parts that are solid as they fold out (its side panels and its arm); the holograms aren't.
        private static readonly string[] BenchMovingParts = { "panel_01", "panel_02", "holo_arms" };
        // How tall the bench's body stands: above anything he could step up onto.
        private const float BenchBodyHeight = 2f;
        // Room left for him at the spot he stands to use it (his body's radius and a little).
        private const float BenchStandClearance = 0.4f;

        /// <summary>
        /// The scene gives the bench no collision part (the store has one). Its body is a box over its base, standing
        /// to head height so he can't step up on it; its panels and arm each get a box that moves with them as they
        /// fold out.
        /// </summary>
        private static void MakeBenchSolid(Transform bench)
        {
            if (bench.Find("mesh") is { } body && body.TryGetComponent<MeshFilter>(out var baseFilter) && baseFilter.sharedMesh != null)
            {
                var bounds = baseFilter.sharedMesh.bounds;
                var scale = Mathf.Max(1e-3f, body.lossyScale.y);
                var min = bounds.min;
                var max = bounds.max;
                max.y = Mathf.Max(max.y, min.y + BenchBodyHeight / scale);
                // He stands at its front edge to use it (locator_bench): the box stops a body's width short of there.
                if (bench.Find("locator_bench") is { } stand)
                {
                    var at = body.InverseTransformPoint(stand.position);
                    var off = at - bounds.center;
                    var clear = BenchStandClearance / Mathf.Max(1e-3f, body.lossyScale.x);
                    if (Mathf.Abs(off.x) >= Mathf.Abs(off.z))
                    {
                        if (off.x < 0f) min.x = Mathf.Max(min.x, Mathf.Min(at.x + clear, max.x - 0.2f));
                        else max.x = Mathf.Min(max.x, Mathf.Max(at.x - clear, min.x + 0.2f));
                    }
                    else if (off.z < 0f) min.z = Mathf.Max(min.z, Mathf.Min(at.z + clear, max.z - 0.2f));
                    else max.z = Mathf.Min(max.z, Mathf.Max(at.z - clear, min.z + 0.2f));
                }
                var box = body.gameObject.AddComponent<BoxCollider>();
                box.center = (min + max) * 0.5f;
                box.size = max - min;
            }
            foreach (var name in BenchMovingParts)
            {
                if (bench.Find(name + "/mesh") is not { } part || !part.TryGetComponent<MeshFilter>(out var filter) || filter.sharedMesh == null) continue;
                var box = part.gameObject.AddComponent<BoxCollider>();
                box.center = filter.sharedMesh.bounds.center;
                box.size = Vector3.Max(filter.sharedMesh.bounds.size, Vector3.one * 0.05f);
            }
        }

        /// <summary>Whether a scene object carries any of the game's own components (DS*, beyond its model parts).</summary>
        private static bool HasGameplayData(ActorDefinition actor)
        {
            if (actor == null) return false;
            foreach (var component in actor.Components)
                if (component.TypeName != null && component.TypeName.StartsWith("DS", StringComparison.Ordinal)) return true;
            return false;
        }

        private void Start()
        {
            // The opening plays on a new game; otherwise a cinematic ends at once, so what waits for it (the first
            // objective, the movement tutorial) unlocks. Done on the first frame, once every listener is in place.
            foreach (var (actor, triggers) in _cinematics)
            {
                if (PlayIntro && Intro == null && actor.name == IntroActor)
                {
                    Intro = IntroCinematic.Play(actor, _assets, triggers, _player);
                    if (Intro != null)
                    {
                        Intro.Finished += () => Objectives.Refresh();
                        IntroStarted?.Invoke(Intro);
                        continue;
                    }
                }
                triggers.Fire(TriggerKind.End);
            }
            Objectives.Refresh();
        }

        private void OnDestroy()
        {
            Camera.CameraVolumes.Clear();
            Environment?.Dispose();
            Objectives?.Dispose();
            foreach (var l in _locks) l.Dispose();
            _locks.Clear();
        }

        /// <summary>
        /// The "script_team" object owns the team; everything else with the team name is a member. Members
        /// handled here leave when their own triggers fire (a panel used, a locator entered, a pickup taken);
        /// spawn zones and scripts leave from the encounter code.
        /// </summary>
        private void AddToTeam(ActorDefinition actor, string team, LevelTriggers triggers)
        {
            if (ObjectType(actor) == "script_team")
            {
                Teams.SetOwner(team, triggers, actor.transform);
                return;
            }
            Teams.Join(team, actor);
            if (triggers != null)
                triggers.Fired += kind =>
                {
                    if (kind is TriggerKind.Use or TriggerKind.Enter or TriggerKind.Pickup) Teams.Leave(team, actor);
                };
        }

        private LockState Track(LockState lockState)
        {
            _locks.Add(lockState);
            return lockState;
        }

        /// <summary>
        /// Door parts are child actors of the prefab: animated panels ("door_01", "door_02"... with node tracks),
        /// the blocker ("collision_door") and the open / locked holograms. Returns false for door frames without
        /// panels (open archways, sealed doorways), which stay plain scenery.
        /// </summary>
        private static bool BuildDoor(ActorDefinition door, GameAssets assets, SoundPlayer sounds, Transform player,
            LockState lockState, LevelTriggers triggers, bool permanentlyClosed)
        {
            var panels = new List<NodeTrackPlayer>();
            var blockers = new List<Collider>();
            var openSigns = new List<Renderer>();
            var lockedSigns = new List<Renderer>();

            foreach (var part in door.GetComponentsInChildren<ActorDefinition>(includeInactive: true))
            {
                if (part == door) continue;
                var name = part.name;
                if (IsDoorPanel(name) && part.TryGetComponentData("GroupComponent", out var group))
                {
                    var panel = NodeTrackPlayer.ForGroup(assets.Models, group["FileName"].AsString(), group["GroupName"].AsString(), part.transform);
                    if (panel != null) panels.Add(panel);
                }
                else if (name.StartsWith("collision_door", StringComparison.OrdinalIgnoreCase))
                {
                    blockers.AddRange(part.GetComponentsInChildren<Collider>(includeInactive: true));
                }
                else if (name.StartsWith("hol_door_open", StringComparison.OrdinalIgnoreCase))
                {
                    openSigns.AddRange(part.GetComponentsInChildren<Renderer>(includeInactive: true));
                }
                else if (name.StartsWith("hol_door_locked", StringComparison.OrdinalIgnoreCase))
                {
                    lockedSigns.AddRange(part.GetComponentsInChildren<Renderer>(includeInactive: true));
                }
            }

            if (panels.Count == 0) return false;

            var component = door.gameObject.AddComponent<Door>();
            component.Initialize(lockState, triggers, sounds, player, panels,
                ReadDoorTimeline(assets, door.Prefab, panels), blockers, openSigns, lockedSigns, permanentlyClosed);

            // The doorway glow ("door_fog_ani") holds the hologram ("hol_scale_ani").
            var glow = FindDescendant(door.transform, "door_fog_ani");
            if (glow != null)
                door.gameObject.AddComponent<DoorHologram>().Initialize(component, player, glow, FindDescendant(glow, "hol_scale_ani"));
            // An airlock's outer door blows air through while it opens and puffs steam as it seals.
            AirlockVacuum.Build(component, door, assets);
            return true;
        }

        // One depth-biased copy of each material door frames use.
        private static readonly Dictionary<Material, Material> FrameMaterials = new();

        /// <summary>
        /// A door frame's floor runs on into the room it stands in (06_titan_reactor_01's env_door_s overlaps
        /// env_room_s_cap's floor by 0.41 m at the same height). The original's 16-bit depth buffer rounds the two
        /// to the same depth and its GL_LEQUAL test lets one win every time; at this depth precision the rotated
        /// frame's depth differs from the room's by rounding noise and the two flicker. The frame's own "mesh" is
        /// drawn with a small depth bias so it wins every time.
        /// </summary>
        private static void PullFrameForward(Transform frame)
        {
            var part = frame.Find("mesh");
            var renderer = part != null ? part.GetComponent<Renderer>() : null;
            if (renderer == null) return;
            var materials = renderer.sharedMaterials;
            for (var i = 0; i < materials.Length; i++)
            {
                var material = materials[i];
                if (material == null || material.renderQueue >= (int)UnityEngine.Rendering.RenderQueue.Transparent) continue;
                if (!FrameMaterials.TryGetValue(material, out var biased) || biased == null)
                {
                    biased = new Material(material) { name = material.name + " (door frame)" };
                    biased.SetFloat("_OffsetFactor", -1f);
                    biased.SetFloat("_OffsetUnits", -1f);
                    FrameMaterials[material] = biased;
                }
                materials[i] = biased;
            }
            renderer.sharedMaterials = materials;
        }

        /// <summary>
        /// The door frame's wall thickness is kept clear of the camera: its own "mesh" part and its wall collision
        /// (as deep as the room walls around it), in the frame's space, with a few centimetres to spare.
        /// </summary>
        private static void AddCameraVolume(Transform frame)
        {
            var bounds = new Bounds();
            var any = false;
            foreach (var part in frame.GetComponentsInChildren<Transform>(includeInactive: true))
            {
                var isFrame = part.parent == frame && part.name == "mesh";
                var isWall = part.parent != null && part.parent.parent == frame &&
                             part.parent.name.StartsWith("collision_wall", StringComparison.OrdinalIgnoreCase);
                var shape = isFrame ? part.GetComponent<MeshFilter>()?.sharedMesh
                    : isWall ? part.GetComponent<MeshCollider>()?.sharedMesh : null;
                if (shape == null) continue;
                var mesh = shape.bounds;
                var toFrame = frame.worldToLocalMatrix * part.localToWorldMatrix;
                for (var i = 0; i < 8; i++)
                {
                    var corner = toFrame.MultiplyPoint3x4(mesh.center + Vector3.Scale(mesh.extents,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                    if (any) bounds.Encapsulate(corner);
                    else bounds = new Bounds(corner, Vector3.zero);
                    any = true;
                }
            }
            if (!any) return;
            bounds.Expand(new Vector3(0f, 0f, 0.1f));
            Camera.CameraVolumes.Add(frame, bounds);
        }

        /// <summary>Sliding panels are "door_01", "door_02"... in most models, a single "door" in the mines.</summary>
        private static bool IsDoorPanel(string name) =>
            name.StartsWith("door_0", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "door", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// The panels' tracks hold a full open-and-close cycle; the model's clip definitions
        /// ("AC_env_door_s_opening" / "_closing") say which part is which.
        /// </summary>
        private static DoorTimeline ReadDoorTimeline(GameAssets assets, string prefab, List<NodeTrackPlayer> panels)
        {
            var clip = ModelClips.Prefix(prefab);
            var timeline = ModelClips.Timeline(assets, prefab, clip + "_opening", clip + "_closing");
            // GameObjectDoor rests a shut door on its "_closed" clip.
            if (timeline.HasValue)
                return ModelClips.TryGetRange(assets, prefab, clip + "_closed", out var closedAt, out _)
                    ? timeline.Value.WithClosedAt(closedAt)
                    : timeline.Value;

            var durationMs = 0f;
            foreach (var panel in panels) durationMs = Mathf.Max(durationMs, panel.Duration);
            return CycleTimeline(panels, durationMs);
        }

        /// <summary>
        /// A door model without clip definitions (env_door_s_b, _div, _airlock_02) still carries the whole open and
        /// close cycle on its panel tracks: the door is open where the panels are furthest from where they start.
        /// Playing the whole track as "opening" drew the door shut again while it counted as open.
        /// </summary>
        private static DoorTimeline CycleTimeline(List<NodeTrackPlayer> panels, float durationMs)
        {
            if (durationMs <= 0f) return DoorTimeline.WholeTrack(durationMs);
            const int Samples = 64;
            var start = new List<Vector3>();
            foreach (var panel in panels)
            {
                panel.Apply(0f);
                start.Add(panel.Target.localPosition);
            }
            float peakMs = durationMs, peak = -1f, endOffset = 0f;
            for (var i = 0; i <= Samples; i++)
            {
                var t = durationMs * i / Samples;
                var offset = 0f;
                for (var p = 0; p < panels.Count; p++)
                {
                    panels[p].Apply(t);
                    offset = Mathf.Max(offset, Vector3.Distance(start[p], panels[p].Target.localPosition));
                }
                if (offset > peak + 1e-4f)
                {
                    peak = offset;
                    peakMs = t;
                }
                if (i == Samples) endOffset = offset;
            }
            foreach (var panel in panels) panel.Apply(0f);
            // A track that ends open is a plain opening.
            if (peak <= 0f || endOffset > peak * 0.5f) return DoorTimeline.WholeTrack(durationMs);
            return new DoorTimeline(0f, peakMs, peakMs, durationMs);
        }

        /// <summary>
        /// Damage zones (locator_damagezone) and environmental hazard scripts (ScriptEnvHazard::initPostLevel):
        /// the script's door malfunctions and its damage zone hurts until the door is held in stasis.
        /// </summary>
        private static void BuildHazards(LoadedLevel level, PlayerHealth player)
        {
            var zones = new Dictionary<ActorDefinition, DamageZone>();
            foreach (var actor in level.Root.GetComponentsInChildren<ActorDefinition>(includeInactive: true))
                if (DamageZone.Build(actor, player) is { } zone) zones[actor] = zone;

            foreach (var script in level.Root.GetComponentsInChildren<ActorDefinition>(includeInactive: true))
            {
                if (!script.TryGetComponentData("DSScriptControllerComponent", out var controller)
                    || controller["EventType"].AsString() != "script_envhazard") continue;
                var name = controller["Name"].AsString();
                Door door = null;
                var flesh = false;
                DamageZone damage = null;
                foreach (var member in level.Root.GetComponentsInChildren<ActorDefinition>(includeInactive: true))
                {
                    if (!member.TryGetComponentData("DSScriptMemberComponent", out var m) || m["Name"].AsString() != name) continue;
                    if (door == null && member.GetComponent<Door>() is { } d)
                    {
                        door = d;
                        flesh = member.Prefab != null && member.Prefab.Contains("env_flesh_processing");
                    }
                    if (zones.TryGetValue(member, out var z)) damage ??= z;
                }
                if (door == null) continue;
                // GameObjectDoor::setEnvHazardMode: the government door's speeds (Tweaks 0xd48-0xd54), the
                // flesh processing door's (0xd58-0xd64).
                door.SetHazard(new Vector2(3f, 6f), flesh ? new Vector2(4f, 7f) : new Vector2(5f, 10f));
                var stasis = door.GetComponent<DeadSpace.Gameplay.Combat.Stasis>();
                if (damage != null && stasis != null) stasis.StateChanged += on => damage.Active = !on;
            }
        }

        /// <summary>
        /// Every animated prop part (M3GAnimatorComponent with node tracks) loops, except the parts an object
        /// drives itself: door panels, airlock vacuum effects, locker doors, power box shields, the gate's bars and
        /// everything on a lift.
        /// </summary>
        private void BuildAmbientAnimations(LoadedLevel level, GameAssets assets)
        {
            var ambient = _ambient = gameObject.AddComponent<AmbientAnimations>();
            foreach (var part in level.Root.GetComponentsInChildren<ActorDefinition>(includeInactive: true))
            {
                if (!part.TryGetComponentData("M3GAnimatorComponent", out var animator)
                    || !part.TryGetComponentData("GroupComponent", out var group)
                    || IsDrivenPart(part)) continue;
                var player = NodeTrackPlayer.ForGroup(assets.Models, group["FileName"].AsString(), group["GroupName"].AsString(), part.transform);
                ambient.Add(player, animator["BaseTime"].AsFloat(), part.gameObject);
            }
            // Looping material tracks (texture scroll, fades) of every model file the level's meshes come from.
            var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var part in level.Root.GetComponentsInChildren<ActorDefinition>(includeInactive: true))
                if (part.TryGetComponentData("MeshComponent", out var mesh))
                    files.Add(mesh["VertexBuffer"].AsObject()["asset"].AsString());
            foreach (var (instance, root) in _pickupGlows) AddTrackedNodes(root, instance, ambient);
            if (_pickupGlows.Count > 0) files.Add(PickupGlowModel);
            foreach (var file in files)
            {
                var model = string.IsNullOrEmpty(file) ? null : assets.Models.Get(file);
                if (model == null) continue;
                foreach (var appearance in model.OfType<DeadSpace.Formats.M3g.M3gAppearance>())
                {
                    if (appearance.AnimationTracks.Count > 0) ambient.AddMaterial(appearance, assets.Materials.Get(appearance, file));
                    if (TextureScrolls.TryGetValue(appearance.Name ?? string.Empty, out var scroll)) ambient.AddScroll(assets.Materials.Get(appearance, file), scroll);
                }
            }
            var flicker = gameObject.AddComponent<FlickerLights>();
            flicker.Initialize(level.Root.transform);
            var fades = gameObject.AddComponent<ProximityFades>();
            fades.Initialize(level.Root.transform);
            var fires = gameObject.AddComponent<FireFlipbooks>();
            fires.Initialize(level.Root.transform);
            AmbientCount = ambient.Count + ambient.MaterialCount + flicker.Count + fades.Count + fires.Count;
        }

        // GameWorld::initBasics: materials the game scrolls itself, in texture widths a millisecond (Tweaks
        // 0x334/0x338 for the smoke, 0x33c/0x340 for the particle cards).
        private static readonly Dictionary<string, Vector2> TextureScrolls = new(StringComparer.OrdinalIgnoreCase)
        {
            ["mat_fade_fog"] = new Vector2(5e-5f, 5e-5f),
            ["mat_uv_particle"] = new Vector2(2.5e-4f, 0f),
        };

        private static bool IsDrivenPart(ActorDefinition part)
        {
            var name = part.name;
            if (IsDoorPanel(name) || name.StartsWith("door_left", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("door_right", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("shield", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("bars", StringComparison.OrdinalIgnoreCase)) return true;
            // An airlock's vacuum effect plays only as its door moves.
            if (part.GetComponentInParent<AirlockVacuum>(includeInactive: true) != null) return true;
            // Locker doors (door_l / door_r on the small lockers) swing only when opened.
            if (name.StartsWith("door", StringComparison.OrdinalIgnoreCase) && part.transform.parent != null
                && part.transform.parent.GetComponent<ActorDefinition>() is { } owner && IsLocker(PrefabLeaf(owner.Prefab))) return true;
            var prefab = part.Prefab ?? string.Empty;
            // The final fight's control panel flips once as it comes online (BossReactor).
            if (prefab.Contains(BossReactor.FlipPrefab)) return true;
            return prefab.Contains(LiftBuilder.LiftPrefab) || prefab.Contains(LiftBuilder.GatePrefab) || prefab.Contains("intobj_powernode_box")
                   || prefab.Contains("/intobj_store") || prefab.Contains("/intobj_bench") || prefab.Contains("/" + BruteBlockerPrefab)
                   || prefab.Contains("/" + LiftBuilder.GondolaStopPrefab + "/");
        }

        /// <summary>Every part of <paramref name="actor"/> that carries node tracks (the store's shutters, the bench's arms).</summary>
        private static List<NodeTrackPlayer> AnimatedParts(ActorDefinition actor, GameAssets assets)
        {
            var parts = new List<NodeTrackPlayer>();
            foreach (var part in actor.GetComponentsInChildren<ActorDefinition>(includeInactive: true))
            {
                if (!part.HasComponentData("M3GAnimatorComponent") || !part.TryGetComponentData("GroupComponent", out var group)) continue;
                var track = NodeTrackPlayer.ForGroup(assets.Models, group["FileName"].AsString(), group["GroupName"].AsString(), part.transform);
                if (track == null) continue;
                // The store's lens flares are shown only by their clip (Store state 9).
                track.ApplyVisibility = true;
                parts.Add(track);
            }
            return parts;
        }

        /// <summary>
        /// The terminal's material tracks (the store's lens flares scroll their textures as they sweep), posed on the
        /// same timeline as its parts: every animated appearance of the model that something of the terminal draws with.
        /// </summary>
        private static void AddTerminalMaterialTracks(ActorDefinition actor, ShopTerminal terminal, GameAssets assets)
        {
            var used = new HashSet<Material>();
            foreach (var r in actor.GetComponentsInChildren<Renderer>(includeInactive: true))
                foreach (var m in r.sharedMaterials)
                    if (m != null) used.Add(m);
            var files = new HashSet<string>();
            foreach (var part in actor.GetComponentsInChildren<ActorDefinition>(includeInactive: true))
                if (part.TryGetComponentData("GroupComponent", out var group)) files.Add(group["FileName"].AsString());
            DeadSpace.Gameplay.Player.ModelTimelineTracks tracks = null;
            foreach (var file in files)
            {
                var model = assets.Models.Get(file);
                if (model == null) continue;
                foreach (var appearance in model.OfType<M3gAppearance>())
                {
                    if (appearance.AnimationTracks.Count == 0) continue;
                    var material = assets.Materials.Get(appearance, file);
                    if (!used.Contains(material)) continue;
                    if (tracks == null)
                    {
                        tracks = actor.gameObject.AddComponent<DeadSpace.Gameplay.Player.ModelTimelineTracks>();
                        tracks.Initialize(() => terminal.TimelineMs);
                    }
                    tracks.AddMaterial(appearance, material);
                }
            }
        }

        private static readonly string[] TerminalClipNames =
            { "approach", "leave", "idle", "open", "open_idle", "closed", "new_suit_enter", "new_suit_exit", "progress_lens_flare" };

        /// <summary>The store's and bench's clips ("AC_intobj_store_approach"...) as millisecond ranges, by short name.</summary>
        private static Dictionary<string, Vector2> TerminalClips(GameAssets assets, string prefab)
        {
            var clips = new Dictionary<string, Vector2>();
            var prefix = ModelClips.Prefix(prefab) + "_";
            foreach (var name in TerminalClipNames)
                if (ModelClips.TryGetRange(assets, prefab, prefix + name, out var from, out var to)) clips[name] = new Vector2(from, to);
            return clips;
        }

        private const string BruteBlockerPrefab = "intobj_bruteBlocker";

        /// <summary>A brute's barricade: its parts hold still on the break clip's first frame until a brute bursts through.</summary>
        private static void BuildBruteBlocker(ActorDefinition blocker, GameAssets assets, SoundPlayer sounds)
        {
            var clip = ModelClips.Prefix(blocker.Prefab) + "_break";
            if (!ModelClips.TryGetRange(assets, blocker.Prefab, clip, out var fromMs, out var toMs)
                && !ModelClips.TryGetRange(assets, blocker.Prefab, clip.Substring(3), out fromMs, out toMs))
            {
                Debug.LogWarning($"[LevelScripting] {blocker.name}: no {clip} clip; the blocker will not break.");
                return;
            }
            blocker.gameObject.AddComponent<BruteBlocker>().Initialize(AnimatedParts(blocker, assets), fromMs, toMs, sounds);
        }

        /// <summary>Locker doors swing on their node tracks; the model's "_open" clip says how far.</summary>
        /// <summary>
        /// Lockers come in several models (intobj_locker_col, the government sector's _02 versions, small and foot
        /// lockers); all open the same way. Weapon racks (intobj_locker_plasmacutter, _ripper...) and scenery
        /// lockers (scnobj_*) are not lockers.
        /// </summary>
        private static readonly System.Text.RegularExpressions.Regex LockerName =
            new("^intobj_(foot)?locker(_small)?(_02)?_col$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        private static bool IsLocker(string leaf) => LockerName.IsMatch(leaf);

        private static Locker BuildLocker(ActorDefinition locker, GameAssets assets, Pickup item, LevelTriggers triggers, SoundPlayer sounds)
        {
            var doors = new List<NodeTrackPlayer>();
            foreach (var part in locker.GetComponentsInChildren<ActorDefinition>(includeInactive: true))
            {
                if (part == locker || !part.name.StartsWith("door", StringComparison.OrdinalIgnoreCase)
                    || !part.TryGetComponentData("GroupComponent", out var group)) continue;
                var door = NodeTrackPlayer.ForGroup(assets.Models, group["FileName"].AsString(), group["GroupName"].AsString(), part.transform);
                if (door != null) doors.Add(door);
            }
            // A variant without its own clip (footlocker_small_02) opens like the original model.
            var clip = ModelClips.Prefix(locker.Prefab) + "_open";
            if (!ModelClips.TryGetRange(assets, locker.Prefab, clip, out var fromMs, out var toMs)
                && !ModelClips.TryGetRange(assets, locker.Prefab, clip.Replace("_02_", "_"), out fromMs, out toMs))
            {
                fromMs = 0f;
                foreach (var d in doors) toMs = Mathf.Max(toMs, d.Duration);
            }
            var component = locker.gameObject.AddComponent<Locker>();
            component.Initialize(doors, fromMs, toMs, FindPart(locker.transform, "locator_interactive"), item, triggers, sounds);
            return component;
        }

        /// <summary>The box as placed is its "mesh" part; the smashed one is a separate node of the same model.</summary>
        private static StompBox BuildStompBox(ActorDefinition box, GameAssets assets, PlayerController player, Pickup item,
            LevelTriggers triggers, SoundPlayer sounds)
        {
            var intact = FindPart(box.transform, "mesh");
            // The scene gives the box no collision part: its own mesh is what shots and the player run into.
            if (intact != null) MakeSolid(intact);
            GameObject broken = null;
            var chunks = new List<NodeTrackPlayer>();
            if (AssetPaths.TrySplitModelPath(box.Prefab, out var model, out _)
                && assets.Models.FindNode(model, BrokenStompBoxNode) is DeadSpace.Formats.M3g.M3gNode node)
            {
                var built = assets.ModelBuilder.Build(node, model, box.transform);
                broken = built.Root;
                CollectTracks(node, built, chunks);
            }
            ModelClips.TryGetRange(assets, box.Prefab, StompBoxBreakClip, out var breakFrom, out var breakTo);
            var component = box.gameObject.AddComponent<StompBox>();
            component.Initialize(player, item, triggers, sounds, intact != null ? intact.gameObject : null, broken, chunks, breakFrom, breakTo);
            return component;
        }

        /// <summary>
        /// Kinesis can carry an unbroken stomp box: its box collider and body take over from the mesh collider (a
        /// moving body can't have a concave one), and a throw that lands hard smashes it.
        /// </summary>
        private void MakeLiftable(StompBox box, SoundPlayer sounds)
        {
            var meshColliders = box.GetComponentsInChildren<MeshCollider>();
            var prop = KinesisObject.Make(box.gameObject);
            if (prop == null) return;
            foreach (var mesh in meshColliders) Destroy(mesh);
            prop.Sounds = sounds;
            prop.DriftsInZeroG = true;
            // Thrown, it breaks at the first thing it touches (GameObjectTelekinesable::contactProcessed).
            prop.ThrownContact += () => box.TakeHit(default);
            KinesisCount++;
        }

        // ---- items left by containers and enemies ----

        /// <summary>
        /// GameObjectLocker::open: a locker the level put nothing in still holds something. A power node box gives
        /// a node; any other locker a random item (<see cref="LootTable"/>), standing at its locator_pickup.
        /// </summary>
        private void FillEmptyLocker(Locker locker)
        {
            // The test is on the object's name, as the original's.
            var item = locker.name.IndexOf(NodeBoxPrefab, StringComparison.OrdinalIgnoreCase) >= 0
                ? NodeItem
                : LootTable.Pick(LootSource.Locker, CarriedAmmo());
            var point = FindPart(locker.transform, "locator_pickup");
            var drop = Drop(item, point != null ? point.position : locker.transform.position, arc: false);
            if (drop != null) drop.SetOwner(locker.transform);
        }

        /// <summary>
        /// Leaves <paramref name="itemType"/> in the world (GameObject::dropPickup): a pickup in the game's glow that
        /// Interact takes. With <paramref name="arc"/> (dropPickupArc, GameObjectPickup::doSpawnArc) its body is
        /// woken and it falls to the floor from where it was dropped (stays there, in zero G); without
        /// (dropPickupStill) it stays where it was put. Null for no item.
        /// </summary>
        public Pickup Drop(string itemType, Vector3 position, bool arc)
        {
            if (string.IsNullOrEmpty(itemType) || _player == null) return null;
            var item = new GameObject("dropped_" + itemType.ToLowerInvariant()).AddComponent<Pickup>();
            item.transform.SetParent(transform, worldPositionStays: false);
            item.transform.position = position;
            item.Initialize(itemType, null, null, _sounds, _player.transform, _inventory, _player.Arsenal,
                BuildPickupVisual(_assets, item.transform));
            item.Collected += taken => ItemCollected?.Invoke(taken);
            Interaction?.Add(item);
            if (arc) item.gameObject.AddComponent<DroppedPickup>();
            return item;
        }

        /// <summary>An enemy's random drop as it dies (GameObjectNecromorph::onDeath), let go at its body.</summary>
        public void DropLoot(LootSource source, Vector3 position) =>
            Drop(LootTable.Pick(source, CarriedAmmo()), position, arc: true);

        // The ammo of each weapon Isaac has, with how full its slots are (GameObject::pickRandomAmmoPickup weighs
        // the emptier ones up).
        private readonly List<(string Item, float Fill)> _carriedAmmo = new();

        private IReadOnlyList<(string Item, float Fill)> CarriedAmmo()
        {
            _carriedAmmo.Clear();
            var arsenal = _player != null ? _player.Arsenal : null;
            if (arsenal == null || !_player.IsArmed) return _carriedAmmo;
            foreach (var definition in WeaponCatalog.All)
            {
                if (!arsenal.Owns(definition) || definition.InfiniteAmmo) continue;
                var max = Mathf.Max(1, arsenal.MaxReserve(definition));
                _carriedAmmo.Add((definition.AmmoItem, Mathf.Clamp01((float)arsenal.Get(definition).ReserveAmmo / max)));
            }
            return _carriedAmmo;
        }

        /// <summary>A player for every node under <paramref name="node"/> that carries keyframe tracks.</summary>
        private static void CollectTracks(DeadSpace.Formats.M3g.M3gNode node, ModelInstance built, List<NodeTrackPlayer> players)
        {
            if (node.AnimationTracks.Count > 0 && built[node] != null) players.Add(new NodeTrackPlayer(built[node], node.AnimationTracks));
            if (node is not DeadSpace.Formats.M3g.M3gGroup group) return;
            foreach (var child in group.Children)
                if (child is DeadSpace.Formats.M3g.M3gNode childNode) CollectTracks(childNode, built, players);
        }

        /// <summary>
        /// A power node box. Interact swings its door open on its node track over the model's "_open" clip, and
        /// inside is a Power Node (GameObjectLocker::open drops item 0xE for intobj_powernode_box).
        /// </summary>
        private NodeBox BuildNodeBox(ActorDefinition actor, GameAssets assets, SoundPlayer sounds, Transform playerTransform,
            PlayerInventory inventory, PlayerController player)
        {
            var doors = new List<NodeTrackPlayer>();
            foreach (var part in actor.GetComponentsInChildren<ActorDefinition>(includeInactive: true))
            {
                if (part == actor || !part.name.StartsWith("door", StringComparison.OrdinalIgnoreCase)
                    || !part.TryGetComponentData("GroupComponent", out var group)) continue;
                var door = NodeTrackPlayer.ForGroup(assets.Models, group["FileName"].AsString(), group["GroupName"].AsString(), part.transform);
                if (door != null) doors.Add(door);
            }
            if (!ModelClips.TryGetRange(assets, actor.Prefab, ModelClips.Prefix(actor.Prefab) + "_open", out var fromMs, out var toMs))
            {
                fromMs = 0f;
                foreach (var d in doors) toMs = Mathf.Max(toMs, d.Duration);
            }

            var box = actor.gameObject.AddComponent<NodeBox>();
            box.Initialize(doors, fromMs, toMs, FindPart(actor.transform, "locator_interactive"), FindPart(actor.transform, "locator_pickup"),
                sounds, opened =>
                {
                    var reward = new GameObject("node_box_reward").AddComponent<Pickup>();
                    reward.transform.SetParent(opened.RewardPoint, worldPositionStays: false);
                    reward.Initialize(NodeItem, null, null, sounds, playerTransform, inventory, player.Arsenal,
                        BuildPickupVisual(assets, reward.transform), opened.Panel);
                    reward.SetOwner(opened.transform);
                    reward.Collected += taken => ItemCollected?.Invoke(taken);
                    Interaction?.Add(reward);
                });
            return box;
        }

        private const string NodeItem = "NODE";

        /// <summary>A shielded power box: its "shield" part slides open over the model's clip of the same name.</summary>
        private static void AddShield(PowerBox box, ActorDefinition actor, GameAssets assets)
        {
            foreach (var part in actor.GetComponentsInChildren<ActorDefinition>(includeInactive: true))
            {
                if (part == actor || !part.name.StartsWith("shield", StringComparison.OrdinalIgnoreCase)
                    || !part.TryGetComponentData("GroupComponent", out var group)) continue;
                var track = NodeTrackPlayer.ForGroup(assets.Models, group["FileName"].AsString(), group["GroupName"].AsString(), part.transform);
                if (track == null) return;
                if (!ModelClips.TryGetRange(assets, actor.Prefab, ModelClips.Prefix(actor.Prefab), out var fromMs, out var toMs))
                {
                    fromMs = 0f;
                    toMs = track.Duration;
                }
                box.SetShield(track, fromMs, toMs);
                return;
            }
        }

        internal static Transform FindDescendant(Transform owner, string name)
        {
            foreach (var t in owner.GetComponentsInChildren<Transform>(includeInactive: true))
                if (t != owner && string.Equals(t.name, name, StringComparison.OrdinalIgnoreCase)) return t;
            return null;
        }

        private static Transform FindPart(Transform owner, string prefix)
        {
            foreach (Transform part in owner)
                if (part.name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return part;
            return null;
        }

        /// <summary>The item displayed on a weapon rack: its part that isn't the rack mesh or a locator.</summary>
        private static GameObject DisplayedItem(Transform rack)
        {
            foreach (Transform part in rack)
                if (part.name != "mesh" && !part.name.StartsWith("locator", StringComparison.OrdinalIgnoreCase)) return part.gameObject;
            return null;
        }

        private const string PickupGlowModel = "models/fx_pickup.m3g";
        // A pickup is a physics sphere of this radius (tweak 0xd6c) resting where it was placed: the glow sits at
        // its centre, clear of the floor.
        private const float PickupRadius = 0.1f;
        private AmbientAnimations _ambient;
        private readonly List<(ModelInstance Instance, DeadSpace.Formats.M3g.M3gNode Root)> _pickupGlows = new();

        /// <summary>
        /// Pickups have no model in the scene; show the game's pickup glow (fx_pickup) in their place. Its two planes
        /// circle and fade on the model's own tracks (looped with the level's ambient animation) and turn to face the camera.
        /// </summary>
        private GameObject BuildPickupVisual(GameAssets assets, Transform parent)
        {
            var file = assets.Models.Get(PickupGlowModel);
            if (file == null) return null;
            foreach (var node in file.Roots)
            {
                if (node is not DeadSpace.Formats.M3g.M3gNode root || root.Parent != null) continue;
                var instance = assets.ModelBuilder.Build(root, PickupGlowModel, parent);
                instance.Root.transform.position += Vector3.up * PickupRadius;
                // Like GameObjectPickup, the model's first child (fx_pickup_model) always faces the camera.
                if (root is DeadSpace.Formats.M3g.M3gGroup { Children: { Count: > 0 } children } && instance[children[0]] is { } facing)
                    facing.gameObject.AddComponent<Effects.CameraFacing>();
                if (_ambient != null) AddTrackedNodes(root, instance, _ambient); // built after the level (node box rewards)
                else _pickupGlows.Add((instance, root));
                return instance.Root;
            }
            return null;
        }

        private static void AddTrackedNodes(DeadSpace.Formats.M3g.M3gNode node, ModelInstance instance, AmbientAnimations ambient)
        {
            if (node.AnimationTracks.Count > 0 && instance[node] != null)
                ambient.Add(new NodeTrackPlayer(instance[node], node.AnimationTracks), 0f, instance.Root);
            if (node is not DeadSpace.Formats.M3g.M3gGroup group) return;
            foreach (var child in group.Children)
                if (child is DeadSpace.Formats.M3g.M3gNode childNode) AddTrackedNodes(childNode, instance, ambient);
        }

        private static string ObjectType(ActorDefinition actor) =>
            actor.TryGetComponentData("ObjectTypeComponent", out var t) ? t["ExportObjectID"].AsString() : string.Empty;

        private static string PrefabLeaf(string prefab)
        {
            if (string.IsNullOrEmpty(prefab)) return string.Empty;
            var slash = prefab.LastIndexOf('/');
            return slash < 0 ? prefab : prefab.Substring(slash + 1);
        }
    }
}
