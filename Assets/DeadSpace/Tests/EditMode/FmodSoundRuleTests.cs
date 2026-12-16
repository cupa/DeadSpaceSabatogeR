using DeadSpace.Formats.Audio;
using NUnit.Framework;

namespace DeadSpace.Tests.EditMode
{
    /// <summary>
    /// The iOS-only sound rules where they must agree with the Android release's table (checked against both
    /// releases: every event they share now matches).
    /// </summary>
    public sealed class FmodSoundRuleTests
    {
        [Test]
        public void TheReactorCannonsFadeWithDistance()
        {
            // Panned, the final level's four turning cannons were heard everywhere at once, as static.
            Assert.AreEqual((0, 2), FmodSoundRules.TypeAndMode("deadspace/ambient/reactor_rotate_01"));
            Assert.AreEqual((0, 2), FmodSoundRules.TypeAndMode("deadspace/ambient/reactor_rotate_02"));
            Assert.AreEqual((0, 2), FmodSoundRules.TypeAndMode("deadspace/ambient/flies"));
            Assert.AreEqual((0, 1), FmodSoundRules.TypeAndMode("deadspace/ambient/wind"));
        }

        [Test]
        public void ScoredCinematicMomentsAreNotSpokenLines()
        {
            Assert.AreEqual((0, 1), FmodSoundRules.TypeAndMode("deadspace/cinematics/ripper_intro"));
            Assert.AreEqual((0, 1), FmodSoundRules.TypeAndMode("deadspace/cinematics/boss_panel_blocked"));
            Assert.AreEqual((2, 1), FmodSoundRules.TypeAndMode("deadspace/cinematics/boss_win"));
            Assert.AreEqual((2, 1), FmodSoundRules.TypeAndMode("deadspace/vandal/2-1_01"));
        }

        [Test]
        public void LoopingFollowsTheAndroidStreamsWhereNamesMislead()
        {
            Assert.IsTrue(FmodSoundRules.Loops("ads_cannon_rotate_lp_01"));
            Assert.IsTrue(FmodSoundRules.Loops("YOYO_BLADE_SPIN"));
            Assert.IsTrue(FmodSoundRules.Loops("static"));
            Assert.IsFalse(FmodSoundRules.Loops("amb_rnd_scream_female7"));
            Assert.IsFalse(FmodSoundRules.Loops("prop_elevator_lp"));
            Assert.IsTrue(FmodSoundRules.Loops("AMB_FAN_DRONE_01"));
        }
    }
}
