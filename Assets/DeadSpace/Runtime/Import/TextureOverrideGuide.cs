using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DeadSpace.DataSource;
using DeadSpace.Formats.M3g;

namespace DeadSpace.Import
{
    /// <summary>
    /// Writes the overrides folder's README: how overriding works, then every texture in the game data in use with
    /// the name its replacement takes and the size of the original.
    /// </summary>
    public static class TextureOverrideGuide
    {
        public const string ReadmeName = "README.txt";

        // Folders whose files are textures in their own right (named by their path); every other file's images are
        // named by their number in it.
        private static readonly string[] TextureFolders = { "textures/", "textures_uncompressed/", "ParticleBaseTextures/" };

        private static readonly (string Folder, string Title)[] Sections =
        {
            ("textures/", "Textures (characters, weapons, environments)"),
            ("textures_uncompressed/", "Uncompressed textures (reflections, effects)"),
            ("ParticleBaseTextures/", "Particle textures"),
            ("particles/", "Particle effect models"),
            ("texturepacks_ui/", "Menu and HUD art (whole atlas pages)"),
            ("models/", "Images inside models"),
        };

        /// <summary>Makes the folder if need be and writes the README into it; returns its path.</summary>
        public static string Write(string folder, GameAssets assets)
        {
            Directory.CreateDirectory(folder);
            var text = new StringBuilder();
            text.AppendLine("DEAD SPACE TEXTURE OVERRIDES");
            text.AppendLine("============================");
            text.AppendLine();
            text.AppendLine("Put PNG or JPG images in this folder to draw them in place of the game's own textures.");
            text.AppendLine("Only the textures you want to change are needed; everything else stays as it is.");
            text.AppendLine();
            text.AppendLine("- The \"Original Textures\" folder holds every texture of the game data in use, already named");
            text.AppendLine("  and placed as an override must be: copy one up into this folder (keeping its subfolders),");
            text.AppendLine("  edit it, and the game uses your version. (It is rewritten when the game data changes.)");
            text.AppendLine("- Name each image after the texture it replaces, keeping the folders: the names are listed");
            text.AppendLine("  below. For example textures/texture_brute.png replaces the brute's skin.");
            text.AppendLine("- Any size works (2x or 4x the original looks sharper); keep the same proportions.");
            text.AppendLine("- Images are read upright, as an image editor shows them. Transparency (alpha) is kept.");
            text.AppendLine("- Menu and HUD art comes in whole atlas pages: a replacement page must keep every picture");
            text.AppendLine("  where it was on the original page, only larger if you like.");
            text.AppendLine("- The same names replace the iPad HD textures when those are on.");
            text.AppendLine("- Turn them on or off in Options > Graphics > Texture overrides. Changes are picked up the");
            text.AppendLine("  next time the game data loads (at the main menu after changing the option, or on start).");
            text.AppendLine();
            text.AppendLine("The sizes below are the originals in the game data in use now.");

            foreach (var (prefix, title) in Sections)
            {
                var lines = new List<string>();
                foreach (var path in assets.Files.Enumerate(prefix).Where(p => p.EndsWith(".m3g", StringComparison.OrdinalIgnoreCase)).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
                {
                    M3gFile file;
                    try
                    {
                        file = assets.Models.Get(path);
                    }
                    catch
                    {
                        continue;
                    }
                    if (file == null) continue;
                    var images = file.OfType<M3gImage2D>().Where(i => !i.IsPlaceholder).ToList();
                    if (images.Count == 0) continue;
                    var ownTexture = TextureFolders.Any(f => path.StartsWith(f, StringComparison.OrdinalIgnoreCase));
                    if (ownTexture)
                    {
                        lines.Add(Line(TextureOverrides.KeyFor(path), images[0]));
                        continue;
                    }
                    for (var i = 0; i < images.Count; i++)
                        lines.Add(Line(TextureOverrides.KeyFor(path, i), images[i], images[i].Name));
                }
                if (lines.Count == 0) continue;
                text.AppendLine();
                text.AppendLine(title);
                text.AppendLine(new string('-', title.Length));
                foreach (var line in lines) text.AppendLine(line);
            }

            var readme = Path.Combine(folder, ReadmeName);
            File.WriteAllText(readme, text.ToString());
            return readme;
        }

        private static string Line(string key, M3gImage2D image, string note = null) =>
            $"{key + ".png",-64} {image.Width,5} x {image.Height,-5}" + (string.IsNullOrEmpty(note) ? string.Empty : "  " + note);
    }
}
