using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// A locator_vacuum_enter / locator_vacuum_exit box (GameObjectLocator types 0x30 / 0x31): when Isaac walks into
    /// it the air goes (or comes back) level-wide (GameObjectLocator::onPlayerEnter, addEnvFlag / removeEnvFlag
    /// 0x80). The Survival map "No Pressure" starts him in one, so his suit's air runs from the start there.
    /// </summary>
    public sealed class VacuumLocator : MonoBehaviour
    {
        public const string EnterType = "locator_vacuum_enter";
        public const string ExitType = "locator_vacuum_exit";

        private LevelEnvironment _environment;
        private Transform _player;
        private Bounds _box;
        private bool _vacuum;
        private bool _inside;

        public void Initialize(LevelEnvironment environment, Transform player, Bounds box, bool vacuum)
        {
            _environment = environment;
            _player = player;
            _box = box;
            _vacuum = vacuum;
        }

        private void Update()
        {
            if (_environment == null || _player == null) return;
            var inside = _box.Contains(_player.position);
            if (inside && !_inside) _environment.Set(EnvironmentFlags.Vacuum, _vacuum);
            _inside = inside;
        }
    }
}
