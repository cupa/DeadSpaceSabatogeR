using System;
using System.Collections.Generic;
using System.Text;
using DeadSpace.Input;

namespace DeadSpace.UI.Hud
{
    /// <summary>
    /// Tutorial texts for the device in use. The original texts describe touch gestures, so keyboard/mouse and
    /// gamepad get their own wording with the actual bindings filled in ("{Interact}" → "E", "A" or "Cross"),
    /// which also follows rebinding. Touch keeps the original text.
    /// </summary>
    public sealed class TutorialPrompts
    {
        // Placeholders are input action names, plus {Look} (mouse, or the look stick on a gamepad).
        private static readonly Dictionary<string, string> Templates = new(StringComparer.OrdinalIgnoreCase)
        {
            ["TUTORIAL_MOVE"] = "Move with {Move}. Hold {Run} to run.",
            ["TUTORIAL_LOOK"] = "Look around with {Look}.",
            ["TUTORIAL_SHOOT"] = "Hold {Aim} to raise your weapon and aim at the power box. Press {Fire} to fire.",
            ["TUTORIAL_SWIPE"] = "Get close to the Power Box and press {Interact} to cut it open with the Plasma Saw.",
            ["TUTORIAL_STOMP"] = "Get close to the stomp box and press {Stomp} to smash it open.",
            ["TUTORIAL_LOCATOR"] = "Press {Locator} to show the way to your objective.",
            ["TUTORIAL_QUICKTURN"] = "Press {QuickTurn} to turn round quickly.",
            ["TUTORIAL_TELEKINESIS"] = "Press {Kinesis} to lift an object with kinesis. Press {Fire} to launch it, or {Kinesis} to let go.",
            ["TUTORIAL_ROTATE"] = "While aiming, press {AltFire} to rotate the plasma beam 90 degrees.",
            ["TUTORIAL_STASIS"] = "While aiming, press {Stasis} to fire a stasis blast at the door.",
            ["TUTORIAL_BENCH"] = "Walk up to the Bench and press {Interact} to upgrade your RIG and weapons with Power Nodes.",
            ["TUTORIAL_STORE"] = "Walk up to the Store and press {Interact} to buy new suits, ammo and Power Nodes.",
            // The phone's zero-G jump was a shake while aiming; here its own key, aiming or not.
            ["TUTORIAL_SHAKE"] = "In zero gravity, point at a surface and press {Jump} to jump to it when the crosshair turns green.",
        };

        // A pad's own wording where it differs: the run is a click of the move stick (it stays on), not a held key.
        private static readonly Dictionary<string, string> GamepadTemplates = new(StringComparer.OrdinalIgnoreCase)
        {
            ["TUTORIAL_MOVE"] = "Move with {Move}. Press {Run} to run.",
        };

        // Tutorials whose original text doesn't depend on the device.
        private static readonly HashSet<string> DeviceNeutral = new(StringComparer.OrdinalIgnoreCase) { "TUTORIAL_O2", "TUTORIAL_NODE" };

        private readonly Func<string, ControlDevice, string> _binding;

        /// <param name="binding">The display text of an input action on a device (GameInput.BindingText).</param>
        public TutorialPrompts(Func<string, ControlDevice, string> binding) => _binding = binding;

        /// <summary>
        /// The hint text for <paramref name="tutorialId"/> on <paramref name="device"/>, or null when the hint
        /// doesn't apply there (a touch gesture with no PC equivalent).
        /// </summary>
        public string Text(string tutorialId, ControlDevice device, string originalText)
        {
            if (device == ControlDevice.Touch || DeviceNeutral.Contains(tutorialId)) return originalText;
            var id = tutorialId ?? string.Empty;
            if (device == ControlDevice.Gamepad && GamepadTemplates.TryGetValue(id, out var pad)) return Fill(pad, device);
            return Templates.TryGetValue(id, out var template) ? Fill(template, device) : null;
        }

        /// <summary>Fills a template's {Action} placeholders with the device's bindings (bold), e.g. "{Interact}" → "E".</summary>
        public string Fill(string template, ControlDevice device)
        {
            var text = new StringBuilder(template.Length + 32);
            var i = 0;
            while (i < template.Length)
            {
                var open = template.IndexOf('{', i);
                if (open < 0)
                {
                    text.Append(template, i, template.Length - i);
                    break;
                }
                var close = template.IndexOf('}', open);
                text.Append(template, i, open - i);
                text.Append(Key(template.Substring(open + 1, close - open - 1), device));
                i = close + 1;
            }
            return text.ToString();
        }

        private string Key(string action, ControlDevice device)
        {
            if (action == "Look")
            {
                if (device == ControlDevice.KeyboardMouse) return "the mouse";
                action = "LookRate";
            }
            var binding = _binding(action, device);
            return string.IsNullOrEmpty(binding) ? "(unbound)" : $"<b>{binding}</b>";
        }
    }
}
