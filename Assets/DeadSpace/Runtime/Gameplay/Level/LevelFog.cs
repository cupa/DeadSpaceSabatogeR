using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// The level's fog (GameWorld::initFog, GameModeMap / GameModeTram::initDynamic): black, from 10 m to 25 m
    /// (Tweaks 0x378, 0x37c, colour 0x3a8), or out to 200 m on the tram rides (0x3ac, 0x3b0, 0x3b4). Every
    /// appearance of the level and of what is spawned into it is fogged (registerFoggedAppearances), except
    /// "_nofog" ones and additive layers. Inside a locator_fog_far box (GameObjectLocator::onPlayerEnter, object
    /// type 0x2a) the fog eases out to 10-300 m (0x388, 0x394: the values for the PC's tier) and back on leaving
    /// (clearFogOverride); the change runs through a filter, here a one-second ease.
    /// </summary>
    public sealed class LevelFog : MonoBehaviour
    {
        private static readonly Vector2 MapFog = new(10f, 25f);
        private static readonly Vector2 TramFog = new(10f, 200f);
        private static readonly Vector2 FarFog = new(10f, 300f);
        private const float EaseSeconds = 1f;

        // GameMode::getDefaultCameraFar: GameModeMap 30 m, GameModeTram 200 m, GameModeBoss 100 m (Tweaks 0x204-0x20c).
        private const float MapFar = 30f, TramFar = 200f, BossFar = 100f;

        private readonly List<Bounds> _farZones = new();
        private Transform _player;
        private UnityEngine.Camera _camera;
        private Vector2 _base, _current;

        public int FarZoneCount => _farZones.Count;

        public void Initialize(Transform player, bool tram, bool boss = false)
        {
            _player = player;
            _camera = UnityEngine.Camera.main;
            _base = _current = tram ? TramFog : MapFog;
            WorldFog.SetBase(_current.x, _current.y, Color.black);
            // The tram (GameModeTram, mode 1) keeps its default far plane; the map and boss modes push it out to the fog.
            CameraClip.DefaultFar = tram ? TramFar : boss ? BossFar : MapFar;
            CameraClip.FollowsFog = !tram;
            CameraClip.Override = 0f;
            CameraClip.Apply(_camera);
        }

        private void LateUpdate()
        {
            if (_camera == null) _camera = UnityEngine.Camera.main;
            CameraClip.Apply(_camera);
        }

        public void AddFarZone(Bounds box) => _farZones.Add(box);

        private void Update()
        {
            var target = _base;
            if (_player != null)
                foreach (var zone in _farZones)
                    if (zone.Contains(_player.position + Vector3.up))
                    {
                        target = FarFog;
                        break;
                    }
            if (_current == target) return;
            var step = Time.deltaTime / EaseSeconds;
            _current = new Vector2(Mathf.MoveTowards(_current.x, target.x, step * Mathf.Abs(target.x - _base.x) + step),
                Mathf.MoveTowards(_current.y, target.y, step * Mathf.Max(1f, Mathf.Abs(FarFog.y - _base.y))));
            WorldFog.SetBase(_current.x, _current.y, Color.black);
        }

        private void OnDestroy()
        {
            WorldFog.ClearBase();
            CameraClip.Reset();
            if (_camera != null) CameraClip.Apply(_camera);
        }
    }
}
