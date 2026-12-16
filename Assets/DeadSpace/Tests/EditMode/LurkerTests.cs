using System.Linq;
using DeadSpace.Animation;
using DeadSpace.Formats.Binx;
using DeadSpace.Formats.M3g;
using DeadSpace.Gameplay;
using DeadSpace.Gameplay.Combat;
using DeadSpace.Gameplay.Enemies;
using DeadSpace.Gameplay.Navigation;
using DeadSpace.Import;
using NUnit.Framework;
using UnityEngine;

namespace DeadSpace.Tests
{
    /// <summary>The lurker: its surface network rules, and its body and clips built from the APK.</summary>
    public class LurkerTests
    {
        // ---- the crawl network (no game data needed) ----

        [Test]
        public void Surfaces_AreFloorOnlyWhenTheNormalPointsUp()
        {
            Assert.That(CrawlNetwork.Classify(Vector3.up), Is.EqualTo(SurfaceKind.Floor));
            Assert.That(CrawlNetwork.Classify(Vector3.down), Is.EqualTo(SurfaceKind.Wall));
            Assert.That(CrawlNetwork.Classify(Vector3.right), Is.EqualTo(SurfaceKind.Wall));
            // A 20° slope is too steep to count as floor (normal.y must exceed 0.95).
            Assert.That(CrawlNetwork.Classify(Quaternion.Euler(20f, 0f, 0f) * Vector3.up), Is.EqualTo(SurfaceKind.Wall));
        }

        [Test]
        public void Links_WalkOnFloorsCrawlOnWallsAndJumpBetween()
        {
            var floor = (SurfaceKind.Floor, Vector3.zero, Vector3.up);
            var floor2 = (SurfaceKind.Floor, new Vector3(3, 0, 0), Vector3.up);
            var ceiling = (SurfaceKind.Wall, new Vector3(0, 3, 0), Vector3.down);
            var ceiling2 = (SurfaceKind.Wall, new Vector3(3, 3, 0), Vector3.down);
            Assert.That(Link(floor, floor2), Is.EqualTo(CrawlLink.Walk));
            Assert.That(Link(ceiling, ceiling2), Is.EqualTo(CrawlLink.Crawl));
            Assert.That(Link(floor, ceiling), Is.EqualTo(CrawlLink.Jump));
            Assert.That(Link(ceiling, floor), Is.EqualTo(CrawlLink.Jump));

            // Corner nodes on one plane crawl; on different planes (or offset out of the plane) they jump.
            var cornerA = (SurfaceKind.WallCorner, new Vector3(0, 3, 0), Vector3.down);
            var cornerB = (SurfaceKind.WallCorner, new Vector3(2, 3.05f, 0), Vector3.down);
            var cornerWall = (SurfaceKind.WallCorner, new Vector3(3, 2, 0), Vector3.left);
            var cornerHigh = (SurfaceKind.WallCorner, new Vector3(2, 3.5f, 0), Vector3.down);
            Assert.That(Link(cornerA, cornerB), Is.EqualTo(CrawlLink.Crawl));
            Assert.That(Link(cornerA, cornerWall), Is.EqualTo(CrawlLink.Jump));
            Assert.That(Link(cornerA, cornerHigh), Is.EqualTo(CrawlLink.Jump));
            Assert.That(Link(ceiling, cornerA), Is.EqualTo(CrawlLink.Crawl));
        }

        [Test]
        public void Filters_ChooseFloorOrWallNodes()
        {
            Assert.That(CrawlNetwork.Accepts(SurfaceKind.Floor, CrawlLink.Walk), Is.True);
            Assert.That(CrawlNetwork.Accepts(SurfaceKind.Floor, CrawlLink.Crawl), Is.False);
            Assert.That(CrawlNetwork.Accepts(SurfaceKind.Wall, CrawlLink.Walk), Is.False);
            Assert.That(CrawlNetwork.Accepts(SurfaceKind.Wall, CrawlLink.Crawl), Is.True);
            Assert.That(CrawlNetwork.Accepts(SurfaceKind.WallCorner, CrawlLink.Crawl), Is.True);
            Assert.That(CrawlNetwork.Accepts(SurfaceKind.Floor, CrawlLink.Any), Is.True);
            Assert.That(CrawlNetwork.Accepts(SurfaceKind.Wall, CrawlLink.Any), Is.True);
        }

