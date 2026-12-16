using System.Linq;
using DeadSpace.Animation;
using DeadSpace.Formats.Binx;
using DeadSpace.Formats.M3g;
using DeadSpace.Import;
using NUnit.Framework;
using UnityEngine;

namespace DeadSpace.Tests
{
    /// <summary>Builds the player character from the APK and checks skinning and animation numerically.</summary>
    public class CharacterTests
    {
        private const string ModelPath = "models/isaac.m3g";

        private M3gAssetCache _models;
        private TextureLibrary _textures;
        private MeshBuilder _meshes;
        private MaterialLibrary _materials;
        private ModelInstance _model;
        private SkinnedMeshRenderer _skin;

        [SetUp]
        public void SetUp()
        {
            _models = new M3gAssetCache(TestGameData.Files);
            _textures = new TextureLibrary(_models);
            _meshes = new MeshBuilder();
            _materials = new MaterialLibrary(Shader.Find("DeadSpace/Unlit"), _textures);

            var file = _models.Get(ModelPath);
            var root = file.Roots.OfType<M3gNode>().First(n => n.Parent == null);
            _model = new ModelBuilder(_meshes, _materials).Build(root, ModelPath, null);
            _skin = _model.Root.GetComponentInChildren<SkinnedMeshRenderer>();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_model.Root);
            _materials.Dispose();
            _textures.Dispose();
            _meshes.Dispose();
        }

        [Test]
        public void RestPose_SkinningReproducesSourceVertices()
        {
            Assert.That(_skin, Is.Not.Null);
            var source = _skin.sharedMesh.vertices;
            var baked = Bake();
            var maxError = source.Select((v, i) => (v - baked[i]).magnitude).Max();
            Assert.That(maxError, Is.LessThan(0.001f));
        }

        [TestCase("AC_IDLE_PLASMACUTTER")]
        [TestCase("AC_RUN_PLASMACUTTER")]
        [TestCase("AC_RELOAD_PLASMACUTTER")]
        [TestCase("AC_STOMP_PLASMACUTTER")]
        public void Clip_DeformsMeshWithoutTearing(string clip)
        {
            var animator = Animate(clip, 0.25f);
            Assert.That(animator.CurrentClip, Is.EqualTo(clip));

            var rest = _skin.sharedMesh.vertices;
            var posed = Bake();
            var triangles = _skin.sharedMesh.triangles;

            // Compare every triangle edge's length before and after posing.
            var ratios = new System.Collections.Generic.List<float>();
            for (var i = 0; i < triangles.Length; i += 3)
            {
                for (var e = 0; e < 3; e++)
                {
                    int a = triangles[i + e], b = triangles[i + (e + 1) % 3];
                    var restLength = (rest[a] - rest[b]).magnitude;
                    if (restLength < 1e-4f) continue;
                    ratios.Add((posed[a] - posed[b]).magnitude / restLength);
                }
            }
            ratios.Sort();
            var p99 = ratios[(int)(ratios.Count * 0.99f)];
            TestContext.WriteLine($"{clip}: edge stretch median {ratios[ratios.Count / 2]:F3}, p99 {p99:F3}, max {ratios[^1]:F3}");
            Assert.That(posed.All(v => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z)), Is.True);
            Assert.That(p99, Is.LessThan(2.0f), "Joints tear apart: bind poses or rotation conversion are wrong.");
        }

        [Test]
        public void Idle_IsUpright()
        {
            Animate("AC_IDLE_PLASMACUTTER", 0.1f);
            float Y(string bone) => _model.Find(bone).position.y;
            TestContext.WriteLine($"pelvis {Y("Pelvis"):F2} neck {Y("Neck"):F2} toes {Y("Ltoe"):F2}/{Y("Rtoe"):F2}");
            Assert.That(Y("Neck"), Is.GreaterThan(Y("Pelvis")));
            Assert.That(Y("Ltoe"), Is.LessThan(Y("Pelvis")));
            Assert.That(Y("Rtoe"), Is.LessThan(Y("Pelvis")));
        }

        [Test]
        public void WalkCycle_RaisesFootstepTriggersEveryLap()
        {
            var source = _models.Get(ModelPath).OfType<M3gSkinnedMesh>().First(s => s.AnimationGroup != null);
            var definitions = new AnimationDefinitions(new BinxDocument(TestGameData.Files.ReadAllBytes("models/isaac.bin")));
            var animator = _model.Root.AddComponent<CharacterAnimator>();
            animator.Initialize(new AnimationSet(source.AnimationGroup, _model, definitions));

            const string walk = "AC_WALK_PLASMACUTTER";
            Assert.That(animator.Set.LengthOf(animator.Set.IndexOf(walk)), Is.EqualTo(1.2f).Within(0.01f), "clip length (30 frames at 25 fps)");

            var now = 0f;
            var steps = new System.Collections.Generic.List<float>();
            animator.Triggered += id => { if (id == "footstep") steps.Add(now); };
            Assert.That(animator.Play(walk, 0f), Is.True);

            const float dt = 1f / 60f;
            for (var frame = 0; frame < 144; frame++) // 2.4 s = two laps
            {
                now += dt;
                animator.Advance(dt);
            }

            Assert.That(steps, Is.EqualTo(new[] { 0.6f, 1.16f, 1.8f, 2.36f }).Within(dt + 1e-4f));
        }

        private CharacterAnimator Animate(string clip, float seconds)
        {
            var source = _models.Get(ModelPath).OfType<M3gSkinnedMesh>().First(s => s.AnimationGroup != null);
            var animator = _model.Root.AddComponent<CharacterAnimator>();
            animator.Initialize(new AnimationSet(source.AnimationGroup, _model));
            Assert.That(animator.Play(clip), Is.True, clip);
            animator.Advance(seconds);
            return animator;
        }

        private Vector3[] Bake()
        {
            var mesh = new Mesh();
            _skin.BakeMesh(mesh, useScale: true);
            var vertices = mesh.vertices;
            Object.DestroyImmediate(mesh);
            return vertices;
        }
    }
}
