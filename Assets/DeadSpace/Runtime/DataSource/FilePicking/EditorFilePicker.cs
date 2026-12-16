#if UNITY_EDITOR
namespace DeadSpace.DataSource.FilePicking
{
    internal sealed class EditorFilePicker : IFilePicker
    {
        public bool IsAvailable => true;

        public string PickFile(string title, string filterName, string extension)
        {
            var path = UnityEditor.EditorUtility.OpenFilePanel(title, "", extension.Replace(";*.", ","));
            return string.IsNullOrEmpty(path) ? null : path;
        }
    }
}
#endif
