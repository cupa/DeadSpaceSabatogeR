using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// Broken lights (GameWorld::registerNodeFlicker / updateVisuals): every node named "..._flicker" or
    /// "..._flicker_ani" (a failing ceiling light with the sparks hanging under it, a broken sign) fades in and out
    /// on its own random rhythm. Each time a cycle ends it rolls 0-99: below 30 it stays dark for 1.2 s, otherwise it
    /// flashes once, rising and falling over 300 ms (30-39), 200 ms (40-69) or 100 ms (70-99). It starts dark for
    /// half a second. The node's alpha factor scales everything under it, so the sparks spit only during flashes.
    /// </summary>
    public sealed class FlickerLights : MonoBehaviour
    {
        private const string Suffix = "_flicker";
        private const string AnimatedSuffix = "_flicker_ani";
        private const float FirstDarkMs = 500f;
        private const float DarkMs = 1200f;
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        private readonly List<Light> _lights = new();
        private MaterialPropertyBlock _block;

        public int Count => _lights.Count;

        public static bool IsFlickerNode(string name) =>
            name.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase) || name.EndsWith(AnimatedSuffix, StringComparison.OrdinalIgnoreCase);

        public void Initialize(Transform root)
        {
            _block = new MaterialPropertyBlock();
            foreach (var node in root.GetComponentsInChildren<Transform>(includeInactive: true))
            {
                if (!IsFlickerNode(node.name)) continue;
                var renderers = node.GetComponentsInChildren<Renderer>(includeInactive: true);
                if (renderers.Length == 0) continue;
                var colors = new Color[renderers.Length];
                for (var i = 0; i < renderers.Length; i++)
                {
                    var material = renderers[i].sharedMaterial;
                    colors[i] = material != null && material.HasProperty(BaseColor) ? material.GetColor(BaseColor) : Color.white;
                }
                _lights.Add(new Light { Renderers = renderers, Colors = colors, PeriodMs = FirstDarkMs, Dark = true, Alpha = -1f });
            }
        }

        private void Update()
        {
            var dtMs = Time.deltaTime * 1000f;
            for (var i = 0; i < _lights.Count; i++)
            {
                var light = _lights[i];
                light.TimeMs += dtMs;
                if (light.TimeMs > light.PeriodMs) Roll(light);

                float alpha;
                if (light.Dark) alpha = 0f;
                else
                {
                    var half = light.PeriodMs * 0.5f;
                    alpha = light.TimeMs > half ? 1f - (light.TimeMs - half) / half : light.TimeMs / half;
                }
                Apply(light, Mathf.Clamp01(alpha));
            }
        }

        private static void Roll(Light light)
        {
            var roll = (int)(UnityEngine.Random.value * 100f);
            light.TimeMs = 0f;
            light.Dark = roll < 30;
            light.PeriodMs = roll < 30 ? DarkMs : roll < 40 ? 300f : roll < 70 ? 200f : 100f;
        }

        private void Apply(Light light, float alpha)
        {
            if (Mathf.Approximately(alpha, light.Alpha)) return;
            light.Alpha = alpha;
            var visible = alpha > 0.004f;
            for (var i = 0; i < light.Renderers.Length; i++)
            {
                var renderer = light.Renderers[i];
                if (renderer == null) continue;
                renderer.enabled = visible;
                if (!visible) continue;
                var color = light.Colors[i];
                color.a *= alpha;
                _block.SetColor(BaseColor, color);
                renderer.SetPropertyBlock(_block);
            }
        }

        private sealed class Light
        {
            public Renderer[] Renderers;
            public Color[] Colors;
            public float TimeMs;
            public float PeriodMs;
            public bool Dark;
            public float Alpha;
        }
    }
}
