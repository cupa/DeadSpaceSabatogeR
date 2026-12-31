using System.Linq;
using DeadSpace.Animation;
using DeadSpace.Audio;
using DeadSpace.Formats.Binx;
using DeadSpace.Formats.M3g;
using DeadSpace.Gameplay.Camera;
using DeadSpace.Gameplay.Effects;
using DeadSpace.Gameplay.Weapons;
using DeadSpace.Import;
using DeadSpace.Input;
using UnityEngine;

namespace DeadSpace.Gameplay.Player
{
    /// <summary>Assembles the player: physics body, character model, animator, weapon, controller and camera.</summary>
    public static class PlayerFactory
    {
        private const string SightTexture = "textures/texture_fx_aiming_beams.m3g";
        private const string ReloadIconTexture = "textures_uncompressed/texture_reload.m3g";
        private const string StasisMeterTexture = "textures_uncompressed/texture_stasis.m3g";
        private const string OxygenPanelTexture = "textures_uncompressed/texture_o2.m3g";
        private const string DigitTexture = "textures/texture_hud_ammo_counter.m3g";
        private const string OxygenJoint = "Midback";
        private const string KinesisBeamFile = "models/fx_telekenisis_beam.m3g";
        // A weapon comes with a full clip and nothing spare: spare rounds are ammo items in the inventory
        // (GameObjectPlayable::pickup adds no ammo with a weapon), so the first ammo pickups always fit.
        private static int StartingReserveAmmo(WeaponDefinition weapon) => 0;

        /// <summary>Fallback point in the reload for the closing sound when the weapon model has no "reload" trigger.</summary>
        private const float DefaultReloadEndFraction = 0.75f;

        // Isaac's model for this session: the iOS release's copy when its Heavy Pulse Rifle is there (the same rig
        // and suits, plus the rifle's clips AC_FIRE / BRING_UP / FLAME_VENT / FLAME_COOL_DOWN_BURST_RIFLE).
        private static string _modelFile = IsaacRig.ModelFile;

        private static string ModelFileFor(GameAssets assets)
        {
            var ios = DeadSpace.DataSource.LayeredFileSystem.IosPrefix + IsaacRig.ModelFile;
            return assets.Files.Exists(WeaponCatalog.PulseRifle.ModelFile) && assets.Files.Exists(ios) ? ios : IsaacRig.ModelFile;
        }

        /// <summary>
        /// Reads Isaac's and his weapons' files into the caches one at a time, so a loading screen can take them a
        /// frame each instead of all at once when he is spawned (about 5 s the first time).
        /// </summary>
        public static System.Collections.Generic.IEnumerable<string> Prewarm(GameAssets assets)
        {
            var files = new System.Collections.Generic.List<string> { ModelFileFor(assets) };
            foreach (var definition in WeaponCatalog.All)
                if (assets.Files.Exists(definition.ModelFile)) files.Add(definition.ModelFile);
            files.Add(KinesisBeamFile);
            // Every texture they draw with, asked for at once and made over the following frames on worker threads.
            foreach (var path in files)
            {
                var file = assets.Models.Get(path);
                yield return path;
                if (file == null) continue;
                foreach (var appearance in file.OfType<M3gAppearance>()) assets.Materials.Prepare(appearance, path);
            }
            while (assets.Textures.HasPending)
            {
                assets.Textures.Pump(0.015f);
                yield return "textures";
            }
            foreach (var path in files)
            {
                var file = assets.Models.Get(path);
                if (file == null) continue;
                assets.Animations.Get(path);
                yield return path + " clips";
                // The materials and meshes, by building it once out of sight: every later build of it comes from the caches.
                foreach (var appearance in file.OfType<M3gAppearance>()) assets.Materials.Get(appearance, path);
                var scratch = new GameObject("Prewarm");
                scratch.SetActive(false);
                assets.ModelBuilder.Build(RootNode(file), path, scratch.transform);
                Object.Destroy(scratch);
                yield return path + " meshes";
            }
            foreach (var texture in new[] { SightTexture, ReloadIconTexture, StasisMeterTexture, OxygenPanelTexture, DigitTexture })
            {
                assets.Textures.GetFile(texture);
                yield return texture;
            }
        }

