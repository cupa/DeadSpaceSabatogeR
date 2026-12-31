using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace DeadSpace.Input
{
    /// <summary>
    /// The Steam Deck's motion sensors, for the touch controls' tilt (alt fire) and shake (zero-G jump) and gyro aiming,
    /// and its rumble (<see cref="Rumble"/>). Unity sees no
    /// accelerometer on the Deck: Steam hides its built-in controller behind a virtual gamepad. The controller's own
    /// reports still reach /dev/hidraw (Steam's udev rules let the signed-in user use Valve devices, and a hidraw
    /// device hands every reader each report), so this reads them directly: natively on Linux, and under Proton
    /// through Wine's Z: drive (the whole Linux file system).
    /// <para>
    /// The controller (Valve 28DE:1205, its third interface) keeps sending state reports, about 250 a second: a
    /// 4-byte header (version 1, type 9 for the Deck's state, length), then packet number (4), buttons (8), the two
    /// trackpads (8) and the accelerometer as three little-endian shorts at byte 24, ±2 g full scale (16384 a g).
    /// Measured on a Deck lying face up: z reads +1 g, so its x, y, z are already the screen's (x right, y up the
    /// screen, z out of it).
    /// </para>
    /// <para>
    /// The motion sensor is off (all zeros) unless something turns it on: a settings feature report, as SDL sends
    /// (ID_SET_SETTINGS_VALUES 0x87, one 3-byte setting: SETTING_IMU_MODE 48 = raw accel 0x08 | raw gyro 0x10). It
    /// stays on until Steam sets the controller up again (a restart, another layout). Natively that is an ioctl
    /// (HIDIOCSFEATURE); under Proton the Windows build can't make one, so it has a Linux helper make it (the Steam
    /// Linux Runtime has Python). Whenever the readings go to zeros again, it is turned on again.
    /// </para>
    /// </summary>
    public static class DeckMotion
    {
        private const string DeckHidId = "000028DE:00001205";
        private const string ControllerInterface = "/input2";
        private const int ReportSize = 64;
        private const byte DeckStateReport = 9;
        private const int AccelOffset = 24;
        private const float CountsPerG = 16384f;
        // The gyro follows the accelerometer, in the same frame: ±2000 degrees a second full scale.
        private const int GyroOffset = 30;
        private const float CountsPerDegree = 32768f / 2000f;
        // A reading older than this is stale (the controller went away, or the reader stopped).
        private const int StaleMilliseconds = 500;
        // Zeros for this long while reports come in: the sensor is off; ask again at most this often.
        private const int OffMilliseconds = 1000, RetryMilliseconds = 5000;

        private static readonly byte[] ImuOn = { 0x87, 3, 48, 0x18, 0x00 };

        private static readonly object Gate = new();
        private static bool _started;
        private static string _root, _controller;
        private static readonly List<FileStream> Streams = new();
        private static long _packed, _packedTurn;
        private static int _lastTick, _lastNonZero, _lastAsk;
        private static volatile bool _seen;

        /// <summary>The Deck's sensor has been heard from (so the device can tilt).</summary>
        public static bool Available
        {
            get
            {
                Start();
                return _seen;
            }
        }

        /// <summary>The latest reading in g, in the screen's frame; false if there is none (not a Deck) or it's stale.</summary>
        public static bool TryRead(out Vector3 g)
        {
            g = default;
            Start();
            if (!_seen || unchecked(Environment.TickCount - Volatile.Read(ref _lastTick)) > StaleMilliseconds) return false;
            var packed = Interlocked.Read(ref _packed);
            g = ToScreen((short)packed, (short)(packed >> 16), (short)(packed >> 32));
            return true;
        }

        /// <summary>How fast the Deck is turning, degrees a second about the screen's x, y and z; false as <see cref="TryRead"/>.</summary>
        public static bool TryReadTurn(out Vector3 rate)
        {
            rate = default;
            if (!TryRead(out _)) return false;
            var packed = Interlocked.Read(ref _packedTurn);
            rate = new Vector3((short)packed, (short)(packed >> 16), (short)(packed >> 32)) / CountsPerDegree;
            return true;
        }

        /// <summary>One report's gyro, in degrees a second in the screen's frame, if it is the Deck's state.</summary>
        public static bool TryParseTurn(byte[] report, int length, out Vector3 rate)
        {
            rate = default;
            if (length < GyroOffset + 6 || !TryRaw(report, length, out _, out _, out _)) return false;
            rate = new Vector3(Short(report, GyroOffset), Short(report, GyroOffset + 2), Short(report, GyroOffset + 4)) / CountsPerDegree;
            return true;
        }

        private static short Short(byte[] report, int at) => (short)(report[at] | report[at + 1] << 8);

        /// <summary>One report as read from hidraw: the accelerometer in the screen's frame, if it is the Deck's state.</summary>
        public static bool TryParse(byte[] report, int length, out Vector3 g)
        {
            g = default;
            if (!TryRaw(report, length, out var x, out var y, out var z)) return false;
            g = ToScreen(x, y, z);
            return true;
        }

        private static bool TryRaw(byte[] report, int length, out short x, out short y, out short z)
        {
            x = y = z = 0;
            if (report == null || length < AccelOffset + 6 || report[0] != 1 || report[1] != 0 || report[2] != DeckStateReport)
                return false;
            x = (short)(report[AccelOffset] | report[AccelOffset + 1] << 8);
            y = (short)(report[AccelOffset + 2] | report[AccelOffset + 3] << 8);
            z = (short)(report[AccelOffset + 4] | report[AccelOffset + 5] << 8);
            return true;
        }

        private static Vector3 ToScreen(short x, short y, short z) => new Vector3(x, y, z) / CountsPerG;

        private static bool Native => Application.platform is RuntimePlatform.LinuxPlayer or RuntimePlatform.LinuxEditor;

        /// <summary>Where the Linux file system is seen from: / natively, Z:/ under Wine (Proton), else null.</summary>
        private static string Root()
        {
            if (Native) return "/";
            if (Application.platform is not (RuntimePlatform.WindowsPlayer or RuntimePlatform.WindowsEditor)) return null;
            try
            {
                return Directory.Exists("Z:/sys/class/hidraw") && Directory.Exists("Z:/dev") ? "Z:/" : null;
            }
            catch
            {
                return null;
            }
        }

        private static void Start()
        {
            if (_started) return;
            lock (Gate)
            {
                if (_started) return;
                _started = true;
                _root = Root();
                if (_root == null) return;
                var found = new List<(string Device, bool Controller)>();
                try
                {
                    foreach (var entry in Directory.GetFileSystemEntries(_root + "sys/class/hidraw"))
                    {
                        string uevent;
                        try
                        {
                            uevent = File.ReadAllText(Path.Combine(entry, "device", "uevent"));
                        }
                        catch
                        {
                            continue;
                        }
                        if (uevent.IndexOf(DeckHidId, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        var controller = uevent.IndexOf(ControllerInterface + "\n", StringComparison.Ordinal) >= 0;
                        found.Add(("dev/" + Path.GetFileName(entry), controller));
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[DeckMotion] Couldn't look for the Steam Deck's controller: {e.Message}");
                }
                if (found.Count == 0) return;
                // Its third interface carries the state reports; if none says so, every one is read.
                var any = found.Exists(f => f.Controller);
                foreach (var (device, controller) in found)
                    if (controller || !any)
                    {
                        if (controller) _controller = device;
                        Open(_root + device);
                    }
                Debug.Log($"[DeckMotion] Steam Deck controller found ({string.Join(", ", found.ConvertAll(f => f.Device))}); reading {Streams.Count}.");
                if (Streams.Count > 0)
                {
                    Application.quitting += Stop;
                    AskForMotion();
                }
            }
        }

        private static void Open(string path)
        {
            FileStream stream;
            try
            {
                stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[DeckMotion] Couldn't open {path} for the Deck's tilt: {e.Message}");
                return;
            }
            Streams.Add(stream);
            var thread = new Thread(() => Read(stream)) { IsBackground = true, Name = "DeckMotion " + Path.GetFileName(path) };
            thread.Start();
        }

        private static void Read(FileStream stream)
        {
            var buffer = new byte[ReportSize];
            try
            {
                while (true)
                {
                    var n = stream.Read(buffer, 0, buffer.Length);
                    if (n <= 0) return;
                    if (!TryRaw(buffer, n, out var x, out var y, out var z)) continue;
                    var now = Environment.TickCount;
                    if (x == 0 && y == 0 && z == 0)
                    {
                        // The sensor is off (a real reading always has gravity in it).
                        if (unchecked(now - Volatile.Read(ref _lastNonZero)) > OffMilliseconds &&
                            unchecked(now - Volatile.Read(ref _lastAsk)) > RetryMilliseconds)
                            AskForMotion();
                        continue;
                    }
                    if (n >= GyroOffset + 6)
                        Interlocked.Exchange(ref _packedTurn, (ushort)Short(buffer, GyroOffset) |
                            (long)(ushort)Short(buffer, GyroOffset + 2) << 16 | (long)(ushort)Short(buffer, GyroOffset + 4) << 32);
                    Interlocked.Exchange(ref _packed, (ushort)x | (long)(ushort)y << 16 | (long)(ushort)z << 32);
                    Volatile.Write(ref _lastNonZero, now);
                    Volatile.Write(ref _lastTick, now);
                    _seen = true;
                }
            }
            catch
            {
                // The device went away or the game is closing.
            }
        }

        // ---- turning the sensor on ----

        private static void AskForMotion()
        {
            Volatile.Write(ref _lastAsk, Environment.TickCount);
            var device = _controller;
            if (device == null) return;
            try
            {
                if (Native)
                {
                    SendNative("/" + device, ImuOn);
                    Debug.Log("[DeckMotion] Motion sensor turned on.");
                }
                else SendThroughHelper("/" + device);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[DeckMotion] Couldn't turn on the Deck's motion sensor: {e.Message}");
            }
        }

        [DllImport("libc", EntryPoint = "open", SetLastError = true)]
        private static extern int LibcOpen(string path, int flags);

        [DllImport("libc", EntryPoint = "close")]
        private static extern int LibcClose(int fd);

        [DllImport("libc", EntryPoint = "ioctl", SetLastError = true)]
        private static extern int LibcIoctl(int fd, ulong request, byte[] data);

        private const int ORdWr = 2;

        private static void SendNative(string path, byte[] message)
        {
            var report = new byte[ReportSize + 1]; // report number 0, then the message
            Array.Copy(message, 0, report, 1, message.Length);
            // HIDIOCSFEATURE(len) = _IOC(_IOC_READ | _IOC_WRITE, 'H', 0x06, len)
            var request = (3UL << 30) | ((ulong)report.Length << 16) | ((ulong)'H' << 8) | 0x06;
            var fd = LibcOpen(path, ORdWr);
            if (fd < 0) throw new IOException($"open {path} failed ({Marshal.GetLastWin32Error()})");
            try
            {
                if (LibcIoctl(fd, request, report) < 0) throw new IOException($"ioctl failed ({Marshal.GetLastWin32Error()})");
            }
            finally
            {
                LibcClose(fd);
            }
        }

        // ---- rumble ----

        // The motors run down by themselves, so a shake is asked for again this often until it ends.
        private const int RumbleAgainMilliseconds = 40;
        private static readonly AutoResetEvent RumbleChanged = new(false);
        private static int _rumble;
        private static bool _rumbling;

        /// <summary>
        /// Shakes the Deck (0-1 for each side's motor, deep and light) until told otherwise. Only the Linux build needs
        /// it: under Proton the pad Steam makes takes rumble as any other does. Does nothing off the Deck.
        /// </summary>
        public static void Rumble(float low, float high)
        {
            if (!Native) return;
            var ask = Mathf.RoundToInt(Mathf.Clamp01(low) * 65535f) << 16 | Mathf.RoundToInt(Mathf.Clamp01(high) * 65535f);
            if (ask == Volatile.Read(ref _rumble)) return;
            Start();
            if (_controller == null) return;
            Volatile.Write(ref _rumble, ask);
            if (!_rumbling)
            {
                _rumbling = true;
                new Thread(RunRumble) { IsBackground = true, Name = "DeckMotion rumble" }.Start();
            }
            RumbleChanged.Set();
        }

        /// <summary>ID_TRIGGER_RUMBLE_CMD, as SDL and Linux's own hid-steam send it: type, intensity, left and right speed, left and right gain.</summary>
        public static byte[] RumbleMessage(ushort low, ushort high) =>
            new byte[] { 0xEB, 9, 0, 0, 0, (byte)low, (byte)(low >> 8), (byte)high, (byte)(high >> 8), 2, 0 };

        private static void RunRumble()
        {
            try
            {
                while (true)
                {
                    if (Volatile.Read(ref _rumble) == 0) RumbleChanged.WaitOne();
                    else RumbleChanged.WaitOne(RumbleAgainMilliseconds);
                    var ask = Volatile.Read(ref _rumble);
                    SendNative("/" + _controller, RumbleMessage((ushort)(ask >> 16), (ushort)ask));
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[DeckMotion] No rumble: {e.Message}");
            }
        }

        private const string HelperScript = "/tmp/deadspace_deck_motion.py";

        /// <summary>
        /// Under Proton: Wine starts a Linux program given by its Linux path (the Z: drive), so a small Python script
        /// makes the ioctl.
        /// </summary>
        private static void SendThroughHelper(string path)
        {
            var bytes = string.Join(", ", Array.ConvertAll(ImuOn, b => "0x" + b.ToString("x2")));
            File.WriteAllText("Z:" + HelperScript,
                "import os, fcntl\n" +
                $"fd = os.open('{path}', os.O_RDWR)\n" +
                $"buf = bytearray([0, {bytes}] + [0] * {ReportSize - ImuOn.Length})\n" +
                "fcntl.ioctl(fd, (3 << 30) | (len(buf) << 16) | (0x48 << 8) | 0x06, buf)\n" +
                "os.close(fd)\n");
            foreach (var python in new[] { "/usr/bin/python3", "/usr/bin/python3.9", "/usr/bin/python3.11" })
            {
                if (!File.Exists("Z:" + python)) continue;
                using var process = Process.Start(new ProcessStartInfo
                {
                    FileName = "start.exe",
                    Arguments = $"/wait /unix {python} {HelperScript}",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });
                Debug.Log($"[DeckMotion] Asked {python} to turn on the motion sensor.");
                return;
            }
            Debug.LogWarning("[DeckMotion] No Python found to turn on the Deck's motion sensor.");
        }

        private static void Stop()
        {
            lock (Gate)
            {
                foreach (var stream in Streams)
                    try
                    {
                        stream.Dispose();
                    }
                    catch
                    {
                        // Already closed.
                    }
                Streams.Clear();
            }
        }
    }
}
