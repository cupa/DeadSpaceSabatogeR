using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DeadSpace.Formats.M3g;
using DeadSpace.Gameplay.Combat;
using DeadSpace.Gameplay.Enemies;
using DeadSpace.Gameplay.Player;
using DeadSpace.Import;
using NUnit.Framework;
using UnityEngine;

namespace DeadSpace.Tests
{
    /// <summary>The swarm shaken off by touch, the exploder's sack, and the stasis hologram's place.</summary>
    public sealed class PhoneReportTests
    {
        private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        private readonly List<Object> _made = new();

        private GameObject Make(string name, Transform parent = null)
        {
            var go = new GameObject(name);
            if (parent != null) go.transform.SetParent(parent, false);
            _made.Add(go);
            return go;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _made)
                if (o != null) Object.DestroyImmediate(o);
            _made.Clear();
        }

        private sealed class Swarmling : ISwarmling
        {
            public bool Thrown;
            public void ThrowOff() => Thrown = true;
            public bool IsDead => false;
            public bool IsAttached { get; set; } = true;
        }

        [Test]
        public void ATouch_TearsOffTheSwarmCreatureUnderIt()
        {
            var isaac = Make("isaac");
            for (var i = 1; i <= 8; i++) Make("SwarmLocator" + i, isaac.transform).transform.position = new Vector3(i - 4f, 0f, 10f);
            var swarm = isaac.AddComponent<PlayerSwarm>();
            swarm.Initialize(null, null, null);
            var held = (ISwarmling[])typeof(PlayerSwarm).GetField("_held", Hidden).GetValue(swarm);
            var left = new Swarmling();
            var right = new Swarmling();
            var leaping = new Swarmling { IsAttached = false };
            held[0] = left;
            held[6] = right;
            held[3] = leaping;
            var camera = Make("camera").AddComponent<UnityEngine.Camera>();
            Vector2 At(int slot) => camera.WorldToScreenPoint(new Vector3(slot - 3f, 0f, 10f));

            Assert.IsFalse(swarm.TearAt(At(3), camera, 5f), "one still leaping can't be grabbed");
            Assert.IsFalse(swarm.TearAt(At(6) + new Vector2(0f, 20f), camera, 5f), "a touch away from them all");
            Assert.IsTrue(swarm.TearAt(At(6) + new Vector2(0f, 2f), camera, 5f));
            Assert.IsTrue(right.Thrown);
            Assert.IsFalse(left.Thrown);
            Assert.AreEqual(2, swarm.Count);
        }

        private NecromorphBody Exploder(GameAssets assets, ZoneDefinition[] zones)
        {
            var file = assets.Models.Get(ExploderRig.ModelFile);
            var go = Make("exploder");
            var model = assets.ModelBuilder.Build(file.Roots.OfType<M3gNode>().First(n => n.Parent == null), ExploderRig.ModelFile, go.transform);
            var skinned = file.OfType<M3gSkinnedMesh>().First();
            var body = go.AddComponent<NecromorphBody>();
            body.Initialize(model, model[skinned].GetComponent<SkinnedMeshRenderer>(), skinned.Submeshes.Select(s => s?.Name).ToArray(), zones, 0);
            return body;
        }

        /// <summary>initExploder: the sack is a ball half a metre about the hand; the arm above it is not part of it.</summary>
        [Test]
        public void ExploderSack_KnowsItsOwnHits([Values] bool uber)
        {
            using var assets = new GameAssets(TestGameData.Files, Shader.Find("DeadSpace/Unlit"));
            var body = Exploder(assets, uber ? ExploderRig.UberZones : ExploderRig.Zones);
            var boxes = body.GetComponentsInChildren<Hitbox>();
            var sack = boxes.Single(b => b.Volatile);
            Assert.AreEqual(BodyZone.ArmLeft, sack.Zone);
            Assert.AreEqual(ExploderRig.SackNode, sack.transform.parent.name);
            Assert.AreEqual(0.5f, ((SphereCollider)sack.Collider).radius);

            void Hit(Hitbox box) => body.TakeHit(new HitInfo(1f, Vector3.zero, Vector3.up, Vector3.down, box.Collider, Vector3.zero, DamageSource.PlasmaCutter));
            Hit(boxes.First(b => b.Zone == BodyZone.Torso));
            Assert.IsFalse(body.LastHitVolatile);
            Hit(sack);
            Assert.IsTrue(body.LastHitVolatile);
        }

