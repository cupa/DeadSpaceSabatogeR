using DeadSpace.Input;
using DeadSpace.UI.Hud;
using NUnit.Framework;

namespace DeadSpace.Tests
{
    public class LoadingTipTests
    {
        private static LoadingTips Tips() =>
            new(new TutorialPrompts((action, device) => device == ControlDevice.Gamepad ? "PAD_" + action : "KEY_" + action),
                id => "original " + id);

        [Test]
        public void TouchTips_AreReworded_WithTheDevicesControls()
        {
            var tips = Tips();
            Assert.That(tips.Text(16, ControlDevice.KeyboardMouse), Does.Contain("<b>KEY_Stasis</b>"));
            Assert.That(tips.Text(16, ControlDevice.Gamepad), Does.Contain("<b>PAD_Stasis</b>"));
            Assert.That(tips.Text(16, ControlDevice.Touch), Is.EqualTo("original LOADING_TIP_16"));
            // Device-neutral tips keep the original wording everywhere.
            Assert.That(tips.Text(1, ControlDevice.Gamepad), Is.EqualTo("original LOADING_TIP_01"));
            for (var n = 1; n <= LoadingTips.Count; n++)
            {
                var text = tips.Text(n, ControlDevice.KeyboardMouse);
                if (text == null) continue;
                Assert.That(text, Does.Not.Contain("tap").IgnoreCase.And.Not.Contain("tilt").IgnoreCase.And.Not.Contain("device").IgnoreCase
                    .Or.StartsWith("original"), $"tip {n}");
            }
        }

        [Test]
        public void TheQuickTurnTip_NamesItsButton_OffTouch()
        {
            var tips = Tips();
            Assert.That(tips.Text(12, ControlDevice.KeyboardMouse), Is.Not.Null);
            Assert.That(tips.Next(11, 1, ControlDevice.KeyboardMouse), Is.EqualTo(12));
            Assert.That(tips.Next(13, -1, ControlDevice.Gamepad), Is.EqualTo(12));
            Assert.That(tips.Next(11, 1, ControlDevice.Touch), Is.EqualTo(12));
            Assert.That(tips.Next(LoadingTips.Count, 1, ControlDevice.Gamepad), Is.EqualTo(1));
        }
    }
}
