#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine;

namespace DeadSpace.DataSource.FilePicking
{
    /// <summary>
    /// Android's own file chooser (PhoneFiles.java). The chosen file is copied into the game's folder, since Android
    /// gives no path to it; <see cref="Keep"/> clears away the copies no longer used.
    /// </summary>
    internal sealed class AndroidFilePicker : IWaitingFilePicker
    {
        private const string JavaClass = "com.deadspacemobile.files.PhoneFiles";

        public bool IsAvailable => true;

        public string PickFile(string title, string filterName, string extension) => null;

        public void Begin()
        {
            using var files = new AndroidJavaClass(JavaClass);
            using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
            files.CallStatic("choose", activity, PhoneGameFiles.Folder);
        }

        public FilePickProgress Poll()
        {
            using var files = new AndroidJavaClass(JavaClass);
            return files.CallStatic<int>("state") switch
            {
                1 => new FilePickProgress(FilePickState.Choosing),
                2 => new FilePickProgress(FilePickState.Copying, copied: files.CallStatic<float>("progress")),
                3 => new FilePickProgress(FilePickState.Picked, files.CallStatic<string>("path")),
                5 => new FilePickProgress(FilePickState.Failed, files.CallStatic<string>("error")),
                _ => new FilePickProgress(FilePickState.Cancelled),
            };
        }

        public void Keep(string path) => PhoneGameFiles.KeepOnly(path);
    }
}
#endif
