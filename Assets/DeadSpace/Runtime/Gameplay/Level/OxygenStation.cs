using DeadSpace.Gameplay.Player;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// An O2 refill station (intobj_o2, GameObjectO2): in a vacuum, Interact at it fills Isaac's suit back up
    /// (GameObjectPlayable::triggerO2Refill, Hud::renderHUDInteractO2). It can be used again and again, whenever his
    /// air is running down: no cooldown or limit, and the station itself shows nothing (GameObjectO2::onUpdate is
    /// empty); the refill shows on his air count. The original gives it no collision either (no physics component in
    /// the scene, no collision part in the model).
    /// </summary>
    public sealed class OxygenStation : MonoBehaviour, IInteractable
    {
        private Transform _point;
        private PlayerOxygen _oxygen;
        private LevelTriggers _triggers;

        public void Initialize(Transform point, PlayerOxygen oxygen, LevelTriggers triggers)
        {
            _point = point != null ? point : transform;
            _oxygen = oxygen;
            _triggers = triggers;
        }

        public Vector3 InteractPosition => _point.position;
        public Transform Owner => transform;
        public InteractPrompt Prompt => new("PROMPT_O2");
        public bool CanInteract => _oxygen != null && _oxygen.CanRefill;

        public void Interact()
        {
            if (!CanInteract || !_oxygen.Refill()) return;
            _triggers?.Fire(TriggerKind.Use);
        }
    }
}