        [Test]
        public void Probe_PutsNodesOnTheFloorOrCeilingTheySitBy()
        {
            var floor = Slab(new Vector3(0, -0.5f, 0));
            var ceiling = Slab(new Vector3(0, 3.75f, 0)); // underside at 3.25 m
            try
            {
                Physics.SyncTransforms();
                const int mask = Physics.DefaultRaycastLayers;

                Assert.That(CrawlNetwork.ProbeSurface(new Vector3(1, 0, 1), mask, out var point, out var normal), Is.True);
                Assert.That(point.y, Is.EqualTo(0f).Within(1e-3f));
                Assert.That(normal, Is.EqualTo(Vector3.up));

                // Like the level-2 quarantine room's ceiling nodes: 0.25 m under the ceiling.
                Assert.That(CrawlNetwork.ProbeSurface(new Vector3(1, 3f, 1), mask, out point, out normal), Is.True);
                Assert.That(point.y, Is.EqualTo(3.25f).Within(1e-3f));
                Assert.That(normal, Is.EqualTo(Vector3.down));

                // A spawn point 0.8 m under the ceiling and 2.5 m over the floor clings to the ceiling.
                Assert.That(CrawlNetwork.NearestSurface(new Vector3(1, 2.45f, 1), 3f, mask, out point, out normal), Is.True);
                Assert.That(normal, Is.EqualTo(Vector3.down));
                Assert.That(point.y, Is.EqualTo(3.25f).Within(1e-3f));

                // A solid box resting on the floor over a node is not a ceiling: the original's downward ray only
                // enters a box through its top.
                var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
                box.transform.position = new Vector3(5, 0.502f, 5);
                Physics.SyncTransforms();
                Assert.That(CrawlNetwork.ProbeSurface(new Vector3(5, 0, 5), mask, out point, out normal), Is.True);
                Object.DestroyImmediate(box);
                Assert.That(normal, Is.EqualTo(Vector3.up));
            }
            finally
            {
                Object.DestroyImmediate(floor);
                Object.DestroyImmediate(ceiling);
            }
        }

        // ---- the model and body (needs the APK) ----

        private M3gAssetCache _models;
        private TextureLibrary _textures;
        private MeshBuilder _meshes;
        private MaterialLibrary _materials;
        private GameObject _enemy;
        private ModelInstance _model;

        private void BuildLurker(bool uber = false)
        {
            _models = new M3gAssetCache(TestGameData.Files);
            _textures = new TextureLibrary(_models);
            _meshes = new MeshBuilder();
            _materials = new MaterialLibrary(Shader.Find("DeadSpace/Unlit"), _textures);

            var file = _models.Get(LurkerRig.ModelFile);
            var root = file.Roots.OfType<M3gNode>().First(n => n.Parent == null);
            _enemy = new GameObject("Lurker");
            _model = new ModelBuilder(_meshes, _materials).Build(root, LurkerRig.ModelFile, _enemy.transform);
            var source = file.OfType<M3gSkinnedMesh>().First(m => m.AnimationGroup != null);
            var skin = _model.Root.GetComponentInChildren<SkinnedMeshRenderer>();
            var body = _enemy.AddComponent<NecromorphBody>();
            body.Initialize(_model, skin, source.Submeshes.Select(s => s?.Name).ToArray(), uber ? LurkerRig.UberZones : LurkerRig.Zones, 0);
        }

