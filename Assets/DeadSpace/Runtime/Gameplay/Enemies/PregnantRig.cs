namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>
    /// The pregnant's model data (GameObjectPregnant). Zones are the original's (DismembermentComponent::initPregnant,
    /// Tweaks 0x8fc-0x948): a torso carrying the swarm-filled belly, two arms and two legs.
    /// </summary>
    public static class PregnantRig
    {
        public const string ModelFile = "models/pregnant.m3g";
        public const string Texture = "textures/texture_pregnant.m3g";
        public const string UberTexture = "textures/texture_pregnant_uber.m3g";
        public const float Radius = 0.4f;

        /// <summary>The belly: hits near it burst it, and the swarm comes out of it.</summary>
        public const string BellyNode = "J_upper_sack";

        /// <summary>Where the swarm comes out (GameObjectPregnant::updateSpawning).</summary>
        public const string SpawnNode = "J_lower_sack";

        public static readonly ZoneDefinition[] Zones = Build(torso: 200f, arm: (20f, 2f, 25f), leg: (10f, 2f, 10f));
        public static readonly ZoneDefinition[] UberZones = Build(torso: 300f, arm: (30f, 2f, 25f), leg: (10f, 2f, 10f));

        private static ZoneDefinition[] Build(float torso, (float Health, float Scale, float OnSever) arm, (float Health, float Scale, float OnSever) leg) =>
            new ZoneDefinition[]
            {
                new(BodyZone.Torso, new[] { "J_pelvis", "J_spine", "J_upper_sack", "J_head" }, "mesh_preg_torso", torso, 0.3f, canSever: false),
                new(BodyZone.ArmLeft, new[] { "J_Left_upper_arm", "J_Left_lower_arm", "J_Left_hand" }, "mesh_preg_arm_left", arm.Health, 0.1f, true, arm.Scale, arm.OnSever),
                new(BodyZone.ArmRight, new[] { "J_Right_upper_arm", "J_Right_lower_arm", "J_Right_hand" }, "mesh_preg_arm_right", arm.Health, 0.1f, true, arm.Scale, arm.OnSever),
                new(BodyZone.LegLeft, new[] { "J_Left_upper_leg", "J_Left_lower_leg", "J_Left_Foot" }, "mesh_preg_leg_left", leg.Health, 0.12f, true, leg.Scale, leg.OnSever),
                new(BodyZone.LegRight, new[] { "J_Right_upper_leg", "J_Right_lower_leg", "J_Right_foot" }, "mesh_preg_leg_right", leg.Health, 0.12f, true, leg.Scale, leg.OnSever),
            };

        /// <summary>Carries the travel of its clips (GameObjectPregnant::init's setOffsetNode).</summary>
        public const string OffsetNode = "locator_offset";

        public static class Clips
        {
            public const string Idle = "AC_STANDING_IDLE";
            public const string Walk = "AC_WALK";
            public const string Run = "AC_RUN";
            public const string CrawlIdle = "AC_CRAWLING_IDLE";
            public const string Crawl = "AC_CRAWL";
            public const string StrafeLeft = "AC_STRAFE_LEFT";
            public const string StrafeRight = "AC_STRAFE_RIGHT";
            public const string AttackRight = "AC_ATTACK_STANDING_RIGHT";
            public const string AttackBoth = "AC_ATTACK_STANDING_BOTH";
            public const string CrawlAttackLeft = "AC_ATTACK_CRAWLING_LEFT";
            public const string CrawlAttackRight = "AC_ATTACK_CRAWLING_RIGHT";
            public const string HitTorso = "AC_HIT_STANDING_TORSO_SPAWN";
            public const string HitLeft = "AC_HIT_STANDING_LEFTSIDE";
            public const string HitRight = "AC_HIT_STANDING_RIGHTSIDE";
            public const string HitHead = "AC_HIT_STANDING_HEAD";
            public const string HitCrawling = "AC_HIT_CRAWLING";
            public const string SeverLegs = "AC_AMPUTATE_STANDING_LEGS";
            public const string SuicideSpawn = "AC_SUICIDE_SPAWN";
            public const string Death = "AC_DEATH_STANDING";
            public const string CrawlDeath = "AC_DEATH_CRAWLING";
            public const string VentAboveFalling = "AC_SPAWN_VENT_ABOVE_FALLING";
            public const string VentAboveLand = "AC_SPAWN_VENT_ABOVE_LAND";
            public const string SpawnTram = "AC_SPAWN_TRAM";
        }

        public const string DamageWindow = "deal_damage";

        public static class Sounds
        {
            public const string Idle = "deadspace/pregnant/idle";
            public const string Roar = "deadspace/pregnant/roar";
            public const string Attack = "deadspace/pregnant/attack";
            public const string Hit = "deadspace/pregnant/hit";
            public const string Death = "deadspace/pregnant/death";
        }
    }
}
