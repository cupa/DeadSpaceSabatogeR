using System.Runtime.InteropServices;
using DeadSpace.Input;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.Utilities;
using Kind = DeadSpace.Input.PadMotion.Kind;

namespace DeadSpace.Tests
{
    /// <summary>PlayStation and Switch controllers' motion sensors, as their reports carry them.</summary>
    public class PadMotionTests
    {
        private static byte[] Report(int length, int at, params int[] values)
        {
            var report = new byte[length];
            for (var i = 0; i < values.Length; i++)
            {
                report[at + i * 2] = (byte)values[i];
                report[at + i * 2 + 1] = (byte)(values[i] >> 8);
            }
            return report;
        }

        [TestCase(Kind.DualSense, 64, 16)]
        [TestCase(Kind.DualSense, 78, 17)]
        [TestCase(Kind.DualShock4, 64, 13)]
        [TestCase(Kind.DualShock4, 78, 15)]
        [TestCase(Kind.DualShock4, 547, 15)]
        public void SonyPads_GyroThenAccelerometer(Kind kind, int length, int at)
        {
            Assert.That(PadMotion.TryParse(kind, Report(length, at, 160, -320, 480, 0, 8192, -4096), length, out var rate, out var up), Is.True);
            Assert.That(Vector3.Distance(rate, new Vector3(10f, -20f, 30f)), Is.LessThan(0.001f));
            Assert.That(Vector3.Distance(up, new Vector3(0f, 1f, -0.5f)), Is.LessThan(0.001f));
        }

        [Test]
        public void SwitchPro_TurnedToTheSameFrame()
        {
            // Lying on a table (z up) and turned counterclockwise as seen from above.
            var report = Report(64, 13, 0, 0, 4096, 0, 0, 1428);
            Assert.That(PadMotion.TryParse(Kind.SwitchPro, report, 64, out var rate, out var up), Is.True);
            Assert.That(Vector3.Distance(up, Vector3.up), Is.LessThan(0.001f));
            Assert.That(Vector3.Distance(rate, Vector3.up * 100f), Is.LessThan(0.1f));
            // Its front edge raised: about the axis to the right, the raw sensor's -y.
            report = Report(64, 13, 0, 0, 4096, 0, -1428, 0);
            PadMotion.TryParse(Kind.SwitchPro, report, 64, out rate, out _);
            Assert.That(rate.x, Is.EqualTo(100f).Within(0.1f));
        }

        [Test]
        public void TurningRightAimsRight_AndRaisingTheFrontAimsUp()
        {
            PadMotion.TryParse(Kind.DualSense, Report(64, 16, 0, -1600, 0, 0, 8192, 0), 64, out var rate, out var up);
            var turn = GyroAim.Turn(rate, up, 0.1f);
            Assert.That(turn.x, Is.EqualTo(10f).Within(0.01f));
            Assert.That(turn.y, Is.Zero.Within(0.01f));
            PadMotion.TryParse(Kind.DualSense, Report(64, 16, 1600, 0, 0, 0, 8192, 0), 64, out rate, out up);
            Assert.That(GyroAim.Turn(rate, up, 0.1f).y, Is.EqualTo(10f).Within(0.01f));
        }

        [Test]
        public void ReportsWithoutTheSensors_AreNoReading()
        {
            Assert.That(PadMotion.TryParse(Kind.DualSense, new byte[78], 78, out _, out _), Is.False, "zeros");
            Assert.That(PadMotion.TryParse(Kind.DualSense, new byte[10], 10, out _, out _), Is.False, "the short report");
            var pad = new PadMotion.Reading(Kind.DualSense);
            var padding = Report(78, 17, 5, 5, 5, 0, 8192, 0);
            pad.Take(padding, 78, 0.0);
            Assert.That(pad.Take(padding, 78, 0.1), Is.False, "the same bytes again");
        }

        [Test]
        public void AtRest_ItsOwnErrorIsTakenOff_ButATurnIsNot()
        {
            var pad = new PadMotion.Reading(Kind.DualSense);
            var now = 0.0;
            // Lying still, reading about 2 degrees a second.
            for (var i = 0; i < 300; i++, now += 0.004)
                Assert.That(pad.Take(Report(64, 16, 0, 32 + i % 2, 0, 0, 8192, 0), 64, now), Is.True);
            Assert.That(pad.TryGet(out var rate, out _), Is.True);
            Assert.That(rate.magnitude, Is.LessThan(0.1f));
            // A steady turn stays, however long it lasts.
            for (var i = 0; i < 1000; i++, now += 0.004) pad.Take(Report(64, 16, 0, 352 + i % 2, 0, 0, 8192, 0), 64, now);
            pad.TryGet(out rate, out _);
            Assert.That(rate.y, Is.EqualTo(20f).Within(0.1f));
        }

