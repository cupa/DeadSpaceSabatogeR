using DeadSpace.Input;
using NUnit.Framework;
using UnityEngine;

namespace DeadSpace.Tests
{
    public class TiltShakeTests
    {
        private static Vector3 Rolled(float degrees)
        {
            var r = degrees * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(r), -Mathf.Cos(r), 0f);
        }

        [Test]
        public void AQuickTiltPastFifteenDegreesSwitches()
        {
            var motion = new TiltShake();
            motion.Update(Rolled(0f), 0.016f);
            Assert.IsFalse(motion.Tilted);
            motion.Update(Rolled(20f), 0.05f); // 20° in 50 ms: 7 rad/s
            Assert.IsTrue(motion.Tilted);
        }

        [Test]
        public void ASlowLeanDoesNot()
        {
            var motion = new TiltShake();
            var t = 0f;
            for (var a = 0f; a <= 40f; a += 1f, t += 0.05f) // 20°/s
            {
                motion.Update(Rolled(a), 0.05f);
                Assert.IsFalse(motion.Tilted);
            }
        }

        [Test]
        public void TiltWaitsASecondBeforeSwitchingAgain()
        {
            var motion = new TiltShake();
            motion.Update(Rolled(0f), 0.016f);
            motion.Update(Rolled(20f), 0.05f);
            Assert.IsTrue(motion.Tilted);
            motion.Update(Rolled(-20f), 0.05f);
            Assert.IsFalse(motion.Tilted);
            for (var i = 0; i < 20; i++) motion.Update(Rolled(-20f), 0.05f);
            motion.Update(Rolled(20f), 0.05f);
            Assert.IsTrue(motion.Tilted);
        }

        [Test]
        public void AHardJoltIntoTheScreenShakes()
        {
            var motion = new TiltShake();
            motion.Update(new Vector3(0f, -1f, 0f), 0.016f);
            Assert.IsFalse(motion.Shaken);
            motion.Update(new Vector3(0f, -0.5f, -2.5f), 0.016f);
            Assert.IsTrue(motion.Shaken);
            motion.Update(new Vector3(0f, -0.5f, -2.5f), 0.016f);
            Assert.IsFalse(motion.Shaken, "500 ms before the same way shakes again");
        }

        [Test]
        public void OnTheDeck_AJoltTheSensorCanStillReadShakes()
        {
            // The Deck's ±2 g axes: a jolt into the screen tops out at -2 g, with gravity on y.
            var jolt = new Vector3(0f, -0.3f, -1.6f);
            var phone = new TiltShake();
            phone.Update(jolt, 0.016f);
            Assert.IsFalse(phone.Shaken, "under 2 g: no shake on a phone");
            var deck = new TiltShake { ShakeThreshold = TiltShake.DeckShakeG };
            deck.Update(new Vector3(0f, -1f, 0f), 0.016f);
            Assert.IsFalse(deck.Shaken, "held still");
            deck.Update(new Vector3(0.4f, -1.2f, 0.3f), 0.016f);
            Assert.IsFalse(deck.Shaken, "an ordinary bump");
            deck.Update(jolt, 0.016f);
            Assert.IsTrue(deck.Shaken);
        }

        [Test]
        public void ASidewaysJoltDoesNotShake()
        {
            var motion = new TiltShake();
            motion.Update(new Vector3(3f, 0f, 0f), 0.016f);
            Assert.IsFalse(motion.Shaken);
        }
    }
}
