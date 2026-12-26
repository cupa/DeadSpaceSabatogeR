using DeadSpace.Gameplay.Player;
using NUnit.Framework;
using UnityEngine;

namespace DeadSpace.Tests
{
    /// <summary>The displays on Isaac's back are drawn solid, so bloom only picks them out if they are marked as lights.</summary>
    public sealed class RigGlowTests
    {
        [Test]
        public void StasisRingAndHealthBar_GlowWithBloom()
        {
            var go = new GameObject("rig");
            var suit = new Material(Shader.Find("DeadSpace/Unlit"));
            try
            {
                var skin = go.AddComponent<SkinnedMeshRenderer>();
                skin.sharedMaterials = new[] { suit, suit, suit };
                go.AddComponent<StasisGauge>().Initialize(skin, new[] { 1 }, null, null);
                go.AddComponent<RigHealthDisplay>().Initialize(skin, new[] { 2 }, null, null, null, null);

                Assert.IsTrue(suit.HasProperty(RigHealthDisplay.Glow), "the shader's property");
                Assert.AreEqual(1f, skin.sharedMaterials[1].GetFloat(RigHealthDisplay.Glow), "stasis ring");
                Assert.AreEqual(1f, skin.sharedMaterials[2].GetFloat(RigHealthDisplay.Glow), "health bar");
                Assert.AreEqual(0f, skin.sharedMaterials[0].GetFloat(RigHealthDisplay.Glow), "the rest of the suit");
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(suit);
            }
        }
    }
}
