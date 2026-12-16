using System;

namespace DeadSpace.Formats.Audio
{
    /// <summary>
    /// What the FMOD project doesn't say about an event, as the Android release's sound table has it, by group:
    /// spoken lines are type 2 (one voice stream); footsteps and kinesis are unpositioned (mode 0); creatures, doors,
    /// lift machinery and impacts are positional (mode 2, culled out of range); everything else pans (mode 1). Also
    /// the tracks each music cue plays (the FMOD music system isn't modelled; the Android table names them).
    /// </summary>
    public static class FmodSoundRules
    {
        private static readonly string[] SpokenGroups =
            { "vandal", "tyler", "insider", "sabotage", "lockdown", "cut_limbs", "suit", "cinematics", "pa" };

        private static readonly string[] PositionalGroups =
            { "slasher", "lurker", "exploder", "pregnant", "swarm", "brute", "ripper_blade", "props/door", "horror/tells" };

        private static readonly string[] PositionalEvents =
        {
            "player/attack", "player/damage", "props/elevator/elevator_loop", "props/elevator/elevator_start",
            "props/elevator/elevator_stop", "props/brute_smash", "props/bench_open", "props/bench_close",
            "horror/drips", "horror/crying", "horror/laughing", "horror/sequences/scurry", "horror/sequences/vent_run",
            "ambient/metal_stress", "ambient/door_pound", "ambient/locker_pound",
            // Placed in the levels, they fade with distance in the Android table: the reactor's cannons turning (four
            // of them in 06_titan_reactor_01, heard level-wide when panned), fires, flies, cables, flickering lights,
            // broken screens and the corruption on corpses.
            "ambient/reactor_rotate_", "ambient/fire", "ambient/flies", "ambient/cables", "ambient/flicker_3D",
            "ambient/frakked_screen_", "horror/corruption",
        };

        // Spoken-group events the Android table plays as ordinary sounds (type 0): the cinematics' scored moments
        // and weapon intros, one suit announcement and one of Vandal's lines.
        private static readonly string[] NotSpoken =
        {
            "cinematics/boss_drill", "cinematics/boss_lose", "cinematics/boss_panel_", "cinematics/brute_intro", "cinematics/corer_intro", "cinematics/linegun_intro",
            "cinematics/plasmacutter_intro", "cinematics/plasmasaw_intro", "cinematics/ripper_intro",
            "suit/locations/enter_reactor", "vandal/2-1_03",
        };

        // The creatures' grab and burst sounds are heard wherever the player is.
        private static readonly string[] Unpositioned = { "grab", "grapple", "explode", "suckle", "return", "launch" };

        public static (int Type, int Mode) TypeAndMode(string eventName)
        {
            var path = eventName.StartsWith(FmodEventProject.EventPrefix + "/", StringComparison.Ordinal)
                ? eventName.Substring(FmodEventProject.EventPrefix.Length + 1)
                : eventName.TrimStart('/');
            var group = path.Split('/')[0];
            foreach (var e in NotSpoken)
                if (path.StartsWith(e, StringComparison.Ordinal)) return (0, 1);
            foreach (var g in SpokenGroups)
                if (group == g) return (2, 1);
            if (path.StartsWith("player/movement/", StringComparison.Ordinal) && !path.EndsWith("stomp", StringComparison.Ordinal)) return (0, 0);
            if (group == "kinesis") return (0, 0);
            foreach (var e in PositionalEvents)
                if (path.StartsWith(e, StringComparison.Ordinal)) return (0, 2);
            foreach (var g in PositionalGroups)
            {
                if (!path.StartsWith(g, StringComparison.Ordinal)) continue;
                var leaf = path.Substring(path.LastIndexOf('/') + 1);
                foreach (var u in Unpositioned)
                    if (leaf == u) return (0, 1);
                return (0, 2);
            }
            return (0, 1);
        }

        /// <summary>The music bank's waves (by name) a cue plays, one picked each time it starts.</summary>
        public static string[] MusicTracks(string cue) => cue switch
        {
            "amb_hall" => new[] { "AMB_HALL_DRONE_01" },
            "necromorph_attack" => new[] { "Combat_01", "Combat_02", "Combat_03", "Combat_04", "Combat_05", "Combat_06", "Combat_07" },
            "enter_zero_g" => new[] { "10 Entering Zero-G" },
            "dementia" => new[] { "Tension_02", "Tension_03", "Tension_04" },
            "tram" => new[] { "03 The Necromorphs Attack" },
            "amb_dementia" => new[] { "amb_dementia_01" },
            "amb_fan" => new[] { "AMB_FAN_DRONE_01" },
            "amb_unit" => new[] { "amb_unitology" },
            "amb_tram" => new[] { "amb_tram_station_01" },
            "main_menu" => new[] { "01 Dead Space Theme" },
            "loading" => new[] { "amb_therapy" },
            "amb_fridge" => new[] { "amb_refrigeration_drone_01" },
            "boss" => new[] { "16 The Hive Mind" },
            "brute" => new[] { "08 The Leviathan" },
            _ => Array.Empty<string>(),
        };

        // Where the naming says otherwise than the Android release's own streams (their loop flag).
        private static readonly string[] Looping = { "fire_kellion_wreck_lp1", "static", "yoyo_blade_spin" };
        private static readonly string[] NotLooping =
        {
            "frakked_screen_lp", "frakked_screen_lp_02", "amb_metal_stress_01", "amb_metal_stress_03", "amb_metal_stress_06",
            "amb_metal_stress_07", "amb_metal_stress_09", "amb_rnd_scream_female7", "amb_rnd_scream_female12",
            "amb_rnd_scream_female13", "prop_doppler_lights_lp_v5", "prop_elevator_lp",
        };

        /// <summary>
        /// Waves that loop: drones and loops, by the FMOD project's own naming, except where the Android release's
        /// streams say otherwise.
        /// </summary>
        public static bool Loops(string waveName)
        {
            var n = waveName.ToLowerInvariant();
            if (Array.IndexOf(NotLooping, n) >= 0) return false;
            if (Array.IndexOf(Looping, n) >= 0) return true;
            return n.Contains("loop") || n.EndsWith("_lp") || n.Contains("_lp_") || n.Contains("drone") || n.StartsWith("amb_");
        }
    }
}
