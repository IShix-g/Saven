#if UNITY_IOS && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
using UnityEngine;
#endif

namespace Saven
{
    static class SavenStorageCapacity
    {
        internal static long? GetAvailableBytes()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            var path = Application.persistentDataPath;
            if (string.IsNullOrEmpty(path))
                return null;

            try
            {
                using var stats = new AndroidJavaObject("android.os.StatFs", path);
                return stats.Call<long>("getAvailableBytes");
            }
            catch (AndroidJavaException)
            {
                return null;
            }
#elif UNITY_IOS && !UNITY_EDITOR
            var path = Application.persistentDataPath;
            if (string.IsNullOrEmpty(path))
                return null;

            var bytes = SavenGetAvailableStorageBytes(path);
            return bytes >= 0 ? bytes : (long?)null;
#else
            return null;
#endif
        }

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")]
        static extern long SavenGetAvailableStorageBytes([MarshalAs(UnmanagedType.LPUTF8Str)] string path);
#endif
    }
}
