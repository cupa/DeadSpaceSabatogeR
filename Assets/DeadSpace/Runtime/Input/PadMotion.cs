using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.HID;
using UnityEngine.InputSystem.LowLevel;

namespace DeadSpace.Input
{
    /// <summary>
    /// The motion sensors of PlayStation (DualSense, DualSense Edge, DualShock 4) and Switch Pro controllers, for gyro
    /// aiming (<see cref="GyroAim"/>). Unity has no controls for them, but on Windows and Mac its events carry the pad's
    /// whole report: the pad's class writes its own state over the first bytes only, and the sensors come after those.
    /// On Linux Unity gets no reports, so they are read from /dev/hidraw, as <see cref="DeckMotion"/> does.
    /// <para>
    /// Frame: x to the right, y up out of the pad's face, z towards the player; turns are counterclockwise about each.
    /// </para>
    /// </summary>
    public static class PadMotion
    {
        public enum Kind { None, DualSense, DualShock4, SwitchPro }

        private const int StaleMilliseconds = 500;
        private const float SonyCountsPerDegree = 16f, SonyCountsPerG = 8192f;
        private const float SwitchCountsPerDegree = 14.2842f, SwitchCountsPerG = 4096f;
        private const int MotionBytes = 12;

        /// <summary>One pad's latest reading, and what its gyro reads at rest.</summary>
        public sealed class Reading
        {
            // Lying or held this still for this long, what the gyro reads is its own error.
            private const float StillSpread = 0.6f, StillMost = 4f, StillSeconds = 1f;

            public readonly Kind Kind;
            private readonly byte[] _last = new byte[MotionBytes];
            private Vector3 _rate, _up, _rest, _low, _high, _sum;
            private int _count, _tick;
            private double _since;
            private bool _read;

            public Reading(Kind kind) => Kind = kind;

            /// <summary>Takes a report in; false if it has no live sensor data in it.</summary>
            public bool Take(byte[] report, int length, double now)
            {
                if (!TryParse(Kind, report, length, out var rate, out var up)) return false;
                var at = MotionOffset(Kind, length);
                lock (_last)
                {
                    // A live sensor never reads the same twice; the padding of a report without one does.
                    var same = true;
                    for (var i = 0; i < MotionBytes; i++)
                    {
                        same &= _last[i] == report[at + i];
                        _last[i] = report[at + i];
                    }
                    if (same) return false;
                    Rest(rate, now);
                    _rate = rate - _rest;
                    _up = up;
                    _tick = Environment.TickCount;
                    _read = true;
                    return true;
                }
            }

            private void Rest(Vector3 rate, double now)
            {
                if (_count > 0)
                {
                    _low = Vector3.Min(_low, rate);
                    _high = Vector3.Max(_high, rate);
                }
                else
                {
                    _low = _high = rate;
                    _sum = Vector3.zero;
                    _since = now;
                }
                _sum += rate;
                _count++;
                var spread = _high - _low;
                if (Mathf.Max(spread.x, spread.y, spread.z) > StillSpread) _count = 0;
                else if (now - _since >= StillSeconds)
                {
                    var mean = _sum / _count;
                    if (mean.magnitude < StillMost) _rest = mean;
                    _count = 0;
                }
            }

            public bool TryGet(out Vector3 rate, out Vector3 up)
            {
                lock (_last)
                {
                    rate = _rate;
                    up = _up;
                    return _read && unchecked(Environment.TickCount - _tick) <= StaleMilliseconds;
                }
            }
        }

        /// <summary>Which pad with a motion sensor this is, by its USB ids.</summary>
        public static Kind KindOf(int vendor, int product) => (vendor, product) switch
        {
            (0x054C, 0x0CE6) or (0x054C, 0x0DF2) => Kind.DualSense,
            (0x054C, 0x05C4) or (0x054C, 0x09CC) => Kind.DualShock4,
            (0x057E, 0x2009) => Kind.SwitchPro,
            _ => Kind.None,
        };

