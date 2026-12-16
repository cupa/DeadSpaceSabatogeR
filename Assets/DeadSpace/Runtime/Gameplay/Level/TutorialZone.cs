using System;
using DeadSpace.World;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>A tutorial hint or a chapter title card to show (DSTutorialComponent).</summary>
    public readonly struct TutorialInfo
    {
        /// <summary>TUTORIAL_MOVE, TUTORIAL_SHOOT...; empty for a chapter title card.</summary>
        public readonly string Id;
        public readonly string TitleKey;
        public readonly string TextKey;
        /// <summary>Seconds to show it; 0 = the presenter's default.</summary>
        public readonly float Timeout;
        /// <summary>The touch game's picture for it (HUD_TUTORIAL_MOVE...), or its text panel alone.</summary>
        public readonly string GestureAnim;

        public bool IsTitleCard => string.IsNullOrEmpty(Id);

        public TutorialInfo(string id, string titleKey, string textKey, float timeout, string gestureAnim = null)
        {
            GestureAnim = gestureAnim;
            Id = id;
            TitleKey = titleKey;
            TextKey = textKey;
            Timeout = timeout;
        }
    }

    /// <summary>
    /// Shows its tutorial (locator_tutorial) or chapter title (locator_title) once, the first time the player
    /// enters its box or radius while it is unlocked.
    /// </summary>
    public sealed class TutorialZone : MonoBehaviour
    {
        private const float DefaultRadius = 3f;

        private TutorialInfo _info;
        private LockState _lock;
        private Transform _player;
        private Action<TutorialInfo> _show;
        private Bounds _box;
        private bool _hasBox;
        private float _radius;

        public void Initialize(ActorDefinition actor, LockState lockState, Transform player, Action<TutorialInfo> show)
        {
            actor.TryGetComponentData("DSTutorialComponent", out var data);
            _info = new TutorialInfo(data["TutorialID"].AsString(), data["TitleString"].AsString(),
                data["TextString"].AsString(), data["Timeout"].AsInt() / 1000f, data["GestureAnim"].AsString());
            _lock = lockState;
            _player = player;
            _show = show;
            _hasBox = SceneShapes.TryGetBox(actor, out _box);
            _radius = actor.TryGetComponentData("DSRadiusComponent", out var r) ? r["Radius"].AsFloat(DefaultRadius) : DefaultRadius;
        }

        private void Update()
        {
            if (_player == null || (_lock != null && _lock.IsLocked) || !Contains(_player.position)) return;
            enabled = false;
            _show?.Invoke(_info);
        }

        private bool Contains(Vector3 feet)
        {
            if (_hasBox) return _box.Contains(feet) || _box.Contains(feet + Vector3.up);
            return (feet + Vector3.up - transform.position).sqrMagnitude <= _radius * _radius;
        }
    }
}