        [TearDown]
        public void TearDown()
        {
            if (_enemy != null) Object.DestroyImmediate(_enemy);
            _materials?.Dispose();
            _textures?.Dispose();
            _meshes?.Dispose();
            _enemy = null;
            _materials = null;
            _textures = null;
            _meshes = null;
        }

        [Test]
        public void Model_HasEveryClipBoneAndSubmeshTheRigNames()
        {
            BuildLurker();
            var set = Animations();
            foreach (var field in typeof(LurkerRig.Clips).GetFields())
                Assert.That(set.IndexOf((string)field.GetValue(null)), Is.GreaterThanOrEqualTo(0), field.Name);
            foreach (var tip in LurkerRig.TentacleTips) Assert.That(_model.Find(tip), Is.Not.Null, tip);
            foreach (var zone in LurkerRig.Zones)
            {
                foreach (var bone in zone.Bones) Assert.That(_model.Find(bone), Is.Not.Null, bone);
                Assert.That(_enemy.GetComponentsInChildren<Hitbox>().Any(h => h.Zone == zone.Zone), Is.True, zone.Zone.ToString());
            }

            // The volley leaves at the attack clip's "fire_projectiles" trigger, 1 s in.
            var attack = set.DefinitionOf(set.IndexOf(LurkerRig.Clips.Attack));
            Assert.That(attack.Triggers.Select(t => t.Id), Is.EqualTo(new[] { LurkerRig.FireTrigger }));
            Assert.That(attack.Triggers[0].Time, Is.EqualTo(1f).Within(1e-4f));
        }

        [Test]
        public void TentaclesDrawnIn_CannotBeHit_AndTheBodyTakesHalf()
        {
            BuildLurker();
            var body = _enemy.GetComponent<NecromorphBody>();
            foreach (var tentacle in LurkerRig.Tentacles) body.SetZoneVisible(tentacle, false);
            body.DamageScale = LurkerRig.Tuning.HiddenDamageScale;

            Assert.That(Hitboxes(BodyZone.TentacleLeft).All(h => !h.Collider.enabled), Is.True);
            Hit(body, BodyZone.TentacleLeft, 10f);
            Assert.That(body.HealthOf(BodyZone.TentacleLeft), Is.EqualTo(10f));

            // The Attack DLC module, if this machine has it unlocked, scales every hit on a necromorph.
            var scale = DlcModules.EnemyDamageScale;
            Hit(body, BodyZone.Torso, 10f);
            Assert.That(body.HealthOf(BodyZone.Torso), Is.EqualTo(100f - 5f * scale).Within(1e-4f));

            foreach (var tentacle in LurkerRig.Tentacles) body.SetZoneVisible(tentacle, true);
            body.DamageScale = 1f;
            Assert.That(Hitboxes(BodyZone.TentacleLeft).All(h => h.Collider.enabled), Is.True);
            Hit(body, BodyZone.Torso, 10f);
            Assert.That(body.HealthOf(BodyZone.Torso), Is.EqualTo(100f - 15f * scale).Within(1e-4f));
        }

        [Test]
        public void SeveringATentacle_CostsTheBodyItsShareAndTheSeverDamage()
        {
            BuildLurker();
            var body = _enemy.GetComponent<NecromorphBody>();
            Hit(body, BodyZone.TentacleLeft, 10f);
            // 10 damage passed on x2, then 15 for the sever (Tweaks 0x88c / 0x890).
            Assert.That(body.IsSevered(BodyZone.TentacleLeft), Is.True);
            Assert.That(body.HealthOf(BodyZone.Torso), Is.EqualTo(65f));
            Assert.That(Hitboxes(BodyZone.TentacleLeft).All(h => !h.Collider.enabled), Is.True);
            Hit(body, BodyZone.TentacleRight, 10f);
            Assert.That(body.HealthOf(BodyZone.Torso), Is.EqualTo(30f));
            Assert.That(body.IsDead, Is.False);
        }

