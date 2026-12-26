using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace DeadSpace.Import
{
    /// <summary>
    /// Texture overrides: PNG or JPG images in a folder beside the game (TextureOverrides) that are drawn in place of
    /// the game's own textures, named after them. Only the textures given are replaced; any size works (the game
    /// stretches them to the same surfaces).
    /// <list type="bullet">
    /// <item>A texture file: its game path with the image's extension, e.g. "textures/texture_brute.m3g" is
    /// "textures/texture_brute.png".</item>
    /// <item>An image inside another file (a model's own image, or a page of a menu art pack): that file's path
    /// without ".m3g", then the image's number in it, e.g. page 0 of "texturepacks_ui/framework.m3g" is
    /// "texturepacks_ui/framework/0.png".</item>
    /// </list>
    /// The same names cover the iPad's HD art: an override replaces whichever version is in use. Images are read
    /// upright, as an image editor shows them.
    /// </summary>
    public sealed class TextureOverrides
    {
        public const string FolderName = "TextureOverrides";
        public static readonly string[] Extensions = { ".png", ".jpg", ".jpeg" };

        private readonly Dictionary<string, string> _files = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Where they go: "TextureOverrides" beside the game (in the editor, beside Assets); on a phone, in the game's
        /// own files folder (Android/data/.../files), which a PC can reach over USB.
        /// </summary>
        public static string DefaultFolder => Application.isMobilePlatform ? Path.Combine(Application.persistentDataPath, FolderName) : Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", FolderName);

        public string Folder { get; }

        /// <summary>How many overriding images there are.</summary>
        public int Count => _files.Count;

        public TextureOverrides(string folder)
        {
            Folder = folder;
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
            var originals = OriginalTextureExport.FolderIn(folder) + Path.DirectorySeparatorChar;
            foreach (var file in Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories))
            {
                // The exported originals are for copying from, not overrides themselves.
                if (file.StartsWith(originals, StringComparison.OrdinalIgnoreCase)) continue;
                var extension = Path.GetExtension(file);
                if (Array.FindIndex(Extensions, e => e.Equals(extension, StringComparison.OrdinalIgnoreCase)) < 0) continue;
                var relative = file.Substring(folder.Length).TrimStart('\\', '/').Replace('\\', '/');
                var key = relative.Substring(0, relative.Length - extension.Length);
                _files[key] = file;
            }
            if (_files.Count > 0) Debug.Log($"[TextureOverrides] {_files.Count} texture(s) from {folder}");
        }

        /// <summary>The override name of a texture file ("textures/texture_brute.m3g" → "textures/texture_brute").</summary>
        public static string KeyFor(string gamePath)
        {
            var path = AssetPaths.Normalize(gamePath);
            return path.EndsWith(".m3g", StringComparison.OrdinalIgnoreCase) ? path.Substring(0, path.Length - 4) : path;
        }

        /// <summary>The override name of image <paramref name="index"/> inside a file ("texturepacks_ui/x.m3g", 0 → "texturepacks_ui/x/0").</summary>
        public static string KeyFor(string gamePath, int index) => KeyFor(gamePath) + "/" + index;

        public bool TryGet(string key, out string file)
        {
            file = null;
            return key != null && _files.TryGetValue(key, out file);
        }

        /// <summary>Reads an override image (upright), or null if it can't be read.</summary>
        public static Texture2D Load(string file, bool mips)
        {
            try
            {
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, mips, linear: false) { name = Path.GetFileName(file) };
                if (!texture.LoadImage(File.ReadAllBytes(file), markNonReadable: false))
                {
                    UnityEngine.Object.Destroy(texture);
                    Debug.LogWarning($"[TextureOverrides] '{file}' isn't a readable PNG or JPG.");
                    return null;
                }
                // LoadImage picks its own format (ARGB32 for most PNGs, RGB24 without alpha): the rest of the game
                // reads RGBA bytes, so it is copied over to that (read as ARGB, red came out of the alpha).
                if (texture.format == TextureFormat.RGBA32) return texture;
                var rgba = new Texture2D(texture.width, texture.height, TextureFormat.RGBA32, mips, linear: false) { name = texture.name };
                rgba.SetPixels32(texture.GetPixels32());
                rgba.Apply(updateMipmaps: mips, makeNoLongerReadable: false);
                UnityEngine.Object.Destroy(texture);
                return rgba;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[TextureOverrides] '{file}' couldn't be read: {e.Message}");
                return null;
            }
        }
    }
}
