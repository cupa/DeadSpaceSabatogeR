using UnityEngine;

namespace DeadSpace.Gameplay
{
    /// <summary>
    /// How far the level camera draws (GameWorld::updateVisuals, CameraController::setClip). The game mode gives a
    /// default far plane (getDefaultCameraFar: 30 m on the map levels, 200 m on the tram rides, 100 m for the boss,
    /// Tweaks 0x204, 0x208, 0x20c), which a cinematic can replace (setClipOverride). Outside the tram the far plane
    /// also reaches out to the fog's far end when that is further, so nothing past both is drawn at all: a far-off
    /// "_nofog" or additive piece the fog would not hide is cut off by the clip instead.
    /// </summary>
    public static class CameraClip
    {
        /// <summary>The game mode's far plane (metres).</summary>
        public static float DefaultFar { get; set; } = 2000f;

        /// <summary>Whether the fog pushes the far plane out (every mode but the tram).</summary>
        public static bool FollowsFog { get; set; }

        /// <summary>A cinematic's far plane in place of the default (setClipOverride); 0 for none.</summary>
        public static float Override { get; set; }

        /// <summary>The far plane for the fog showing now.</summary>
        public static float Far
        {
            get
            {
                var far = Override > 0f ? Override : DefaultFar;
                return FollowsFog ? Mathf.Max(far, WorldFog.Far) : far;
            }
        }

        public static void Apply(UnityEngine.Camera camera)
        {
            if (camera != null) camera.farClipPlane = Far;
        }

        /// <summary>Out of the level: no clip of its own.</summary>
        public static void Reset()
        {
            DefaultFar = 2000f;
            FollowsFog = false;
            Override = 0f;
        }
    }
}
