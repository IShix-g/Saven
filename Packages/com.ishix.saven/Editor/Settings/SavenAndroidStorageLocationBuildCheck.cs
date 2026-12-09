#if UNITY_6000_3_OR_NEWER
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace Saven.Editor
{
    internal sealed class SavenAndroidStorageLocationBuildCheck : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            if (report.summary.platform != BuildTarget.Android)
                return;

            var settings = SavenEditorProjectSettings.instance;
            var problem = GetProblem(settings.SettingsEditMode, settings.ReleaseAndroidStorageLocation,
                PlayerSettings.Android.preferredDataLocation);
            if (problem != null)
                throw new BuildFailedException(problem);
        }

        internal static string GetProblem(SavenSettingsEditMode mode, AndroidPreferredDataLocation? recorded,
            AndroidPreferredDataLocation current)
        {
            if (mode != SavenSettingsEditMode.Release)
                return null;

            if (!recorded.HasValue)
            {
                return "Saven has no Android Storage Location recorded for Release mode. Verify the value in Android Player Settings " +
                       "against the last published build, then choose Update Release Baseline in Saven Settings to record it.";
            }

            if (recorded.Value == current)
                return null;

            var expectedName = ObjectNames.NicifyVariableName(recorded.Value.ToString());
            var currentName = ObjectNames.NicifyVariableName(current.ToString());
            return $"Android Storage Location changed from {expectedName} to {currentName} compared with the Saven Release baseline. " +
                   $"Restore {expectedName} in Android Player Settings, or use Update Release Baseline after verifying save compatibility.";
        }
    }
}
#endif
