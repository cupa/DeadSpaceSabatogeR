using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// The game tints its holograms in code (Model::applyColor, which sets every mesh's colour under a node):
    /// cyan when the thing can be used, orange when it can't (Tweaks 0xd34 / 0xd38). The model data itself is
    /// white, so anything not tinted here shows up white.
    /// </summary>
    public static class HologramTint
    {
        public static readonly Color Usable = new Color32(0x6E, 0xE1, 0xE1, 0xFF);
        public static readonly Color Unusable = new Color32(0xFA, 0xA0, 0x32, 0xFF);

        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly int SrcBlend = Shader.PropertyToID("_SrcBlend");
        private static readonly int DstBlend = Shader.PropertyToID("_DstBlend");
        private static MaterialPropertyBlock _block;

        /// <summary>
        /// Model::applyColorAdditive: colours only the meshes under <paramref name="root"/> drawn additively
        /// (blending 0x41, the hologram layers), leaving the solid model as it is.
        /// </summary>
        public static void ApplyAdditive(GameObject root, Color color)
        {
            if (root == null) return;
            _block ??= new MaterialPropertyBlock();
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(includeInactive: true))
            {
                var material = renderer.sharedMaterial;
                if (material == null || !material.HasProperty(DstBlend) ||
                    (int)material.GetFloat(SrcBlend) != (int)UnityEngine.Rendering.BlendMode.SrcAlpha ||
                    (int)material.GetFloat(DstBlend) != (int)UnityEngine.Rendering.BlendMode.One) continue;
                renderer.GetPropertyBlock(_block);
                _block.SetColor(BaseColor, color);
                renderer.SetPropertyBlock(_block);
            }
        }

        /// <summary>Colours every renderer under <paramref name="root"/> (inactive ones too).</summary>
        public static void Apply(GameObject root, Color color)
        {
            if (root == null) return;
            _block ??= new MaterialPropertyBlock();
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(includeInactive: true))
            {
                renderer.GetPropertyBlock(_block);
                _block.SetColor(BaseColor, color);
                renderer.SetPropertyBlock(_block);
            }
        }
    }
}
