using System;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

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

        /// <summary>
        /// Ambient occlusion is chosen in the game too, and a build keeps only the shaders the saved renderer uses: saved
        /// switched off, or at other qualities than the options ask for, the option did nothing in every build.
        /// </summary>
        [Test]
        public void AmbientOcclusion_IsKeptInBuilds([Values(1, 2)] int level, [Values] bool phone)
        {
            const string path = "Assets/DeadSpace/Settings/Rendering/URP_Renderer.asset";
            var saved = AssetDatabase.LoadAllAssetsAtPath(path).OfType<ScreenSpaceAmbientOcclusion>()
                .Single(f => f.name == DeadSpace.App.PostEffects.PhoneOcclusion == phone);
            Assert.IsTrue(saved.isActive, "saved switched off");
            var used = UnityEngine.Object.Instantiate(saved);
            try
            {
                new DeadSpace.App.PostEffects { Occlusion = used, OnPhone = phone }.Apply(new DeadSpace.App.GameSettings { AmbientOcclusion = level });
                SerializedObject before = new(saved), after = new(used);
                foreach (var field in new[] { "AOMethod", "Source", "NormalSamples", "Samples", "AfterOpaque" })
                {
                    SerializedProperty a = before.FindProperty("m_Settings." + field), b = after.FindProperty("m_Settings." + field);
                    Assert.IsTrue(SerializedProperty.DataEquals(a, b), field);
                }
                Assert.AreEqual(phone, after.FindProperty("m_Settings.Downsample").boolValue, "half resolution on phones only");
            }
            finally { UnityEngine.Object.DestroyImmediate(used); }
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
