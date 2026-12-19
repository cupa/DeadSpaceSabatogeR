using UnityEngine;

namespace DeadSpace.Gameplay
{
    /// <summary>
    /// Physics layers used by gameplay (named in Project Setup) and the query masks built from them.
    /// - Player: the player's body; ignored by the player's own weapon and camera.
    /// - EnemyMovement: enemy bodies (CharacterControllers); they block movement but weapons pass through to the hitboxes.
    /// - EnemyHitbox: per-limb colliders; hit by weapon rays only, they never collide with anything.
    /// - SeveredLimb: detached enemy parts that collide with the level and let the player pass through.
    /// A missing layer is treated as absent, so the game still runs before Project Setup has named them.
    /// </summary>
    public static class GameLayers
    {
        public const string PlayerName = "Player";
        public const string EnemyMovementName = "EnemyMovement";
        public const string EnemyHitboxName = "EnemyHitbox";
        public const string SeveredLimbName = "SeveredLimb";

        public static int Player => LayerMask.NameToLayer(PlayerName);
        public static int EnemyMovement => LayerMask.NameToLayer(EnemyMovementName);
        public static int EnemyHitbox => LayerMask.NameToLayer(EnemyHitboxName);
        public static int SeveredLimb => LayerMask.NameToLayer(SeveredLimbName);

        /// <summary>Detached limbs don't count as a surface Isaac can step on or land on.</summary>
        public static int PlayerFloorMask => ~LayerMask.GetMask(SeveredLimbName);

        /// <summary>What the player's weapon, laser sight and aim ray can hit: the world and enemy hitboxes.</summary>
        public static int WeaponMask => Without(Player, EnemyMovement);

        /// <summary>What the camera keeps clear of: the world only.</summary>
        public static int CameraMask => Without(Player, EnemyMovement, EnemyHitbox);

        /// <summary>What blocks an enemy's line of sight and straight-line movement: the world only.</summary>
        public static int EnemyObstacleMask => Without(Player, EnemyMovement, EnemyHitbox);

        /// <summary>
        /// What a dropped item can come to rest on: the world only. Severed limbs fall and roll away, so an item
        /// stopped on one (a ceiling lurker's, dropped with its loot) was left hanging in the air.
        /// </summary>
        public static int PickupFloorMask => Without(Player, EnemyMovement, EnemyHitbox, SeveredLimb);

        /// <summary>Hitboxes are for queries only: they must not push or block any body, including their owner's.</summary>
        public static void ConfigureCollisions()
        {
            var player = Player;
            var limb = SeveredLimb;
            if (player >= 0 && limb >= 0) Physics.IgnoreLayerCollision(player, limb, true);

            var hitbox = EnemyHitbox;
            if (hitbox < 0) return;
            for (var layer = 0; layer < 32; layer++) Physics.IgnoreLayerCollision(hitbox, layer, true);
        }

        private static int Without(params int[] layers)
        {
            var mask = Physics.DefaultRaycastLayers;
            foreach (var layer in layers)
                if (layer >= 0) mask &= ~(1 << layer);
            return mask;
        }
    }
}
