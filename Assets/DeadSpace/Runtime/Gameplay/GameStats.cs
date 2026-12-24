using System;
using DeadSpace.Gameplay.Combat;
using DeadSpace.Gameplay.Enemies;

namespace DeadSpace.Gameplay
{
    /// <summary>The kinds of necromorph (the achievements' enemy types).</summary>
    public enum EnemyKind { Slasher, Lurker, Swarm, Pregnant, Brute, Exploder }

    /// <summary>
    /// What the game reports for the achievements to count (AchievementData::registerKill, registerLimbDismemberment,
    /// registerKinesisHit...): kills and severed limbs with what did them, and kinesis hits.
    /// </summary>
    public static class GameStats
    {
        /// <summary>
        /// A necromorph died: which, what killed it, whether it was held in stasis, and whether a weapon other than
        /// the plasma saw or a blast ever hit it.
        /// </summary>
        public static event Action<EnemyKind, DamageSource, bool, bool> Killed;

        /// <summary>A limb came off: whose, which, and what cut it.</summary>
        public static event Action<EnemyKind, BodyZone, DamageSource> Severed;

        /// <summary>A thrown object struck a necromorph.</summary>
        public static event Action KinesisHit;

        /// <summary>A pregnant's belly burst.</summary>
        public static event Action SacBurst;

        /// <summary>A pregnant died with its belly whole.</summary>
        public static event Action PregnantKilledWhole;

        /// <summary>A swarm group was wiped out before any of it leapt at Isaac.</summary>
        public static event Action SwarmClearedWithoutJump;

        public static void ReportSwarmClearedWithoutJump() => SwarmClearedWithoutJump?.Invoke();

        public static void ReportSacBurst() => SacBurst?.Invoke();

        public static void ReportPregnantKilledWhole() => PregnantKilledWhole?.Invoke();

        /// <summary>A necromorph died; <paramref name="inStasis"/> is read before its death ends the stasis.</summary>
        public static void ReportKill(NecromorphBody body, bool inStasis) =>
            Killed?.Invoke(body.Kind, body.LastSource, inStasis, body.HurtByOtherWeapons);

        public static void ReportSever(NecromorphBody body, BodyZone zone) => Severed?.Invoke(body.Kind, zone, body.LastSource);

        public static void ReportKinesisHit() => KinesisHit?.Invoke();
    }
}
