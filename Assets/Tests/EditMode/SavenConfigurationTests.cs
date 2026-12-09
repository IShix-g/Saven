using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using NUnit.Framework;
using Saven.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Saven.Tests
{
    public sealed class SavenConfigurationTests
    {
        [Test]
        public void DefaultDialogTextsProvideEverySupportedLanguage()
        {
            var languages = new[]
            {
                SystemLanguage.English, SystemLanguage.Japanese, SystemLanguage.Arabic, SystemLanguage.Italian,
                SystemLanguage.Indonesian, SystemLanguage.Ukrainian, SystemLanguage.Dutch, SystemLanguage.Catalan,
                SystemLanguage.Greek, SystemLanguage.Swedish, SystemLanguage.Spanish, SystemLanguage.Slovak,
                SystemLanguage.Slovenian, SystemLanguage.Thai, SystemLanguage.Czech, SystemLanguage.Danish,
                SystemLanguage.German, SystemLanguage.Turkish, SystemLanguage.Norwegian, SystemLanguage.Hungarian,
                SystemLanguage.Hindi, SystemLanguage.Finnish, SystemLanguage.French, SystemLanguage.Vietnamese,
                SystemLanguage.Hebrew, SystemLanguage.Polish, SystemLanguage.Portuguese, SystemLanguage.Romanian,
                SystemLanguage.Russian, SystemLanguage.Korean, SystemLanguage.ChineseSimplified, SystemLanguage.ChineseTraditional
            };
            var settings = SavenSettings.LoadFromResources();
            var bundled = SavenSettings.LoadFromResources().DialogTexts;
            Assert.That(bundled, Is.Not.Null);
            using var serialized = new SerializedObject(settings);
            using var reference = serialized.FindProperty("_dialogTexts");
            Assert.That(reference.objectReferenceValue, Is.SameAs(bundled));
            var assetPath = AssetDatabase.GetAssetPath(bundled);
            Assert.That(assetPath, Does.Not.Contain("/Resources/"));
            Assert.That(AssetDatabase.GetDependencies(AssetDatabase.GetAssetPath(settings)), Does.Contain(assetPath));

            foreach (var language in languages)
            {
                Assert.That(bundled.Resolve(language).Language, Is.EqualTo(language));
                Assert.That(bundled.ResolveStartupStorageWarning(language)?.Language, Is.EqualTo(language));
            }

            Assert.That(bundled.Resolve(SystemLanguage.Unknown).Language, Is.EqualTo(SystemLanguage.English));
        }

        [Test]
        public void SettingsUseCustomDialogTextsAndFallBackForMissingTranslations()
        {
            var settings = ScriptableObject.CreateInstance<SavenSettings>();
            var bundled = SavenSettings.LoadFromResources().DialogTexts;
            var custom = UnityEngine.Object.Instantiate(bundled);
            try
            {
                SavenSettingsEditor.InitializeDialogs(settings);
                Assert.That(settings.DialogTexts, Is.SameAs(bundled));
                using var serialized = new SerializedObject(settings);
                using var reference = serialized.FindProperty("_dialogTexts");
                reference.objectReferenceValue = custom;
                serialized.ApplyModifiedPropertiesWithoutUndo();

                using var customTexts = new SerializedObject(custom);
                using var translations = customTexts.FindProperty("_translations");
                translations.arraySize = 1;
                using var english = translations.GetArrayElementAtIndex(0);
                using var title = english.FindPropertyRelative("_saveFailedTitle");
                title.stringValue = "Custom save failure";
                customTexts.ApplyModifiedPropertiesWithoutUndo();

                Assert.That(settings.DialogTexts.Resolve(SystemLanguage.English).SaveFailedTitle,
                    Is.EqualTo("Custom save failure"));
                Assert.That(settings.DialogTexts.Resolve(SystemLanguage.Japanese).SaveFailedTitle,
                    Is.EqualTo("Custom save failure"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(settings);
                UnityEngine.Object.DestroyImmediate(custom);
            }
        }

        [TestCase("_saveFolderName", true)]
        [TestCase("_encryptLocalSaves", true)]
        [TestCase("_serializer", true)]
        [TestCase("_serializer._minify", true)]
        [TestCase("_editorSerializerOverride", false)]
        [TestCase("_editorSerializerOverride._minify", false)]
        [TestCase("_autoSaveInterval", false)]
        [TestCase("_saveOnPause", false)]
        [TestCase("_verifyAfterSave", false)]
        [TestCase("_allowWorkerDeserialization", false)]
        [TestCase("_pauseTimeOnSaveFailure", false)]
        [TestCase("_startupStorageWarningMegabytes", false)]
        [TestCase("_showStartupStorageWarning", false)]
        [TestCase("_recoveryDialogMode", false)]
        [TestCase("_dialogPresenter", false)]
        [TestCase("_dialogTexts", false)]
        public void SettingsEditModeOnlyLocksReleaseSensitiveProperties(string propertyPath, bool lockedInRelease)
        {
            Assert.That(SavenSettingsEditor.IsPropertyLocked(propertyPath, SavenSettingsEditMode.Development), Is.False);
            Assert.That(SavenSettingsEditor.IsPropertyLocked(propertyPath, SavenSettingsEditMode.Release), Is.EqualTo(lockedInRelease));
        }

#if UNITY_6000_3_OR_NEWER
        [TestCase(false, null, AndroidPreferredDataLocation.ForceInternal, null)]
        [TestCase(false, AndroidPreferredDataLocation.PreferExternal,
            AndroidPreferredDataLocation.ForceInternal, null)]
        [TestCase(true, AndroidPreferredDataLocation.ForceInternal,
            AndroidPreferredDataLocation.ForceInternal, null)]
        [TestCase(true, null, AndroidPreferredDataLocation.ForceInternal, "no Android Storage Location recorded")]
        [TestCase(true, AndroidPreferredDataLocation.PreferExternal,
            AndroidPreferredDataLocation.ForceInternal, "from Prefer External to Force Internal")]
        [TestCase(true, AndroidPreferredDataLocation.ForceInternal,
            AndroidPreferredDataLocation.PreferExternal, "from Force Internal to Prefer External")]
        public void AndroidStorageLocationChecksTheRecordedReleaseValue(bool releaseMode,
            AndroidPreferredDataLocation? recorded, AndroidPreferredDataLocation current, string expectedProblem)
        {
            var mode = releaseMode ? SavenSettingsEditMode.Release : SavenSettingsEditMode.Development;
            var problem = SavenAndroidStorageLocationBuildCheck.GetProblem(mode, recorded, current);

            if (expectedProblem == null)
                Assert.That(problem, Is.Null);
            else
                Assert.That(problem, Does.Contain(expectedProblem));
        }
#endif

        [TestCase(null, "", false)]
        [TestCase(null, "TEAM000001", false)]
        [TestCase("", "", false)]
        [TestCase("TEAM000001", "TEAM000001", false)]
        [TestCase("TEAM000001", "TEAM000002", true)]
        [TestCase("TEAM000001", "", true)]
        [TestCase("", "TEAM000001", true)]
        public void IosSigningTeamCheckWarnsOnlyWhenARecordedValueChanges(
            string recorded, string current, bool shouldWarn)
        {
            if (shouldWarn)
                LogAssert.Expect(LogType.Warning, new Regex("^The iOS Signing Team ID differs.*Keychain group"));

            SavenIosSigningTeamBuildCheck.WarnIfChanged(recorded, current);

            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public async Task EditModeInitializationUsesIndependentServices()
        {
            var directory = Path.Combine(Path.GetTempPath(), $"saven-editor-{Guid.NewGuid():N}");
            var configuration = new SavenConfiguration(saveDirectoryRoot: directory);
            configuration.Register<EditorData>("progress.dat");

            var syncError = Assert.Throws<InvalidOperationException>(() => SavenManager.Initialize(configuration));
            Assert.That(syncError.Message, Does.Contain(nameof(SavenInitializer)));
            var asyncError = Assert.ThrowsAsync<InvalidOperationException>(() => SavenManager.InitializeAsync(configuration));
            Assert.That(asyncError.Message, Does.Contain(nameof(SavenInitializer)));
            var recoveryError = Assert.ThrowsAsync<InvalidOperationException>(() =>
                SavenManager.InitializeAsyncWithRecovery(_ => Task.FromResult(SavenLoadRecoveryAction.Retry), configuration));
            Assert.That(recoveryError.Message, Does.Contain(nameof(SavenInitializer)));
            Assert.Throws<InvalidOperationException>(() => SavenManager.GetInitializedService());

            var settings = SavenSettings.LoadFromResources();
            SaveStoreEditor.EditorSaveObservation? observation = null;

            void ObserveSave(SaveStoreEditor.EditorSaveObservation save)
            {
                if (save.ModelType == typeof(EditorData) && save.Written)
                    observation = save;
            }

            SaveStoreEditor.EditorSaveObserved += ObserveSave;
            try
            {
                var first = SavenInitializer.Initialize(configuration);
                first.Get<EditorData>().Level = 42;
                first.SaveAsync<EditorData>().GetAwaiter().GetResult();
                var verification = first.GetState<EditorData>().LatestVerification;
                if (verification != null)
                    Assert.That(verification.GetAwaiter().GetResult(), Is.True);

                var second = await SavenInitializer.InitializeAsync(configuration);
                Assert.That(first, Is.Not.SameAs(second));
                Assert.That(first.GetState<EditorData>(), Is.Not.SameAs(second.GetState<EditorData>()));
                Assert.That(second.Get<EditorData>().Level, Is.EqualTo(42));
                Assert.Throws<InvalidOperationException>(() => SavenManager.GetInitializedService());

                Assert.That(observation.HasValue, Is.True);
                var save = observation.Value;
                Assert.That(Path.GetDirectoryName(save.Path), Is.EqualTo(Path.Combine(directory, settings.SaveFolderName)));
                Assert.That(save.SerializerType, Is.EqualTo(settings.ResolveSerializer().GetType()));
            }
            finally
            {
                SaveStoreEditor.EditorSaveObserved -= ObserveSave;
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
            }
        }

        [Serializable]
        sealed class EditorData
        {
            public int Level;
        }
    }
}
