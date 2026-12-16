using System.Collections.Generic;
using DeadSpace.Gameplay.Level;
using UnityEngine;

namespace DeadSpace.Gameplay.Enemies
{
    /// <summary>
    /// The level's dark corners on its necromorphs (GameObjectLighting::onUpdate): anything standing in a
    /// lighting_dim zone is drawn mixed toward #505050 by how far in it is (GameObject::setEnvironmentTint). While a
    /// quarantine's alarm lights are on the zones give way, eased in and out as the original's filtered light level.
    /// </summary>
    public sealed class DimLighting : MonoBehaviour
    {
        private static readonly Color Dark = new(0x50 / 255f, 0x50 / 255f, 0x50 / 255f, 1f);
        private static readonly int EnvTint = Shader.PropertyToID("_EnvTint");
        private const float AlarmFadeSeconds = 1f;
        private const float Threshold = 0.001f;

        private readonly List<NecromorphBody> _bodies = new();
        private readonly Dictionary<NecromorphBody, (Renderer[] Renderers, float Applied)> _tinted = new();
        private readonly List<NecromorphBody> _gone = new();
        private MaterialPropertyBlock _block;
        private float _alarm;

        private void Update()
        {
            var environment = LevelEnvironment.Current;
            if (environment == null || environment.DimZoneCount == 0) return;
            _alarm = Mathf.MoveTowards(_alarm, environment.AlarmLights ? 1f : 0f, Time.deltaTime / AlarmFadeSeconds);

            GetComponentsInChildren(_bodies);
            foreach (var body in _bodies)
            {
                var factor = environment.DimFactor(body.transform.position) * (1f - _alarm);
                if (factor < Threshold) factor = 0f;
                if (!_tinted.TryGetValue(body, out var state))
                {
                    if (factor == 0f) continue;
                    state = (body.GetComponentsInChildren<Renderer>(includeInactive: true), 0f);
                }
                if (Mathf.Abs(state.Applied - factor) < Threshold) continue;
                Apply(state.Renderers, Color.Lerp(Color.white, Dark, factor));
                _tinted[body] = (state.Renderers, factor);
            }

            _gone.Clear();
            foreach (var body in _tinted.Keys)
                if (body == null) _gone.Add(body);
            foreach (var body in _gone) _tinted.Remove(body);
        }

        private void Apply(Renderer[] renderers, Color tint)
        {
            _block ??= new MaterialPropertyBlock();
            foreach (var r in renderers)
            {
                if (r == null) continue;
                r.GetPropertyBlock(_block);
                _block.SetColor(EnvTint, tint);
                r.SetPropertyBlock(_block);
            }
        }
    }
}
