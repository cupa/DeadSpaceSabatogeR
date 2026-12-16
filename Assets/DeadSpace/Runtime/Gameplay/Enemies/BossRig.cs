namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>The final boss's damage zones, in the original's order (DismembermentComponent::initBoss).</summary>
    public enum BossZone
    {
        Body,
        Neck1,
        Neck2,
        Neck3,
        Neck4,
        Torso,
        ShoulderLeft,
        ShoulderRight,
        ArmLeft,
        ArmRight,
        Final,
        Tongue,
    }

    /// <summary>
    /// The final boss's model data and tuning (GameObjectBoss, the ai::ActionBoss* actions, Tweaks 0x780-0x820).
    /// </summary>
    public static class BossRig
    {
        public const string ModelFile = "models/boss.m3g";
        public const string BloodFile = "models/fx_boss_blood.m3g";
        public const string NeedleFile = "models/fx_boss_projectile_needle.m3g";
        public const string SpikeballFile = "models/fx_boss_projectile_spikeball.m3g";
        public const string CarrieHeadFile = "models/carrie_head.m3g";
        public const string NeedleFlight = "AC_NEEDLEFLIGHT";
        public const string SpikeballFlight = "AC_SPIKEBALLFLIGHT";
        /// <summary>The ending clips, which its blood plays along with.</summary>
        public const string CinematicPrefix = "AC_CINEMATIC_";

        /// <summary>One damage zone: the joint its hitbox sits on, the submesh that shows it, and its health.</summary>
        public readonly struct Zone
        {
            public readonly BossZone Id;
            public readonly string Bone;
            public readonly string Submesh;
            public readonly float Health;
            public readonly float Radius;

            public Zone(BossZone id, string bone, string submesh, float health, float radius)
            {
                Id = id;
                Bone = bone;
                Submesh = submesh;
                Health = health;
                Radius = radius;
            }
        }

        // Neck 50 (0x788), torso 100 (0x790), shoulders 100 (0x798), spitting arms 200 (0x7a0), final 200 (0x7a8).
        public const float NeckHealth = 50f;
        public const float TorsoHealth = 100f;
        public const float ShoulderHealth = 100f;
        public const float ArmHealth = 200f;
        public const float FinalHealth = 200f;

        // Each zone's hit sphere around its joint (DismembermentComponent::initBoss, createRagdollSegment's radius):
        // neck 1 (0x784), torso 2 (0x78c), shoulders 3 (0x794), spitting arms 1.2 (0x79c), final 1.2 (0x7a4).
        public const float NeckRadius = 1f;
        public const float TorsoRadius = 2f;
        public const float ShoulderRadius = 3f;
        public const float ArmRadius = 1.2f;
        public const float FinalRadius = 1.2f;

        public static readonly Zone[] Zones =
        {
            new(BossZone.Neck1, "J_weakpoint_neck_01", "mesh_weakpoint_neck_01", NeckHealth, NeckRadius),
            new(BossZone.Neck2, "J_weakpoint_neck_02", "mesh_weakpoint_neck_02", NeckHealth, NeckRadius),
            new(BossZone.Neck3, "J_weakpoint_neck_03", "mesh_weakpoint_neck_03", NeckHealth, NeckRadius),
            new(BossZone.Neck4, "J_weakpoint_neck_04", "mesh_weakpoint_neck_04", NeckHealth, NeckRadius),
            new(BossZone.Torso, "J_weakpoint_torso", "mesh_weakpoint_torso", TorsoHealth, TorsoRadius),
            new(BossZone.ShoulderLeft, "J_branch_left_weakpoint", "mesh_weakpoint_shoulder_left", ShoulderHealth, ShoulderRadius),
            new(BossZone.ShoulderRight, "J_branch_right_weakpoint", "mesh_weakpoint_shoulder_right", ShoulderHealth, ShoulderRadius),
            new(BossZone.ArmLeft, "J_left_spittingarm_spitter", null, ArmHealth, ArmRadius),
            new(BossZone.ArmRight, "J_right_spittingarm_spitter", null, ArmHealth, ArmRadius),
            new(BossZone.Final, "J_weakpoint_final", "mesh_weakpoint_final", FinalHealth, FinalRadius),
        };

        // The tethers: the arms that hold it to the reactor, shown until phase 4 (GameObjectBoss::showTethers).
        public const string TetherLeft = "mesh_boss_attatchement_arm_left";
        public const string TetherRight = "mesh_boss_attatchement_arm_right";

        // Nodes (GameObjectBoss::init).
        public const string TorsoController = "J_torsocontroller";
        public const string NeedleArmController = "J_needlearmcontroller";
        public const string CutsceneCamera = "locator_camera_cutscenes";
        public const string DeathCamera = "End_Death_Camera_locator";
        public const string IsaacSnap = "Isaac_Snap_Locator";
        public const string Mouth = "J_sarlacc_mouth";
        public const string SpitterLeft = "J_left_spittingarm_spitter";
        public const string SpitterRight = "J_right_spittingarm_spitter";
        // The tongue, swept for hits while an attack window is open (GameObjectBoss::updateHit).
        public static readonly string[] Tongue = { "J_head", "J_tongue_01", "J_tongue_02" };
        public const float TongueRadius = 0.6f;
        // Isaac's helmets in its model for the ending (MESH_isaac_helmet_N, N = suit).
        public const string HelmetFormat = "MESH_isaac_helmet_{0}";

        public static class Clips
        {
            public const string Intro = "AC_INTRO_REVEAL_INTO_PHASE_1_TONGUEATTACK";
            public const string ToPhase2 = "AC_PHASE_1_TRANSITION_TO_PHASE_2_WEAKPOINTDESTROYED";
            public const string ToPhase3 = "AC_PHASE_2_TRANSITION_TO_PHASE_3_WEAKPOINTDESTROYED";
            public const string ToPhase4 = "AC_PHASE_3_TRANSITION_TO_PHASE_4_DRILLDAMAGE";
            public const string IdleFormat = "AC_PHASE_{0}_TONGUEATTACK_IDLE";
            public const string SweepLeft = "AC_PHASE_1_TONGUESWEEPATTACK_LEFT";
            public const string SweepRight = "AC_PHASE_1_TONGUESWEEPATTACK_RIGHT";
            public const string ToNeedles = "AC_PHASE_1_TRANSITION_TONGUEATTACK_TO_NEEDLESHOT";
            public const string NeedleIdle = "AC_PHASE_1_NEEDLESHOT_IDLE";
            public const string NeedleAttack = "AC_PHASE_1_NEEDLESHOT_ATTACK";
            public const string FromNeedles = "AC_PHASE_1_TRANSITION_NEEDLESHOT_TO_TONGUEATTACK";
            public const string SlamWindup = "AC_PHASE_1_TONGUEATTACK_SLAM_WINDUP";
            public const string SlamAttack = "AC_PHASE_1_TONGUEATTACK_SLAM_ATTACK";
            public const string SlamRecover = "AC_PHASE_1_TONGUEATTACK_SLAM_DAMAGE_TO_TONGUEATTACK";
            public const string SlamDamageFormat = "AC_PHASE_{0}_TONGUEATTACK_SLAM_DAMAGE";
            public const string ExposedFormat = "AC_PHASE_{0}_WEAKPOINTEXPOSED_IDLE";
            public const string UnexposeFormat = "AC_PHASE_{0}_TRANSITION_WEAKPOINTEXPOSED_TO_TONGUEATTACK";
            public const string LeftDestroyedFormat = "AC_PHASE_{0}_TRANSITION_LEFT_WEAKPOINTDESTROYED_TO_TONGUEATTACK";
            public const string RightDestroyedFormat = "AC_PHASE_{0}_TRANSITION_RIGHT_WEAKPOINTDESTROYED_TO_TONGUEATTACK";
            public const string ToStab = "AC_PHASE_2_TRANSITION_TONGUEATTACK_TO_TONGUESTAB";
            public const string StabIdle = "AC_PHASE_2_TONGUESTAB_IDLE";
            public const string StabAttack = "AC_PHASE_2_TONGUESTAB_ATTACK";
            public const string FromStab = "AC_PHASE_2_TRANSITION_TONGUESTAB_TO_TONGUEATTACK";
            public const string SpawnEnemies = "AC_PHASE_2_SPAWN_ENEMIES";
            public const string ToSpit = "AC_PHASE_3_TRANSITION_TONGUEATTACK_TO_ACIDSPIT";
            public const string SpitIdle = "AC_PHASE_3_ACIDSPIT_IDLE";
            public const string SpitAttack = "AC_PHASE_3_ACIDSPIT_ATTACK";
            public const string FromSpit = "AC_PHASE_3_TRANSITION_ACIDSPIT_TO_TONGUEATTACK";
            public const string TongueAttack = "AC_PHASE_3_TONGUEATTACK_ATTACK";
            public const string ToPanel = "AC_PHASE_3_TRANSITION_TONGUEATTACK_TO_PANELEXPOSED";
            public const string PanelIdle = "AC_PHASE_3_PANELEXPOSED_IDLE";
            public const string FromPanel = "AC_PHASE_3_TRANSITION_PANELEXPOSED_TO_TONGUEATTACK";
            public const string Success = "AC_CINEMATIC_SUCCESS";
            public const string SuccessLoop = "AC_CINEMATIC_SUCCESS_LOOP";
            public const string Failure = "AC_CINEMATIC_FAILURE";
            public const string FailureLoop = "AC_CINEMATIC_FAILURE_LOOP";
        }

        /// <summary>Isaac's side of the ending (GameObjectPlayable::doGenericAnim).</summary>
        public static class IsaacClips
        {
            public const string Success = "AC_FINAL_CINEMATIC_SUCCESS";
            public const string Failure = "AC_FINAL_CINEMATIC_FAILURE";
        }

        public static class Sounds
        {
            public const string Idle = "deadspace/boss/idle";
            public const string Inhale = "deadspace/boss/inhale";
            public const string Pain = "deadspace/boss/pain";
            public const string Roar = "deadspace/boss/roar";
            public const string Scream = "deadspace/boss/scream";
            public const string Slam = "deadspace/boss/slam";
            public const string Spit = "deadspace/boss/spit";
            public const string Stab = "deadspace/boss/stab";
            public const string Stun = "deadspace/boss/stun";
            public const string Explode = "deadspace/exploder/explode";
            public const string Drill = "deadspace/cinematics/boss_drill";
            public const string Lose = "deadspace/cinematics/boss_lose";
            public const string Win = "deadspace/cinematics/boss_win";
            public const string PanelBlocked = "deadspace/cinematics/boss_panel_blocked";
            public const string PanelReblocked = "deadspace/cinematics/boss_panel_reblocked";
            public const string PanelUnblocked = "deadspace/cinematics/boss_panel_unblocked";
            public const string CreditsKarrie = "deadspace/cinematics/credits_karrie";
            public const string CreditsTyler = "deadspace/cinematics/credits_tyler";
            public const string PanelActivate = "deadspace/props/control_panels/activate";
        }

        /// <summary>Tuning (Tweaks 0x780-0x820; times in seconds).</summary>
        public static class Tuning
        {
            /// <summary>How fast it turns to follow Isaac: 0.785 rad/s (0x780).</summary>
            public const float YawSpeed = 45f;

            // Projectiles (GameObjectProjectileBoss): 6 m/s (0x7ac); a needle does 25 (0x7b4), the acid ball 75 (0x7b8).
            public const float ProjectileSpeed = 6f;
            public const float NeedleDamage = 25f;
            public const float SpikeballDamage = 75f;

            // The tongue's blows (GameObjectBoss::updateHit): the slam 75 (0x7c0), the sweeps 50 (0x7c4), the stab 50
            // (0x7c8), the phase-3 lash 75 (0x7cc).
            public const float SlamDamage = 75f;
            public const float SweepDamage = 50f;
            public const float StabDamage = 50f;
            public const float LashDamage = 75f;

            // The slam's wind-up is slowed down to give Isaac time on the necks: half speed in phase 1, 0.75 in 2.
            public const float WindupSpeedPhase1 = 0.5f;
            public const float WindupSpeedPhase2 = 0.75f;
            // How long the stunned boss keeps its weak point open: 15 s in phase 1, 10 s in 2 (0x7dc, 0x7e0).
            public const float ExposedPhase1 = 15f;
            public const float ExposedPhase2 = 10f;
            // Needle volleys: 0.8 s / 0.5 s apart (0x7e4, 0x7e8), three of them (0x7ec, 0x7f0).
            public const float NeedleGapPhase1 = 0.8f;
            public const float NeedleGapPhase2 = 0.5f;
            public const int NeedleVolleys = 3;
            // Three stabs 2 s apart (0x7f4, 0x7f8); three acid balls 1.5 s apart (0x7fc, 0x800).
            public const int Stabs = 3;
            public const float StabGap = 2f;
            public const int Spits = 3;
            public const float SpitGap = 1.5f;
            // The reactor panel stays open 5 s (0x804); phase 4 gives Isaac 15 s (0x808).
            public const float PanelOpen = 5f;
            public const float FinalWindow = 15f;
            // Idles between attacks: 2 s after each phase's opening (0x80c-0x814), then 3, 2 and 1 s (0x818-0x820).
            public const float IntroIdle = 2f;
            public static readonly float[] Idle = { 3f, 2f, 1f };
            // The camera eases between Isaac and the cutscene view over 1.5 s (GameObjectBoss::stateTransitionCamera).
            public const float CameraBlend = 1.5f;
        }
    }
}