        public static PlayerController Spawn(GameAssets assets, GameInput input, UnityEngine.Camera camera,
            SoundPlayer sounds, ParticleEffects effects, Vector3 position, Quaternion rotation)
        {
            _modelFile = ModelFileFor(assets);
            var file = assets.Models.Get(_modelFile);
            var modelRoot = RootNode(file);

            var player = new GameObject("Player");
            player.transform.SetPositionAndRotation(position, Quaternion.Euler(0, rotation.eulerAngles.y, 0));

            // The model faces -Z after conversion to Unity space; turn it so the player's forward is +Z.
            var visual = new GameObject("Model").transform;
            visual.SetParent(player.transform, worldPositionStays: false);
            visual.localRotation = Quaternion.Euler(0, 180, 0);
            var model = assets.ModelBuilder.Build(modelRoot, _modelFile, visual);

            AddBody(player);
            var health = player.AddComponent<PlayerHealth>();
            player.AddComponent<PlayerInventory>();

            var weaponMask = GameLayers.WeaponMask;
            var context = new WeaponContext(assets, sounds, effects, weaponMask, GameLayers.EnemyObstacleMask);
            var arsenal = player.AddComponent<PlayerArsenal>();
            foreach (var definition in WeaponCatalog.All)
            {
                // The pulse rifle only exists when the player's data has it (the iOS release).
                if (!assets.Files.Exists(definition.ModelFile)) continue;
                arsenal.Add(AttachWeapon(assets, model, definition, player.transform, weaponMask, context));
            }
            AlignBarrels(arsenal);
            var weapon = arsenal.Current;
            var layer = GameLayers.Player;
            if (layer >= 0) SetLayer(player, layer);

            var animated = file.OfType<M3gSkinnedMesh>().First(m => m.AnimationGroup != null);
            DressModel(player, model, file, animated);
            AddRigDisplay(assets, player, model, animated, health, rigLevel: 1);
            var animator = model.Root.AddComponent<CharacterAnimator>();
            var definitions = assets.Animations.Get(_modelFile);
            animator.Initialize(new AnimationSet(animated.AnimationGroup, model, definitions), IsaacRig.IsUpperBody);

            var cameraRig = camera.gameObject.AddComponent<ThirdPersonCamera>();
            cameraRig.Initialize(input, player.transform, GameLayers.CameraMask);

            var spine = IsaacRig.AimSpine.Select(model.Find).Where(t => t != null).ToArray();
            var aimPitch = player.AddComponent<AimPitchOffset>();
            aimPitch.Initialize(player.transform, spine, weapon.BarrelStart, weapon.AimEnd);

            var kinesis = player.AddComponent<PlayerKinesis>();
            kinesis.Initialize(camera.transform, player.GetComponent<PlayerInventory>(), weaponMask);
            AddKinesisBeam(assets, player, model, kinesis, sounds);
            var stasisEffects = player.AddComponent<StasisEffects>();
            stasisEffects.Initialize(assets, sounds);
            var stasis = player.AddComponent<PlayerStasis>();
            stasis.Initialize(player.GetComponent<PlayerInventory>(), model.Find(PlayerStasis.FirePoint), camera.transform,
                stasisEffects, sounds, weaponMask);
            AddStasisGauge(assets, player, model, animated, stasis);
            player.AddComponent<PlayerGrapple>().Initialize(input, animator, health, sounds);
            var swarmGrip = player.AddComponent<PlayerSwarm>();
            swarmGrip.Initialize(input, health, sounds);
            swarmGrip.Effects = effects;
            player.AddComponent<PlayerUpgrades>().Initialize(arsenal, health, stasis, player.GetComponent<PlayerInventory>());
            player.AddComponent<PlayerZeroG>().Initialize(animator, cameraRig, sounds, GameLayers.CameraMask);
            var oxygen = player.AddComponent<PlayerOxygen>();
            oxygen.Initialize(health, animator, sounds);
            player.AddComponent<OxygenDisplay>().Initialize(oxygen, health, model.Find(OxygenJoint),
                assets.Materials.GetEffect(assets.Textures.GetFile(OxygenPanelTexture), M3gBlending.AlphaAdd),
                assets.Materials.GetEffect(assets.Textures.GetFile(DigitTexture), M3gBlending.AlphaAdd));
            var controller = player.AddComponent<PlayerController>();
            controller.Initialize(input, cameraRig, animator, arsenal, aimPitch, health, weaponMask);
            // A brute's charge bowls him over (GameObjectPlayable state 8): the knockdown clips carry his travel.
            player.AddComponent<PlayerKnockdown>().Initialize(controller, health, animator,
                RootMotion.Find(modelRoot, DeadSpace.Gameplay.Enemies.SlasherRig.OffsetNode), definitions, sounds);
            player.AddComponent<StasisMeter>().Initialize(stasis, model.Find(StasisMeter.Bone),
                assets.Materials.GetEffect(assets.Textures.GetFile(StasisMeterTexture), M3gBlending.AlphaAdd), () => controller.IsAiming);
            AddTimelineTracks(assets, player, model, file, animated, animator, definitions);

            // Scripted moments with their own camera in the model (the saw pickup).
            var collectCamera = model.Find(IsaacRig.WeaponCollectCamera);
            // The control room scene's camera (mode 8) is built the same way, on its own locator.
            var controlRoomCamera = model.Find(IsaacRig.ControlRoomCamera);
            Transform SceneCamera(string clip) =>
                IsaacRig.Clips.IsWeaponCollect(clip) ? collectCamera :
                clip == IsaacRig.Clips.SecondCinematic ? controlRoomCamera : null;
            // CameraController mode 9 keeps its camera out of the level (CameraSourcePlayer's collision is on): the
            // corer's rack stands where its scene's camera starts.
            controller.SequenceStarted += clip =>
            {
                var anchor = SceneCamera(clip);
                if (anchor == null) return;
                cameraRig.Anchor = anchor;
                cameraRig.AnchorCollides = true;
            };
            controller.SequenceEnded += clip =>
            {
                if (SceneCamera(clip) == null) return;
                // Back over his shoulder, looking the way he faces, so he doesn't turn round to the old view.
                cameraRig.Anchor = null;
                cameraRig.AnchorCollides = false;
                cameraRig.SnapBehindTarget();
            };

            var playerSounds = player.AddComponent<PlayerSounds>();
            playerSounds.Initialize(sounds, animator, arsenal, health, w => ReloadEndFraction(assets, w.Definition));
            controller.WeaponChanged += playerSounds.PlayWeaponSwitch;
            controller.StompStarted += playerSounds.PlayStompGrunt;
            player.AddComponent<PlayerRumble>().Initialize(arsenal, health);
            player.AddComponent<WeaponImpacts>().Initialize(effects, arsenal.Weapons);
            controller.StompHit += point => { if (effects != null) effects.Play(ParticleEffects.BloodSpatter, point, Vector3.up); };
            controller.SawHit += point =>
            {
                playerSounds.PlaySawHit(point);
                if (effects != null) effects.Play(ParticleEffects.BloodSpatter, point, -controller.transform.forward);
            };
            return controller;
        }

