using DeadSpace.Gameplay.Combat;
using UnityEngine;

namespace DeadSpace.Gameplay.Weapons
{
    /// <summary>
    /// The line gun (WeaponLineGun). Fire sends out a level line of energy as wide as the beam model
    /// (GameObjectProjectileLineGun): it flies on and cuts every limb it crosses until it meets a wall. Alt mode
    /// lobs a mine (GameObjectProjectileLineGunMine).
    /// </summary>
    internal sealed class LineGunAction : WeaponAction
    {
        private const string BeamFile = "models/fx_linegun_beam.m3g";
        // How thick the line cuts (it is drawn as a thin band).
        private const float HalfThickness = 0.15f;
        private const float HalfDepth = 0.1f;

        public LineGunAction(Weapon weapon, WeaponContext context) : base(weapon, context) { }

        public override void Fire(bool alt, Transform muzzle, Vector3 aimPoint)
        {
            var direction = AimDirection(muzzle, aimPoint);
            if (alt)
            {
                LineGunMine.Launch(Context, Weapon, muzzle.position, direction);
                return;
            }

            // Level across the view: its width runs along the horizontal at right angles to the shot.
            var right = Vector3.Cross(Vector3.up, direction);
            if (right.sqrMagnitude < 1e-4f) right = muzzle.right;
            var line = new GameObject("LineGunShot");
            line.transform.SetPositionAndRotation(muzzle.position, Quaternion.LookRotation(direction, Vector3.Cross(direction, right.normalized)));
            var halfWidth = 1f;
            var model = Context.Build(BeamFile, line.transform);
            if (model != null)
            {
                var bounds = WeaponContext.LocalBounds(model.Root.transform);
                // fx_linegun_beam is a flat lens (its UVs run from the rim in to the middle, so the scrolling texture
                // rolls rings across it): it faces along the shot, its long side across (local X), as the original
                // carries it in the shot's frame. Laid flat it was seen edge on, a thin line.
                var turn = FaceAlongShot(bounds);
                model.Root.transform.localRotation = turn;
                model.Root.transform.localPosition = -(turn * bounds.center);
                halfWidth = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z)) * 0.5f;
                // Wider with the WID upgrades (the shot box keeps its own size; this only stretches the picture).
                line.transform.localScale = new Vector3(Weapon.Stats.WidthScale, 1f, 1f);
                var file = Context.Assets?.Models.Get(BeamFile);
                if (file != null)
                    line.AddComponent<LineGunBeam>().Initialize(model.Root, file, Weapon.Definition.ProjectileLife);
            }
            var shot = line.AddComponent<WeaponShot>();
            shot.HalfExtents = new Vector3(halfWidth * Weapon.Stats.WidthScale, HalfThickness, HalfDepth);
            shot.WorldHalfExtents = new Vector3(HalfDepth, HalfDepth, HalfDepth);
            var definition = Weapon.Definition;
            shot.Launch(Context, direction * definition.ProjectileSpeed, definition.ProjectileLife, Weapon.Stats.Damage,
                definition.TickInterval, cuts: true);
            shot.Source = DamageSource.LineGun;
        }

        /// <summary>A rotation that turns a flat model's thinnest axis along +Z and its longest across (X).</summary>
        private static Quaternion FaceAlongShot(Bounds bounds)
        {
            var size = bounds.size;
            var axes = new[] { Vector3.right, Vector3.up, Vector3.forward };
            int longest = 0, shortest = 0;
            for (var i = 1; i < 3; i++)
            {
                if (size[i] > size[longest]) longest = i;
                if (size[i] < size[shortest]) shortest = i;
            }
            if (shortest == longest) shortest = (longest + 1) % 3;
            var middle = 3 - longest - shortest;
            return Quaternion.Inverse(Quaternion.LookRotation(axes[shortest], axes[middle]));
        }
    }
}
