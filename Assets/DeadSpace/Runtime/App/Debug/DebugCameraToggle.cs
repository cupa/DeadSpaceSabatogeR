using DeadSpace.Gameplay.Camera;
using DeadSpace.Gameplay.Player;
using DeadSpace.Input;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DeadSpace.App.Debug
{
    /// <summary>
    /// Development tool: F8 switches the main camera between the player camera and a free-fly camera
    /// (player control is suspended while flying).
    /// </summary>
    public sealed class DebugCameraToggle : MonoBehaviour
    {
        private ThirdPersonCamera _playerCamera;
        private DebugFlyCamera _flyCamera;
        private PlayerController _player;

        public void Initialize(GameInput input, PlayerController player)
        {
            _player = player;
            _playerCamera = GetComponent<ThirdPersonCamera>();
            _flyCamera = gameObject.AddComponent<DebugFlyCamera>();
            _flyCamera.Initialize(input);
            _flyCamera.enabled = false;
        }

        private void Update()
        {
            if (Keyboard.current == null || !Keyboard.current.f8Key.wasPressedThisFrame) return;

            var flying = !_flyCamera.enabled;
            _flyCamera.enabled = flying;
            if (_playerCamera != null) _playerCamera.enabled = !flying;
            if (_player != null) _player.enabled = !flying;
            if (flying) _flyCamera.SyncToTransform();
        }
    }
}
