namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>
    /// Everything specific to the slasher's model data: file, body zones (bone chains, submeshes, health)
    /// and clip names. Behaviour code refers to these names only through this class.
    /// Zone values are the original's (DismembermentComponent::initSlasher, Tweaks 0x834-0x880).
    /// </summary>
    public static class SlasherRig
    {
        public const string ModelFile = "models/slasher.m3g";
        // The model's own skin and the ones swapped in for some slashers (GameObjectSlasher::init).
        public const string Texture = "textures/texture_slasher.m3g";
        public const string AltTexture = "textures/texture_slasher_alt.m3g";
        public const string UberTexture = "textures/texture_slasher_uber.m3g";

        /// <summary>Collision radius of the body (original tuning).</summary>
        public const float Radius = 0.45f;

        /// <summary>Carries the root motion of clips authored in place (GameObjectSlasher's AnimPlayer3D::setOffsetNode).</summary>
        public const string OffsetNode = "locator_offset";

        // Each limb: health, damage passed on to the torso (x), torso damage when severed.
        public static readonly ZoneDefinition[] Zones = Build(
            head: (10f, 2f, 30f), arm: (10f, 2f, 25f), leg: (10f, 2f, 10f), torsoHealth: 100f);

        /// <summary>The uber slasher's zones (same tweak block, 0x85c-0x880).</summary>
        public static readonly ZoneDefinition[] UberZones = Build(
            head: (10f, 2f, 20f), arm: (10f, 3f, 10f), leg: (10f, 3f, 10f), torsoHealth: 200f);

        private static ZoneDefinition[] Build((float Health, float Scale, float OnSever) head, (float Health, float Scale, float OnSever) arm,
            (float Health, float Scale, float OnSever) leg, float torsoHealth) => new ZoneDefinition[]
        {
            new(BodyZone.Head, new[] { "head" }, "MESH_head", head.Health, 0.16f, true, head.Scale, head.OnSever),
            new(BodyZone.ArmLeft, new[] { "Lshoulder", "Lelbow", "Lwrist", "Lhand" }, "MESH_arm_left", arm.Health, 0.09f, true, arm.Scale, arm.OnSever),
            new(BodyZone.ArmRight, new[] { "Rshoulder", "Relbow", "Rwrist", "Rhand" }, "MESH_arm_right", arm.Health, 0.09f, true, arm.Scale, arm.OnSever),
            new(BodyZone.LegLeft, new[] { "Lthigh", "Lknee", "Lankle" }, "MESH_leg_left", leg.Health, 0.11f, true, leg.Scale, leg.OnSever),
            new(BodyZone.LegRight, new[] { "Rthigh", "Rknee", "Rankle" }, "MESH_leg_right", leg.Health, 0.11f, true, leg.Scale, leg.OnSever),
            new(BodyZone.Torso, new[] { "Pelvis", "Lback", "Midback" }, "MESH_torso", torsoHealth, 0.22f, canSever: false),
        };

        public static class Clips
        {
            public const string Idle = "AC_STANDING_IDLE";
            public const string Walk = "AC_WALK";
            public const string Run = "AC_RUN";
            public const string CombatIdle = "AC_COMBAT_IDLE";

            // Sidesteps (ai::ActionStrafe): looping from afar, a single wide step when close.
            public const string StrafeLeft = "AC_STRAFE_LEFT";
            public const string StrafeRight = "AC_STRAFE_RIGHT";
            public const string StrafeLeftCombat = "AC_STRAFE_LEFT_COMBAT";
            public const string StrafeRightCombat = "AC_STRAFE_RIGHT_COMBAT";

            // Backing off after a swing (ai::ActionRetreatSlasher).
            public const string IdleToCombatRetreat = "AC_IDLE_TO_COMBAT_RETREAT";
            public const string CombatRetreat = "AC_COMBAT_RETREAT";
            public const string CombatIdleToStandingIdle = "AC_COMBAT_IDLE_TO_STANDING_IDLE";

            // Headless, it lashes about blindly (ai::ActionHeadlessRage).
            public const string HeadlessRageIntro = "AC_HEADLESS_RAGE_INTRO";
            public const string HeadlessRageLoop = "AC_HEADLESS_RAGE_LOOP";
            public const string AttackLeft = "AC_ATTACK_STANDING_LEFT";
            public const string AttackRight = "AC_ATTACK_STANDING_RIGHT";
            public const string HitTorso = "AC_HIT_STANDING_TORSO";
            public const string HitLegLeft = "AC_HIT_STANDING_LEFTLEG";
            public const string HitLegRight = "AC_HIT_STANDING_RIGHTLEG";
            public const string SeverArmLeft = "AC_AMPUTATION_STANDING_LEFTARM";
            public const string SeverArmRight = "AC_AMPUTATION_STANDING_RIGHTARM";
            public const string SeverHead = "AC_AMPUTATION_STANDING_HEAD";
            public const string Death = "AC_DEATH_STANDING";
            public const string Dead = "AC_DEAD";

            public const string StandToCrawl = "AC_STANDING_TO_CRAWL";
            public const string CrawlIdle = "AC_CRAWLING_IDLE";
            public const string Crawl = "AC_CRAWL";
            public const string CrawlAttackLeft = "AC_ATTACK_CRAWLING_LEFT";
            public const string CrawlAttackRight = "AC_ATTACK_CRAWLING_RIGHT";
            public const string CrawlSeverArmLeft = "AC_AMPUTATION_CRAWLING_LEFTARM";
            public const string CrawlSeverArmRight = "AC_AMPUTATION_CRAWLING_RIGHTARM";
            public const string CrawlSeverHead = "AC_AMPUTATION_CRAWLING_HEAD";
            public const string CrawlDeath = "AC_DEATH_CRAWLING";

            // Scripted entrances and exits (GameObjectSlasher::initPostSpawn, ::scurryTo).
            public const string VentSideFront = "AC_SPAWN_VENT_FRONT";
            public const string VentSideLeft = "AC_SPAWN_VENT_LEFT";
            public const string VentSideRight = "AC_SPAWN_VENT_RIGHT";
            public const string VentAboveFalling = "AC_SPAWN_VENT_ABOVE_FALLING";
            public const string VentAboveLand = "AC_SPAWN_VENT_ABOVE_LAND";
            public const string VentFloor = "AC_SPAWN_VENT_FLOOR";
            // Up over the tram's rail from outside (SpawnMode climb_over).
            public const string ClamberOverRails = "AC_CLAMBER_OVER_RAILS";
            public const string ScurryForwards = "AC_SCURRY_FORWARDS";
            public const string ScurryEnterGrate = "AC_SCURRY_ENTER_GRATE";
            public const string ScurryExitGrate = "AC_SCURRY_EXIT_GRATE";
            public const string StandingIdle = "AC_STANDING_IDLE";

            // Lying as a corpse until the player comes close (ai::ActionPlayDead).
            public const string PlayDead = "AC_PLAY_DEAD";
            public const string PlayDeadGetUp = "AC_PLAY_DEAD_GETUP";

            // Grabbing Isaac (ai::ActionGrappleSlasher); the struggle poses (GRAPPLE_POSE_A / _B) are driven from
            // Isaac's side.
            public const string IntoGrapple = "AC_MELEE_SLASHER_INTO_GRAPPLE";
            public const string PlayDeadAttack = "AC_PLAY_DEAD_ATTACK";
            public const string GrappleThrown = "AC_MELEE_SLASHER_SUCCEED_LEFT_ARM";
            public const string GrappleKill = "AC_MELEE_SLASHER_FAIL_PLAYERDEATH";
        }

        /// <summary>The bones the grapple's swipe runs between (getGrappleSwipeLocatorA / B): its left arm.</summary>
        public const string SwipeLocatorA = "Lshoulder";
        public const string SwipeLocatorB = "Lelbow";

        /// <summary>Clip triggers in the grapple endings: Isaac's blade takes the arm; the kill lands.</summary>
        public const string GrappleAmputateTrigger = "amputate_left_arm";
        public const string GrappleFailTrigger = "grapple_fail";

        /// <summary>Animation window in which an attack can hit (from the model's .bin data).</summary>
        public const string DamageWindow = "deal_damage";

        /// <summary>A single damage moment ("deal_damage:N", N the swipe's arc), as the headless rage clips mark theirs.</summary>
        public const string DamageTrigger = "deal_damage";

        /// <summary>Sound events (sounds/soundBase.sb).</summary>
        public static class Sounds
        {
            public const string Ambient = "deadspace/slasher/ambient";
            public const string Charge = "deadspace/slasher/charge";
            public const string Attack = "deadspace/slasher/attack";
            public const string Damaged = "deadspace/slasher/damaged";
            public const string Death = "deadspace/slasher/death";
            public const string Headless = "deadspace/slasher/headless";
            /// <summary>A play-dead slasher getting up (ai::ActionPlayDead::playStinger).</summary>
            public const string PlayDeadStinger = "deadspace/stingers/stingers_long/stinger_long";
            public const string Grab = "deadspace/slasher/grab";
            /// <summary>The arm coming off as Isaac breaks free.</summary>
            public const string GrappleCut = "deadspace/ripper_blade/hit_flesh";
        }
    }
}
