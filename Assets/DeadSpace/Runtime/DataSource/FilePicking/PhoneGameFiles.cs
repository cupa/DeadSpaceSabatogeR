using System;
using System.IO;
using UnityEngine;

namespace DeadSpace.DataSource.FilePicking
{
    /// <summary>Where a phone keeps its copy of the player's game file.</summary>
    public static class PhoneGameFiles
    {
        private const string FolderName = "GameFile";

        public static string Folder => Path.Combine(Application.persistentDataPath, FolderName);

        /// <summary>Removes the other copies made earlier.</summary>
        public static void KeepOnly(string path)
        {
            try
            {
                if (!Directory.Exists(Folder)) return;
                foreach (var file in Directory.GetFiles(Folder))
                    if (Path.GetFullPath(file) != Path.GetFullPath(path)) File.Delete(file);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[GameFiles] Old copies not removed: {e.Message}");
            }
        }

        /// <summary>
        /// A saved path to the game's own copy, found again in <paramref name="folder"/> if it is no longer where it was:
        /// iOS moves an app's folder whenever the app is updated. Any other path comes back as it is.
        /// </summary>
        public static string Find(string saved, string folder)
        {
            if (string.IsNullOrEmpty(saved) || File.Exists(saved)) return saved;
            if (Path.GetFileName(Path.GetDirectoryName(saved)) != FolderName) return saved;
            var here = Path.Combine(folder, Path.GetFileName(saved));
            return File.Exists(here) ? here : saved;
        }
    }
}
