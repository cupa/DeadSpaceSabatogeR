using UnityEngine;

namespace DeadSpace.Gameplay.Player
{
    /// <summary>
    /// Everything specific to the player model's data: file, bone names, clip naming and locators.
    /// Keeping these here means the controller and camera stay model-agnostic.
    /// </summary>
    public static class IsaacRig
    {
        public const string ModelFile = "models/isaac.m3g";

        /// <summary>Bone the weapon is held by.</summary>
        public const string WeaponHand = "Rwrist";

        /// <summary>Over-the-shoulder camera placement authored for the original game.</summary>
        public const string CameraLocator = "locator_camera_position";

        /// <summary>Animated camera locator for the plasma saw pickup scene.</summary>
        public const string WeaponCollectCamera = "locator_camera_weaponcollect";

        /// <summary>Animated camera locator for the control room scene in 05_tube_01 (camera mode 8).</summary>
        public const string ControlRoomCamera = "locator_camera_Cinematic2";

        /// <summary>Where the kinesis (and stasis) beam leaves Isaac's hand.</summary>
        public const string KinesisFirePoint = "locator_stasis_firepoint";

        // Bones driven by the base (legs) layer; everything else may be overridden by the upper-body layer.
        private static readonly string[] LowerBody =
        {
            "Pelvis", "Lthigh", "Lknee", "Lankle", "Ltoe", "Rthigh", "Rknee", "Rankle", "Rtoe",
        };

        public static bool IsUpperBody(Transform bone)
        {
            foreach (var name in LowerBody)
                if (bone.name == name) return false;
            return true;
        }

        /// <summary>Spine bones bent to aim up and down (parent first).</summary>
        public static readonly string[] AimSpine = { "J_torsocontroller", "Lback", "Midback" };

        /// <summary>Clips that don't depend on the equipped weapon.</summary>
        public static class Clips
        {
            // Swarm clinging to him (GameObjectPlayable state 10).
            public const string SwarmAttachedStart = "AC_SWARM_ATTACHED_START";
            public const string SwarmAttachedLoop = "AC_SWARM_ATTACHED_LOOP";
            public const string SwarmAttachedEnd = "AC_SWARM_ATTACHED_END";
            public const string SwarmAttachedDeath = "AC_SWARM_ATTACHED_DEATH";

            public const string WalkLegsOnly = "AC_WALK_LEGSONLY";
            public const string RunUnarmed = "AC_RUN";
            public const string Slash = "AC_MELEE_UPWARDS_SLASH";
            public const string SawCollect = "AC_WEAPONCOLLECT_PLASMASAW";
            public const string WeaponCollectPrefix = "AC_WEAPONCOLLECT_";
            // The control room scene in 05_tube_01 (GameObjectCinematic2).
            public const string SecondCinematic = "AC_SECOND_CINEMATIC";
            // The locator: the wrist comes up, held while the line shows, then lowered.
            public const string LocatorRaise = "AC_PATHFINDING_ACTIVATE";
            public const string LocatorHold = "AC_PATHFINDING_WAIT";
            public const string LocatorLower = "AC_PATHFINDING_DEACTIVATE";

            /// <summary>Isaac's first look at a weapon, e.g. WeaponCollect("PLASMACUTTER").</summary>
            public static string WeaponCollect(string weapon) => WeaponCollectPrefix + weapon;

            public static bool IsWeaponCollect(string clip) =>
                clip != null && clip.StartsWith(WeaponCollectPrefix, System.StringComparison.Ordinal);
            public const string Turn180 = "AC_TURN_180";
            public const string KinesisActivate = "AC_TELEKENISIS_ACTIVATE";
            public const string KinesisHold = "AC_TELEKENISIS_ACTIVE_LOOP";
            public const string KinesisDeactivate = "AC_TELEKENISIS_DEACTIVATE";
            public const string KinesisHit = "AC_TELEKENISIS_HIT";
        }

        /// <summary>
        /// Weapon-specific clip names, e.g. Clip("IDLE", "PLASMACUTTER") → "AC_IDLE_PLASMACUTTER". Asked for every
        /// frame, so each name is built once and kept.
        /// </summary>
        public static string Clip(string action, string weapon)
        {
            var key = (action, weapon);
            if (ClipNames.TryGetValue(key, out var name)) return name;
            return ClipNames[key] = "AC_" + action + "_" + weapon;
        }

        private static readonly System.Collections.Generic.Dictionary<(string, string), string> ClipNames = new();

        public static class Actions
        {
            public const string IdleRelaxed = "IDLE_PASSIVE";
            public const string IdleAiming = "IDLE";
            public const string Walk = "WALK";
            public const string Run = "RUN";
            public const string Fire = "FIRE";
            public const string FireStasis = "FIRE_STASIS";
            public const string Reload = "RELOAD";
            public const string Stomp = "STOMP";
            public const string Damage = "DAMAGE";
            public const string DamagePassive = "DAMAGE_PASSIVE";
            public const string Death = "DEATH";
        }
    }
}
