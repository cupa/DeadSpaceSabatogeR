using UnityEngine;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// The colour the whole scene is multiplied by (GameWorld's tint override, used by quarantine lighting).
    /// White is normal. Drawn by the DeadSpace/Unlit shader through a global.
    /// </summary>
    public static class WorldTint
    {
        private static readonly int Darken = Shader.PropertyToID("_DeadSpaceWorldDarken");

        public static void Set(Color tint) =>
            Shader.SetGlobalVector(Darken, new Vector4(1f - tint.r, 1f - tint.g, 1f - tint.b, 0f));

        public static void Clear() => Shader.SetGlobalVector(Darken, Vector4.zero);
    }
}
