using DeadSpace.Formats.Sbin;
using DeadSpace.Import;
using DeadSpace.World;
using NUnit.Framework;
using UnityEngine;

namespace DeadSpace.Tests
{
    public class SceneTransformTests
    {
        /// <summary>
        /// Scene files repeat each prefab part's transform as Euler angles. The same part's M3G node holds it
        /// as an axis-angle orientation, so every part checks the Euler conversion.
        /// </summary>
        [TestCase("maps/01_gov_01.scene.sb")]
        [TestCase("maps/02_mines_01.scene.sb")]
        public void SceneEulerAngles_MatchTheModelsOrientations(string sceneFile)
        {
            var files = TestGameData.Files;
            var models = new M3gAssetCache(files);
            var document = new SbinDocument(files.ReadAllBytes(sceneFile));
            var scene = document.Root["asset"].AsObject()["data"].AsObject();

            var checkedParts = 0;
            var worst = 0f;
            foreach (var actor in scene["actors"].AsArray())
                Check(actor.AsObject(), isPart: false);

            Assert.That(checkedParts, Is.GreaterThan(20));
            Assert.That(worst, Is.LessThan(0.5f), "largest difference in degrees");

            void Check(SbinObject actor, bool isPart)
            {
                if (isPart && TryGetRotation(actor, out var yaw, out var pitch, out var roll)
                    && AssetPaths.TrySplitModelPath(actor["prefab"].AsString(), out var model, out var path)
                    && !string.IsNullOrEmpty(path))
                {
                    var node = models.FindNode(model, path);
                    if (node != null && !node.GeneralTransform.HasValue && Mathf.Abs(node.OrientationAngle) > 0.01f)
                    {
                        var expected = CoordinateSystem.AngleAxis(node.OrientationAngle, node.OrientationAxis);
                        worst = Mathf.Max(worst, Quaternion.Angle(CoordinateSystem.Euler(yaw, pitch, roll), expected));
                        checkedParts++;
                    }
                }
                foreach (var child in actor["children"].AsArray())
                    Check(child.AsObject(), isPart: true);
            }
        }

        private static bool TryGetRotation(SbinObject actor, out float yaw, out float pitch, out float roll)
        {
            yaw = pitch = roll = 0f;
            foreach (var value in actor["components"].AsArray())
            {
                var component = value.AsObject();
                if (component.TypeName != "TransformComponent") continue;
                var rotation = component["LocalRotation"].AsObject();
                yaw = rotation["yaw"].AsFloat();
                pitch = rotation["pitch"].AsFloat();
                roll = rotation["roll"].AsFloat();
                return true;
            }
            return false;
        }
    }
}
