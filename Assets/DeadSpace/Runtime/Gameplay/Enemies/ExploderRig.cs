namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>
    /// Everything specific to the exploder's model data: file, body zones and clip names.
    /// Zones are the original's (DismembermentComponent::initExploder, Tweaks 0x8ac-0x8f0): the body (with the
    /// head), one leg, the right arm and the sack on its left arm. The game numbers them body 0, leg 1, arm 2 and
    /// sack 3; here they are Torso, LegLeft, ArmRight and ArmLeft.
    /// </summary>
    public static class ExploderRig
    {
        public const string ModelFile = "models/exploder.m3g";
        public const string Texture = "textures/texture_exploder.m3g";
        public const string UberTexture = "textures/texture_exploder_uber.m3g";

        /// <summary>Collision radius of the body (Tweaks 0x67c).</summary>
        public const float Radius = 0.45f;

        /// <summary>Where the sack bursts (GameObjectExploder::explode).</summary>
        public const string SackNode = "J_Left_hand1_exploding_arm";

        public static readonly ZoneDefinition[] Zones = Build(torso: 100f, limb: (10f, 2f, 25f), leg: (10f, 2f, 10f));
        public static readonly ZoneDefinition[] UberZones = Build(torso: 200f, limb: (10f, 3f, 10f), leg: (10f, 3f, 10f));

        private static ZoneDefinition[] Build(float torso, (float Health, float Scale, float OnSever) limb,
            (float Health, float Scale, float OnSever) leg) => new ZoneDefinition[]
        {
            new(BodyZone.Torso, new[] { "J_pelvis", "J_spine", "J_head" }, "mesh_exploder_body", torso, 0.25f, canSever: false),
            new(BodyZone.LegLeft, new[] { "J_upper_leg", "J_lower_leg", "J_foot" }, "mesh_exploder_leg", leg.Health, 0.12f, true, leg.Scale, leg.OnSever),
            new(BodyZone.ArmRight, new[] { "J_Right_upper_arm", "J_Right_lower_arm", "J_Right_hand" }, "mesh_exploder_arm", limb.Health, 0.09f, true, limb.Scale, limb.OnSever),
            // Hit on the arm, the sack comes off at the first hit as a live explosive Isaac can lift and throw
            // (GameObjectLimb with 0x244). Hit on the sack itself, a ball half a metre about its hand (initExploder's
            // fifth segment, Tweaks 0x674), or by a blast anywhere on that arm, it goes off where it hangs
            // (GameObjectExploder::onDamageReceived).
            new(BodyZone.ArmLeft, new[] { "J_Left_upper_exploding_arm", "J_Left_lower_exploding_arm", "J_Left_hand1_exploding_arm" }, "mesh_exploder_sack", 0.1f, 0.16f,
                severedLimbSupportsKinesis: true, severedLimbExplodes: true, volatileBone: SackNode, volatileRadius: 0.5f),
        };

        public static class Clips
        {
            public const string Idle = "AC_STANDING_IDLE";
            public const string Walk = "AC_WALK";
            public const string Run = "AC_RUN";
            public const string CrawlIdle = "AC_CRAWLING_IDLE";
            public const string Crawl = "AC_CRAWL";
            public const string AttackSack = "AC_ATTACK_EXPLODING_ARM";
            public const string AttackSackCrawling = "AC_ATTACK_EXPLODING_ARM_CRAWLING";
            public const string AttackArm = "AC_ATTACK_NON_EXPLODING_ARM";
            public const string AttackGimpArm = "AC_ATTACK_GIMP_ARM";
            public const string HitTorso = "AC_HIT_STANDING_TORSO";
            public const string HitCrawling = "AC_HIT_CRAWLING_TORSO";
            public const string SeverLeg = "AC_AMPUTATE_STANDING_LEG";
            public const string SeverSack = "AC_AMPUTATE_STANDING_EXPLODING_ARM";
            public const string Death = "AC_DEATH_STANDING";
            public const string CrawlDeath = "AC_DEATH_CRAWLING";
            public const string SpawnFloor = "AC_SPAWN_FLOOR";
            public const string SpawnTram = "AC_SPAWN_TRAM";
        }

        public const string DamageWindow = "deal_damage";

        public static class Sounds
        {
            public const string Idle = "deadspace/exploder/idle";
            public const string Muttering = "deadspace/exploder/muttering";
            public const string Attack = "deadspace/exploder/attack";
            public const string Hit = "deadspace/exploder/hit";
            public const string Death = "deadspace/exploder/death";
            public const string Explode = "deadspace/exploder/explode";
        }
    }
}
