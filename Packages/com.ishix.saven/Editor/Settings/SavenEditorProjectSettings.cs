using UnityEditor;
using UnityEngine;

namespace Saven.Editor
{
    internal enum SavenSettingsEditMode
    {
        Development = 0,
        Release = 1
    }

    [FilePath("ProjectSettings/SavenEditorSettings.asset", FilePathAttribute.Location.ProjectFolder)]
    internal sealed class SavenEditorProjectSettings : ScriptableSingleton<SavenEditorProjectSettings>
    {
        [SerializeField] SavenSettingsEditMode _settingsEditMode;
#if UNITY_6000_3_OR_NEWER
        [SerializeField] bool _hasReleaseAndroidStorageLocation;
        [SerializeField] AndroidPreferredDataLocation _releaseAndroidStorageLocation;
#endif
        [SerializeField] bool _hasReleaseIosSigningTeamId;
        [SerializeField] string _releaseIosSigningTeamId;

        internal SavenSettingsEditMode SettingsEditMode => _settingsEditMode;

#if UNITY_6000_3_OR_NEWER
        internal AndroidPreferredDataLocation? ReleaseAndroidStorageLocation
            => _hasReleaseAndroidStorageLocation ? _releaseAndroidStorageLocation : null;
#endif

        internal string ReleaseIosSigningTeamId
            => _hasReleaseIosSigningTeamId ? _releaseIosSigningTeamId ?? string.Empty : null;

        // Unity uses the External Tools default when the project has no Signing Team ID.
        internal static string CurrentIosSigningTeamId => PlayerSettings.iOS.appleDeveloperTeamID?.Trim() ?? string.Empty;

        internal void SetSettingsEditMode(SavenSettingsEditMode mode)
        {
            if (_settingsEditMode == mode)
                return;

            if (mode == SavenSettingsEditMode.Release && !_hasReleaseIosSigningTeamId
#if UNITY_6000_3_OR_NEWER
                && !_hasReleaseAndroidStorageLocation
#endif
               )
                RecordReleaseBaseline(CurrentIosSigningTeamId);

            _settingsEditMode = mode;
            Save(saveAsText: true);
        }

        internal void UpdateReleaseBaseline(string iosSigningTeamId)
        {
            RecordReleaseBaseline(iosSigningTeamId);
            Save(saveAsText: true);
        }

        void RecordReleaseBaseline(string iosSigningTeamId)
        {
#if UNITY_6000_3_OR_NEWER
            _releaseAndroidStorageLocation = PlayerSettings.Android.preferredDataLocation;
            _hasReleaseAndroidStorageLocation = true;
#endif
            _releaseIosSigningTeamId = iosSigningTeamId;
            _hasReleaseIosSigningTeamId = true;
        }
    }
}