        [Test]
        public void UberLurker_DiesOnLosingItsLastTentacle()
        {
            BuildLurker(uber: true);
            var body = _enemy.GetComponent<NecromorphBody>();
            var animator = _model.Root.AddComponent<CharacterAnimator>();
            animator.Initialize(Animations());
            var brain = _enemy.AddComponent<LurkerBrain>();
            brain.Initialize(animator, body, null, null, null, null);
            foreach (var tentacle in LurkerRig.Tentacles) body.SetZoneVisible(tentacle, true);
            body.DamageScale = 1f;

            Hit(body, BodyZone.TentacleLeft, 20f);
            Hit(body, BodyZone.TentacleMiddle, 20f);
            Assert.That(body.IsDead, Is.False);
            Hit(body, BodyZone.TentacleRight, 20f);
            // 200 - 3 x (20 x 2 + 20) leaves the body 20, but with no tentacles it is dead (GameObjectLurker::isAlive).
            Assert.That(body.HealthOf(BodyZone.Torso), Is.EqualTo(20f));
            Assert.That(body.IsDead, Is.True);
            Assert.That(brain.IsDead, Is.True);
        }

        [Test]
        public void ReversedClip_RunsFromItsLastPoseToItsFirst()
        {
            BuildLurker();
            var animator = _model.Root.AddComponent<CharacterAnimator>();
            animator.Initialize(Animations());
            var tip = _model.Find("Tentacle_mid_end");
            var length = animator.Set.LengthOf(animator.Set.IndexOf(LurkerRig.Clips.PassiveToAggressive));

            Vector3 Pose(bool reversed, float time)
            {
                if (reversed) animator.PlayReversed(LurkerRig.Clips.PassiveToAggressive, 0f);
                else animator.Play(LurkerRig.Clips.PassiveToAggressive, 0f, restart: true);
                animator.Advance(0f);
                animator.Advance(time);
                return tip.position;
            }

            var start = Pose(false, 0f);
            var end = Pose(false, length);
            Assert.That((start - end).magnitude, Is.GreaterThan(0.5f), "the tentacle comes out over the clip");
            Assert.That((Pose(true, 0f) - end).magnitude, Is.LessThan(1e-3f));
            Assert.That((Pose(true, length) - start).magnitude, Is.LessThan(1e-3f));
            Assert.That(animator.IsFinished, Is.True);
        }

        private AnimationSet Animations()
        {
            var file = _models.Get(LurkerRig.ModelFile);
            var source = file.OfType<M3gSkinnedMesh>().First(m => m.AnimationGroup != null);
            var definitions = new AnimationDefinitions(new BinxDocument(TestGameData.Files.ReadAllBytes("models/lurker.bin")));
            return new AnimationSet(source.AnimationGroup, _model, definitions);
        }

        private Hitbox[] Hitboxes(BodyZone zone) =>
            _enemy.GetComponentsInChildren<Hitbox>(includeInactive: true).Where(h => h.Zone == zone).ToArray();

        private void Hit(NecromorphBody body, BodyZone zone, float damage)
        {
            var hitbox = Hitboxes(zone).First();
            body.TakeHit(new HitInfo(damage, hitbox.transform.position, Vector3.up, Vector3.forward, hitbox.Collider, Vector3.zero));
        }

        private static CrawlLink Link((SurfaceKind Kind, Vector3 Centre, Vector3 Normal) a, (SurfaceKind Kind, Vector3 Centre, Vector3 Normal) b) =>
            CrawlNetwork.LinkBetween(a.Kind, a.Centre, a.Normal, b.Kind, b.Centre, b.Normal);

        private static GameObject Slab(Vector3 centre)
        {
            // Level geometry is triangle meshes.
            var slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(slab.GetComponent<BoxCollider>());
            slab.AddComponent<MeshCollider>().sharedMesh = slab.GetComponent<MeshFilter>().sharedMesh;
            slab.transform.position = centre;
            slab.transform.localScale = new Vector3(20f, 1f, 20f);
            return slab;
        }
    }
}
