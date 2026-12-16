using System;
using System.Collections.Generic;
using DeadSpace.Input;

namespace DeadSpace.UI.Hud
{
    /// <summary>
    /// The loading screen's hints (LOADING_TIP_01 to _34, LoadingTips) for the device in use. Many of the originals
    /// describe the phone's touch controls ("tilt the device", "tap the GRIP icon"); on keyboard / mouse and gamepad
    /// those are reworded for this port's controls with the actual bindings filled in (<see cref="TutorialPrompts"/>),
    /// and the few with no equivalent here are skipped. Touch keeps the original text.
    /// </summary>
    public sealed class LoadingTips
    {
        public const int Count = 34;
        public const string SwipeHintId = "SWIPE_HINT";
        public const string TapToContinueId = "TAP_TO_CONTINUE";

        // Tips whose original wording is about touch: a template for keyboard / mouse and gamepad, or null to skip.

        private static readonly Dictionary<int, string> Reworded = new()
        {
            [2] = "While aiming, press {AltFire} to use your weapon's secondary fire. Some enemies are easier to kill with secondary fire modes. Experiment!",
            [3] = "Let go of {Aim} to quickly lower your weapon.",
            [6] = "Press {Interact} rapidly to tear off Swarm that attach to you.",
            [7] = "Press {Kinesis} to lift an object with kinesis. Aim and press {Fire} to launch it.",
            [8] = "Press {Locator} to show the way to your objective.",
            [9] = "The Ripper's blade follows your aim: sweep it through Necromorphs' limbs.",
            // The phone's double-tap quick turn, on its own button here.
            [12] = "Press {QuickTurn} to turn round quickly.",
            [13] = "Press {Reload} to reload your weapon.",
            [14] = "The Corer's secondary fire beam follows your aim: hold it on your target.",
            [15] = "While aiming the Ripper, press {AltFire} to throw a powerful high velocity saw blade.",
            [16] = "While aiming, press {Stasis} to fire a stasis blast. Stasis slows down enemies dramatically for a short period of time.",
            [17] = "Press {NextWeapon} or {PreviousWeapon} to change weapons.",
            [18] = "In zero gravity, point at a surface and press {Jump} to jump to it when the crosshair turns green.",
        };

        private readonly TutorialPrompts _prompts;
        private readonly Func<string, string> _localize;

        public LoadingTips(TutorialPrompts prompts, Func<string, string> localize)
        {
            _prompts = prompts;
            _localize = localize;
        }

        public static string Id(int number) => $"LOADING_TIP_{number:00}";

        /// <summary>Tip <paramref name="number"/> (1-34) on <paramref name="device"/>, or null if it doesn't apply there.</summary>
        public string Text(int number, ControlDevice device)
        {
            if (number < 1 || number > Count) return null;
            if (device != ControlDevice.Touch && Reworded.TryGetValue(number, out var template))
                return template == null ? null : _prompts.Fill(template, device);
            var text = _localize(Id(number));
            return string.IsNullOrEmpty(text) || text == Id(number) ? null : text;
        }

        /// <summary>The next tip that applies on the device, <paramref name="step"/> (+1 / -1) from <paramref name="from"/>.</summary>
        public int Next(int from, int step, ControlDevice device)
        {
            var number = from;
            for (var i = 0; i < Count; i++)
            {
                number = (number - 1 + step + Count) % Count + 1;
                if (Text(number, device) != null) return number;
            }
            return from;
        }
    }
}
