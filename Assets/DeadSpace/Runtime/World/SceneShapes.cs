using DeadSpace.Formats.Sbin;
using DeadSpace.Import;
using UnityEngine;

namespace DeadSpace.World
{
    /// <summary>Volumes that scene actors carry as data (trigger boxes, lighting zones).</summary>
    public static class SceneShapes
    {
        /// <summary>
        /// The actor's BoxShapeComponent as an axis-aligned box in level space. The scene stores two corners
        /// (Vector3D2 {X, Y, Z}) in level coordinates, not relative to the actor and in no particular order.
        /// </summary>
        public static bool TryGetBox(ActorDefinition actor, out Bounds bounds)
        {
            bounds = default;
            if (!actor.TryGetComponentData("BoxShapeComponent", out var shape)) return false;
            var corners = shape["Bounds"].AsObject();
            if (!corners.IsValid || !TryGetCorner(corners["min"], out var a) || !TryGetCorner(corners["max"], out var b))
                return false;
            bounds = new Bounds((a + b) * 0.5f, Vector3.zero);
            bounds.Encapsulate(a);
            bounds.Encapsulate(b);
            return true;
        }

        private static bool TryGetCorner(SbinValue value, out Vector3 corner)
        {
            corner = default;
            var v = value.AsObject();
            if (!v.IsValid) return false;
            corner = CoordinateSystem.Position(v["X"].AsFloat(), v["Y"].AsFloat(), v["Z"].AsFloat());
            return true;
        }
    }
}
