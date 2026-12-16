using UnityEngine;

namespace DeadSpace.Input
{
    /// <summary>
    /// What the touch controls ask of the game this frame, in the same terms as the other devices (move, aim, fire,
    /// reload...). <see cref="TouchControls"/> fills it early each frame; <see cref="GameInput"/> folds it into its
    /// properties, so gameplay reads touch exactly as it reads keys and pads.
    /// </summary>
    public sealed class TouchIntents
    {
        public Vector2 Move;
        public bool Running;
        /// <summary>How far to turn this frame, in degrees (right, up).</summary>
        public Vector2 LookDegrees;
        /// <summary>The weapon is up: raised by a tap, lowered after a while without one (Tweaks 0x1bc).</summary>
        public bool Aiming;
        public bool FirePressed, FireHeld;
        public bool AltFirePressed, ReloadPressed, StasisPressed, KinesisPressed;
        public bool StompPressed, InteractPressed, LocatorPressed, JumpPressed, QuickTurnPressed;
        /// <summary>A weapon picked on the RIG (0 plasma cutter .. 4 pulse rifle), or -1.</summary>
        public int WeaponSlot = -1;

        /// <summary>The one-frame presses go; held things (move, aim, a held fire) stay as the controls set them.</summary>
        public void ClearPresses()
        {
            LookDegrees = Vector2.zero;
            FirePressed = AltFirePressed = ReloadPressed = StasisPressed = KinesisPressed = false;
            StompPressed = InteractPressed = LocatorPressed = JumpPressed = QuickTurnPressed = false;
            WeaponSlot = -1;
        }

        /// <summary>Everything let go (the controls were switched off).</summary>
        public void Clear()
        {
            ClearPresses();
            Move = Vector2.zero;
            Running = Aiming = FireHeld = false;
        }
    }
}
