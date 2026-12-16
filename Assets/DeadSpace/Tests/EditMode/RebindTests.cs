using System.Linq;
using DeadSpace.Input;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.InputSystem;

namespace DeadSpace.Tests
{
    public class RebindTests
    {
        private const string ControlsPath = "Assets/DeadSpace/Settings/Input/DeadSpaceControls.inputactions";

        private InputActionAsset _asset;
        private GameInput _input;

        [SetUp]
        public void SetUp()
        {
            // A copy, so overrides made here never touch the project's asset.
            _asset = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<InputActionAsset>(ControlsPath));
            _asset.RemoveAllBindingOverrides();
            // Button names, whether or not a play session left the icons installed.
            _input = new GameInput(_asset) { UsePadIcons = false };
            _asset.RemoveAllBindingOverrides();
        }

        [TearDown]
        public void TearDown()
        {
            _input.Dispose();
            UnityEngine.Object.DestroyImmediate(_asset);
        }

        [Test]
        public void Slots_CoverTheControls_WithTheDefaultKeys()
        {
            var slots = _input.RebindSlots;
            Assert.That(slots.Count, Is.EqualTo(25));
            Assert.That(slots.All(s => s.KeyboardBinding >= 0), Is.True, "every slot has a keyboard/mouse binding");
            var use = slots.First(s => s.Action == "Interact");
            Assert.That(_input.SlotText(use, ControlDevice.KeyboardMouse), Is.EqualTo("E"));
            Assert.That(_input.SlotText(slots.First(s => s.Label == "Move forward"), ControlDevice.KeyboardMouse), Is.EqualTo("W"));
            Assert.That(_input.SlotText(slots.First(s => s.Label == "Move forward"), ControlDevice.Gamepad), Is.EqualTo("Left stick"));
            Assert.That(GameInput.CanRebind(slots.First(s => s.Action == "Weapon1"), ControlDevice.Gamepad), Is.False);
            Assert.That(GameInput.CanRebind(slots.First(s => s.Action == "Fire"), ControlDevice.Gamepad), Is.True);
            var turn = slots.First(s => s.Action == "QuickTurn");
            Assert.That(_input.SlotText(turn, ControlDevice.KeyboardMouse), Is.EqualTo("Q"));
            Assert.That(_input.SlotText(turn, ControlDevice.Gamepad), Does.Contain("D-pad").IgnoreCase.Or.Contain("Down"));
        }

        [Test]
        public void PadPrompts_NameTheButtons_OfTheLastPadUsed()
        {
            // Dead Space (2023)'s layout, with run on the left bumper as well as the stick.
            Assert.That(GameInput.PadName("<Gamepad>/buttonEast", GamepadStyle.Xbox), Is.EqualTo("B"));
            Assert.That(GameInput.PadName("<Gamepad>/buttonEast", GamepadStyle.PlayStation), Is.EqualTo("Circle"));
            Assert.That(GameInput.PadName("<Gamepad>/leftShoulder", GamepadStyle.PlayStation), Is.EqualTo("L1"));
            Assert.That(GameInput.PadName("<Gamepad>/rightTrigger", GamepadStyle.Xbox), Is.EqualTo("RT"));
            Assert.That(_input.AllBindingTexts("Run", ControlDevice.Gamepad), Is.EqualTo("LB / LS"));
            Assert.That(_input.BindingText("Kinesis", ControlDevice.Gamepad), Is.EqualTo("B"));
            Assert.That(_input.BindingText("Stasis", ControlDevice.Gamepad), Is.EqualTo("Y"));
            Assert.That(_input.BindingText("Stomp", ControlDevice.Gamepad), Is.EqualTo("RT"));
        }

        [Test]
        public void SlotText_FollowsAnOverride_AndPrompts()
        {
            var use = _input.RebindSlots.First(s => s.Action == "Interact");
            _asset.FindAction("Gameplay/Interact").ApplyBindingOverride(use.KeyboardBinding, "<Keyboard>/g");
            Assert.That(_input.SlotText(use, ControlDevice.KeyboardMouse), Is.EqualTo("G"));
            Assert.That(_input.BindingText("Interact", ControlDevice.KeyboardMouse), Is.EqualTo("G"));
        }
    }
}
