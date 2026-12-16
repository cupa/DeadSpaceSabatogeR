using System;
using System.Collections.Generic;
using DeadSpace.Gameplay.Level;
using DeadSpace.Import;
using UnityEngine;

namespace DeadSpace.Gameplay.Encounters
{
    /// <summary>
    /// A tram ride between sectors (GameModeTram: 01_gov_04, 02_mines_03, 03_water_03, 04_food_03, 05_tube_03).
    /// The tram stands still and the tunnel runs past it: six 80 m sections (env_tunnel_01..04 of
    /// env_tram_tunnel.m3g, picked at random) from -240 m to +160 m along the line, moving at 50 m/s (Tweaks
    /// 0x328); a section that falls behind -240 m jumps 480 m ahead as a fresh random one. The tunnel lights
    /// sweep over the tram, its light rising and falling between 0.3 (0x330) and full every 750 ms (0x32c).
    /// Necromorphs board the tram in waves; once the waves are over the ride ends 5 s later and the next
    /// sector loads (updateEndLevelConditions).
    /// </summary>
    public sealed class TramRide : MonoBehaviour
    {
        public const string TramPrefab = "scnobj_tram";
        private const string ModelFile = "models/env_tram_tunnel.m3g";
        private const int SectionCount = 6;
        private const float SectionLength = 80f;
        private const float FirstSection = -240f;
        private const float Speed = 50f;
        private const float MinLight = 0.3f;
        private const float LightCycle = 0.75f;
        private const float EndDelay = 5f;
        private static readonly string[] SectionNodes = { "env_tunnel_01", "env_tunnel_02", "env_tunnel_03", "env_tunnel_04" };

        private readonly List<(Transform Section, float Offset)> _sections = new();
        private GameAssets _assets;
        private EncounterDirector _encounters;
        private Func<bool> _anyEnemyAlive;
        private Vector3 _axis = Vector3.right;
        private float _light, _ending = -1f;

        /// <summary>The waves are over: on to the next sector.</summary>
        public event Action Finished;

        public static bool IsTramLevel(Transform levelRoot)
        {
            foreach (Transform actor in levelRoot)
                if (actor.name.StartsWith(TramPrefab, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public void Initialize(GameAssets assets, EncounterDirector encounters, Func<bool> anyEnemyAlive)
        {
            _assets = assets;
            _encounters = encounters;
            _anyEnemyAlive = anyEnemyAlive;
            for (var i = 0; i < SectionCount; i++)
            {
                var section = BuildSection();
                if (section == null) return;
                _sections.Add((section, FirstSection + i * SectionLength));
            }
            // The line runs along a section's long side.
            if (_sections.Count > 0) _axis = LongAxis(_sections[0].Section);
            Place();
        }

        private Transform BuildSection()
        {
            var name = SectionNodes[UnityEngine.Random.Range(0, SectionNodes.Length)];
            if (_assets.Models.FindNode(ModelFile, name) is not DeadSpace.Formats.M3g.M3gNode node) return null;
            var instance = _assets.ModelBuilder.Build(node, ModelFile, transform);
            return instance.Root.transform;
        }

        private static Vector3 LongAxis(Transform section)
        {
            var any = false;
            var bounds = new Bounds();
            foreach (var r in section.GetComponentsInChildren<Renderer>())
            {
                if (!any) bounds = r.bounds;
                else bounds.Encapsulate(r.bounds);
                any = true;
            }
            return !any || bounds.size.x >= bounds.size.z ? Vector3.right : Vector3.forward;
        }

        private void Update()
        {
            var dt = Time.deltaTime;
            var step = Speed * dt;
            for (var i = 0; i < _sections.Count; i++)
            {
                var (section, offset) = _sections[i];
                offset -= step;
                if (offset < FirstSection)
                {
                    offset += SectionLength * SectionCount;
                    Destroy(section.gameObject);
                    section = BuildSection();
                }
                _sections[i] = (section, offset);
            }
            Place();

            _light += dt;
            var t = Mathf.PingPong(_light / LightCycle, 1f);
            WorldTint.Set(Color.white * Mathf.Lerp(MinLight, 1f, t) + new Color(0f, 0f, 0f, 1f));

            if (_ending < 0f)
            {
                if (WavesOver()) _ending = EndDelay;
                return;
            }
            _ending -= dt;
            if (_ending > 0f) return;
            _ending = float.PositiveInfinity;
            Finished?.Invoke();
        }

        private bool WavesOver()
        {
            if (_encounters == null || _encounters.Waves.Count == 0) return false;
            foreach (var wave in _encounters.Waves)
                if (!wave.IsDone) return false;
            return _anyEnemyAlive == null || !_anyEnemyAlive();
        }

        private void Place()
        {
            foreach (var (section, offset) in _sections)
                if (section != null) section.position = _axis * offset;
        }

        private void OnDestroy() => WorldTint.Clear();
    }
}
