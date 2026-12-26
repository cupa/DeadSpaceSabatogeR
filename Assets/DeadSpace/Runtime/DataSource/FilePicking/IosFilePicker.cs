#if UNITY_IOS && !UNITY_EDITOR
using System.Runtime.InteropServices;
using UnityEngine;

namespace DeadSpace.DataSource.FilePicking
{
    /// <summary>The iPhone and iPad's own file chooser (PhoneFiles.mm). The chosen file is copied into the game's folder.</summary>
    internal sealed class IosFilePicker : IWaitingFilePicker
    {
        [DllImport("__Internal")] private static extern void DeadSpaceFiles_Choose(string folder);
        [DllImport("__Internal")] private static extern int DeadSpaceFiles_State();
        [DllImport("__Internal")] private static extern string DeadSpaceFiles_Text();

        public bool IsAvailable => true;

        public string PickFile(string title, string filterName, string extension) => null;

        public void Begin() => DeadSpaceFiles_Choose(PhoneGameFiles.Folder);

        public FilePickProgress Poll() => DeadSpaceFiles_State() switch
        {
            1 => new FilePickProgress(FilePickState.Choosing),
            2 => new FilePickProgress(FilePickState.Copying),
            3 => new FilePickProgress(FilePickState.Picked, DeadSpaceFiles_Text()),
            5 => new FilePickProgress(FilePickState.Failed, DeadSpaceFiles_Text()),
            _ => new FilePickProgress(FilePickState.Cancelled),
        };

        public void Keep(string path) => PhoneGameFiles.KeepOnly(path);
    }
}
#endif
