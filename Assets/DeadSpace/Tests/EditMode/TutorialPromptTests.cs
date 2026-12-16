using DeadSpace.Input;
using DeadSpace.UI.Hud;
using NUnit.Framework;

namespace DeadSpace.Tests
{
    public class TutorialPromptTests
    {
        private static string FakeBinding(string action, ControlDevice device) =>
            device == ControlDevice.Gamepad ? action + "Pad" : action + "Key";

        [Test]
        public void KeyboardAndGamepad_GetTheirOwnBindings()
        {
            var prompts = new TutorialPrompts(FakeBinding);

            Assert.That(prompts.Text("TUTORIAL_SHOOT", ControlDevice.KeyboardMouse, "touch text"),
                Is.EqualTo("Hold <b>AimKey</b> to raise your weapon and aim at the power box. Press <b>FireKey</b> to fire."));
            Assert.That(prompts.Text("TUTORIAL_SHOOT", ControlDevice.Gamepad, "touch text"), Does.Contain("<b>AimPad</b>"));
            Assert.That(prompts.Text("TUTORIAL_LOOK", ControlDevice.KeyboardMouse, "touch text"), Is.EqualTo("Look around with the mouse."));
            Assert.That(prompts.Text("TUTORIAL_LOOK", ControlDevice.Gamepad, "touch text"), Does.Contain("LookRatePad"));
        }

        [Test]
        public void Touch_KeepsTheOriginalText_AndTheQuickTurnGetsItsButton()
        {
            var prompts = new TutorialPrompts(FakeBinding);

            Assert.That(prompts.Text("TUTORIAL_SHOOT", ControlDevice.Touch, "touch text"), Is.EqualTo("touch text"));
            Assert.That(prompts.Text("TUTORIAL_O2", ControlDevice.KeyboardMouse, "oxygen text"), Is.EqualTo("oxygen text"));
            Assert.That(prompts.Text("TUTORIAL_QUICKTURN", ControlDevice.KeyboardMouse, "double-tap"), Does.Contain("<b>QuickTurnKey</b>"));
            Assert.That(prompts.Text("TUTORIAL_SHAKE", ControlDevice.Gamepad, "shake"), Does.Contain("<b>JumpPad</b>"));
        }
    }
}
