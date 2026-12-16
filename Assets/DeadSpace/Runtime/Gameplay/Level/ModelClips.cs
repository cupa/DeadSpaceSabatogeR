using DeadSpace.Import;

namespace DeadSpace.Gameplay.Level
{
    /// <summary>
    /// Named clip ranges for scene props, from their model's clip definitions (the .bin next to the .m3g), e.g.
    /// "AC_env_door_s_opening". Props play these ranges of the node tracks their model carries.
    /// </summary>
    public static class ModelClips
    {
        /// <summary>The clip's start and end in milliseconds, for a prefab such as "/prototype_env_generic.m3g/intobj_lift".</summary>
        public static bool TryGetRange(GameAssets assets, string prefab, string clipName, out float fromMs, out float toMs)
        {
            fromMs = toMs = 0f;
            if (!AssetPaths.TrySplitModelPath(prefab, out var model, out _)) return false;
            var definitions = assets.Animations.Get(model);
            if (definitions == null || definitions.Fps <= 0f || !definitions.TryGet(clipName, out var clip)) return false;
            var msPerFrame = 1000f / definitions.Fps;
            fromMs = clip.StartFrame * msPerFrame;
            toMs = clip.EndFrame * msPerFrame;
            return true;
        }

        /// <summary>As <see cref="TryGetRange(GameAssets, string, string, out float, out float)"/>, and whether the clip loops.</summary>
        public static bool TryGetRange(GameAssets assets, string prefab, string clipName, out float fromMs, out float toMs, out bool loops)
        {
            loops = false;
            if (!TryGetRange(assets, prefab, clipName, out fromMs, out toMs)) return false;
            AssetPaths.TrySplitModelPath(prefab, out var model, out _);
            loops = assets.Animations.Get(model).TryGet(clipName, out var clip) && clip.Loops;
            return true;
        }

        /// <summary>"AC_" + the prefab's own node name: "/x.m3g/env_door_s" → "AC_env_door_s".</summary>
        public static string Prefix(string prefab)
        {
            if (!AssetPaths.TrySplitModelPath(prefab, out _, out var node) || string.IsNullOrEmpty(node)) return "AC_";
            var slash = node.LastIndexOf('/');
            return "AC_" + (slash < 0 ? node : node.Substring(slash + 1));
        }

        /// <summary>A door-like timeline from an opening and a closing clip, or null if either is missing.</summary>
        public static DoorTimeline? Timeline(GameAssets assets, string prefab, string openingClip, string closingClip)
        {
            if (TryGetRange(assets, prefab, openingClip, out var openFrom, out var openTo)
                && TryGetRange(assets, prefab, closingClip, out var closeFrom, out var closeTo))
                return new DoorTimeline(openFrom, openTo, closeFrom, closeTo);
            return null;
        }
    }
}
