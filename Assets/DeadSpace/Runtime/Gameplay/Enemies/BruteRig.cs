namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>
    /// The brute's model data (GameObjectBrute). Zones are the original's (DismembermentComponent::initBrute, Tweaks
    /// 0x94c-0x980): its limbs pass no damage on to the body, which has 750 (1000 for an uber).
    /// </summary>
    public static class BruteRig
    {
        public const string ModelFile = "models/brute.m3g";
        public const string Texture = "textures/texture_brute.m3g";
        public const string UberTexture = "textures/texture_brute_uber.m3g";
        /// <summary>An unused skin in the iPad's HD art only (no model or data names it).</summary>
        public const string SuperTexture = "textures/texture_super_brute.m3g";
        public const string SpitFile = "models/fx_brute_projectile_spit.m3g";

        /// <summary>Collision radius and height (Tweaks 0x5b0, 0x5ac).</summary>
        public const float Radius = 1.2f;
        public const float Height = 2.8f;

        public static readonly ZoneDefinition[] Zones = Build(750f, 175f, 75f);
        public static readonly ZoneDefinition[] UberZones = Build(1000f, 250f, 125f);

        private static ZoneDefinition[] Build(float body, float limb, float onSever) => new ZoneDefinition[]
        {
            new(BodyZone.Torso, new[] { "Pelvis", "Lback", "Midback", "Head" }, "mesh_brute_body", body, 0.55f, canSever: false),
            new(BodyZone.ArmLeft, new[] { "Lclavicle", "Lshoulder", "Lelbow", "Lwrist" }, "mesh_brute_left_arm", limb, 0.22f, true, 0f, onSever),
            new(BodyZone.ArmRight, new[] { "Rclavicle", "Rshoulder", "Relbow", "Rwrist" }, "mesh_brute_right_arm", limb, 0.22f, true, 0f, onSever),
            new(BodyZone.LegLeft, new[] { "Lthigh", "Lknee", "Lankle" }, "mesh_brute_left_leg", limb, 0.24f, true, 0f, onSever),
            new(BodyZone.LegRight, new[] { "Lthigh1", "Lknee1", "Lankle1" }, "mesh_brute_right_leg", limb, 0.24f, true, 0f, onSever),
        };

        public static class Clips
        {
            public const string Idle = "AC_PASSIVE_IDLE";
            public const string DefensiveIdle = "AC_DEFENSIVE_IDLE";
            public const string Walk = "AC_WALK";
            public const string Run = "AC_RUN";
            public const string PrepareCharge = "AC_PREPARE_T0_CHARGE";
            public const string ChargeHit = "AC_CHARGE_SUCCESS";
            public const string AttackLeft = "AC_DEFENSIVE_ATTACK_LEFT_ARM";
            public const string AttackRight = "AC_DEFENSIVE_ATTACK_RIGHT_ARM";
            public const string HitFront = "AC_HIT_FRONT_BODY";
            public const string HitRearLeftArm = "AC_HIT_REAR_LEFT_ARM";
            public const string HitRearRightArm = "AC_HIT_REAR_RIGHT_ARM";
            public const string HitRearLeftLeg = "AC_HIT_REAR_LEFT_LEG";
            public const string HitRearRightLeg = "AC_HIT_REAR_RIGHT_LEG";
            public const string SeverLeftLeg = "AC_AMPUTATE_LEFT_LEG";
            public const string SeverRightLeg = "AC_AMPUTATE_RIGHT_LEG";
            public const string Crawl = "AC_CRAWL";
            public const string CrawlIdle = "AC_CRAWL_IDLE";
            public const string CrawlAttack = "AC_CRAWLING_ATTACK_LEFT_ARM";
            public const string CrawlShoot = "AC_CRAWLING_SHOOT";
            public const string HitCrawling = "AC_HIT_CRAWLING_BODY";
            public const string Death = "AC_DEATH";
            public const string CrawlDeath = "AC_CRAWL_DEATH";
            public const string Intro = "AC_BRUTE_INTRO";
            public const string TurnLeft = "AC_TURN_180_LEFT";
            public const string TurnRight = "AC_TURN_180_RIGHT";
        }

        public const string DamageWindow = "deal_damage";
        /// <summary>The node carrying its clips' travel (PREPARE_T0_CHARGE, CHARGE_SUCCESS).</summary>
        public const string OffsetNode = "locator_offset";
        /// <summary>The appearance of the card its teeth are drawn on ("brute"; "brute_mesh_new_brute" in the HD model).</summary>
        public const string TeethMaterial = "brute";
        /// <summary>Where a brute_intro brute stands (ActionIntroSequenceBrute: findClosestLocator).</summary>
        public const string IntroLocator = "brute_locator";

        public static class Sounds
        {
            public const string Idle = "deadspace/brute/idle";
            public const string Roar = "deadspace/brute/roar";
            public const string Attack = "deadspace/brute/attack";
            public const string Hit = "deadspace/brute/hit";
            public const string Death = "deadspace/brute/death";
        }
    }
}
