#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using Unity.Profiling;
using UnityEngine;

namespace DeadSpace.App
{
    /// <summary>
    /// Development: measures gameplay frames in a player build. Launched with
    /// <c>-bootlevel N -framebudget</c>, the game starts level N straight away (no menus, no profile), lets it
    /// settle, records managed allocations and frame times over a few hundred frames, logs them as
    /// "[FrameBudget]" and quits. With <c>-batchmode -nographics</c> it runs headless.
    /// </summary>
    public sealed class FrameBudgetProbe : MonoBehaviour
    {
        private const int SettleFrames = 180, MeasuredFrames = 600;

        /// <summary>Reads the command line before the game starts: sets the boot level and adds the probe.</summary>
        public static void FromCommandLine(GameObject host)
        {
            var args = Environment.GetCommandLineArgs();
            var level = Array.IndexOf(args, "-bootlevel");
            if (level >= 0 && level + 1 < args.Length && int.TryParse(args[level + 1], out var number))
                GameBootstrap.BootLevel = number;
            var upscale = Array.IndexOf(args, "-textureupscale");
            if (upscale >= 0 && upscale + 1 < args.Length && int.TryParse(args[upscale + 1], out var factor))
                GameBootstrap.TextureUpscaleOverride = factor;
            if (Array.IndexOf(args, "-framebudget") >= 0) host.AddComponent<FrameBudgetProbe>();
        }

        private IEnumerator Start()
        {
            var startedAt = Time.realtimeSinceStartup;
            while (FindAnyObjectByType<Gameplay.Player.PlayerController>() == null) yield return null;
            UnityEngine.Debug.Log($"[FrameBudget] level up after {Time.realtimeSinceStartup - startedAt:F1} s " +
                                  $"(textures x{GameBootstrap.TextureUpscaleOverride ?? 1})");
            var largest = 0;
            long pixels = 0;
            var seen = new System.Collections.Generic.HashSet<Texture>();
            foreach (var renderer in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
                foreach (var material in renderer.sharedMaterials)
                    if (material != null && material.HasProperty("_BaseMap") && material.GetTexture("_BaseMap") is Texture2D t && seen.Add(t))
                    {
                        largest = Mathf.Max(largest, Mathf.Max(t.width, t.height));
                        pixels += (long)t.width * t.height;
                    }
            UnityEngine.Debug.Log($"[FrameBudget] {seen.Count} level textures, largest {largest} px, {pixels / 1000000f:F1} Mpx in all");
            for (var i = 0; i < SettleFrames; i++) yield return null;
            using var gc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
            var allocating = 0;
            long total = 0, worst = 0;
            float frameTotal = 0f, frameWorst = 0f;
            for (var i = 0; i < MeasuredFrames; i++)
            {
                yield return null;
                var bytes = gc.LastValue;
                if (bytes > 0) allocating++;
                total += bytes;
                worst = Math.Max(worst, bytes);
                var ms = Time.unscaledDeltaTime * 1000f;
                frameTotal += ms;
                frameWorst = Mathf.Max(frameWorst, ms);
            }
            UnityEngine.Debug.Log($"[FrameBudget] {MeasuredFrames} frames: {frameTotal / MeasuredFrames:F2} ms avg, {frameWorst:F2} ms worst; " +
                      $"GC {total / MeasuredFrames} B/frame avg, {worst} B worst, {allocating} frames allocating");
            if (total > 0) yield return Attribute(gc, (float)total / MeasuredFrames);
            Application.Quit();
        }

        /// <summary>Switches each of the game's component types off in turn and logs what that saves per frame.</summary>
        private IEnumerator Attribute(ProfilerRecorder gc, float baseline)
        {
            var groups = new System.Collections.Generic.Dictionary<Type, System.Collections.Generic.List<MonoBehaviour>>();
            foreach (var behaviour in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
            {
                var type = behaviour.GetType();
                if (behaviour == this || !behaviour.enabled || type.Namespace == null || !type.Namespace.StartsWith("DeadSpace", StringComparison.Ordinal)) continue;
                if (!groups.TryGetValue(type, out var list)) groups[type] = list = new System.Collections.Generic.List<MonoBehaviour>();
                list.Add(behaviour);
            }
            var report = new System.Text.StringBuilder("[FrameBudget] by component (B/frame saved when off):");
            foreach (var pair in groups)
            {
                foreach (var b in pair.Value) b.enabled = false;
                yield return null;
                yield return null;
                long sum = 0;
                for (var i = 0; i < 30; i++)
                {
                    yield return null;
                    sum += gc.LastValue;
                }
                foreach (var b in pair.Value) if (b != null) b.enabled = true;
                var saved = baseline - sum / 30f;
                if (saved > 4f) report.Append($"\n  {pair.Key.Name} x{pair.Value.Count}: {saved:F0}");
            }
            UnityEngine.Debug.Log(report.ToString());
        }
    }
}
#endif
