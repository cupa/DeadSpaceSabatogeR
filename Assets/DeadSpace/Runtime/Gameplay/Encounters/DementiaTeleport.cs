using System;
using DeadSpace.Gameplay.Player;
using DeadSpace.World;
using UnityEngine;

namespace DeadSpace.Gameplay.Encounters
{
    /// <summary>
    /// A hallucination teleport (DSTeleportComponent {Name, Repeatable, TeleportType}, DementiaTeleport::onTrigger).
    /// When its name is broadcast it moves Isaac without warning:
    /// <list type="bullet">
    /// <item>"relative": by the offset from the trigger that sent the name to this object, keeping where he stands
    /// and which way he faces. The levels build copies of a room below the real one, so he walks on into the copy
    /// without noticing (and the copy can then differ).</item>
    /// <item>"fixed": onto this object, facing its way.</item>
    /// </list>
    /// Unless Repeatable, it works once.
    /// </summary>
    public sealed class DementiaTeleport
    {
        private const string Relative = "relative";
        private const string Fixed = "fixed";

        private readonly Transform _transform;
        private readonly PlayerController _player;
        private readonly bool _repeatable;
        private readonly string _type;
        private bool _used;

        public string Name { get; }

        public DementiaTeleport(ActorDefinition actor, PlayerController player)
        {
            _transform = actor.transform;
            _player = player;
            actor.TryGetComponentData("DSTeleportComponent", out var teleport);
            Name = teleport["Name"].AsString();
            _type = teleport["TeleportType"].AsString();
            _repeatable = teleport["Repeatable"].AsBool();
        }

        public void OnBroadcast(string name, Transform sender)
        {
            if (_used || _player == null || !string.Equals(name, Name, StringComparison.OrdinalIgnoreCase)) return;
            if (string.Equals(_type, Relative, StringComparison.OrdinalIgnoreCase))
            {
                // Without a sender there is nothing to measure from.
                if (sender == null) return;
                _player.Teleport(_player.transform.position + (_transform.position - sender.position));
            }
            else if (string.Equals(_type, Fixed, StringComparison.OrdinalIgnoreCase))
            {
                _player.Teleport(OnFloor(_transform.position), SceneFacing.Of(_transform));
            }
            else return;
            if (!_repeatable) _used = true;
            Debug.Log($"[Dementia] Teleport {Name} ({_type}) -> {_player.transform.position}");
        }

        private const float FloorSearch = 2.5f;

        /// <summary>
        /// The floor under a fixed teleport's marker. The markers sit about a metre up (06_titan_01's come_back is 1 m
        /// over the airlock floor), and standing Isaac there put his head in the doorway's ceiling collision, which held
        /// him fast.
        /// </summary>
        private Vector3 OnFloor(Vector3 marker)
        {
            var best = float.MaxValue;
            var floor = marker;
            foreach (var hit in Physics.RaycastAll(marker + Vector3.up * 0.25f, Vector3.down, FloorSearch, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider.transform.IsChildOf(_player.transform) || hit.distance >= best) continue;
                best = hit.distance;
                floor = hit.point;
            }
            return floor;
        }
    }
}
