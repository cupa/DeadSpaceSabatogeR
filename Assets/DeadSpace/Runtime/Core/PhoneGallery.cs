namespace DeadSpace.Core
{
    /// <summary>The phone's photo gallery, where the original saved its wallpapers (Android 10 on, and iOS).</summary>
    public static class PhoneGallery
    {
#if UNITY_IOS && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")]
        private static extern bool DeadSpaceFiles_SavePicture(byte[] bytes, int length);

#endif
        public static bool Save(string name, byte[] png)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            using var files = new UnityEngine.AndroidJavaClass("com.deadspacemobile.files.PhoneFiles");
            using var player = new UnityEngine.AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = player.GetStatic<UnityEngine.AndroidJavaObject>("currentActivity");
            return files.CallStatic<bool>("savePicture", activity, name, png);
#elif UNITY_IOS && !UNITY_EDITOR
            return DeadSpaceFiles_SavePicture(png, png.Length);
#else
            return false;
#endif
        }
    }
}
