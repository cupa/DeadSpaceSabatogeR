namespace DeadSpace.DataSource.FilePicking
{
    /// <summary>Shows a native "open file" dialog. Returns null if the user cancelled or no dialog is available.</summary>
    public interface IFilePicker
    {
        bool IsAvailable { get; }
        string PickFile(string title, string filterName, string extension);
    }

    public enum FilePickState { Choosing, Copying, Picked, Cancelled, Failed }

    /// <summary>How a phone's file chooser stands: the path when picked, or why it failed.</summary>
    public readonly struct FilePickProgress
    {
        public readonly FilePickState State;
        public readonly string Text;
        /// <summary>While copying, how much is done (0-1), or less than 0 when that isn't known.</summary>
        public readonly float Copied;

        public FilePickProgress(FilePickState state, string text = "", float copied = -1f)
        {
            State = state;
            Text = text;
            Copied = copied;
        }
    }

    /// <summary>
    /// A phone's chooser: it takes the screen while the game goes on, then the file is copied into the game's own
    /// folder. Begin it, then poll until it is picked, cancelled or failed.
    /// </summary>
    public interface IWaitingFilePicker : IFilePicker
    {
        void Begin();
        FilePickProgress Poll();

        /// <summary>The file now in use: other copies made earlier are removed.</summary>
        void Keep(string path);
    }

    public static class FilePicker
    {
        /// <summary>The best picker for the current platform. Callers should still offer manual path entry.</summary>
        public static IFilePicker CreateForPlatform()
        {
#if UNITY_EDITOR
            return new EditorFilePicker();
#elif UNITY_STANDALONE_WIN
            return new WindowsFilePicker();
#elif UNITY_STANDALONE_LINUX
            return new LinuxFilePicker();
#elif UNITY_STANDALONE_OSX
            return new MacFilePicker();
#elif UNITY_ANDROID
            return new AndroidFilePicker();
#elif UNITY_IOS
            return new IosFilePicker();
#else
            return new NullFilePicker();
#endif
        }
    }

    internal sealed class NullFilePicker : IFilePicker
    {
        public bool IsAvailable => false;
        public string PickFile(string title, string filterName, string extension) => null;
    }
}
