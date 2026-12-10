using System;
using System.Reflection;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace Saven.Editor
{
    [InitializeOnLoad]
    internal sealed class SavenUIToolkitRtlBuildSettings : IPreprocessBuildWithReport
    {
        static readonly Func<bool> s_getAdvancedTextEnabled = (Func<bool>)Type
            .GetType("UnityEditor.UIElements.UIToolkitProjectSettings, UnityEditor.UIElementsModule")
            ?.GetProperty("enableAdvancedText", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            ?.GetGetMethod(nonPublic: true)?.CreateDelegate(typeof(Func<bool>));

        static SavenUIToolkitRtlBuildSettings()
            => SavenUIToolkitDialogPresenter.GetAdvancedTextEnabledInEditor = GetAdvancedTextEnabled;

        internal static bool? GetAdvancedTextEnabled() => s_getAdvancedTextEnabled?.Invoke();

        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            var settings = SavenSettings.LoadFromResources();
            if (settings == null || GetAdvancedTextEnabled() is not bool enabled ||
                settings.UIToolkitAdvancedTextEnabled == enabled)
                return;

            if (SerializationUtility.HasManagedReferencesWithMissingTypes(settings))
            {
                UnityEngine.Debug.LogWarning(
                    "Saven could not sync Advanced Text Generator for the Player. Restore the missing types referenced by Saven Settings.",
                    settings);
                return;
            }

            using var serialized = new SerializedObject(settings);
            using var property = serialized.FindProperty("_uiToolkitAdvancedTextEnabled");
            property.boolValue = enabled;
            if (serialized.ApplyModifiedPropertiesWithoutUndo())
                AssetDatabase.SaveAssetIfDirty(settings);
        }
    }
}
