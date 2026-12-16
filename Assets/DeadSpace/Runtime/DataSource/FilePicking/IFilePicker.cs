namespace DeadSpace.DataSource.FilePicking
{
    /// <summary>Shows a native "open file" dialog. Returns null if the user cancelled or no dialog is available.</summary>
    public interface IFilePicker
    {
        bool IsAvailable { get; }
        string PickFile(string title, string filterName, string extension);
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
