using UnityEditor;
using UnityEngine;

namespace Saven.Editor
{
    internal enum SavenAndroidWritePermissionPolicy
    {
        Error = 0,
        Warning = 1,
        AllowExternal = 2
    }

    [FilePath("ProjectSettings/SavenAndroidWritePermission.asset", FilePathAttribute.Location.ProjectFolder)]
    internal sealed class SavenAndroidWritePermissionSettings : ScriptableSingleton<SavenAndroidWritePermissionSettings>
    {
        const SavenAndroidWritePermissionPolicy _uninitializedPolicy = (SavenAndroidWritePermissionPolicy)(-1);

        [SerializeField] SavenAndroidWritePermissionPolicy _policy = _uninitializedPolicy;
        [SerializeField] bool _allowedOnFirstLoad;

        internal static bool IsExternalWritePermissionEnabled => PlayerSettings.Android.forceSDCardPermission;

        internal static bool IsPolicyLocked
            => SavenEditorProjectSettings.instance.SettingsEditMode == SavenSettingsEditMode.Release;

        internal SavenAndroidWritePermissionPolicy Policy => _policy;
        internal bool WasAllowedOnFirstLoad => _allowedOnFirstLoad;

        [InitializeOnLoadMethod]
        static void InitializeOnLoad() => Load();

        internal static SavenAndroidWritePermissionSettings Load()
        {
            var settings = instance;
            if (settings._policy == _uninitializedPolicy)
            {
                settings._allowedOnFirstLoad = IsExternalWritePermissionEnabled;
                settings._policy = settings._allowedOnFirstLoad
                    ? SavenAndroidWritePermissionPolicy.AllowExternal
                    : SavenAndroidWritePermissionPolicy.Error;
                settings.Save(saveAsText: true);
            }

            return settings;
        }

        internal bool TrySetPolicy(SavenAndroidWritePermissionPolicy policy)
        {
            if (IsPolicyLocked)
                return false;

            _policy = policy;
            _allowedOnFirstLoad = false;
            Save(saveAsText: true);
            return true;
        }
    }
}
