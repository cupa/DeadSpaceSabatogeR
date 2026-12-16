using DeadSpace.Gameplay.Level;
using UnityEngine;

namespace DeadSpace.Gameplay.Encounters
{
    /// <summary>
    /// The scene lighting of a quarantine (ScriptQuarantine::setLights), as a sequence of world tints: the lights
    /// go down to dark, hold, turn alarm red, then pulse between two reds until the quarantine lifts; lifting runs
    /// the sequence back to normal and clears the tint. Colours and timings are the game's tuning values
    /// (0xe18-0xe34 for a quarantine, 0xe38-0xe54 for the strobe variant).
    /// </summary>
    public sealed class QuarantineLighting
    {
        private readonly float _fadeDown, _hold, _toRed, _pulse;
        private readonly Color _normal, _dark, _red, _deepRed;

        private int _step = -1;
        private float _time;

        public bool IsActive => _step >= 0;

        public QuarantineLighting(bool strobe)
        {
            if (strobe)
            {
                // Flickering greys instead of red (0xe38-0xe54): it pulses between near-black and pale grey, so most
                // of the time a corridor's far end is lost in the dark. 0xe50 is set in the Tweaks constructor to
                // 0xe4c's colour minus 0x202020: #404040 - #202020 = #202020.
                _fadeDown = 0.1f; _hold = 0f; _toRed = 0.1f; _pulse = 0.2f;
                _normal = Color.white;
                _dark = Argb(0xff404040);
                _red = Argb(0xff202020);
                _deepRed = Argb(0xffd0d0d0);
            }
            else
            {
                _fadeDown = 0.75f; _hold = 1f; _toRed = 1.5f; _pulse = 0.5f;
                _normal = Color.white;
                _dark = Argb(0xff404040);
                _red = Argb(0xffe64632);
                _deepRed = Argb(0xff963622);
            }
        }

        /// <summary>Lights down, then the alarm.</summary>
        public void Start() => Go(0);

        /// <summary>Back to normal lighting.</summary>
        public void LightsUp()
        {
            if (_step >= 0 && _step < 4) Go(4);
        }

        public void Update(float dt)
        {
            if (_step < 0) return;
            _time += dt;
            switch (_step)
            {
                case 0: Blend(_normal, _dark, _fadeDown, next: 1); break;
                case 1: Blend(_dark, _dark, _hold, next: 2); break;
                case 2: Blend(_dark, _red, _toRed, next: 3); break;
                case 3:
                    // Ping-pong between the two reds for as long as the quarantine lasts.
                    WorldTint.Set(Color.Lerp(_red, _deepRed, Mathf.PingPong(_time / Mathf.Max(0.01f, _pulse), 1f)));
                    break;
                case 4: Blend(_red, _dark, _toRed, next: 5); break;
                case 5: Blend(_dark, _dark, _hold, next: 6); break;
                case 6: Blend(_dark, _normal, _fadeDown, next: 7); break;
                default:
                    WorldTint.Clear();
                    _step = -1;
                    break;
            }
        }

        private void Blend(Color from, Color to, float seconds, int next)
        {
            var t = seconds > 0f ? Mathf.Clamp01(_time / seconds) : 1f;
            WorldTint.Set(Color.Lerp(from, to, t));
            if (t >= 1f) Go(next);
        }

        private void Go(int step)
        {
            _step = step;
            _time = 0f;
        }

        private static Color Argb(uint argb) => new Color32((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, 255);
    }
}
