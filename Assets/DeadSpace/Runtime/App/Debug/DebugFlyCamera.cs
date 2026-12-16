using DeadSpace.Input;
using UnityEngine;

namespace DeadSpace.App.Debug
{
    /// <summary>
    /// Development free-fly camera used until the player character exists.
    /// Look: hold Aim (right mouse) and move the mouse, or use the right stick. Move: WASD / left stick.
    /// Run: faster. Stomp (Space) / Stasis (C): up / down.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public sealed class DebugFlyCamera : MonoBehaviour
    {
        [SerializeField] private float speed = 30f;
        [SerializeField] private float runMultiplier = 4f;
        [SerializeField] private float mouseSensitivity = 0.12f;
        [SerializeField] private float stickTurnRate = 120f;

        private GameInput _input;
        private float _yaw;
        private float _pitch;

        public void Initialize(GameInput input)
        {
            _input = input;
            SyncToTransform();
        }

        /// <summary>Continues from the camera's current orientation (e.g. after another camera moved it).</summary>
        public void SyncToTransform()
        {
            var euler = transform.eulerAngles;
            _yaw = euler.y;
            _pitch = euler.x > 180 ? euler.x - 360 : euler.x;
        }

        private void Update()
        {
            if (_input == null) return;
            var dt = Time.unscaledDeltaTime;

            var look = _input.LookRate * (stickTurnRate * dt);
            if (_input.IsAiming) look += _input.LookDelta * mouseSensitivity;
            _yaw += look.x;
            _pitch = Mathf.Clamp(_pitch - look.y, -89f, 89f);
            transform.rotation = Quaternion.Euler(_pitch, _yaw, 0);

            var move = _input.Move;
            var direction = transform.forward * move.y + transform.right * move.x + Vector3.up * VerticalInput();
            var velocity = speed * (_input.IsRunning ? runMultiplier : 1f);
            transform.position += direction * (velocity * dt);
        }

        /// <summary>Up/down for this dev tool only (Space / C held). Gameplay never reads keys directly.</summary>
        private static float VerticalInput()
        {
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            if (keyboard == null) return 0f;
            return (keyboard.spaceKey.isPressed ? 1f : 0f) - (keyboard.cKey.isPressed ? 1f : 0f);
        }
    }
}
