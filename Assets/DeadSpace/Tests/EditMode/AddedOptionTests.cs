using System.Linq;
using DeadSpace.App;
using DeadSpace.Input;
using DeadSpace.UI;
using NUnit.Framework;
using UnityEngine;

namespace DeadSpace.Tests
{
    /// <summary>The port's gyro aiming, vibration, reflections and 16x filtering options.</summary>
    public sealed class AddedOptionTests
    {
        [Test]
        public void GyroTurnsAboutTheVerticalHoweverItIsHeld([Values(0f, 30f, 60f, 90f)] float leanBack)
        {
            // Held upright at 0, flat on its back at 90; turned right (clockwise from above) at 90 degrees a second.
            var up = Quaternion.AngleAxis(leanBack, Vector3.right) * Vector3.up;
            var turn = GyroAim.Turn(up * -90f, up, 0.1f);
            Assert.That(turn.x, Is.EqualTo(9f).Within(0.01f));
            Assert.That(turn.y, Is.EqualTo(0f).Within(0.01f));
            // Its top tipped towards the player: the view goes up.
            Assert.That(GyroAim.Turn(Vector3.right * 90f, up, 0.1f).y, Is.EqualTo(9f).Within(0.01f));
        }

        [Test]
        public void GyroHoldsStillAgainstNoise() =>
            Assert.That(GyroAim.Turn(new Vector3(0f, 0.15f, 0f), Vector3.up, 1f).magnitude, Is.LessThan(0.02f));

        [Test]
        public void VibrationShakesOnlyWhenChosen_AndTheStrongerWins()
        {
            var was = Rumble.Enabled;
            try
            {
                Rumble.Stop();
                Rumble.Enabled = false;
                Rumble.Pulse(1f, 1f, 1f);
                Assert.That(Rumble.Low + Rumble.High, Is.Zero);
                Rumble.Enabled = true;
                Rumble.Pulse(0.8f, 0.2f, 1f);
                Rumble.Pulse(0.3f, 0.5f, 0.1f);
                Assert.That((Rumble.Low, Rumble.High), Is.EqualTo((0.8f, 0.5f)));
            }
            finally
            {
                Rumble.Stop();
                Rumble.Enabled = was;
            }
        }

        [Test]
        public void TheyStartAsTheOriginalIs()
        {
            var settings = new GameSettings();
            Assert.That(settings.GyroAiming, Is.Zero);
            Assert.That(settings.Vibration, Is.False);
            Assert.That(settings.Reflections, Is.True);
            Assert.That(settings.FullAnisotropic, Is.False);
        }

        [Test]
        public void TheirNamesAreInEveryLanguage([Values("Gyro aiming", "Vibration", "Reflections", "Anisotropic filtering")] string name)
        {
            var was = PortText.Locale;
            try
            {
                var column = new[] { "es-es", "ja-jp", "ko-kr", "zh-cn", "it-it" };
                foreach (var locale in column)
                {
                    PortText.Locale = locale;
                    Assert.That(PortText.T(name), Is.Not.EqualTo(name), locale);
                }
            }
            finally { PortText.Locale = was; }
        }

        [Test]
        public void ReflectionsOff_LeavesOnlyTheSurface()
        {
            var shader = Shader.Find("DeadSpace/Unlit");
            var material = new Material(shader);
            var cube = new Cubemap(4, TextureFormat.RGBA32, false);
            foreach (CubemapFace face in System.Enum.GetValues(typeof(CubemapFace)))
                if (face != CubemapFace.Unknown) cube.SetPixels(Enumerable.Repeat(Color.white, 16).ToArray(), face);
            cube.Apply();
            var black = new Texture2D(1, 1);
            black.SetPixel(0, 0, Color.black);
            black.Apply();
            material.SetTexture("_BaseMap", black);
            material.SetTexture("_SpecMap", Texture2D.whiteTexture);
            material.SetTexture("_ReflectCube", cube);
            material.SetFloat("_SpecStrength", 1f);
            material.SetFloat("_FogAmount", 0f);
            material.EnableKeyword("_SPECCUBE_ON");
            var off = Shader.PropertyToID("_DeadSpaceNoReflections");
            var was = Shader.GetGlobalFloat(off);
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            var eye = new GameObject("Eye").AddComponent<Camera>();
            var target = new RenderTexture(8, 8, 16);
            // The editor draws nothing with a shader variant it is still compiling.
            var compiles = UnityEditor.ShaderUtil.allowAsyncCompilation;
            UnityEditor.ShaderUtil.allowAsyncCompilation = false;
            try
            {
                var mesh = quad.GetComponent<MeshFilter>().sharedMesh = Object.Instantiate(quad.GetComponent<MeshFilter>().sharedMesh);
                mesh.colors32 = Enumerable.Repeat(new Color32(255, 255, 255, 255), mesh.vertexCount).ToArray();
                quad.transform.position = new Vector3(5000f, 0f, 1f);
                quad.GetComponent<MeshRenderer>().sharedMaterial = material;
                eye.transform.position = new Vector3(5000f, 0f, 0f);
                eye.clearFlags = CameraClearFlags.SolidColor;
                eye.backgroundColor = Color.black;
                eye.targetTexture = target;
                float Seen(float none)
                {
                    Shader.SetGlobalFloat(off, none);
                    eye.Render();
                    RenderTexture.active = target;
                    var read = new Texture2D(8, 8);
                    read.ReadPixels(new Rect(0, 0, 8, 8), 0, 0);
                    RenderTexture.active = null;
                    var light = read.GetPixel(4, 4).grayscale;
                    Object.DestroyImmediate(read);
                    return light;
                }
                // The first picture after the scripts reload can come out empty.
                Seen(0f);
                Assert.That(Seen(0f), Is.GreaterThan(0.5f), "it shines");
                Assert.That(Seen(1f), Is.LessThan(0.05f), "and doesn't");
            }
            finally
            {
                UnityEditor.ShaderUtil.allowAsyncCompilation = compiles;
                Shader.SetGlobalFloat(off, was);
                Object.DestroyImmediate(quad);
                Object.DestroyImmediate(eye.gameObject);
                target.Release();
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(material);
                Object.DestroyImmediate(cube);
                Object.DestroyImmediate(black);
            }
        }
    }
}
