using System;
using UnityEngine;

namespace DeadSpace.Input
{
    /// <summary>
    /// A phone's own motor, or on Android that of the pad in use (a handheld's built-in pad has its motor there or as
    /// the device's own). Does nothing elsewhere.
    /// </summary>
    internal static class PhoneVibration
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        private const int SourceGamepad = 0x401;
        private const int FirstWithStrength = 26; // VibrationEffect
        private const float LookAgainSeconds = 5f;

        private static AndroidJavaObject _motor;
        private static AndroidJavaClass _effects;
        private static int _sdk;
        private static bool _forPad, _failed;
        private static float _lookAgain;

        public static void Pulse(float strength, float seconds, bool pad)
        {
            if (_failed || strength <= 0f) return;
            try
            {
                if (_motor == null || _forPad != pad || Time.unscaledTime >= _lookAgain) Find(pad);
                if (_motor == null) return;
                var ms = (long)Mathf.Max(1f, seconds * 1000f);
                if (_sdk < FirstWithStrength)
                {
                    _motor.Call("vibrate", ms);
                    return;
                }
                _effects ??= new AndroidJavaClass("android.os.VibrationEffect");
                using var effect = _effects.CallStatic<AndroidJavaObject>("createOneShot", ms, Mathf.Clamp(Mathf.RoundToInt(strength * 255f), 1, 255));
                _motor.Call("vibrate", effect);
            }
            catch (Exception e)
            {
                _failed = true;
                Debug.LogWarning($"[PhoneVibration] No vibration: {e.Message}");
            }
        }

        public static void Stop()
        {
            if (_failed || _motor == null) return;
            try
            {
                _motor.Call("cancel");
            }
            catch (Exception)
            {
                _failed = true;
            }
        }

        private static void Find(bool pad)
        {
            _motor?.Dispose();
            _motor = null;
            _forPad = pad;
            _lookAgain = Time.unscaledTime + LookAgainSeconds;
            if (_sdk == 0)
            {
                using var version = new AndroidJavaClass("android.os.Build$VERSION");
                _sdk = version.GetStatic<int>("SDK_INT");
            }
            if (pad)
            {
                using var devices = new AndroidJavaClass("android.view.InputDevice");
                foreach (var id in devices.CallStatic<int[]>("getDeviceIds"))
                {
                    using var device = devices.CallStatic<AndroidJavaObject>("getDevice", id);
                    if (device == null || (device.Call<int>("getSources") & SourceGamepad) != SourceGamepad) continue;
                    var motor = device.Call<AndroidJavaObject>("getVibrator");
                    if (motor != null && motor.Call<bool>("hasVibrator"))
                    {
                        _motor = motor;
                        return;
                    }
                    motor?.Dispose();
                }
            }
            using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
            var own = activity.Call<AndroidJavaObject>("getSystemService", "vibrator");
            if (own != null && own.Call<bool>("hasVibrator")) _motor = own;
            else own?.Dispose();
        }

        // Unity asks for Android's VIBRATE permission only when a script calls this.
        [UnityEngine.Scripting.Preserve]
        private static void AskForPermission() => Handheld.Vibrate();
#elif UNITY_IOS && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")]
        private static extern void DeadSpaceHaptics_Tap(float strength);

        // An iPhone gives taps, not lengths: one for each shake.
        public static void Pulse(float strength, float seconds, bool pad) => DeadSpaceHaptics_Tap(Mathf.Clamp01(strength));

        public static void Stop()
        {
        }
#else
        public static void Pulse(float strength, float seconds, bool pad)
        {
        }

        public static void Stop()
        {
        }
#endif
    }
}