        /// <summary>
        /// isaac.m3g holds all four suits in its skinned mesh plus effect meshes (plasma saw, sparks, muzzle
        /// flares, blood gushers) as separate nodes. Show one suit and keep the effects hidden until used.
        /// </summary>
        private static void DressModel(GameObject player, ModelInstance model, M3gFile file, M3gSkinnedMesh body)
        {
            var skin = model[body]?.GetComponent<SkinnedMeshRenderer>();
            if (skin != null)
            {
                // Scenes walk his bones metres from his own transform (the control room's from the room's centre):
                // bounds kept at the transform left him culled once the camera turned to where he really stood.
                skin.updateWhenOffscreen = true;
                player.AddComponent<PlayerOutfit>().Initialize(skin, body.Submeshes.Select(s => s?.Name).ToArray());
            }

            foreach (var effect in file.OfType<M3gMesh>())
            {
                if (effect is M3gSkinnedMesh || HasVisibilityTrack(effect)) continue;
                var renderer = model[effect]?.GetComponent<MeshRenderer>();
                if (renderer != null) renderer.enabled = false;
            }
        }

        /// <summary>Where in the reload the weapon model's "reload" trigger sits (the clip locking home).</summary>
        private static float ReloadEndFraction(GameAssets assets, WeaponDefinition weapon)
        {
            var definitions = assets.Animations.Get(weapon.ModelFile);
            if (definitions == null || !definitions.TryGet("AC_RELOAD", out var reload) || reload.Duration <= 0 ||
                !reload.TryGetTrigger("reload", out var trigger)) return DefaultReloadEndFraction;
            return Mathf.Clamp01(trigger.Time / reload.Duration);
        }

