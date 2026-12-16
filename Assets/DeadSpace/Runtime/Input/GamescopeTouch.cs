using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace DeadSpace.Input
{
    /// <summary>
    /// Real touches in the Steam Deck's Game Mode. Gamescope turns the touchscreen into mouse clicks unless its touch
    /// mode is "passthrough": it reads that mode from the STEAM_TOUCH_CLICK_MODE property on the X root window
    /// (gamescope's steamcompmgr, TouchClickModes: Hover 0, Left 1, Right 2, Middle 3, Passthrough 4, Disabled 5,
    /// Trackpad 6), which Steam sets for the game in focus from its controller layout ("Touchscreen Native
    /// Support" sets passthrough). While touch controls are on, the game sets passthrough itself, again every couple of
    /// seconds in case Steam puts its own back, and restores the mode it found when touch goes off or the game quits.
    /// Only on the Linux build under gamescope; elsewhere it does nothing.
    /// </summary>
    public static class GamescopeTouch
    {
        private const string Atom = "STEAM_TOUCH_CLICK_MODE";
        private const long Passthrough = 4;
        private const float ReassertSeconds = 1f;

        private static bool _checked, _available, _applied;
        private static IntPtr _display;
        private static IntPtr _root, _atom;
        private static long? _found;
        private static float _nextAssert;

        /// <summary>Whether the game runs under gamescope (Game Mode).</summary>
        public static bool UnderGamescope =>
            !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GAMESCOPE_WAYLAND_DISPLAY")) ||
            string.Equals(Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP"), "gamescope", StringComparison.OrdinalIgnoreCase);

        /// <summary>Every frame: <paramref name="wanted"/> is whether touch controls are on.</summary>
        public static void Tick(bool wanted)
        {
#if UNITY_STANDALONE_LINUX && !UNITY_EDITOR
            if (!_checked) Open();
            if (!_available) return;
            if (!wanted)
            {
                if (_applied) Restore();
                return;
            }
            if (_applied && Time.unscaledTime < _nextAssert) return;
            _nextAssert = Time.unscaledTime + ReassertSeconds;
            var now = Read();
            if (!_applied)
            {
                _found = now;
                Debug.Log($"[GamescopeTouch] Touch mode was {(now?.ToString() ?? "unset")}; setting passthrough for real touches");
                if (!_quitHooked)
                {
                    _quitHooked = true;
                    Application.quitting += Restore;
                }
            }
            else if (now != Passthrough) Debug.Log($"[GamescopeTouch] Touch mode changed to {now}; setting passthrough again");
            // Written every time, not only when ours changed: gamescope keeps one touch mode, taken from whichever
            // root window last changed it, so Steam writing its own (on its own X server) took it back while ours
            // still read passthrough. Each write is a fresh change, and wins it back within a second.
            Write(Passthrough);
            _applied = true;
#endif
        }

        private static bool _quitHooked;

        /// <summary>Puts back the touch mode found before the game set passthrough.</summary>
        public static void Restore()
        {
#if UNITY_STANDALONE_LINUX && !UNITY_EDITOR
            if (!_available || !_applied) return;
            _applied = false;
            if (_found.HasValue) Write(_found.Value);
            else XDeleteProperty(_display, _root, _atom);
            XFlush(_display);
            Debug.Log($"[GamescopeTouch] Touch mode restored to {(_found?.ToString() ?? "unset")}");
#endif
        }

#if UNITY_STANDALONE_LINUX && !UNITY_EDITOR
        private static void Open()
        {
            _checked = true;
            if (!UnderGamescope) return;
            try
            {
                _display = XOpenDisplay(IntPtr.Zero);
                if (_display == IntPtr.Zero)
                {
                    Debug.Log("[GamescopeTouch] No X display");
                    return;
                }
                _root = XDefaultRootWindow(_display);
                _atom = XInternAtom(_display, Atom, false);
                _available = _root != IntPtr.Zero && _atom != IntPtr.Zero;
            }
            catch (Exception e)
            {
                Debug.Log("[GamescopeTouch] libX11 unavailable: " + e.Message);
            }
        }

        private static long? Read()
        {
            if (XGetWindowProperty(_display, _root, _atom, 0, 1, false, (IntPtr)XaCardinal, out _, out var format, out var items,
                    out _, out var data) != 0 || data == IntPtr.Zero)
                return null;
            try
            {
                if (format != 32 || items == 0) return null;
                return Marshal.ReadInt64(data) & 0xffffffffL; // format 32 items come as C longs
            }
            finally
            {
                XFree(data);
            }
        }

        private static void Write(long value)
        {
            var data = Marshal.AllocHGlobal(8);
            try
            {
                Marshal.WriteInt64(data, value);
                XChangeProperty(_display, _root, _atom, (IntPtr)XaCardinal, 32, PropModeReplace, data, 1);
                XFlush(_display);
            }
            finally
            {
                Marshal.FreeHGlobal(data);
            }
        }

        private const int XaCardinal = 6;
        private const int PropModeReplace = 0;
        private const string X11 = "libX11.so.6";

        [DllImport(X11)] private static extern IntPtr XOpenDisplay(IntPtr name);
        [DllImport(X11)] private static extern IntPtr XDefaultRootWindow(IntPtr display);
        [DllImport(X11)] private static extern IntPtr XInternAtom(IntPtr display, string name, bool onlyIfExists);
        [DllImport(X11)] private static extern int XChangeProperty(IntPtr display, IntPtr window, IntPtr property, IntPtr type,
            int format, int mode, IntPtr data, int elements);
        [DllImport(X11)] private static extern int XDeleteProperty(IntPtr display, IntPtr window, IntPtr property);
        [DllImport(X11)] private static extern int XGetWindowProperty(IntPtr display, IntPtr window, IntPtr property, long offset,
            long length, bool delete, IntPtr reqType, out IntPtr actualType, out int actualFormat, out ulong items,
            out ulong bytesAfter, out IntPtr data);
        [DllImport(X11)] private static extern int XFree(IntPtr data);
        [DllImport(X11)] private static extern int XFlush(IntPtr display);
#endif
    }
}
