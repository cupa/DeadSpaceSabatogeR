using UnityEngine;

namespace DeadSpace.Gameplay.Effects
{
    /// <summary>
    /// Turns an effect node to face the camera every frame, keeping the camera's up direction, as the game does
    /// for the pickup glow (GameObjectPickup::onUpdatePostCamera with CameraController::getLookAtTransform).
    /// The node's flat parts lie in its local XY plane; after the Z mirror, local forward points at the camera.
    /// Runs after the camera has moved.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public sealed class CameraFacing : MonoBehaviour
    {
        private UnityEngine.Camera _camera;

        /// <summary>
        /// Optionally kept at a point of another object (<see cref="Anchor"/>, <see cref="AnchorOffset"/> in its
        /// space) brought <see cref="TowardCamera"/> metres toward the camera, so it isn't cut by what it hangs over.
        /// </summary>
        public Transform Anchor { get; set; }
        public Vector3 AnchorOffset { get; set; }
        public float TowardCamera { get; set; }

        private void LateUpdate()
        {
            if (_camera == null || !_camera.isActiveAndEnabled)
            {
                _camera = UnityEngine.Camera.main;
                if (_camera == null) return;
            }
            var view = _camera.transform;
            if (Anchor != null)
            {
                var anchor = Anchor.TransformPoint(AnchorOffset);
                var away = view.position - anchor;
                transform.position = away.sqrMagnitude > 1e-6f ? anchor + away.normalized * TowardCamera : anchor;
            }
            var toCamera = view.position - transform.position;
            if (toCamera.sqrMagnitude < 1e-6f) return;
            transform.rotation = Quaternion.LookRotation(toCamera, view.up);
        }
    }
}