        // Sony's Bluetooth reports have a longer header than the 64-byte USB ones.
        private static int MotionOffset(Kind kind, int length) => kind switch
        {
            Kind.DualSense => length > 64 ? 17 : 16,
            Kind.DualShock4 => length > 64 ? 15 : 13,
            _ => 13,
        };

        /// <summary>A report's gyro (degrees a second) and accelerometer (g: at rest, the way up) in the pad's frame.</summary>
        public static bool TryParse(Kind kind, byte[] report, int length, out Vector3 rate, out Vector3 up)
        {
            rate = up = default;
            var at = MotionOffset(kind, length);
            if (kind == Kind.None || report == null || length < at + MotionBytes) return false;
            var first = new Vector3(Short(report, at), Short(report, at + 2), Short(report, at + 4));
            var second = new Vector3(Short(report, at + 6), Short(report, at + 8), Short(report, at + 10));
            if (kind == Kind.SwitchPro)
            {
                // The accelerometer first, and its x towards the player's far side, y to the left, z up.
                up = new Vector3(-first.y, first.z, -first.x) / SwitchCountsPerG;
                rate = new Vector3(-second.y, second.z, -second.x) / SwitchCountsPerDegree;
            }
            else
            {
                rate = first / SonyCountsPerDegree;
                up = second / SonyCountsPerG;
            }
            return up != Vector3.zero;
        }

        private static short Short(byte[] report, int at) => (short)(report[at] | report[at + 1] << 8);

        // ---- the pads there are ----

        private static readonly Dictionary<int, Reading> Pads = new();
        private static readonly byte[] Buffer = new byte[1024];
        private static bool _started;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            InputSystem.onEvent -= OnEvent;
            InputSystem.onDeviceChange -= OnDeviceChange;
            Pads.Clear();
            _started = false;
        }

        /// <summary>A pad with a motion sensor is connected.</summary>
        public static bool Available
        {
            get
            {
                Start();
                return Pads.Count > 0 || LinuxPads.Any;
            }
        }

        /// <summary>The pad in use's turning (degrees a second) and way up, in its own frame; false if there is none.</summary>
        public static bool TryRead(out Vector3 rate, out Vector3 up)
        {
            Start();
            rate = up = default;
            var current = Gamepad.current;
            if (current != null && Pads.TryGetValue(current.deviceId, out var own)) return own.TryGet(out rate, out up);
            // Steam may stand a pad of its own in for the real one.
            foreach (var pad in Pads.Values)
                if (pad.TryGet(out rate, out up)) return true;
            return LinuxPads.TryGet(out rate, out up);
        }

        private static void Start()
        {
            if (_started) return;
            _started = true;
            if (Application.isMobilePlatform) return;
            foreach (var device in InputSystem.devices) Add(device);
            InputSystem.onDeviceChange += OnDeviceChange;
            InputSystem.onEvent += OnEvent;
            LinuxPads.Start();
        }

        private static void Add(InputDevice device)
        {
            if (device is not Gamepad || device.description.interfaceName != "HID") return;
            var hid = HID.HIDDeviceDescriptor.FromJson(device.description.capabilities);
            var kind = KindOf(hid.vendorId, hid.productId);
            if (kind != Kind.None) Pads[device.deviceId] = new Reading(kind);
        }