        [Test]
        public void PadsAreKnownByTheirIds()
        {
            Assert.That(PadMotion.KindOf(0x054C, 0x0CE6), Is.EqualTo(Kind.DualSense));
            Assert.That(PadMotion.KindOf(0x054C, 0x0DF2), Is.EqualTo(Kind.DualSense));
            Assert.That(PadMotion.KindOf(0x054C, 0x09CC), Is.EqualTo(Kind.DualShock4));
            Assert.That(PadMotion.KindOf(0x045E, 0x0B12), Is.EqualTo(Kind.None), "an Xbox pad has none");
            Assert.That(PadMotion.KindOfUevent("DRIVER=nintendo\nHID_ID=0005:0000057E:00002009\nHID_NAME=Pro Controller\n"), Is.EqualTo(Kind.SwitchPro));
            Assert.That(PadMotion.KindOfUevent("HID_ID=0003:000028DE:00001205\n"), Is.EqualTo(Kind.None), "the Deck has its own reader");
        }

        [Test]
        public void SwitchCommand_AsThePadExpectsIt() =>
            Assert.That(PadMotion.SwitchCommand(0x40, 1, 17), Is.EqualTo(new byte[] { 1, 1, 0, 1, 0x40, 0x40, 0, 1, 0x40, 0x40, 0x40, 1 }));

        [Test]
        public void OnlyWholeReportsCarryTheSensors()
        {
            Assert.That(PadMotion.IsFull(Kind.DualSense, new byte[] { 0x01 }, 10), Is.False);
            var wireless = new byte[78];
            wireless[0] = 0x31;
            Assert.That(PadMotion.IsFull(Kind.DualSense, wireless, 78), Is.True);
            wireless[0] = 0x01;
            Assert.That(PadMotion.IsFull(Kind.DualSense, wireless, 78), Is.False, "the simple report, padded");
        }

        /// <summary>A pad's report as Unity's backend hands it over goes through the pad's own class and still has the sensors in it.</summary>
        [TestCase(0x0CE6, 64, 0x01, 16)]
        [TestCase(0x0CE6, 78, 0x31, 17)]
        [TestCase(0x09CC, 64, 0x01, 13)]
        [TestCase(0x09CC, 547, 0x11, 15)]
        [TestCase(0x2009, 64, 0x30, 13)]
        public void ThroughUnitysInput(int product, int length, int id, int at)
        {
            var nintendo = product == 0x2009;
            var pad = InputSystem.AddDevice(new UnityEngine.InputSystem.Layouts.InputDeviceDescription
            {
                interfaceName = "HID",
                manufacturer = nintendo ? "Nintendo" : "Sony Interactive Entertainment",
                product = nintendo ? "Pro Controller" : "Wireless Controller",
                capabilities = $"{{\"vendorId\":{(nintendo ? 0x57E : 0x54C)},\"productId\":{product},\"usage\":5,\"usagePage\":1,\"inputReportSize\":{length}}}",
            });
            try
            {
                Assert.That(pad, Is.InstanceOf<Gamepad>());
                GyroAim.Scale = 1f;
                Assert.That(PadMotion.Available, Is.True);
                for (var i = 0; i < 2; i++)
                {
                    var report = nintendo ? Report(length, at, 0, 0, 4096, 0, 0, 1428 + i) : Report(length, at, 0, 1600 + i, 0, 0, 8192, 0);
                    report[0] = (byte)id;
                    if (id == 0x11) report[1] = 0xC0;
                    Queue(pad, report);
                    InputSystem.Update();
                }
                pad.MakeCurrent();
                Assert.That(PadMotion.TryRead(out var rate, out var up), Is.True);
                Assert.That(rate.y, Is.EqualTo(100f).Within(0.2f));
                Assert.That(up.y, Is.EqualTo(1f).Within(0.001f));
            }
            finally
            {
                GyroAim.Scale = 0f;
                InputSystem.RemoveDevice(pad);
            }
            // A real one may be plugged in, but it isn't turning at 100 degrees a second.
            Assert.That(PadMotion.TryRead(out var left, out _) && left.y > 90f, Is.False, "gone with the pad");
        }

        private static unsafe void Queue(InputDevice pad, byte[] report)
        {
            // The event's own header (20 bytes) and its state's format (4).
            var size = 24 + report.Length;
            var memory = stackalloc byte[size];
            var e = (StateEvent*)memory;
            e->baseEvent = new InputEvent(StateEvent.Type, size, pad.deviceId, InputState.currentTime);
            e->stateFormat = new FourCC('H', 'I', 'D');
            Marshal.Copy(report, 0, (System.IntPtr)e->state, report.Length);
            InputSystem.QueueEvent(new InputEventPtr((InputEvent*)memory));
        }
    }
}
