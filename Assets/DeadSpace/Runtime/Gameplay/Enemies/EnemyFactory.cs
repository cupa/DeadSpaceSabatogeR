using System.Linq;
using DeadSpace.Animation;
using DeadSpace.Audio;
using DeadSpace.Formats.Binx;
using DeadSpace.Formats.M3g;
using DeadSpace.Gameplay.Effects;
using DeadSpace.Gameplay.Level;
using DeadSpace.Gameplay.Navigation;
using DeadSpace.Gameplay.Player;
using DeadSpace.Import;
using UnityEngine;

namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>Builds enemies: model, animator, physics body, damageable zones and behaviour.</summary>
    public sealed class EnemyFactory
    {
        /// <summary>
        /// Graphics > Super enemy skins: brutes and lurkers made from now on wear the unused "super" skins of the
        /// iPad's HD art (only there with the iPad release and its HD art on; otherwise nothing changes).
        /// </summary>
        public static bool SuperTextures { get; set; }

        private readonly GameAssets _assets;
        private readonly PathGraph _paths;
        private readonly PlayerHealth _player;
        private readonly SoundPlayer _sounds;
        private readonly int _movementLayer;
        private readonly int _hitboxLayer;
        private readonly int _obstacleMask;
        private RootMotion _slasherRootMotion;
        private bool _slasherRootMotionLoaded;
        private float _swarmRunSpeed = -1f;
        // Walk, run, crawl and strafe speeds from the pregnant's clips, worked out once.
        private float[] _pregnantSpeeds;
        private CrawlNetwork _crawlNetwork;
        private LurkerProjectiles _lurkerProjectiles;

        /// <summary>Particle effects (the exploder's blast).</summary>
        public ParticleEffects Effects { get; set; }

        /// <summary>Where objects shared by a level's enemies (the lurkers' projectile pool) are kept.</summary>
        public Transform SharedParent { get; set; }

        /// <summary>Whether slashers may grab the player in this level (not in 01_gov_01, GameObjectSlasher::canGrapple).</summary>
        public bool SlasherGrapples { get; set; } = true;

        /// <summary>The level's objects texture sheet (what a cutscene corpse wears).</summary>
        public string ObjectsTexture { get; set; }

        /// <summary>
        /// An enemy died: what kind it was (for what it drops, GameObjectNecromorph::onDeath) and where its body is.
        /// </summary>
        public event System.Action<LootSource, Vector3> EnemyDied;

        public EnemyFactory(GameAssets assets, PathGraph paths, PlayerHealth player, SoundPlayer sounds)
        {
            _assets = assets;
            _sounds = sounds;
            _paths = paths;
            _player = player;
            _movementLayer = GameLayers.EnemyMovement;
            _hitboxLayer = Mathf.Max(0, GameLayers.EnemyHitbox);
            _obstacleMask = GameLayers.EnemyObstacleMask;
            GameLayers.ConfigureCollisions();
        }

        /// <summary>
        /// A slasher's body with nothing behind it (no brain, collision or hitboxes), on <paramref name="parent"/>:
        /// what a hallucination dresses Isaac in (DementiaIdentity's Model::load).
        /// </summary>
        public (GameObject Root, CharacterAnimator Animator) BuildSlasherPuppet(Transform parent)
        {
            var file = _assets.Models.Get(SlasherRig.ModelFile);
            var root = file.Roots.OfType<M3gNode>().First(n => n.Parent == null);
            var visual = new GameObject("SlasherPuppet").transform;
            visual.SetParent(parent, worldPositionStays: false);
            visual.localRotation = Quaternion.Euler(0, 180, 0);
            var model = _assets.ModelBuilder.Build(root, SlasherRig.ModelFile, visual);
            var skinnedSource = file.OfType<M3gSkinnedMesh>().First(m => m.AnimationGroup != null);
            foreach (var skin in model.Root.GetComponentsInChildren<SkinnedMeshRenderer>(true)) skin.updateWhenOffscreen = true;
            var animator = model.Root.AddComponent<CharacterAnimator>();
            animator.Initialize(new AnimationSet(skinnedSource.AnimationGroup, model, _assets.Animations.Get(SlasherRig.ModelFile)));
            animator.Play(SlasherRig.Clips.Idle, 0f);
            return (visual.gameObject, animator);
        }

        public SlasherBrain SpawnSlasher(Vector3 position, Quaternion rotation, bool uber = false)
        {
            var file = _assets.Models.Get(SlasherRig.ModelFile);
            var root = file.Roots.OfType<M3gNode>().First(n => n.Parent == null);

            var enemy = new GameObject("Slasher");
            enemy.transform.SetPositionAndRotation(position, Quaternion.Euler(0, rotation.eulerAngles.y, 0));
            if (_movementLayer >= 0) enemy.layer = _movementLayer;

            // Like the player model, the data faces -Z in Unity space.
            var visual = new GameObject("Model").transform;
            visual.SetParent(enemy.transform, worldPositionStays: false);
            visual.localRotation = Quaternion.Euler(0, 180, 0);
            var model = _assets.ModelBuilder.Build(root, SlasherRig.ModelFile, visual);
            // GameObjectSlasher::init: an uber slasher wears its own skin; any other has an even chance of the
            // alternative one.
            var skinFile = uber ? SlasherRig.UberTexture : Random.value < 0.5f ? SlasherRig.AltTexture : null;
            if (skinFile != null) ReplaceTexture(model.Root, SlasherRig.Texture, skinFile);

            var body = enemy.AddComponent<CharacterController>();
            EnemyPropCollision.AddEnemy(body);
            body.radius = SlasherRig.Radius;
            // Kept under doorway lintels with its step height, like the player's (PlayerFactory.BodyHeight).
            body.height = PlayerFactory.BodyHeight;
            body.center = new Vector3(0, body.height * 0.5f + body.skinWidth, 0);
            body.stepOffset = PlayerFactory.StepHeight;
            body.minMoveDistance = 0f; // slow moves (crawling) at high frame rates fall below the default threshold

            var skinnedSource = file.OfType<M3gSkinnedMesh>().First(m => m.AnimationGroup != null);
            var skin = model.Root.GetComponentInChildren<SkinnedMeshRenderer>();
            // The vent and lunge clips move the body metres from its root: bounds from the rest pose would get it
            // culled while still on screen.
            skin.updateWhenOffscreen = true;
            var submeshNames = skinnedSource.Submeshes.Select(s => s?.Name).ToArray();
            var necromorph = enemy.AddComponent<NecromorphBody>();
            necromorph.Kind = EnemyKind.Slasher;
            necromorph.Initialize(model, skin, submeshNames, uber ? SlasherRig.UberZones : SlasherRig.Zones, _hitboxLayer);

            var animator = model.Root.AddComponent<CharacterAnimator>();
            animator.Initialize(new AnimationSet(skinnedSource.AnimationGroup, model, _assets.Animations.Get(SlasherRig.ModelFile)));

            // Stasis slows it to a tenth (Tweaks 0x108-0x110); the cloud hangs at chest height.
            var stasis = enemy.AddComponent<DeadSpace.Gameplay.Combat.Stasis>();
            stasis.Factor = 0.1f;
            stasis.EffectOffset = Vector3.up * 1.1f;

            var brain = enemy.AddComponent<SlasherBrain>();
            if (!_slasherRootMotionLoaded)
            {
                _slasherRootMotion = RootMotion.Find(root, SlasherRig.OffsetNode);
                _slasherRootMotionLoaded = true;
            }
            brain.Initialize(animator, necromorph, new PathFollower(_paths, _obstacleMask), _player, _sounds, _slasherRootMotion);
            brain.IsUber = uber;
            brain.CanGrab = SlasherGrapples;
            necromorph.Died += () => EnemyDied?.Invoke(uber ? LootSource.SlasherUber : LootSource.Slasher,
                enemy.transform.position + Vector3.up);
            return brain;
        }

        /// <summary>A swarm creature (GameObjectSwarm::init): a small body that hops, with one zone any hit destroys.</summary>
        public SwarmBrain SpawnSwarm(Vector3 position, Quaternion rotation)
        {
            var file = _assets.Models.Get(SwarmRig.ModelFile);
            var root = file.Roots.OfType<M3gNode>().First(n => n.Parent == null);

            var enemy = new GameObject("Swarm");
            enemy.transform.SetPositionAndRotation(position, Quaternion.Euler(0, rotation.eulerAngles.y, 0));
            if (_movementLayer >= 0) enemy.layer = _movementLayer;

            var visual = new GameObject("Model").transform;
            visual.SetParent(enemy.transform, worldPositionStays: false);
            visual.localRotation = Quaternion.Euler(0, 180, 0);
            var model = _assets.ModelBuilder.Build(root, SwarmRig.ModelFile, visual);

            var skinnedSource = file.OfType<M3gSkinnedMesh>().First(m => m.AnimationGroup != null);
            var skin = model.Root.GetComponentInChildren<SkinnedMeshRenderer>();
            skin.updateWhenOffscreen = true;
            var submeshNames = skinnedSource.Submeshes.Select(s => s?.Name).ToArray();
            var necromorph = enemy.AddComponent<NecromorphBody>();
            necromorph.Kind = EnemyKind.Swarm;
            necromorph.Initialize(model, skin, submeshNames, SwarmRig.Zones, _hitboxLayer);

            var animator = model.Root.AddComponent<CharacterAnimator>();
            animator.Initialize(new AnimationSet(skinnedSource.AnimationGroup, model, _assets.Animations.Get(SwarmRig.ModelFile)));

            var stasis = enemy.AddComponent<DeadSpace.Gameplay.Combat.Stasis>();
            stasis.Factor = 0.1f;
            stasis.EffectOffset = Vector3.up * 0.2f;
            stasis.EffectScale = 0.4f;

            // How fast its run cycle carries it: the clip's root motion over one lap.
            if (_swarmRunSpeed < 0f)
            {
                _swarmRunSpeed = 0f;
                var run = animator.Set.DefinitionOf(animator.Set.IndexOf(SwarmRig.Clips.Run));
                if (RootMotion.Find(root, SwarmRig.OffsetNode) is { } motion && run != null && run.Duration > 0f)
                    _swarmRunSpeed = Mathf.Abs(motion.Forward(run, run.Duration)) / run.Duration;
            }
            var brain = enemy.AddComponent<SwarmBrain>();
            brain.Initialize(animator, necromorph, _player, _sounds, _swarmRunSpeed);
            brain.Effects = Effects;
            return brain;
        }

        /// <summary>
        /// A swarm creature that is only seen (GameObjectPlayable::stateTransitionGrappleSwarm 2's stand-in, set
        /// immovable and without collision): the last one, in Isaac's hand as he throws it down and stomps it.
        /// </summary>
        public CharacterAnimator SpawnSwarmProp(Transform parent)
        {
            var file = _assets.Models.Get(SwarmRig.ModelFile);
            var root = file?.Roots.OfType<M3gNode>().FirstOrDefault(n => n.Parent == null);
            var skinnedSource = file?.OfType<M3gSkinnedMesh>().FirstOrDefault(m => m.AnimationGroup != null);
            if (root == null || skinnedSource == null) return null;
            var prop = new GameObject("Swarm (held)");
            prop.transform.SetParent(parent, worldPositionStays: false);
            var visual = new GameObject("Model").transform;
            visual.SetParent(prop.transform, worldPositionStays: false);
            visual.localRotation = Quaternion.Euler(0, 180, 0);
            var model = _assets.ModelBuilder.Build(root, SwarmRig.ModelFile, visual);
            foreach (var skin in model.Root.GetComponentsInChildren<SkinnedMeshRenderer>(true)) skin.updateWhenOffscreen = true;
            var animator = model.Root.AddComponent<CharacterAnimator>();
            animator.Initialize(new AnimationSet(skinnedSource.AnimationGroup, model, _assets.Animations.Get(SwarmRig.ModelFile)));
            return animator;
        }

        /// <summary>
        /// A clip's travel per second from the model's offset node (forward, or sideways for a strafe), 0 if the
        /// model or clip carries none.
        /// </summary>
        private static float ClipSpeed(RootMotion motion, AnimationSet set, string clip, bool sideways)
        {
            var definition = set.DefinitionOf(set.IndexOf(clip));
            if (motion == null || definition == null || definition.Duration <= 0f) return 0f;
            var travel = sideways ? motion.Sideways(definition, definition.Duration) : motion.Forward(definition, definition.Duration);
            return Mathf.Abs(travel) / definition.Duration;
        }

        /// <summary>A pregnant (GameObjectPregnant::init): an uber one wears its own skin. Its swarm is made here too.</summary>
        public PregnantBrain SpawnPregnant(Vector3 position, Quaternion rotation, bool uber = false)
        {
            var file = _assets.Models.Get(PregnantRig.ModelFile);
            var root = file.Roots.OfType<M3gNode>().First(n => n.Parent == null);

            var enemy = new GameObject("Pregnant");
            enemy.transform.SetPositionAndRotation(position, Quaternion.Euler(0, rotation.eulerAngles.y, 0));
            if (_movementLayer >= 0) enemy.layer = _movementLayer;

            var visual = new GameObject("Model").transform;
            visual.SetParent(enemy.transform, worldPositionStays: false);
            visual.localRotation = Quaternion.Euler(0, 180, 0);
            var model = _assets.ModelBuilder.Build(root, PregnantRig.ModelFile, visual);
            if (uber) ReplaceTexture(model.Root, PregnantRig.Texture, PregnantRig.UberTexture);

            var body = enemy.AddComponent<CharacterController>();
            EnemyPropCollision.AddEnemy(body);
            body.radius = PregnantRig.Radius;
            body.height = PlayerFactory.BodyHeight;
            body.center = new Vector3(0, body.height * 0.5f + body.skinWidth, 0);
            body.stepOffset = PlayerFactory.StepHeight;
            body.minMoveDistance = 0f;

            var skinnedSource = file.OfType<M3gSkinnedMesh>().First(m => m.AnimationGroup != null);
            var skin = model.Root.GetComponentInChildren<SkinnedMeshRenderer>();
            skin.updateWhenOffscreen = true;
            var submeshNames = skinnedSource.Submeshes.Select(s => s?.Name).ToArray();
            var necromorph = enemy.AddComponent<NecromorphBody>();
            necromorph.Kind = EnemyKind.Pregnant;
            necromorph.Initialize(model, skin, submeshNames, uber ? PregnantRig.UberZones : PregnantRig.Zones, _hitboxLayer);

            var animator = model.Root.AddComponent<CharacterAnimator>();
            animator.Initialize(new AnimationSet(skinnedSource.AnimationGroup, model, _assets.Animations.Get(PregnantRig.ModelFile)));

            var stasis = enemy.AddComponent<DeadSpace.Gameplay.Combat.Stasis>();
            stasis.Factor = 0.1f;
            stasis.EffectOffset = Vector3.up * 1.1f;

            // It moves as far as each clip's offset node carries it (ActionChasePlayer / ActionStrafe with the anim's
            // offset): the brain's own fallbacks only where the model has none.
            if (_pregnantSpeeds == null)
            {
                var motion = RootMotion.Find(root, PregnantRig.OffsetNode);
                _pregnantSpeeds = new[]
                {
                    ClipSpeed(motion, animator.Set, PregnantRig.Clips.Walk, sideways: false),
                    ClipSpeed(motion, animator.Set, PregnantRig.Clips.Run, sideways: false),
                    ClipSpeed(motion, animator.Set, PregnantRig.Clips.Crawl, sideways: false),
                    ClipSpeed(motion, animator.Set, PregnantRig.Clips.StrafeLeft, sideways: true),
                };
            }
            var brain = enemy.AddComponent<PregnantBrain>();
            if (_pregnantSpeeds[0] > 0f) brain.WalkSpeed = _pregnantSpeeds[0] * PregnantBrain.WalkScale;
            if (_pregnantSpeeds[1] > 0f) brain.RunSpeed = _pregnantSpeeds[1];
            if (_pregnantSpeeds[2] > 0f) brain.CrawlSpeed = _pregnantSpeeds[2];
            if (_pregnantSpeeds[3] > 0f) brain.StrafeSpeed = _pregnantSpeeds[3];
            // Its belly's swarm is one group, done once the pregnant is dead (SwarmGroup::killPregnant).
            var group = new SwarmGroup();
            necromorph.Died += group.Close;
            brain.Initialize(animator, necromorph, new PathFollower(_paths, _obstacleMask), _player, _sounds, (from, velocity) =>
            {
                var swarm = SpawnSwarm(from, Quaternion.LookRotation(new Vector3(velocity.x, 0f, velocity.z) + Vector3.forward * 1e-3f));
                swarm.transform.SetParent(enemy.transform.parent, worldPositionStays: true);
                swarm.Launch(velocity);
                group.Add(swarm);
                return swarm;
            });
            brain.IsUber = uber;
            necromorph.Died += () => EnemyDied?.Invoke(uber ? LootSource.PregnantUber : LootSource.Pregnant,
                enemy.transform.position + Vector3.up);
            return brain;
        }

        /// <summary>
        /// The final boss (GameObjectBoss::init): its model, weak points and brain. It fires its needles and acid
        /// balls through <see cref="BossProjectile"/>s built here.
        /// </summary>
        public BossBrain SpawnBoss(Vector3 position, Quaternion rotation, PlayerController player, BossReactor reactor,
            System.Func<bool> wavesActive, System.Action nextWave, System.Action<string> broadcast)
        {
            var file = _assets.Models.Get(BossRig.ModelFile);
            var root = file.Roots.OfType<M3gNode>().First(n => n.Parent == null);

            var boss = new GameObject("Boss");
            boss.transform.SetPositionAndRotation(position, Quaternion.Euler(0, rotation.eulerAngles.y, 0));
            var visual = new GameObject("Model").transform;
            visual.SetParent(boss.transform, worldPositionStays: false);
            visual.localRotation = Quaternion.Euler(0, 180, 0);
            var model = _assets.ModelBuilder.Build(root, BossRig.ModelFile, visual);

            var skinnedSource = file.OfType<M3gSkinnedMesh>().First(m => m.AnimationGroup != null);
            SkinnedMeshRenderer skin = null;
            foreach (var renderer in model.Root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                renderer.updateWhenOffscreen = true;
                if (skin == null || renderer.sharedMesh.subMeshCount > skin.sharedMesh.subMeshCount) skin = renderer;
            }
            var submeshNames = skinnedSource.Submeshes.Select(s => s?.Name).ToArray();
            var body = boss.AddComponent<BossBody>();
            body.Initialize(model, skin, submeshNames, _hitboxLayer);
            BossDrool.Attach(boss, model.Root.transform);

            var definitions = _assets.Animations.Get(BossRig.ModelFile);
            var animator = model.Root.AddComponent<CharacterAnimator>();
            animator.Initialize(new AnimationSet(skinnedSource.AnimationGroup, model, definitions));
            // What animates besides the skeleton (the cutscene cameras): on the clips' timeline. Isaac's helmets in its
            // hand are the code's to show (GameObjectBoss::showHelmet).
            var timeline = boss.AddComponent<ModelTimelineTracks>();
            timeline.Initialize(animator, definitions != null ? definitions.Fps : 25f);
            var bones = new System.Collections.Generic.HashSet<M3gObject>();
            foreach (var target in skinnedSource.AnimationGroup.Targets) bones.Add(target.Object);
            foreach (var node in file.OfType<M3gNode>())
                if (node.AnimationTracks.Count > 0 && !bones.Contains(node) &&
                    (node.Name == null || !node.Name.StartsWith("MESH_isaac_helmet", System.StringComparison.Ordinal)))
                    timeline.AddNode(node, model[node]);

            // Its blood (fx_boss_blood.m3g on the model's root) plays along with the ending cinematics only
            // (GameObjectBoss::onUpdate: the same clip at the same time, hidden otherwise).
            GameObject blood = null;
            blood = BuildEffect(BossRig.BloodFile, model.Root.transform, boss, definitions =>
            {
                var clip = animator.CurrentClip;
                var shown = clip != null && clip.StartsWith(BossRig.CinematicPrefix, System.StringComparison.Ordinal);
                if (blood != null && blood.activeSelf != shown) blood.SetActive(shown);
                return shown ? ModelTimelineTracks.TimelineMs(definitions, clip, animator.ClipTime) : null;
            });
            if (blood != null) blood.SetActive(false);

            var brain = boss.AddComponent<BossBrain>();
            brain.Initialize(animator, body, model, submeshNames, player, _sounds, reactor, wavesActive, nextWave, broadcast,
                (shotFile, from, to, damage) =>
                {
                    var shot = new GameObject("BossProjectile");
                    shot.transform.position = from;
                    if (SharedParent != null) shot.transform.SetParent(SharedParent, worldPositionStays: true);
                    shot.AddComponent<BossProjectile>().Launch(to, _player, damage);
                    // Each flies with its own looping clip (NEEDLEFLIGHT / SPIKEBALLFLIGHT, GameObjectProjectileBoss::init).
                    var flight = shotFile == BossRig.NeedleFile ? BossRig.NeedleFlight : BossRig.SpikeballFlight;
                    var launched = Time.time;
                    BuildEffect(shotFile, shot.transform, shot,
                        definitions => ModelTimelineTracks.TimelineMs(definitions, flight, Time.time - launched, loop: true));
                });
            brain.HeadSwap = SwapInCarrieHead;
            return brain;
        }

        /// <summary>
        /// An effect model with no skeleton under <paramref name="parent"/>: its nodes and materials animate on its own
        /// timeline, posed each frame at the time <paramref name="clock"/> gives (null leaves it as it is). The
        /// tracks run on <paramref name="host"/>, which stays active while the model is hidden.
        /// </summary>
        private GameObject BuildEffect(string path, Transform parent, GameObject host, System.Func<AnimationDefinitions, float?> clock)
        {
            var file = _assets.Models.Get(path);
            var root = file?.Roots.OfType<M3gNode>().FirstOrDefault(n => n.Parent == null);
            if (root == null) return null;
            var model = _assets.ModelBuilder.Build(root, path, parent);
            var definitions = _assets.Animations.Get(path);
            var tracks = host.AddComponent<ModelTimelineTracks>();
            tracks.Initialize(() => clock(definitions));
            foreach (var node in file.OfType<M3gNode>())
                if (node.AnimationTracks.Count > 0) tracks.AddNode(node, model[node]);
            foreach (var appearance in file.OfType<M3gAppearance>())
                if (appearance.AnimationTracks.Count > 0) tracks.AddMaterial(appearance, _assets.Materials.Get(appearance, path));
            return model.Root;
        }

        /// <summary>
        /// The ending takes Isaac's helmet off (GameObjectPlayable::switchToCarrieHead): carrie_head.m3g goes on in
        /// its place, playing its own copy of his clip in step with him.
        /// </summary>
        private void SwapInCarrieHead(PlayerController player)
        {
            var isaac = player != null ? player.GetComponentInChildren<CharacterAnimator>() : null;
            var file = _assets.Models.Get(BossRig.CarrieHeadFile);
            var root = file?.Roots.OfType<M3gNode>().FirstOrDefault(n => n.Parent == null);
            var skinned = file?.OfType<M3gSkinnedMesh>().FirstOrDefault(m => m.AnimationGroup != null);
            if (isaac == null || root == null || skinned == null) return;
            var model = _assets.ModelBuilder.Build(root, BossRig.CarrieHeadFile, isaac.transform.parent);
            foreach (var renderer in model.Root.GetComponentsInChildren<SkinnedMeshRenderer>(true)) renderer.updateWhenOffscreen = true;
            var animator = model.Root.AddComponent<CharacterAnimator>();
            animator.Initialize(new AnimationSet(skinned.AnimationGroup, model, _assets.Animations.Get(BossRig.CarrieHeadFile)));
            model.Root.AddComponent<ClipFollower>().Follow(isaac, animator);
            if (player.Outfit != null) player.Outfit.HelmetOff = true;
        }

        /// <summary>A brute (GameObjectBrute::init): an uber one wears its own skin.</summary>
        public BruteBrain SpawnBrute(Vector3 position, Quaternion rotation, bool uber = false)
        {
            var file = _assets.Models.Get(BruteRig.ModelFile);
            var root = file.Roots.OfType<M3gNode>().First(n => n.Parent == null);

            var enemy = new GameObject("Brute");
            enemy.transform.SetPositionAndRotation(position, Quaternion.Euler(0, rotation.eulerAngles.y, 0));
            if (_movementLayer >= 0) enemy.layer = _movementLayer;

            var visual = new GameObject("Model").transform;
            visual.SetParent(enemy.transform, worldPositionStays: false);
            visual.localRotation = Quaternion.Euler(0, 180, 0);
            var model = _assets.ModelBuilder.Build(root, BruteRig.ModelFile, visual);
            // Teeth first: the uber skin's copy of each material keeps the cut-out (and is no longer named "brute").
            CutOutTeeth(model.Root);
            if (uber) ReplaceTexture(model.Root, BruteRig.Texture, BruteRig.UberTexture);
            if (SuperTextures) ReplaceTexture(model.Root, uber ? BruteRig.UberTexture : BruteRig.Texture, BruteRig.SuperTexture);
            FillCutOuts(model.Root);

            var body = enemy.AddComponent<CharacterController>();
            EnemyPropCollision.AddEnemy(body);
            // Wide and low enough for doorways (its full 2.8 m height would catch every lintel, see PlayerFactory).
            body.radius = 0.9f;
            body.height = 2f;
            body.center = new Vector3(0, body.height * 0.5f + body.skinWidth, 0);
            body.stepOffset = PlayerFactory.StepHeight;
            body.minMoveDistance = 0f;

            var skinnedSource = file.OfType<M3gSkinnedMesh>().First(m => m.AnimationGroup != null);
            var skin = model.Root.GetComponentInChildren<SkinnedMeshRenderer>();
            skin.updateWhenOffscreen = true;
            var submeshNames = skinnedSource.Submeshes.Select(s => s?.Name).ToArray();
            var necromorph = enemy.AddComponent<NecromorphBody>();
            necromorph.Kind = EnemyKind.Brute;
            necromorph.Initialize(model, skin, submeshNames, uber ? BruteRig.UberZones : BruteRig.Zones, _hitboxLayer);

            var bruteDefinitions = _assets.Animations.Get(BruteRig.ModelFile);
            var animator = model.Root.AddComponent<CharacterAnimator>();
            animator.Initialize(new AnimationSet(skinnedSource.AnimationGroup, model, bruteDefinitions));
            // Its intro's camera (the brute_intro node) animates on the clips' timeline.
            var bruteTimeline = enemy.AddComponent<ModelTimelineTracks>();
            bruteTimeline.Initialize(animator, bruteDefinitions != null ? bruteDefinitions.Fps : 25f);
            var bruteBones = new System.Collections.Generic.HashSet<M3gObject>();
            foreach (var target in skinnedSource.AnimationGroup.Targets) bruteBones.Add(target.Object);
            foreach (var node in file.OfType<M3gNode>())
                if (node.AnimationTracks.Count > 0 && !bruteBones.Contains(node) && node.Name != BruteRig.OffsetNode)
                    bruteTimeline.AddNode(node, model[node]);

            var stasis = enemy.AddComponent<DeadSpace.Gameplay.Combat.Stasis>();
            stasis.Factor = 0.1f;
            stasis.EffectOffset = Vector3.up * 1.6f;
            stasis.EffectScale = 2f;

            var brain = enemy.AddComponent<BruteBrain>();
            var spitFile = _assets.Models.Get(BruteRig.SpitFile);
            var spitRoot = spitFile?.Roots.OfType<M3gNode>().FirstOrDefault(n => n.Parent == null);
            brain.Initialize(animator, necromorph, new PathFollower(_paths, _obstacleMask), _player, _sounds, (from, to) =>
            {
                var spit = new GameObject("BruteSpit");
                spit.transform.position = from;
                if (SharedParent != null) spit.transform.SetParent(SharedParent, worldPositionStays: true);
                if (spitRoot != null) _assets.ModelBuilder.Build(spitRoot, BruteRig.SpitFile, spit.transform);
                spit.AddComponent<BruteSpit>().Launch(to, _player);
                return true;
            });
            brain.IsUber = uber;
            brain.RootMotion = RootMotion.Find(root, BruteRig.OffsetNode);
            brain.MakeCorpse = SpawnCorpse;
            necromorph.Died += () => EnemyDied?.Invoke(uber ? LootSource.BruteUber : LootSource.Brute,
                enemy.transform.position + Vector3.up);
            return brain;
        }

        /// <summary>A body for a cutscene (GameObjectCorpse, corpse.m3g): only seen, standing on <paramref name="at"/>.</summary>
        public CharacterAnimator SpawnCorpse(Transform at)
        {
            var corpse = new GameObject("Corpse");
            corpse.transform.SetPositionAndRotation(at.position, DeadSpace.World.SceneFacing.Of(at));
            if (SharedParent != null) corpse.transform.SetParent(SharedParent, worldPositionStays: true);
            var visual = new GameObject("Model").transform;
            visual.SetParent(corpse.transform, worldPositionStays: false);
            visual.localRotation = Quaternion.Euler(0, 180, 0);
            var animator = CorpseCinematic.BuildProp(visual, _assets, ObjectsTexture);
            if (animator == null) Object.Destroy(corpse);
            return animator;
        }

        /// <summary>
        /// The brute's teeth hang in front of its mouth on a card of their own (its "brute" appearance): the texture
        /// masks them out with its alpha, the rest of the card a flat blue (white on the phone) that is meant to be
        /// cut away. The model marks the card opaque, so it is cut out here at half alpha.
        /// </summary>
        private static void CutOutTeeth(GameObject model)
        {
            foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
            {
                var materials = renderer.sharedMaterials;
                var changed = false;
                for (var i = 0; i < materials.Length; i++)
                {
                    var m = materials[i];
                    if (m == null || !(m.name == BruteRig.TeethMaterial || m.name.EndsWith("_" + BruteRig.TeethMaterial))) continue;
                    m = new Material(m) { name = m.name + " (cut out)" };
                    m.SetFloat("_Cutoff", 0.5f);
                    m.EnableKeyword("_ALPHATEST_ON");
                    m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
                    materials[i] = m;
                    changed = true;
                }
                if (changed) renderer.sharedMaterials = materials;
            }
        }

        /// <summary>
        /// The teeth's texture (either skin's) with its cut-away colour filled in: blue behind the teeth on the
        /// card, it otherwise bled into them at a distance and the mouth looked blue.
        /// </summary>
        private static void FillCutOuts(GameObject model)
        {
            foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
                foreach (var m in renderer.sharedMaterials)
                {
                    if (m == null || !m.name.Contains("(cut out)") || !m.HasProperty("_BaseMap")) continue;
                    var texture = m.GetTexture("_BaseMap");
                    var filled = DeadSpace.Import.CutOutTextures.For(texture);
                    if (filled != texture) m.SetTexture("_BaseMap", filled);
                    // No iPad shine in the mouth: the shine mask is the plain brute's (the uber skin has none of its
                    // own) and the characters' cube is blue, which laid a blue-purple sheen over the teeth.
                    m.DisableKeyword("_SPECCUBE_ON");
                }
        }

        /// <summary>An exploder (GameObjectExploder::init): an uber one wears its own skin.</summary>
        public ExploderBrain SpawnExploder(Vector3 position, Quaternion rotation, bool uber = false)
        {
            var file = _assets.Models.Get(ExploderRig.ModelFile);
            var root = file.Roots.OfType<M3gNode>().First(n => n.Parent == null);

            var enemy = new GameObject("Exploder");
            enemy.transform.SetPositionAndRotation(position, Quaternion.Euler(0, rotation.eulerAngles.y, 0));
            if (_movementLayer >= 0) enemy.layer = _movementLayer;

            var visual = new GameObject("Model").transform;
            visual.SetParent(enemy.transform, worldPositionStays: false);
            visual.localRotation = Quaternion.Euler(0, 180, 0);
            var model = _assets.ModelBuilder.Build(root, ExploderRig.ModelFile, visual);
            if (uber) ReplaceTexture(model.Root, ExploderRig.Texture, ExploderRig.UberTexture);

            var body = enemy.AddComponent<CharacterController>();
            EnemyPropCollision.AddEnemy(body);
            body.radius = ExploderRig.Radius;
            body.height = PlayerFactory.BodyHeight;
            body.center = new Vector3(0, body.height * 0.5f + body.skinWidth, 0);
            body.stepOffset = PlayerFactory.StepHeight;
            body.minMoveDistance = 0f;

            var skinnedSource = file.OfType<M3gSkinnedMesh>().First(m => m.AnimationGroup != null);
            var skin = model.Root.GetComponentInChildren<SkinnedMeshRenderer>();
            skin.updateWhenOffscreen = true;
            var submeshNames = skinnedSource.Submeshes.Select(s => s?.Name).ToArray();
            var necromorph = enemy.AddComponent<NecromorphBody>();
            necromorph.Kind = EnemyKind.Exploder;
            necromorph.Initialize(model, skin, submeshNames, uber ? ExploderRig.UberZones : ExploderRig.Zones, _hitboxLayer);

            var animator = model.Root.AddComponent<CharacterAnimator>();
            animator.Initialize(new AnimationSet(skinnedSource.AnimationGroup, model, _assets.Animations.Get(ExploderRig.ModelFile)));

            var stasis = enemy.AddComponent<DeadSpace.Gameplay.Combat.Stasis>();
            stasis.Factor = 0.1f;
            stasis.EffectOffset = Vector3.up * 1.1f;

            var brain = enemy.AddComponent<ExploderBrain>();
            brain.Initialize(animator, necromorph, new PathFollower(_paths, _obstacleMask), _player, _sounds, Effects);
            brain.IsUber = uber;
            necromorph.Died += () => EnemyDied?.Invoke(uber ? LootSource.ExploderUber : LootSource.Exploder,
                enemy.transform.position + Vector3.up);
            return brain;
        }

        /// <summary>
        /// A lurker standing on a surface at <paramref name="point"/> whose normal is <paramref name="up"/>, facing as
        /// near <paramref name="forward"/> as the surface allows.
        /// </summary>
        public LurkerBrain SpawnLurker(Vector3 point, Vector3 up, Vector3 forward, bool uber = false)
        {
            var file = _assets.Models.Get(LurkerRig.ModelFile);
            var root = file.Roots.OfType<M3gNode>().First(n => n.Parent == null);

            var enemy = new GameObject("Lurker");
            var facing = Vector3.ProjectOnPlane(forward, up);
            if (facing.sqrMagnitude < 1e-6f) facing = Vector3.ProjectOnPlane(Vector3.forward, up);
            if (facing.sqrMagnitude < 1e-6f) facing = Vector3.right;
            enemy.transform.SetPositionAndRotation(point, Quaternion.LookRotation(facing, up));
            if (_movementLayer >= 0) enemy.layer = _movementLayer;

            var visual = new GameObject("Model").transform;
            visual.SetParent(enemy.transform, worldPositionStays: false);
            visual.localRotation = Quaternion.Euler(0, 180, 0);
            var model = _assets.ModelBuilder.Build(root, LurkerRig.ModelFile, visual);
            if (uber) ReplaceTexture(model.Root, LurkerRig.Texture, LurkerRig.UberTexture);
            if (SuperTextures) ReplaceTexture(model.Root, uber ? LurkerRig.UberTexture : LurkerRig.Texture, LurkerRig.SuperTexture);

            // It clings to walls and ceilings, so it has no character controller: a sphere a body radius off the
            // surface keeps the player out of it (GameObjectLurker::init).
            var sphere = enemy.AddComponent<SphereCollider>();
            sphere.radius = LurkerRig.Radius;
            sphere.center = Vector3.up * LurkerRig.Radius;

            var skinnedSource = file.OfType<M3gSkinnedMesh>().First(m => m.AnimationGroup != null);
            var skin = model.Root.GetComponentInChildren<SkinnedMeshRenderer>();
            // The vent clip starts the body more than a metre from its root.
            skin.updateWhenOffscreen = true;
            var submeshNames = skinnedSource.Submeshes.Select(s => s?.Name).ToArray();
            var necromorph = enemy.AddComponent<NecromorphBody>();
            necromorph.Kind = EnemyKind.Lurker;
            necromorph.Initialize(model, skin, submeshNames, uber ? LurkerRig.UberZones : LurkerRig.Zones, _hitboxLayer);

            var animator = model.Root.AddComponent<CharacterAnimator>();
            animator.Initialize(new AnimationSet(skinnedSource.AnimationGroup, model, _assets.Animations.Get(LurkerRig.ModelFile)));

            var stasis = enemy.AddComponent<DeadSpace.Gameplay.Combat.Stasis>();
            stasis.Factor = LurkerRig.Tuning.StasisFactor;
            stasis.EffectOffset = Vector3.up * 0.5f;
            stasis.EffectScale = 0.5f; // GameObjectLurker::getStasisEffectScaleFactor

            _crawlNetwork ??= new CrawlNetwork(_paths, _obstacleMask);
            var brain = enemy.AddComponent<LurkerBrain>();
            brain.Initialize(animator, necromorph, _crawlNetwork, _player, _sounds, LurkerProjectiles());
            brain.IsUber = uber;
            necromorph.Died += () => EnemyDied?.Invoke(uber ? LootSource.LurkerUber : LootSource.Lurker,
                enemy.transform.position + enemy.transform.up * 0.5f);
            return brain;
        }

        /// <summary>Model::replaceTexture: every material of the model drawing texture file <paramref name="from"/> draws <paramref name="to"/>.</summary>
        private void ReplaceTexture(GameObject root, string from, string to)
        {
            var original = _assets.Textures.GetFile(from);
            var replacement = _assets.Textures.GetFile(to);
            if (original == null || replacement == null) return;
            foreach (var r in root.GetComponentsInChildren<Renderer>(includeInactive: true))
            {
                var materials = r.sharedMaterials;
                var changed = false;
                for (var i = 0; i < materials.Length; i++)
                {
                    if (!MaterialLibrary.Draws(materials[i], original)) continue;
                    materials[i] = _assets.Materials.WithTexture(materials[i], replacement);
                    changed = true;
                }
                if (changed) r.sharedMaterials = materials;
            }
        }

        /// <summary>The level's pool of lurker projectiles, made with the first lurker.</summary>
        private LurkerProjectiles LurkerProjectiles()
        {
            if (_lurkerProjectiles != null) return _lurkerProjectiles;
            var pool = new GameObject("Lurker Projectiles");
            if (SharedParent != null) pool.transform.SetParent(SharedParent, worldPositionStays: false);
            _lurkerProjectiles = pool.AddComponent<LurkerProjectiles>();
            var file = _assets.Models.Get(LurkerRig.ProjectileModelFile);
            var root = file.Roots.OfType<M3gNode>().FirstOrDefault(n => n.Parent == null);
            _lurkerProjectiles.Initialize(_player, parent =>
            {
                if (root == null) return null;
                var model = _assets.ModelBuilder.Build(root, LurkerRig.ProjectileModelFile, parent);
                return model.Find(LurkerRig.ProjectileSpinNode);
            });
            return _lurkerProjectiles;
        }
    }
}
