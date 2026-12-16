using System.Linq;
using DeadSpace.Input;
using NUnit.Framework;

namespace DeadSpace.Tests
{
    public class PadIconTests
    {
        private static readonly string[] Controls =
        {
            "buttonSouth", "buttonEast", "buttonWest", "buttonNorth", "leftShoulder", "rightShoulder", "leftTrigger",
            "rightTrigger", "leftStickPress", "rightStickPress", "start", "select", "dpad/up", "dpad/down", "dpad/left",
            "dpad/right", "leftStick", "rightStick",
        };

        [Test]
        public void EveryPadControl_HasAnIcon_InTheSheet_ForBothPads()
        {
            var asset = PadIcons.Build();
            try
            {
                Assert.That(asset, Is.Not.Null);
                Assert.That(asset.spriteSheet, Is.Not.Null);
                foreach (var style in new[] { GamepadStyle.Xbox, GamepadStyle.PlayStation })
                foreach (var control in Controls)
                {
                    var icon = GameInput.PadIcon("<Gamepad>/" + control, style);
                    Assert.That(icon, Is.Not.Null, control);
                    Assert.That(asset.GetSpriteIndexFromName(icon), Is.GreaterThanOrEqualTo(0), icon);
                }
                Assert.That(GameInput.PadIcon("<Gamepad>/buttonSouth", GamepadStyle.PlayStation), Is.EqualTo("ps_cross"));
                Assert.That(GameInput.PadIcon("<Gamepad>/leftShoulder", GamepadStyle.Xbox), Is.EqualTo("pad_lb"));
                Assert.That(PadIcons.Names.Count(), Is.EqualTo(asset.spriteCharacterTable.Count));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(asset.material);
                UnityEngine.Object.DestroyImmediate(asset.spriteSheet);
                UnityEngine.Object.DestroyImmediate(asset);
            }
        }

        [Test]
        public void Upper_LeavesIconTags_AsTheyAre()
        {
            var text = "Press " + PadIcons.Tag("ps_cross") + " to use";
            Assert.That(PadIcons.Upper(text), Is.EqualTo("PRESS " + PadIcons.Tag("ps_cross") + " TO USE"));
            Assert.That(PadIcons.Upper("Esc"), Is.EqualTo("ESC"));
        }
    }
}
