using DeadSpace.Gameplay.Combat;
using DeadSpace.Gameplay.Player;
using DeadSpace.World;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// A hurting volume (locator_damagezone, DSDamageComponent{Rate, Damage} with a box): while active, the
    /// player standing in it takes Damage every Rate milliseconds (GameObjectDamageZone). A script can switch it
    /// off, as the stasis door's hazard script does while the door is held in stasis.
    /// </summary>
    public sealed class DamageZone : MonoBehaviour
    {
        private Bounds _box;
        private float _damage;
        private float _interval;
        private float _timer;
        private PlayerHealth _player;

        public bool Active { get; set; } = true;

        public static DamageZone Build(ActorDefinition actor, PlayerHealth player)
        {
            if (!actor.TryGetComponentData("DSDamageComponent", out var data) || !SceneShapes.TryGetBox(actor, out var box))
                return null;
            var zone = actor.gameObject.AddComponent<DamageZone>();
            zone._box = box;
            zone._damage = data["Damage"].AsFloat(10f);
            zone._interval = Mathf.Max(0.05f, data["Rate"].AsFloat(500f) / 1000f);
            zone._player = player;
            return zone;
        }

        private void Update()
        {
            if (_player == null || _player.IsDead) return;
            var feet = _player.transform.position;
            if (!Active || !(_box.Contains(feet) || _box.Contains(feet + Vector3.up)))
            {
                _timer = 0f;
                return;
            }
            _timer -= Time.deltaTime;
            if (_timer > 0f) return;
            _timer = _interval;
            var point = feet + Vector3.up;
            _player.TakeHit(new HitInfo(_damage, point, Vector3.up, Vector3.down, null, Vector3.zero));
        }
    }
}
