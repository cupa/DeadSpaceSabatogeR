using System.Collections.Generic;
using DeadSpace.Input;
using DeadSpace.UI.Screens;

namespace DeadSpace.App
{
    /// <summary>
    /// The options' Controls pages (the PC's own; the phone had touch only): one row per rebindable control, showing
    /// its keyboard/mouse control and its gamepad control ("E  |  A"). Either arrow, or Enter / A on the row, listens
    /// for a new control on the device being played with (a key or mouse button, or a gamepad button); Escape
    /// cancels. A last button puts every control back (after asking). Changes are kept at once (not undone by the
    /// options' Back).
    /// </summary>
    public static class ControlChoices
    {
        private const string Listening = "Press a key...";
        private const string ListeningPad = "Press a button...";

        /// <summary>Goes up whenever the bindings change, so an open options screen redraws.</summary>
        public static int Version { get; private set; }

        private static GameInput _subscribed;

        public static IEnumerable<OptionChoice> Build(GameInput input)
        {
            if (input == null) yield break;
            if (_subscribed != input)
            {
                if (_subscribed != null)
                {
                    _subscribed.BindingsChanged -= Bump;
                    _subscribed.DeviceChanged -= BumpDevice;
                }
                input.BindingsChanged += Bump;
                // The pad column names the buttons of the pad last used (A or Cross).
                input.DeviceChanged += BumpDevice;
                _subscribed = input;
            }
            foreach (var slot in input.RebindSlots)
            {
                var row = slot;
                yield return new OptionChoice(row.Label, () => Text(input, row), _ =>
                    input.Rebind(row, input.CurrentDevice == ControlDevice.Gamepad ? ControlDevice.Gamepad : ControlDevice.KeyboardMouse))
                {
                    Category = OptionCategory.Controls,
                    SubmitSteps = true,
                };
            }
            // "Reset all" fits the button; the question says what it resets.
            yield return new OptionChoice("Reset controls", () => "Reset all", _ => input.ResetBindings())
            {
                Category = OptionCategory.Controls,
                IsButton = true,
                ButtonIcon = "RESET",
                ConfirmKey = "RESET_CONTROLS_CONFIRM",
            };
        }

        private static void Bump() => Version++;
        private static void BumpDevice(ControlDevice _) => Version++;

        private static string Text(GameInput input, RebindSlot slot)
        {
            if (input.RebindingSlot == slot)
                return input.RebindingDevice == ControlDevice.Gamepad ? ListeningPad : Listening;
            return $"{input.SlotText(slot, ControlDevice.KeyboardMouse)}  |  {input.SlotText(slot, ControlDevice.Gamepad)}";
        }
    }
}
