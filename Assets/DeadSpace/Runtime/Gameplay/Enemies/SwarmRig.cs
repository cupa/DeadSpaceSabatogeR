namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>The swarm creature's model data (GameObjectSwarm): file, its one body zone, clips and sounds.</summary>
    public static class SwarmRig
    {
        public const string ModelFile = "models/swarm.m3g";
        /// <summary>Carries its run cycle's travel (GameObjectSwarm::init's setOffsetNode).</summary>
        public const string OffsetNode = "locator_offset";

        // Any hit kills it (GameObjectSwarm::onHit).
        public static readonly ZoneDefinition[] Zones =
        {
            new(BodyZone.Torso, new[] { "J_bottom", "J_middle", "J_top" }, "mesh_swarm", 0.1f, 0.14f, canSever: false),
        };

        public static class Clips
        {
            public const string Idle = "AC_STANDING_IDLE";
            public const string Run = "AC_RUN";
            public const string LeapIntro = "AC_ATTACK_LEAP_INTRO";
            public const string LeapLoop = "AC_ATTACK_LEAP_LOOP";
            public const string LeapAttach = "AC_ATTACK_LEAP_ATTACH";
            public const string Attached = "AC_ATTACH_LOOP";
            public const string Thrown = "AC_SWARM_THROWN";
            public const string Death = "AC_DEATH";
            public const string DeathAttached = "AC_DEATH_ATTACHED";
            /// <summary>Dropping from a ceiling vent: one of three (SPAWN_ROOF%i).</summary>
            public const string SpawnRoofPrefix = "AC_SPAWN_ROOF";
        }

        public static class Sounds
        {
            public const string Idle = "deadspace/swarm/idle";
            public const string Attack = "deadspace/swarm/attack";
            public const string Hit = "deadspace/swarm/hit";
            public const string Death = "deadspace/swarm/death";
            public const string Suckle = "deadspace/swarm/suckle";
        }
    }
}