        private static void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (change is InputDeviceChange.Added or InputDeviceChange.Reconnected) Add(device);
            else if (change is InputDeviceChange.Removed or InputDeviceChange.Disconnected)
            {
                Pads.Remove(device.deviceId);
                Asks.Remove(device.deviceId);
            }
        }

        private static unsafe void OnEvent(InputEventPtr e, InputDevice device)
        {
            if (GyroAim.Scale <= 0f || device == null || e.type != StateEvent.Type || !Pads.TryGetValue(device.deviceId, out var pad)) return;
            var state = StateEvent.From(e);
            var length = (int)Mathf.Min(state->stateSizeInBytes, Buffer.Length);
            Marshal.Copy((IntPtr)state->state, Buffer, 0, length);
            pad.Take(Buffer, length, Time.realtimeSinceStartupAsDouble);
        }

        // ---- turning the sensors on ----

        private const double AskAgainSeconds = 1.5;
        private const int MostAsks = 8;
        private static readonly Dictionary<int, (double At, int Count)> Asks = new();

        /// <summary>
        /// Over Bluetooth, Sony's pads leave the sensors out of their reports until they are asked for one of their
        /// feature reports, and Switch pads until told to. Call each frame while gyro aiming is on.
        /// </summary>
        internal static void KeepOn()
        {
            Start();
            var now = Time.realtimeSinceStartupAsDouble;
            foreach (var (id, pad) in Pads)
            {
                if (pad.TryGet(out _, out _)) continue;
                if (!Asks.TryGetValue(id, out var ask))
                {
                    // Give it the time to be heard first.
                    Asks[id] = (now, 0);
                    continue;
                }
                if (ask.Count >= MostAsks || now - ask.At < AskAgainSeconds) continue;
                Asks[id] = (now, ask.Count + 1);
                if (pad.Kind == Kind.SwitchPro)
                {
                    var device = InputSystem.GetDeviceById(id);
                    // One command at a time is all the pad takes: the sensor, then the full reports.
                    if (device == null) continue;
                    if (ask.Count % 2 == 0) SendSwitch(device, 0x40, 1, ask.Count);
                    else SendSwitch(device, 0x03, 0x30, ask.Count);
                }
                else WindowsPads.AskForMotion(pad.Kind);
            }
        }

        /// <summary>A Switch pad's command: report 1, a counter, both motors at rest, the command and its argument.</summary>
        public static byte[] SwitchCommand(byte command, byte argument, int counter) => new byte[]
        {
            0x01, (byte)(counter & 0xF), 0x00, 0x01, 0x40, 0x40, 0x00, 0x01, 0x40, 0x40, command, argument,
        };

        private static unsafe void SendSwitch(InputDevice device, byte command, byte argument, int counter)
        {
            var bytes = SwitchCommand(command, argument, counter);
            // Unity refuses a report that isn't the length the pad expects: 49 over Bluetooth, 64 by cable.
            var wireless = new Output49 { Base = new InputDeviceCommand(Output49.Type, Output49.Size) };
            for (var i = 0; i < bytes.Length; i++) wireless.Report[i] = bytes[i];
            if (device.ExecuteCommand(ref wireless) >= 0) return;
            var wired = new Output64 { Base = new InputDeviceCommand(Output49.Type, Output64.Size) };
            for (var i = 0; i < bytes.Length; i++) wired.Report[i] = bytes[i];
            device.ExecuteCommand(ref wired);
        }

        [StructLayout(LayoutKind.Explicit, Size = Size)]
        private unsafe struct Output49 : IInputDeviceCommandInfo
        {
            public const int Size = InputDeviceCommand.BaseCommandSize + 49;
            public static UnityEngine.InputSystem.Utilities.FourCC Type => new('H', 'I', 'D', 'O');
            public UnityEngine.InputSystem.Utilities.FourCC typeStatic => Type;
            [FieldOffset(0)] public InputDeviceCommand Base;
            [FieldOffset(InputDeviceCommand.BaseCommandSize)] public fixed byte Report[49];
        }

        [StructLayout(LayoutKind.Explicit, Size = Size)]
        private unsafe struct Output64 : IInputDeviceCommandInfo
        {
            public const int Size = InputDeviceCommand.BaseCommandSize + 64;
            public UnityEngine.InputSystem.Utilities.FourCC typeStatic => Output49.Type;
            [FieldOffset(0)] public InputDeviceCommand Base;
            [FieldOffset(InputDeviceCommand.BaseCommandSize)] public fixed byte Report[64];
        }

        /// <summary>Windows: asks Sony's pads for the feature report that starts their full reports.</summary>
        private static class WindowsPads
        {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            private const int DeviceInterface = 0x12; // DIGCF_PRESENT | DIGCF_DEVICEINTERFACE
            private static readonly IntPtr Invalid = new(-1);
            private static int _asking;

            [StructLayout(LayoutKind.Sequential)]
            private struct InterfaceData
            {
                public int Size;
                public Guid Class;
                public int Flags;
                public IntPtr Reserved;
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct Attributes
            {
                public int Size;
                public ushort Vendor, Product, Version;
            }

            [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid guid);
            [DllImport("hid.dll")] private static extern byte HidD_GetAttributes(IntPtr file, ref Attributes attributes);
            [DllImport("hid.dll")] private static extern byte HidD_GetFeature(IntPtr file, byte[] report, int length);
            [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
            private static extern IntPtr SetupDiGetClassDevsW(ref Guid guid, IntPtr enumerator, IntPtr parent, int flags);
            [DllImport("setupapi.dll")]
            private static extern int SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid guid, int index, ref InterfaceData data);
            [DllImport("setupapi.dll", CharSet = CharSet.Unicode)]
            private static extern int SetupDiGetDeviceInterfaceDetailW(IntPtr set, ref InterfaceData data, IntPtr detail, int size, out int needed, IntPtr info);
            [DllImport("setupapi.dll")] private static extern int SetupDiDestroyDeviceInfoList(IntPtr set);
            [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
            private static extern IntPtr CreateFileW(string path, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
            [DllImport("kernel32.dll")] private static extern int CloseHandle(IntPtr handle);

            public static void AskForMotion(Kind kind)
            {
                // A pad can take a moment to answer, so not on the game's own thread.
                if (Interlocked.Exchange(ref _asking, 1) != 0) return;
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        Debug.Log($"[PadMotion] {kind}: asked for its motion sensor ({Ask(kind)}).");
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning($"[PadMotion] Couldn't ask for the motion sensor: {e.Message}");
                    }
                    finally
                    {
                        Interlocked.Exchange(ref _asking, 0);
                    }
                });
            }

            private static int Ask(Kind kind)
            {
                var answered = 0;
                foreach (var path in Paths())
                {
                    // Read and write, shared with whoever else has it open (the game itself, Steam).
                    var file = CreateFileW(path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                    if (file == Invalid) continue;
                    try
                    {
                        var ids = new Attributes { Size = Marshal.SizeOf<Attributes>() };
                        if (HidD_GetAttributes(file, ref ids) == 0 || KindOf(ids.Vendor, ids.Product) != kind) continue;
                        // Their calibration reports.
                        var report = new byte[64];
                        report[0] = (byte)(kind == Kind.DualSense ? 0x05 : 0x02);
                        if (HidD_GetFeature(file, report, report.Length) != 0) answered++;
                    }
                    finally
                    {
                        CloseHandle(file);
                    }
                }
                return answered;
            }

            private static List<string> Paths()
            {
                var paths = new List<string>();
                HidD_GetHidGuid(out var guid);
                var set = SetupDiGetClassDevsW(ref guid, IntPtr.Zero, IntPtr.Zero, DeviceInterface);
                if (set == Invalid) return paths;
                try
                {
                    var data = new InterfaceData { Size = Marshal.SizeOf<InterfaceData>() };
                    for (var i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref data) != 0; i++)
                    {
                        SetupDiGetDeviceInterfaceDetailW(set, ref data, IntPtr.Zero, 0, out var needed, IntPtr.Zero);
                        if (needed <= 0) continue;
                        var detail = Marshal.AllocHGlobal(needed);
                        try
                        {
                            Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                            if (SetupDiGetDeviceInterfaceDetailW(set, ref data, detail, needed, out _, IntPtr.Zero) != 0)
                                paths.Add(Marshal.PtrToStringUni(detail + 4));
                        }
                        finally
                        {
                            Marshal.FreeHGlobal(detail);
                        }
                    }
                }
                finally
                {
                    SetupDiDestroyDeviceInfoList(set);
                }
                return paths;
            }
#else
            public static void AskForMotion(Kind kind)
            {
            }
#endif
        }

        /// <summary>
        /// Linux: the pads' hidraw devices, looked for again every few seconds. The kernel's own drivers for these pads
        /// have already turned the sensors on.
        /// </summary>
        private static class LinuxPads
        {
            private const int LookAgainMilliseconds = 3000;
            private static readonly Dictionary<string, Reading> Open = new();
            private static readonly HashSet<string> Refused = new();
            private static bool _looking;

            public static bool Any
            {
                get
                {
                    lock (Open) return Open.Count > 0;
                }
            }

            public static bool TryGet(out Vector3 rate, out Vector3 up)
            {
                lock (Open)
                    foreach (var pad in Open.Values)
                        if (pad.TryGet(out rate, out up)) return true;
                rate = up = default;
                return false;
            }

            public static void Start()
            {
                if (_looking || Application.platform is not (RuntimePlatform.LinuxPlayer or RuntimePlatform.LinuxEditor)) return;
                _looking = true;
                Look();
                new Thread(() =>
                {
                    while (true)
                    {
                        Thread.Sleep(LookAgainMilliseconds);
                        Look();
                    }
                }) { IsBackground = true, Name = "PadMotion" }.Start();
            }

            private static void Look()
            {
                try
                {
                    foreach (var entry in Directory.GetFileSystemEntries("/sys/class/hidraw"))
                    {
                        var path = "/dev/" + Path.GetFileName(entry);
                        lock (Open)
                            if (Open.ContainsKey(path)) continue;
                        Kind kind;
                        try
                        {
                            kind = KindOfUevent(File.ReadAllText(Path.Combine(entry, "device", "uevent")));
                        }
                        catch
                        {
                            continue;
                        }
                        if (kind != Kind.None) Listen(path, kind);
                    }
                }
                catch (Exception e)
                {
                    if (Refused.Add("look")) Debug.LogWarning($"[PadMotion] Couldn't look for controllers: {e.Message}");
                }
            }

            private static void Listen(string path, Kind kind)
            {
                FileStream stream;
                try
                {
                    stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1);
                }
                catch (Exception e)
                {
                    if (Refused.Add(path)) Debug.LogWarning($"[PadMotion] Couldn't open {path} for the {kind}'s motion sensor: {e.Message}");
                    return;
                }
                var pad = new Reading(kind);
                lock (Open) Open[path] = pad;
                Debug.Log($"[PadMotion] {kind} found ({path}).");
                new Thread(() =>
                {
                    var buffer = new byte[256];
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    try
                    {
                        while (true)
                        {
                            var n = stream.Read(buffer, 0, buffer.Length);
                            if (n <= 0) break;
                            // Every kind sends other, shorter reports too (a Switch pad's answers, a pad's simple mode).
                            if (IsFull(kind, buffer, n)) pad.Take(buffer, n, clock.Elapsed.TotalSeconds);
                        }
                    }
                    catch
                    {
                        // The pad went away.
                    }
                    lock (Open) Open.Remove(path);
                    stream.Dispose();
                }) { IsBackground = true, Name = "PadMotion " + Path.GetFileName(path) }.Start();
            }
        }

        /// <summary>The pad a hidraw device's uevent names: HID_ID=bus:vendor:product, in hexadecimal.</summary>
        public static Kind KindOfUevent(string uevent)
        {
            foreach (var line in uevent.Split('\n'))
            {
                if (!line.StartsWith("HID_ID=", StringComparison.Ordinal)) continue;
                var parts = line.Trim().Substring(7).Split(':');
                if (parts.Length == 3 && TryHex(parts[1], out var vendor) && TryHex(parts[2], out var product))
                    return KindOf(vendor, product);
            }
            return Kind.None;
        }

        private static bool TryHex(string text, out int value) => int.TryParse(text,
            System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out value);

        /// <summary>A report as the pad sent it is one that carries its sensors.</summary>
        public static bool IsFull(Kind kind, byte[] report, int length) => kind switch
        {
            Kind.DualSense => length >= 64 && (report[0] == 0x31 || report[0] == 0x01 && length == 64),
            Kind.DualShock4 => length >= 64 && (report[0] == 0x11 || report[0] == 0x01 && length == 64),
            Kind.SwitchPro => length >= 49 && report[0] == 0x30,
            _ => false,
        };
    }
}
