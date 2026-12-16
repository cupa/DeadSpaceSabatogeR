using UnityEngine;

namespace DeadSpace.World
{
    /// <summary>
    /// The game's models face +Z, which is -Z once mirrored into Unity space. A scene marker (player start,
    /// spawn point) therefore points along its local -Z; this turns it to Unity's forward = +Z.
    /// </summary>
    public static class SceneFacing
    {
        public static Quaternion Of(Transform marker) => marker.rotation * Quaternion.Euler(0f, 180f, 0f);
    }
}
