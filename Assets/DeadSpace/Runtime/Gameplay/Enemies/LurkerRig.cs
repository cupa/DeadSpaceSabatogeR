namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>
    /// Everything specific to the lurker's model data: file, body zones, clip names, sounds and the original's tuning
    /// (GameObjectLurker, DismembermentComponent::initLurker, ai::Action*Lurker, Tweaks 0x50c-0x580 and 0x884-0x8a8).
    /// Behaviour code refers to these names only through this class.
    /// </summary>
    public static class LurkerRig
    {
        public const string ModelFile = "models/lurker.m3g";
        // The model's own skin, and the uber lurker's (GameObjectLurker::init).
        public const string Texture = "textures/texture_lurker.m3g";
        public const string UberTexture = "textures/texture_lurker_uber.m3g";
        /// <summary>An unused skin in the iPad's HD art only (no model or data names it).</summary>
        public const string SuperTexture = "textures/texture_super_lurker.m3g";
        public const string ProjectileModelFile = "models/lurker_projectile.m3g";

        /// <summary>The projectile model's spinning node (its name is misspelt in the data).</summary>
        public const string ProjectileSpinNode = "lurker_pojectile";

        /// <summary>Body radius (Tweaks 0x540): the collision sphere sits this far off the surface.</summary>
        public const float Radius = 0.25f;

        // Each tentacle: health, damage passed on to the body (x), body damage when severed. The body is the core.
        public static readonly ZoneDefinition[] Zones = Build(tentacle: (10f, 2f, 15f), bodyHealth: 100f);

        /// <summary>The uber lurker's zones (Tweaks 0x898-0x8a4).</summary>
        public static readonly ZoneDefinition[] UberZones = Build(tentacle: (20f, 2f, 20f), bodyHealth: 200f);

        /// <summary>The three tentacles, the order the attack fires them in (ActionAttackLurker::onFireProjectilesTrigger).</summary>
        public static readonly BodyZone[] Tentacles = { BodyZone.TentacleLeft, BodyZone.TentacleMiddle, BodyZone.TentacleRight };

        /// <summary>Where each tentacle's projectile leaves from (same order as <see cref="Tentacles"/>).</summary>
        public static readonly string[] TentacleTips = { "Tentacle_Left_end", "Tentacle_mid_end", "Tentacle_Right_end" };

        private static ZoneDefinition[] Build((float Health, float Scale, float OnSever) tentacle, float bodyHealth) => new ZoneDefinition[]
        {
            new(BodyZone.TentacleLeft, new[] { "Chickentail", "Tentacle_Left_mid", "Tentacle_Left_end" }, "MESH_lurker_tentacle_left",
                tentacle.Health, 0.08f, true, tentacle.Scale, tentacle.OnSever),
            new(BodyZone.TentacleRight, new[] { "Chickentail", "Tentacle_Right_mid", "Tentacle_Right_end" }, "MESH_lurker_tentacle_right",
                tentacle.Health, 0.08f, true, tentacle.Scale, tentacle.OnSever),
            new(BodyZone.TentacleMiddle, new[] { "Chickentail", "Tentacle_mid_mid", "Tentacle_mid_end" }, "MESH_lurker_tentacle_mid",
                tentacle.Health, 0.08f, true, tentacle.Scale, tentacle.OnSever),
            new(BodyZone.Torso, new[] { "Pelvis", "Lback", "Midback", "Head" }, "MESH_lurker_body", bodyHealth, 0.17f, canSever: false),
        };

        public static class Clips
        {
            public const string PassiveIdle = "AC_PASSIVE_IDLE";
            public const string AggressiveIdle = "AC_AGGRESSIVE_IDLE";
            /// <summary>Tentacles out; played backwards to draw them in.</summary>
            public const string PassiveToAggressive = "AC_PASSIVE_TO_AGGRESSIVE";
            public const string Crawl = "AC_PASSIVE_CRAWL";
            /// <summary>The run (getRunAnimation), used when chasing.</summary>
            public const string Bound = "AC_PASSIVE_BOUND";
            public const string PreJump = "AC_PRE_JUMP";
            public const string JumpLaunch = "AC_JUMP_LAUNCH";
            public const string JumpIdle = "AC_JUMP_IDLE";
            public const string JumpLand = "AC_JUMP_LAND";
            public const string TurnLeft = "AC_TURN_180_LEFT";
            public const string TurnRight = "AC_TURN_180_RIGHT";
            public const string Attack = "AC_AGGRESSIVE_ATTACK";
            public const string Hit1 = "AC_HIT1";
            public const string Hit2 = "AC_HIT2";
            public const string Hit3 = "AC_HIT3";
            public const string SeverLeft = "AC_AMPUTATION_LEFT_TENTACLE";
            public const string SeverRight = "AC_AMPUTATION_RIGHT_TENTACLE";
            public const string SeverMiddle = "AC_AMPUTATION_MIDDLE_TENTACLE";
            public const string SpawnVent = "AC_SPAWN_VENT";
            public const string SpawnTram = "AC_SPAWN_TRAM";

            // Deaths by the surface it dies on (GameObjectLurker::startDeathSequence).
            public const string DeathFloor = "AC_DEATH_FLOOR";
            public const string Dead = "AC_DEAD";
            public const string DeathRoof = "AC_DEATH_ROOF";
            public const string DeathRoofFall = "AC_DEATH_ROOF_FALL";
            public const string DeathRoofLand = "AC_DEATH_ROOF_LAND";
            public const string DeathRoofDead = "AC_DEATH_ROOF_DEAD";
            public const string DeathWall = "AC_DEATH_LEFT_WALL";
            public const string DeathWallTransition = "AC_DEATH_LEFT_WALL_TRANSITION";
            public const string DeathWallFall = "AC_DEATH_LEFT_WALL_FALL";
            public const string DeathWallLand = "AC_DEATH_LEFT_WALL_LAND";
            public const string DeathWallDead = "AC_DEATH_LEFT_WALL_DEAD";

            // Leaping onto Isaac (ai::ActionGrappleLurker): crouch, flight, landing on him; the tug of war's
            // TOWARDS_SUCCESS / _FAILURE clips are scrubbed from Isaac's side.
            public const string IntoGrapple = "AC_MELEE_LURKER_INTO_GRAPPLE";
            public const string IntoGrappleAir = "AC_MELEE_LURKER_INTO_GRAPPLE_AIR";
            public const string IntoGrappleEnd = "AC_MELEE_LURKER_INTO_GRAPPLE_END";
            public const string GrappleHeldOff = "AC_MELEE_LURKER_GRAPPLE_SUCCESS_IDLE";
            public const string GrappleKilled = "AC_MELEE_LURKER_SUCCEED_LURKER_DEATH";
            public const string GrappleKill = "AC_MELEE_LURKER_FAIL_PLAYERDEATH";
            public const string GrappleKillLoop = "AC_MELEE_LURKER_FAIL_PLAYERDEATH_LOOP";
        }

        /// <summary>The attack clip's trigger that launches the projectiles.</summary>
        public const string FireTrigger = "fire_projectiles";

        /// <summary>Sound events (GameObjectLurker::get*SFX).</summary>
        /// <summary>The bones the grapple's killing swipe is drawn between (getGrappleSwipeLocatorA / B).</summary>
        public const string SwipeLocatorA = "Tentacle_Left_mid";
        public const string SwipeLocatorB = "Tentacle_Right_mid";

        /// <summary>Clip triggers in the grapple endings.</summary>
        public const string GrappleAmputateTrigger = "amputate_tentacles";
        public const string GrappleFailTrigger = "grapple_fail";
        public const string GrappleDropTrigger = "drop_pickup";

        public static class Sounds
        {
            public const string Grapple = "deadspace/lurker/grapple";
            public const string GrappleCut = "deadspace/ripper_blade/hit_flesh";
            public const string Taunt = "deadspace/lurker/taunt";
            public const string Attack = "deadspace/lurker/attack";
            public const string Hit = "deadspace/lurker/hit";
            public const string Death = "deadspace/lurker/death";
            public const string Growl = "deadspace/lurker/growl";
        }

        /// <summary>The original's tuning.</summary>
        public static class Tuning
        {
            /// <summary>Crawling and chasing speed, m/s (Tweaks 0x50c).</summary>
            public const float MoveSpeed = 3f;
            /// <summary>Turn rate, degrees/s (Tweaks 0x518: 6.284 rad/s).</summary>
            public const float TurnSpeed = 6.284f * UnityEngine.Mathf.Rad2Deg;
            /// <summary>Flight speed of a jump between surfaces, m/s (Tweaks 0x514).</summary>
            public const float JumpSpeed = 5f;
            /// <summary>Path nodes the lurker picks to shoot from: this far from the player (Tweaks 0x530 / 0x534).</summary>
            public const float AttackNodeMin = 4f, AttackNodeMax = 10f;
            /// <summary>A chase ends this close to the player (ActionDecideLurker::startChasePlayer) or after this long.</summary>
            public const float ChaseArrival = 2.4f, ChaseTimeout = 8f;
            /// <summary>Volleys per attack sequence (Tweaks 0x564).</summary>
            public const int VolleysPerSequence = 2;
            /// <summary>
            /// ActionDecideLurker::startGrapple: a quarter of decisions (Tweaks 0x57c / 0x580) try a leap onto the
            /// player within 4.5 m (0x584), on the same plane (up vectors' dot > 0.98) and in sight.
            /// </summary>
            public const float GrappleChance = 0.25f, GrappleRange = 4.5f, GrapplePlane = 0.98f;
            /// <summary>ActionGrappleLurker::start: it lands on the player from this far in front of him.</summary>
            public const float GrappleDistance = 2.43f;
            /// <summary>Pause with tentacles out before the first volley (ActionAttackSequenceLurker::onAnimEnd).</summary>
            public const float PauseBeforeAttack = 1f;
            /// <summary>A volley only leaves when the player is within 60° of the lurker's facing (cosine).</summary>
            public const float FireFacing = 0.5f;
            /// <summary>Projectile speed m/s and damage (GameObjectProjectileLurker: Tweaks 0x570 / 0x574), lifetime s.</summary>
            public const float ProjectileSpeed = 4f, ProjectileDamage = 20f, ProjectileLifetime = 10f;
            /// <summary>Damage to the body while the tentacles are drawn in (Tweaks 0x894, uber 0x8a8).</summary>
            public const float HiddenDamageScale = 0.5f;
            /// <summary>No new hit reaction within this long of the last (getDamageSuppressionCooldown, Tweaks 0x9bc).</summary>
            // GameObjectLurker::getDamageSuppressionThreshold / Cooldown (Tweaks 0x994, 0x9bc): after a second of
            // reacting it shrugs hits off for two. The uber kind has no such limit (0x998: -1).
            public const float ReactionThreshold = 1f;
            public const float ReactionSuppression = 2f;
            /// <summary>Vent and tram entrances leave it this far ahead of where it climbs out (Tweaks 0x578).</summary>
            public const float SpawnForward = 1f;
            /// <summary>Falls at this rate when it dies on a wall or ceiling (Tweaks 0x414).</summary>
            public const float FallGravity = 10f;
            /// <summary>A lurker that fell to its death is removed this long after landing (Tweaks 0x428, ms).</summary>
            public const float FallenCorpseTime = 10f;
            /// <summary>Stasis slows it to a tenth (Tweaks 0x108-0x110).</summary>
            public const float StasisFactor = 0.1f;
        }
    }
}
