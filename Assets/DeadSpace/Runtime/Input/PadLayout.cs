using System;

namespace DeadSpace.Input
{
    /// <summary>
    /// Accessibility's left-handed pad layouts, the usual set in shooters: the stick layouts (default, southpaw with
    /// the sticks swapped, legacy and legacy southpaw with their axes split between the sticks) and swapping the
    /// triggers and bumpers. A layout moves a binding from one physical control to its mirror; each swap undoes itself.
    /// </summary>
    public static class PadLayout
    {
        public const int Default = 0, Southpaw = 1, Legacy = 2, LegacySouthpaw = 3;

        public static readonly string[] Names = { "Default", "Southpaw", "Legacy", "Legacy southpaw" };

        private static readonly (string A, string B)[] Sticks =
        {
            ("<Gamepad>/leftStick", "<Gamepad>/rightStick"),
            ("<Gamepad>/leftStickPress", "<Gamepad>/rightStickPress"),
        };

        private static readonly (string A, string B)[] Triggers =
        {
            ("<Gamepad>/leftTrigger", "<Gamepad>/rightTrigger"),
            ("<Gamepad>/leftShoulder", "<Gamepad>/rightShoulder"),
        };

        /// <summary>
        /// Where <paramref name="path"/> goes under the layout. Southpaw swaps the sticks (clicks too, so the click of
        /// the stick you move with still runs); the legacy layouts mix the sticks' axes in code instead
        /// (GameInput.LegacySticks), and legacy southpaw swaps the clicks with them.
        /// </summary>
        public static string Map(string path, int stickLayout, bool swapTriggers)
        {
            if (string.IsNullOrEmpty(path)) return path;
            if (stickLayout == Southpaw) path = Swap(path, Sticks, wholeSticks: true);
            else if (stickLayout == LegacySouthpaw) path = Swap(path, Sticks, wholeSticks: false);
            if (swapTriggers) path = Swap(path, Triggers, wholeSticks: true);
            return path;
        }

        private static string Swap(string path, (string A, string B)[] pairs, bool wholeSticks)
        {
            foreach (var (a, b) in pairs)
            {
                // The legacy layouts keep the sticks' own bindings (the axes are mixed in code), only their clicks swap.
                if (!wholeSticks && !a.EndsWith("Press", StringComparison.Ordinal)) continue;
                if (Is(path, a)) return b + path.Substring(a.Length);
                if (Is(path, b)) return a + path.Substring(b.Length);
            }
            return path;
        }

        // The whole control or one of its parts ("<Gamepad>/leftStick/up"), not a longer name ("leftStickPress").
        private static bool Is(string path, string control) =>
            path.StartsWith(control, StringComparison.OrdinalIgnoreCase) &&
            (path.Length == control.Length || path[control.Length] == '/');
    }
}