        private static Weapon AttachWeapon(GameAssets assets, ModelInstance character, WeaponDefinition definition,
            Transform player, int hitMask, WeaponContext context)
        {
            // Weapon models are authored around their grip; the grip goes in the right hand.
            var hand = character.Find(IsaacRig.WeaponHand) ?? character.Root.transform;
            var file = assets.Models.Get(definition.ModelFile);
            var model = assets.ModelBuilder.Build(RootNode(file), definition.ModelFile, hand);
            model.Root.transform.localPosition = Vector3.zero;
            model.Root.transform.localRotation = Quaternion.identity;

            var effects = assets.Materials.GetEffect(assets.Textures.GetFile(SightTexture), M3gBlending.AlphaAdd);

            var tracers = new GameObject("BoltTracers").AddComponent<BoltTracers>();
            tracers.transform.SetParent(player, worldPositionStays: false);
            tracers.Initialize(effects);

            var weapon = model.Root.AddComponent<Weapon>();
            var stats = new WeaponStats(definition, 0, 0, 0, 0);
            weapon.Initialize(definition, stats, model, tracers, hitMask, StartingReserveAmmo(definition), context);
            var sight = model.Root.AddComponent<LaserSight>();
            sight.Initialize(effects, hitMask);
            weapon.SetSight(sight);
            AnimateWeapon(assets, definition, file, model, weapon);
            var ammo = model.Root.AddComponent<AmmoCounter>();
            ammo.Initialize(assets.Materials.GetEffect(assets.Textures.GetFile(ReloadIconTexture), M3gBlending.AlphaAdd));
            ammo.Aiming = () => model.Root.GetComponent<LaserSight>().Visible;
            return weapon;
        }

        /// <summary>The weapon model's clips and everything they move (flares, clip, fins, blade, barrels).</summary>
        private static void AnimateWeapon(GameAssets assets, WeaponDefinition definition, M3gFile file, ModelInstance model, Weapon weapon)
        {
            var clips = assets.Animations.Get(definition.ModelFile);
            if (clips == null) return;
            var tracks = model.Root.AddComponent<ModelTimelineTracks>();
            foreach (var node in file.OfType<M3gNode>())
                if (node.AnimationTracks.Count > 0) tracks.AddNode(node, model[node]);
            foreach (var appearance in file.OfType<M3gAppearance>())
                if (appearance.AnimationTracks.Count > 0) tracks.AddMaterial(appearance, assets.Materials.Get(appearance, definition.ModelFile));
            model.Root.AddComponent<WeaponAnimator>().Initialize(weapon, clips, tracks);
        }

        /// <summary>
        /// The aim lines a weapon up by its barrel (start to centre sight). Only the plasma cutter's model has nodes
        /// along its barrel (the ripper's run across it, the corer's sit on one point); every gun is held in the same
        /// grip, so the others take the cutter's barrel line, in the hand's space, ending at their own centre sight.
        /// Both ends are fixed in the hand where the gun rests, so the gun's clips moving its parts don't move the aim.
        /// </summary>
        private static void AlignBarrels(PlayerArsenal arsenal)
        {
            var cutter = arsenal.Get(WeaponCatalog.PlasmaCutter);
            var hand = cutter != null ? cutter.transform.parent : null;
            if (hand == null) return;
            var axis = hand.InverseTransformDirection(cutter.BarrelEnd.position - cutter.BarrelStart.position);
            if (axis.sqrMagnitude < 1e-8f) return;
            axis.Normalize();
            foreach (var weapon in arsenal.Weapons)
            {
                if (weapon == null) continue;
                var end = new GameObject("barrel_end").transform;
                end.SetParent(hand, worldPositionStays: false);
                end.localPosition = hand.InverseTransformPoint(weapon.BarrelEnd.position);
                weapon.SetAimEnd(end);
                if (weapon == cutter) continue;
                var start = new GameObject("barrel_start").transform;
                start.SetParent(hand, worldPositionStays: false);
                start.localPosition = end.localPosition - axis * 0.3f;
                weapon.SetBarrelStart(start);
            }
        }

        /// <summary>The RIG health bar on the spine, with the texture set for the RIG level (1 until upgrades exist).</summary>
        private static void AddRigDisplay(GameAssets assets, GameObject player, ModelInstance model, M3gSkinnedMesh body,
            PlayerHealth health, int rigLevel)
        {
            var skin = model[body]?.GetComponent<SkinnedMeshRenderer>();
            if (skin == null) return;
            var bars = RigHealthDisplay.BarsFor(rigLevel);
            Texture Load(string suffix) => assets.Textures.GetFile($"textures/texture_isaac_rig_health_{bars}bars{suffix}.m3g");
            player.AddComponent<RigHealthDisplay>().Initialize(skin, SubmeshesWith(body, "isaac_health_4_bars"), health,
                Load(""), Load("_orange"), Load("_red"));
        }

