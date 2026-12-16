using System;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>The level's end point (locator_endlevel + DSRadiusComponent): reaching it completes the level.</summary>
    public sealed class LevelExit : MonoBehaviour
    {
        private const float BodyCentreHeight = 1f;

        private Transform _player;
        private LockState _lock;
        private float _radius;
        private bool _reached;

        public event Action Reached;

        public void Initialize(Transform player, LockState lockState, float radius)
        {
            _player = player;
            _lock = lockState;
            _radius = Mathf.Max(0.5f, radius);
        }

        private void Update()
        {
            if (_reached || _player == null || (_lock != null && _lock.IsLocked)) return;
            // A sphere around the locator, as GameObjectLocator does; measured from the player's body centre.
            var delta = _player.position + Vector3.up * BodyCentreHeight - transform.position;
            if (delta.sqrMagnitude > _radius * _radius) return;
            _reached = true;
            Reached?.Invoke();
        }
    }
}
