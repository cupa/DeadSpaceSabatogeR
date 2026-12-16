using UnityEngine;

namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>
    /// Rays through the level as the original casts them (GameObject::AiCanSee, GameWorld::IsPointVisible, a
    /// projectile's step): Bullet's ray test hits a collision triangle from either side, so a ray starting outside a
    /// room still meets its walls. Unity's mesh colliders skip back faces by default, which let a lurker on a far
    /// catwalk see, and shoot, into a junction through the outside of its walls.
    /// </summary>
    public static class EnemySight
    {
        /// <summary>True if nothing in <paramref name="mask"/> lies between the two points.</summary>
        public static bool Clear(Vector3 from, Vector3 to, int mask)
        {
            var backfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            var blocked = Physics.Linecast(from, to, mask, QueryTriggerInteraction.Ignore);
            Physics.queriesHitBackfaces = backfaces;
            return !blocked;
        }

        /// <summary>A ray that hits collision from either side.</summary>
        public static bool Raycast(Vector3 from, Vector3 direction, out RaycastHit hit, float distance, int mask)
        {
            var backfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            var found = Physics.Raycast(from, direction, out hit, distance, mask, QueryTriggerInteraction.Ignore);
            Physics.queriesHitBackfaces = backfaces;
            return found;
        }
    }
}