        /// <summary>
        /// The stasis gauge beside the health bar: always the 4-bar RIG texture (GameObjectPlayable::init), filled
        /// with the stasis charge.
        /// </summary>
        private static void AddStasisGauge(GameAssets assets, GameObject player, ModelInstance model, M3gSkinnedMesh body,
            PlayerStasis stasis)
        {
            var skin = model[body]?.GetComponent<SkinnedMeshRenderer>();
            if (skin == null) return;
            player.AddComponent<StasisGauge>().Initialize(skin, SubmeshesWith(body, "isaac_stasis_gauge"), stasis,
                assets.Textures.GetFile("textures/texture_isaac_rig_health_4bars.m3g"));
        }

        private static System.Collections.Generic.List<int> SubmeshesWith(M3gSkinnedMesh body, string appearance)
        {
            var list = new System.Collections.Generic.List<int>();
            for (var i = 0; i < body.Submeshes.Count; i++)
                if (body.Submeshes[i]?.Appearance?.Name == appearance) list.Add(i);
            return list;
        }

        /// <summary>
        /// The model's non-skeletal tracks (saw, streak, sparks, kinesis glow, blood, camera locators) and its
        /// material tracks, played on the clips' timeline.
        /// </summary>
        private static void AddTimelineTracks(GameAssets assets, GameObject player, ModelInstance model, M3gFile file,
            M3gSkinnedMesh body, CharacterAnimator animator, AnimationDefinitions definitions)
        {
            var timeline = player.AddComponent<ModelTimelineTracks>();
            timeline.Initialize(animator, definitions != null ? definitions.Fps : 25f);

            var bones = new System.Collections.Generic.HashSet<M3gObject>();
            foreach (var target in body.AnimationGroup.Targets) bones.Add(target.Object);
            foreach (var node in file.OfType<M3gNode>())
                if (node.AnimationTracks.Count > 0 && !bones.Contains(node)) timeline.AddNode(node, model[node]);
            foreach (var appearance in file.OfType<M3gAppearance>())
                if (appearance.AnimationTracks.Count > 0) timeline.AddMaterial(appearance, assets.Materials.Get(appearance, _modelFile));
        }

        private static bool HasVisibilityTrack(M3gNode node)
        {
            for (var n = node; n != null; n = n.Parent as M3gNode)
                foreach (var track in n.AnimationTracks)
                    if (track?.Property == M3gAnimationProperty.Visibility) return true;
            return false;
        }

        /// <summary>The kinesis beam model, kept outside the player so it can be stretched freely.</summary>
        private static void AddKinesisBeam(GameAssets assets, GameObject player, ModelInstance model, PlayerKinesis kinesis,
            SoundPlayer sounds)
        {
            var file = assets.Models.Get(KinesisBeamFile);
            if (file == null) return;
            var beam = new GameObject("KinesisBeam").transform;
            assets.ModelBuilder.Build(RootNode(file), KinesisBeamFile, beam);
            player.AddComponent<KinesisBeam>().Initialize(kinesis, model.Find(IsaacRig.KinesisFirePoint), beam, sounds);
        }

        // Body height plus step height stays under a 2.2 m lintel.
        public const float BodyHeight = 1.6f;
        public const float StepHeight = 0.3f;

        private static M3gNode RootNode(M3gFile file) => file.Roots.OfType<M3gNode>().First(n => n.Parent == null);

        /// <summary>
        /// The player's collision capsule, feet at the player origin. It is shorter than Isaac (the original's body
        /// is a sphere and never touches a ceiling): the controller lifts the capsule by its step height as it
        /// moves, and a full-height capsule lifted that far catches doorway lintels (2.2 m in the ship's rooms).
        /// </summary>
        private static void AddBody(GameObject player)
        {
            var body = player.AddComponent<CharacterController>();
            body.height = BodyHeight;
            body.radius = 0.35f;
            body.center = new Vector3(0, BodyHeight * 0.5f + body.skinWidth, 0);
            body.stepOffset = StepHeight;
            body.slopeLimit = 50f;
            body.minMoveDistance = 0f; // per-frame steps at uncapped frame rates fall below the default threshold
        }

        private static void SetLayer(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform child in go.transform) SetLayer(child.gameObject, layer);
        }
    }
}
