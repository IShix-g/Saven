using System;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Saven.Editor
{
    internal sealed class SavenIosSigningTeamBuildCheck : IPreprocessBuildWithReport
    {
        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            if (report.summary.platform != BuildTarget.iOS)
                return;

            var settings = SavenEditorProjectSettings.instance;
            if (settings.SettingsEditMode != SavenSettingsEditMode.Release)
                return;

            WarnIfChanged(settings.ReleaseIosSigningTeamId, SavenEditorProjectSettings.CurrentIosSigningTeamId);
        }

        internal static void WarnIfChanged(string recorded, string current)
        {
            if (recorded == null || string.Equals(recorded, current, StringComparison.Ordinal))
                return;

            Debug.LogWarning("The iOS Signing Team ID differs from the value recorded in the Saven Release baseline. " +
                             "Existing encrypted saves may become unreadable if the signed app loses access to its previous Keychain group. " +
                             "Check Signing Team ID in iOS Player Settings or Preferences > External Tools.");
        }
    }
}
