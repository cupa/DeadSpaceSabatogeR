using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// Props necromorphs walk through. Two kinds:
    /// <list type="bullet">
    /// <item>Furniture the port makes solid from its own meshes (scnobj_..._col without a collision shape in the level
    /// data, and the weapon racks). The original has no collision for these at all; Isaac still bumps into them here,
    /// but a necromorph's body would ride up the lumpy ones (the body bag piles) and judder over them.</item>
    /// <item>Liftable flesh (GameObjectTelekinesable::isMeat: scnobj_body_ / scnobj_corpse_), collision group 0x200,
    /// which a necromorph's mask (0x18ff, GameObjectSlasher / GameObjectBrute) leaves out.</item>
    /// <item>Loose props (GameObjectTelekinesable: crates, stomp boxes, explosive cans), collision group 0x800. A
    /// necromorph does meet these in the original, but they are free bodies it shoves out of its way. A character
    /// controller can't push them: it took them for steps and the Brute climbed and juddered over them. So its body
    /// passes through them and <see cref="EnemyPropShove"/> pushes them aside instead.</item>
    /// </list>
    /// Each enemy body ignores each of them, whichever is made first.
    /// </summary>
    public static class EnemyPropCollision
    {
        private static readonly List<Collider> Props = new();
        private static readonly List<CharacterController> Enemies = new();

        public static void AddProp(Collider prop)
        {
            if (prop == null) return;
            Prune();
            Props.Add(prop);
            foreach (var enemy in Enemies) Physics.IgnoreCollision(enemy, prop, true);
        }

        public static void AddProps(GameObject root)
        {
            if (root == null) return;
            foreach (var collider in root.GetComponentsInChildren<Collider>(includeInactive: true)) AddProp(collider);
        }

        public static void AddEnemy(CharacterController enemy)
        {
            if (enemy == null) return;
            Prune();
            Enemies.Add(enemy);
            foreach (var prop in Props) Physics.IgnoreCollision(enemy, prop, true);
            if (enemy.GetComponent<EnemyPropShove>() == null) enemy.gameObject.AddComponent<EnemyPropShove>();
        }

        private static void Prune()
        {
            Props.RemoveAll(p => p == null);
            Enemies.RemoveAll(e => e == null);
        }
    }
}
