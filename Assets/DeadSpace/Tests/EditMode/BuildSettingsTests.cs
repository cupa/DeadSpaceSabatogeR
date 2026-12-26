using System;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.Rendering;

namespace DeadSpace.Tests
{
    /// <summary>Settings only a build shows: the editor always runs at its own quality level with every shader.</summary>
    public sealed class BuildSettingsTests
    {
        /// <summary>The models bend with up to four bones a vertex; a level that drops some deforms them.</summary>
        [TestCase("Standalone")]
        [TestCase("Android")]
        [TestCase("iPhone")]
        public void DefaultQuality_UsesAllFourBones(string platform)
        {
            var settings = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0]);
            var defaults = settings.FindProperty("m_PerPlatformDefaultQuality");
            var level = -1;
            for (var i = 0; i < defaults.arraySize; i++)
            {
                var entry = defaults.GetArrayElementAtIndex(i);
                if (entry.FindPropertyRelative("first").stringValue == platform) level = entry.FindPropertyRelative("second").intValue;
            }
            Assert.GreaterOrEqual(level, 0, "no default quality level");
            var bones = settings.FindProperty("m_QualitySettings").GetArrayElementAtIndex(level).FindPropertyRelative("skinWeights").intValue;
            Assert.GreaterOrEqual(bones, 4);
        }

        /// <summary>STP is chosen in the game, so its shaders go into every build whatever the pipeline asset says.</summary>
        [Test]
        public void Stp_IsKeptInBuilds()
        {
            var resources = typeof(STP).GetNestedType("RuntimeResources", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            Assert.NotNull(resources, "STP's resources");
            var rule = typeof(IRenderPipelineGraphicsSettingsStripper<>).MakeGenericType(resources);
            var instance = Activator.CreateInstance(resources, nonPublic: true);
            var kept = TypeCache.GetTypesDerivedFrom(rule).Where(t => !t.IsAbstract)
                .Any(t => !(bool)rule.GetMethod("CanRemoveSettings").Invoke(Activator.CreateInstance(t, nonPublic: true), new[] { instance }));
            Assert.IsTrue(kept);
        }
    }
}
