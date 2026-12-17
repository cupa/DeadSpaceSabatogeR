using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DeadSpace.DataSource;
using DeadSpace.Formats.M3g;
using DeadSpace.Formats.Textures;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace DeadSpace.Import
{
    /// <summary>
    /// Writes every texture of the game data in use into TextureOverrides/Original Textures as PNGs named exactly as
    /// overrides are (textures/texture_brute.png, texturepacks_ui/gbr/0.png...), so a modder can copy one up into
    /// the overrides folder and edit it. Done when the game data is opened (its first launch, or after the APK / IPA
    /// changed), in the background: files are read a few a frame, decoded and written on worker threads. A stamp
    /// in the folder skips it while the data in use is the same.
    /// </summary>
    public static class OriginalTextureExport
    {
        public const string FolderName = "Original Textures";
        private const string StampName = ".source";

        // Folders whose files are textures in their own right (named by path); other files' images by number.
        private static readonly string[] TextureFolders = { "textures/", "textures_uncompressed/", "ParticleBaseTextures/" };
        private static readonly string[] Folders = { "textures/", "textures_uncompressed/", "ParticleBaseTextures/", "particles/", "texturepacks_ui/", "models/" };

        public static string FolderIn(string overridesFolder) => Path.Combine(overridesFolder, FolderName);

        /// <summary>What identifies the data in use (the stamp): which releases, HD or not, how many files.</summary>
        private static string Identity(IGameFileSystem files, IReadOnlyList<string> paths)
        {
            var kind = files is LayeredFileSystem l ? $"android={l.HasAndroid} ios={l.HasIos} hd={l.UseHd}" : files.GetType().Name;
            return $"{kind} files={paths.Count} v2";
        }

        /// <summary>
        /// With the iPad's HD art in use, the files only its HD folders have (the specular maps and cube maps, the
        /// super brute and lurker skins, the dynamic text sheets), named as plain paths like the rest: reading one
        /// through the layered data serves the HD file.
        /// </summary>
        private static IEnumerable<string> HdOnly(IGameFileSystem files, List<string> listed)
        {
            if (files is not LayeredFileSystem { UseHd: true } layered || layered.Ios == null) yield break;
            var seen = new HashSet<string>(listed, StringComparer.OrdinalIgnoreCase);
            foreach (var prefix in Folders)
            foreach (var hd in layered.Ios.Enumerate(IpaFileSystem.HdPrefix + prefix))
            {
                if (!hd.EndsWith(".m3g", StringComparison.OrdinalIgnoreCase)) continue;
                var plain = hd.Substring(IpaFileSystem.HdPrefix.Length);
                if (seen.Add(plain)) yield return plain;
            }
        }

        /// <summary>Exports into <paramref name="overridesFolder"/>/Original Textures unless it is already up to date.</summary>
        public static IEnumerator Run(IGameFileSystem files, string overridesFolder, int filesPerFrame = 4)
        {
            var folder = FolderIn(overridesFolder);
            var paths = new List<string>();
            foreach (var prefix in Folders)
                paths.AddRange(files.Enumerate(prefix).Where(p => p.EndsWith(".m3g", StringComparison.OrdinalIgnoreCase)));
            paths.AddRange(HdOnly(files, paths));
            var identity = Identity(files, paths);
            var stamp = Path.Combine(folder, StampName);
            try
            {
                if (File.Exists(stamp) && File.ReadAllText(stamp) == identity) yield break;
                Directory.CreateDirectory(folder);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[OriginalTextures] can't write to {folder}: {e.Message}");
                yield break;
            }

            var started = Time.realtimeSinceStartup;
            var tasks = new List<Task<int>>();
            var written = 0;
            for (var i = 0; i < paths.Count; i++)
            {
                var path = paths[i];
                byte[] data = null;
                try
                {
                    data = files.ReadAllBytes(path);
                }
                catch
                {
                    // unreadable: left out
                }
                if (data != null) tasks.Add(Task.Run(() => Export(path, data, folder)));
                // Not too far ahead of the workers, and a few files a frame.
                while (tasks.Count >= Environment.ProcessorCount * 2)
                {
                    written += Collect(tasks);
                    yield return null;
                }
                if (i % filesPerFrame == filesPerFrame - 1) yield return null;
            }
            while (tasks.Count > 0)
            {
                written += Collect(tasks);
                yield return null;
            }
            try
            {
                File.WriteAllText(stamp, identity);
            }
            catch
            {
                // next time, then
            }
            Debug.Log($"[OriginalTextures] {written} textures written to {folder} in {Time.realtimeSinceStartup - started:F1} s");
        }

        private static int Collect(List<Task<int>> tasks)
        {
            var count = 0;
            for (var i = tasks.Count - 1; i >= 0; i--)
            {
                if (!tasks[i].IsCompleted) continue;
                if (tasks[i].Status == TaskStatus.RanToCompletion) count += tasks[i].Result;
                tasks.RemoveAt(i);
            }
            return count;
        }

        /// <summary>One file's images as PNGs (on a worker thread); how many were written.</summary>
        private static int Export(string path, byte[] data, string folder)
        {
            M3gFile file;
            try
            {
                file = M3gFile.Parse(data);
            }
            catch
            {
                return 0;
            }
            var images = file.OfType<M3gImage2D>().Where(i => !i.IsPlaceholder).ToList();
            var ownTexture = TextureFolders.Any(f => path.StartsWith(f, StringComparison.OrdinalIgnoreCase));
            var count = 0;
            for (var i = 0; i < images.Count; i++)
            {
                if (images[i].Pixels == null) continue;
                try
                {
                    var decoded = DecodedImage.FromM3g(images[i]);
                    var key = ownTexture && i == 0 ? TextureOverrides.KeyFor(path) : TextureOverrides.KeyFor(path, i);
                    var png = ImageConversion.EncodeArrayToPNG(decoded.Rgba, GraphicsFormat.R8G8B8A8_SRGB,
                        (uint)decoded.Width, (uint)decoded.Height);
                    var target = Path.Combine(folder, key.Replace('/', Path.DirectorySeparatorChar) + ".png");
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.WriteAllBytes(target, png);
                    count++;
                }
                catch
                {
                    // a format we can't decode: left out
                }
            }
            return count;
        }
    }
}
