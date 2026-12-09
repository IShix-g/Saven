using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Saven.Editor
{
    internal sealed class SavenAndroidWritePermissionBuildCheck : IPreprocessBuildWithReport
    {
        internal const string Guidance = "Saven does not require external storage write permission. In Android Player Settings, set Write Permission to Internal unless another feature requires External (SDCard).";
        internal const string Message = "Android Write Permission is External (SDCard). " + Guidance +
            " If your project needs this permission, choose Allow External under Android Write Permission in Saven Settings.";

        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            if (report.summary.platform != BuildTarget.Android)
                return;

            var settings = SavenAndroidWritePermissionSettings.Load();
            if (!SavenAndroidWritePermissionSettings.IsExternalWritePermissionEnabled)
                return;

            switch (settings.Policy)
            {
                case SavenAndroidWritePermissionPolicy.AllowExternal:
                    return;
                case SavenAndroidWritePermissionPolicy.Warning:
                    Debug.LogWarning(Message);
                    return;
                default:
                    throw new BuildFailedException(Message);
            }
        }
    }
}
