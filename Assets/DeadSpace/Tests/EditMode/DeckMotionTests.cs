using DeadSpace.Input;
using NUnit.Framework;
using UnityEngine;

namespace DeadSpace.Tests
{
    public class DeckMotionTests
    {
        private static byte[] Report(short x, short y, short z, byte type = 9)
        {
            var report = new byte[64];
            report[0] = 1;
            report[2] = type;
            report[3] = 60;
            void Put(int at, short v)
            {
                report[at] = (byte)v;
                report[at + 1] = (byte)(v >> 8);
            }
            Put(24, x);
            Put(26, y);
            Put(28, z);
            return report;
        }

        [Test]
        public void AStateReportGivesTheAccelerometerInG()
        {
            Assert.IsTrue(DeckMotion.TryParse(Report(16384, -8192, 4096), 64, out var g));
            Assert.AreEqual(new Vector3(1f, -0.5f, 0.25f), g);
        }

        [Test]
        public void OtherReportsAreSkipped()
        {
            Assert.IsFalse(DeckMotion.TryParse(Report(16384, 0, 0, type: 4), 64, out _));
            Assert.IsFalse(DeckMotion.TryParse(Report(16384, 0, 0), 20, out _));
        }

        [Test]
        public void SteeringTheDeckLikeAWheelTilts()
        {
            // Held level, gravity pulls along the Deck's face; turned 25° in 60 ms, part of it moves to x.
            var motion = new TiltShake();
            DeckMotion.TryParse(Report(0, 0, -16384), 64, out var level);
            motion.Update(level, 0.016f);
            var r = 25f * Mathf.Deg2Rad;
            DeckMotion.TryParse(Report((short)(Mathf.Sin(r) * 16384), 0, (short)(-Mathf.Cos(r) * 16384)), 64, out var turned);
            motion.Update(turned, 0.06f);
            Assert.IsTrue(motion.Tilted);
        }
    }
}
