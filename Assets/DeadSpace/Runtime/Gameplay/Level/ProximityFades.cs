using System;
using System.Collections.Generic;
using DeadSpace.World;
using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// Fog sheets and glows that fade with the camera's distance (GameWorld::registerProximityFade / updateVisuals):
    /// every node named "..._fade" or "fx_fog_l/m/s..." draws its first mesh at an alpha set each frame from how far
    /// the camera is from it. Up close it is gone, fading in from 2 m to 4 m (4 m to 7 m for the crossover tube's
    /// fx_fog_l_fade; Tweaks 0x354/0x358, 0x36c/0x370, squared), fully there out to 20 m, and fading out again by
    /// 25 m (0x35c/0x360). Distance is to the sheet's plane (the mesh's own z axis through its origin), except for
    /// fx_fog_fan_fade, which uses the distance to its origin; anything over 50 m away is hidden outright.
    /// </summary>
    public sealed class ProximityFades : MonoBehaviour
    {
        private const string FadeSuffix = "_fade";
        private static readonly string[] FogPrefixes = { "fx_fog_l", "fx_fog_m", "fx_fog_s" };
        private const string FanFog = "fx_fog_fan_fade";
        private const string TubeFog = "fx_fog_l_fade";
        private const string TubeModel = "env_crossover_tube";
        private const float NearFrom = 2f, NearTo = 4f, TubeNearFrom = 4f, TubeNearTo = 7f;
        private const float FarFrom = 20f, FarTo = 25f, Cutoff = 50f;
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

        private readonly List<Fade> _fades = new();
        private MaterialPropertyBlock _block;

        public int Count => _fades.Count;

        public static bool IsFadeNode(string name)
        {
            if (name.EndsWith(FadeSuffix, StringComparison.Ordinal)) return true;
            foreach (var prefix in FogPrefixes)
                if (name.StartsWith(prefix, StringComparison.Ordinal)) return true;
            return false;
        }

        public void Initialize(Transform root)
        {
            _block = new MaterialPropertyBlock();
            foreach (var node in root.GetComponentsInChildren<Transform>(includeInactive: true))
            {
                if (!IsFadeNode(node.name)) continue;
                var mesh = FirstMesh(node);
                if (mesh == null) continue;
                var renderers = mesh.GetComponents<Renderer>();
                var colors = new Color[renderers.Length];
                for (var i = 0; i < renderers.Length; i++)
                {
                    var material = renderers[i].sharedMaterial;
                    colors[i] = material != null && material.HasProperty(BaseColor) ? material.GetColor(BaseColor) : Color.white;
                }
                var tube = node.name == TubeFog && InModel(node, TubeModel);
                _fades.Add(new Fade
                {
                    Mesh = mesh,
                    Renderers = renderers,
                    Colors = colors,
                    ToPoint = node.name == FanFog,
                    NearFrom = tube ? TubeNearFrom : NearFrom,
                    NearTo = tube ? TubeNearTo : NearTo,
                    Alpha = -1f,
                });
            }
        }

        /// <summary>The group's first mesh child (the node itself when it is the mesh).</summary>
        private static Transform FirstMesh(Transform node)
        {
            if (node.GetComponent<Renderer>() != null) return node;
            foreach (Transform child in node)
                if (child.GetComponent<Renderer>() != null) return child;
            return null;
        }

        private static bool InModel(Transform node, string model)
        {
            for (var t = node; t != null; t = t.parent)
                if (t.GetComponent<ActorDefinition>() is { } actor && actor.Prefab != null
                    && actor.Prefab.IndexOf(model, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private void LateUpdate()
        {
            var view = UnityEngine.Camera.main;
            if (view == null) return;
            var eye = view.transform.position;
            foreach (var fade in _fades)
            {
                if (fade.Mesh == null) continue;
                Apply(fade, AlphaAt(fade, eye));
            }
        }

        private static float AlphaAt(Fade fade, Vector3 eye)
        {
            var origin = fade.Mesh.position;
            var offset = eye - origin;
            if (offset.sqrMagnitude >= Cutoff * Cutoff) return 0f;
            var distance = fade.ToPoint ? offset.magnitude : Mathf.Abs(Vector3.Dot(offset, fade.Mesh.forward));
            // The original compares squared distances and ramps linearly in them.
            var d = distance * distance;
            if (d < fade.NearFrom * fade.NearFrom) return 0f;
            if (d < fade.NearTo * fade.NearTo)
                return (d - fade.NearFrom * fade.NearFrom) / (fade.NearTo * fade.NearTo - fade.NearFrom * fade.NearFrom);
            if (d <= FarFrom * FarFrom) return 1f;
            if (d < FarTo * FarTo) return 1f - (d - FarFrom * FarFrom) / (FarTo * FarTo - FarFrom * FarFrom);
            return 0f;
        }

        private void Apply(Fade fade, float alpha)
        {
            if (Mathf.Approximately(alpha, fade.Alpha)) return;
            fade.Alpha = alpha;
            var visible = alpha > 0f;
            for (var i = 0; i < fade.Renderers.Length; i++)
            {
                var renderer = fade.Renderers[i];
                if (renderer == null) continue;
                renderer.enabled = visible;
                if (!visible) continue;
                var color = fade.Colors[i];
                color.a *= alpha;
                _block.SetColor(BaseColor, color);
                renderer.SetPropertyBlock(_block);
            }
        }

        private sealed class Fade
        {
            public Transform Mesh;
            public Renderer[] Renderers;
            public Color[] Colors;
            public bool ToPoint;
            public float NearFrom, NearTo;
            public float Alpha;
        }
    }
}
