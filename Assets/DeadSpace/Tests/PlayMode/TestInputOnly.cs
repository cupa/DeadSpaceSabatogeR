using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine.InputSystem;

namespace DeadSpace.Tests
{
    /// <summary>
    /// Keeps these tests to the input they make themselves. Controllers really plugged in are switched off meanwhile (one
    /// picked up would take over), and touches reach the game whichever window has the focus: the editor otherwise
    /// keeps them, but not a pad's input, from a Game view that isn't in front.
    /// </summary>
    [SetUpFixture]
    public class TestInputOnly
    {
        private readonly List<Gamepad> _aside = new();
        private InputSettings.EditorInputBehaviorInPlayMode _editor;
        private InputSettings.BackgroundBehavior _background;

        [OneTimeSetUp]
        public void Begin()
        {
            var settings = InputSystem.settings;
            _editor = settings.editorInputBehaviorInPlayMode;
            _background = settings.backgroundBehavior;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            foreach (var pad in Gamepad.all.Where(p => p.native && p.enabled).ToList())
            {
                InputSystem.DisableDevice(pad);
                _aside.Add(pad);
            }
        }

        [OneTimeTearDown]
        public void End()
        {
            InputSystem.settings.editorInputBehaviorInPlayMode = _editor;
            InputSystem.settings.backgroundBehavior = _background;
            foreach (var pad in _aside)
                if (pad.added) InputSystem.EnableDevice(pad);
            _aside.Clear();
        }
    }
}