        /// <summary>A shot into the sack sets it off; one into the arm above cuts it loose; a thrown object sets it off.</summary>
        [TestCase(true, DamageSource.PlasmaCutter, true)]
        [TestCase(true, DamageSource.Kinesis, true)]
        [TestCase(false, DamageSource.Kinesis, true)]
        [TestCase(false, DamageSource.Explosion, true)]
        [TestCase(false, DamageSource.PlasmaCutter, false)]
        public void ExploderSack_GoesOff(bool onSack, DamageSource source, bool explodes)
        {
            using var assets = new GameAssets(TestGameData.Files, Shader.Find("DeadSpace/Unlit"));
            var body = Exploder(assets, ExploderRig.Zones);
            var brain = body.gameObject.AddComponent<ExploderBrain>();
            typeof(ExploderBrain).GetField("_body", Hidden).SetValue(brain, body);
            var box = body.GetComponentsInChildren<Hitbox>().First(b => b.Zone == BodyZone.ArmLeft && b.Volatile == onSack);
            body.TakeHit(new HitInfo(0.05f, Vector3.zero, Vector3.up, Vector3.down, box.Collider, Vector3.zero, source));
            try
            {
                typeof(ExploderBrain).GetMethod("OnDamaged", Hidden).Invoke(brain, new object[] { BodyZone.ArmLeft, 0.05f });
            }
            catch (TargetInvocationException)
            {
                // No animator here: past the sack's rule it staggers, which needs one.
            }
            Assert.AreEqual(explodes, (bool)typeof(ExploderBrain).GetField("_exploded", Hidden).GetValue(brain));
        }

        /// <summary>
        /// GameObjectPlayable's update: the hologram floats behind and above the stasis ring on his back (Midback), clear
        /// of the suit. On the wrist's fire point, where it was, his own arm hid it.
        /// </summary>
        [Test]
        public void StasisHologram_FloatsOverTheRingOnHisBack()
        {
            using var assets = new GameAssets(TestGameData.Files, Shader.Find("DeadSpace/Unlit"));
            var file = assets.Models.Get(IsaacRig.ModelFile);
            var model = assets.ModelBuilder.Build(file.Roots.OfType<M3gNode>().First(n => n.Parent == null), IsaacRig.ModelFile, Make("suit").transform);
            Assert.IsNotNull(model.Find(StasisMeter.Bone), "the bone it hangs from");

            var point = Make(StasisMeter.Bone);
            var isaac = Make("isaac");
            var meter = isaac.AddComponent<StasisMeter>();
            var material = new Material(Shader.Find("DeadSpace/Unlit"));
            _made.Add(material);
            meter.Initialize(null, point.transform, material, () => true);
            // -0.025 along the turned Z from (-0.133, 0.234, -0.124), Z mirrored.
            var at = meter.Quad.transform.localPosition;
            Assert.That(at.x, Is.EqualTo(-0.133f - 0.025f * Mathf.Sin(0.47124f) * Mathf.Cos(0.20944f)).Within(1e-4f));
            Assert.That(at.y, Is.EqualTo(0.234f + 0.025f * Mathf.Sin(0.47124f) * Mathf.Sin(0.20944f)).Within(1e-4f));
            Assert.That(at.z, Is.EqualTo(0.124f + 0.025f * Mathf.Cos(0.47124f)).Within(1e-4f));
        }
    }
}
