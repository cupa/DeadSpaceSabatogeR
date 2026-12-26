using System.Linq;
using System.Reflection;
using DeadSpace.App;
using DeadSpace.Formats.M3g;
using DeadSpace.Gameplay.Level;
using DeadSpace.Import;
using NUnit.Framework;
using UnityEngine;

namespace DeadSpace.Tests
{
    public sealed class MenuBackdropTests
    {
        /// <summary>The store room's three moving textures: the hologram screens' sweep, the dust and the light's motes.</summary>
        [Test]
        public void MovingTextures_AreAnimatedTheRightWayUp()
        {
            var files = TestGameData.Files;
            using var assets = new GameAssets(files, Shader.Find("DeadSpace/Unlit"));
            var camera = new GameObject("Camera").AddComponent<UnityEngine.Camera>();
            MenuBackdrop backdrop = null;
            try
            {
                backdrop = MenuBackdrop.Build(assets, camera);
                Assert.That(backdrop, Is.Not.Null);
                Assert.That(backdrop.GetComponent<AmbientAnimations>().MaterialCount, Is.EqualTo(3));

                // The sweep's track runs from (0, 0) to (1, 1) in 2 s, and is added as it is: half a second in, a
                // quarter across and a quarter up.
                var screens = assets.Models.Get(MenuBackdrop.ModelFile).OfType<M3gAppearance>().Single(a => a.Name == "mat_holback4");
                var textures = backdrop.GetComponent<AmbientAnimations>();
                const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Instance;
                typeof(AmbientAnimations).GetField("_timeMs", hidden).SetValue(textures, 500f);
                typeof(AmbientAnimations).GetMethod("UpdateMaterials", hidden).Invoke(textures, null);
                var offset = assets.Materials.Get(screens, MenuBackdrop.ModelFile).GetTextureOffset("_BaseMap");
                Assert.That(offset.x, Is.EqualTo(0.25f).Within(0.01f));
                Assert.That(offset.y, Is.EqualTo(0.25f).Within(0.01f));
            }
            finally
            {
                if (backdrop != null) Object.DestroyImmediate(backdrop.gameObject);
                Object.DestroyImmediate(camera.gameObject);
            }
        }

        /// <summary>LayerMainMenu: 55 degrees over the screen's aspect, whatever its shape (a phone's 19.5:9 included).</summary>
        [TestCase(1.5f, 36.67f)]
        [TestCase(16f / 9f, 30.94f)]
        [TestCase(2340f / 1080f, 25.38f)]
        public void View_IsTheOriginals(float aspect, float degrees) =>
            Assert.That(MenuBackdrop.FieldOfView(aspect), Is.EqualTo(degrees).Within(0.01f));
    }
}
