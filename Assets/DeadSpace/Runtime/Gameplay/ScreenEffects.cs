using UnityEngine;

namespace DeadSpace.Gameplay
{
    /// <summary>
    /// The full-screen hallucination effects (LayerGameWorld::addFSDementiaEffect): gameplay sets what is showing,
    /// the app draws it over the world (under its own black level-change fade).
    /// <list type="bullet">
    /// <item>A picture (a UI image name) fitted to the screen at some opacity: the faces (FSDEOverlay).</item>
    /// <item>The phone "dying" (FSDELowBattery): the low battery icon, the screen collapsing to a white line like an
    /// old television switching off, then static.</item>
    /// </list>
    /// </summary>
    public static class ScreenEffects
    {
        /// <summary>The picture laid over the screen (a UI image name), or null.</summary>
        public static string Picture { get; set; }

        public static float PictureAlpha { get; set; }

        /// <summary>The blinking low-battery icon (a UI image name), or null.</summary>
        public static string Icon { get; set; }

        /// <summary>
        /// The screen switched off down to a white rectangle this fraction of it across and up (x, y), drawn on black;
        /// negative for none.
        /// </summary>
        public static Vector2 Collapse { get; set; } = new(-1f, -1f);

        /// <summary>Television static over everything.</summary>
        public static bool Static { get; set; }

        public static bool Any => Picture != null || Icon != null || Collapse.x >= 0f || Static;

        public static void Clear()
        {
            Picture = null;
            PictureAlpha = 0f;
            Icon = null;
            Collapse = new Vector2(-1f, -1f);
            Static = false;
        }
    }

    /// <summary>
    /// Distance fog over the whole world (the level's m3g::Fog, GameWorld::initFog / setFogOverride): linear from
    /// <c>near</c> to <c>far</c> metres into a colour, drawn by the DeadSpace/Unlit shader through globals. The level
    /// keeps a base fog (<see cref="SetBase"/>); a hallucination's fog overrides it until cleared.
    /// </summary>
    public static class WorldFog
    {
        private static readonly int Range = Shader.PropertyToID("_DeadSpaceWorldFog");
        private static readonly int FogColour = Shader.PropertyToID("_DeadSpaceWorldFogColor");

        private static bool _baseOn, _overridden;
        private static Vector2 _base, _override;
        private static Color _baseColor, _overrideColor;

        /// <summary>A hallucination's fog is showing.</summary>
        public static bool IsOn => _overridden;

        /// <summary>Where the fog showing now is complete (metres), or 0 with no fog at all.</summary>
        public static float Far => _overridden ? _override.y : _baseOn ? _base.y : 0f;

        /// <summary>The override (setFogOverride from a hallucination).</summary>
        public static void Set(float near, float far, Color color)
        {
            _overridden = true;
            _override = new Vector2(near, far);
            _overrideColor = color;
            Apply();
        }

        /// <summary>Back to the level's own fog.</summary>
        public static void Clear()
        {
            _overridden = false;
            Apply();
        }

        /// <summary>The level's fog (GameWorld::initFog, and locator_fog_far zones easing it).</summary>
        public static void SetBase(float near, float far, Color color)
        {
            _baseOn = true;
            _base = new Vector2(near, far);
            _baseColor = color;
            if (!_overridden) Apply();
        }

        /// <summary>No fog at all (the front end, between levels).</summary>
        public static void ClearBase()
        {
            _baseOn = false;
            _overridden = false;
            Apply();
        }

        private static void Apply()
        {
            if (!_overridden && !_baseOn)
            {
                Shader.SetGlobalVector(Range, Vector4.zero);
                return;
            }
            var range = _overridden ? _override : _base;
            Shader.SetGlobalVector(Range, new Vector4(range.x, Mathf.Max(range.x + 0.01f, range.y), 1f, 0f));
            Shader.SetGlobalColor(FogColour, _overridden ? _overrideColor : _baseColor);
        }
    }
}
