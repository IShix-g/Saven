using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Object = UnityEngine.Object;
using UnityEditor;
using UnityEngine;

namespace Saven.Tests
{
    public sealed class SavenSettingsTests
    {
        SavenSettings _settings;

        [SetUp]
        public void SetUp()
        {
            _settings = ScriptableObject.CreateInstance<SavenSettings>();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_settings);
        }

        [Test]
        public void SaveOnQuitDefaultsOnAndCanBeDisabled()
        {
            Assert.That(_settings.SaveOnQuit, Is.True);

            using var serialized = new SerializedObject(_settings);
            var saveOnQuit = serialized.FindProperty("_saveOnQuit");
            Assert.That(saveOnQuit.displayName, Is.EqualTo("Save On Quit"));
            saveOnQuit.boolValue = false;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            Assert.That(_settings.SaveOnQuit, Is.False);
        }

        [Test]
        public void SaveOnQuitDefaultsOnWhenMissingFromSettingsAsset()
        {
            var assetPath = $"Assets/SavenSettingsLegacy-{Guid.NewGuid():N}.asset";
            try
            {
                using var serialized = new SerializedObject(_settings);
                serialized.FindProperty("_saveOnPause").boolValue = false;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                UnityEditorInternal.InternalEditorUtility.SaveToSerializedFileAndForget(
                    new Object[] { _settings }, assetPath, true);

                var yaml = File.ReadAllText(assetPath);
                var legacyYaml = Regex.Replace(yaml, @"(?m)^  _saveOnQuit: 1\r?\n", "");
                Assert.That(legacyYaml, Is.Not.EqualTo(yaml));
                File.WriteAllText(assetPath, legacyYaml);
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);

                var restored = AssetDatabase.LoadAssetAtPath<SavenSettings>(assetPath);
                Assert.That(restored != null, Is.True);
                Assert.That(restored.SaveOnQuit, Is.True);
                Assert.That(restored.SaveOnPause, Is.False);
            }
            finally
            {
                AssetDatabase.DeleteAsset(assetPath);
                File.Delete(assetPath);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void WorkerDeserializationSettingControlsTheSaveStore(bool enabled)
        {
            using var serialized = new SerializedObject(_settings);
            serialized.FindProperty("_serializer").managedReferenceValue = new JsonSavenSerializer();
            serialized.FindProperty("_allowWorkerDeserialization").boolValue = enabled;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            Assert.That(_settings.AllowWorkerDeserialization, Is.EqualTo(enabled));
            Assert.That(_settings.CreateSaveStore("player.dat").PreferWorkerDeserialization, Is.EqualTo(enabled));
        }

        [Test]
        public void SerializedSaveFolderControlsTheSaveStorePath()
        {
            const string folder = "TestSaves";
            const string fileName = "player.dat";
            JsonUtility.FromJsonOverwrite("{\"_saveFolderName\":\"" + folder + "\"}", _settings);
            var json = JsonUtility.ToJson(_settings);
            var restored = ScriptableObject.CreateInstance<SavenSettings>();

            try
            {
                JsonUtility.FromJsonOverwrite(json, restored);
                Assert.That(restored.SaveFolderName, Is.EqualTo(folder));
                var root = Path.GetTempPath();
                var store = restored.CreateSaveStore(fileName, schemaVersion: 1, saveDirectoryRoot: root);
                Assert.That(store.FilePath, Is.EqualTo(Path.GetFullPath(Path.Combine(root, folder, fileName))));
            }
            finally
            {
                Object.DestroyImmediate(restored);
            }
        }

        [Test]
        public void JsonEditorOverrideTextSettingSelectsTheSaveStorePath()
        {
            const string fileName = "player.dat";
            SetEditorOverride(new JsonSavenSerializer());
            Assert.That(_settings.CreateSaveStore(fileName).FilePath,
                Is.EqualTo(_settings.CreateEditorSaveStore(fileName, 1, text: true).FilePath));
            using var serialized = new SerializedObject(_settings);
            serialized.FindProperty("_editorSerializerOverride").FindPropertyRelative("_editorTextSaves").boolValue = false;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            Assert.That(_settings.CreateSaveStore(fileName).FilePath,
                Is.EqualTo(_settings.CreateEditorSaveStore(fileName, 1, text: false).FilePath));
        }

        [Test]
        public void FileBrowserPathsMatchTheRegularSavePaths()
        {
            var original = _settings.CreateSaveStore("player.dat");
            SetEditorOverride(new JsonSavenSerializer());

            var primary = _settings.CreateBaseSaveStore("player.dat", 1);
            var editorBinary = _settings.CreateEditorSaveStore("player.dat", 1, false);
            var editorText = _settings.CreateEditorSaveStore("player.dat", 1, true);

            Assert.That(primary.FilePath, Is.EqualTo(original.FilePath));
            Assert.That(editorBinary.FilePath, Is.EqualTo(Path.Combine(_settings.SaveDirectory, "player.editor.dat")));
            Assert.That(editorText.FilePath, Is.EqualTo(_settings.CreateSaveStore("player.dat").FilePath));
        }

        [Test]
        public void EditorJsonIsReadableAndUsesASeparateSaveFile()
        {
            var folder = "saven-editor-json-" + Guid.NewGuid().ToString("N");
            JsonUtility.FromJsonOverwrite("{\"_saveFolderName\":\"" + folder + "\"}", _settings);
            var binary = _settings.CreateSaveStore("player.dat");
            try
            {
                binary.Save(new Model { Level = 3 });
                JsonUtility.FromJsonOverwrite("{\"_encryptLocalSaves\":true}", _settings);
                SetEditorOverride(new JsonSavenSerializer());
                var text = _settings.CreateSaveStore("player.dat");

                Assert.That(Path.GetFileName(text.FilePath), Is.EqualTo("player.editor.json"));
                Assert.That(text.TryLoad<Model>(out _, out _), Is.False);
                text.Save(new Model { Level = 7 });

                var json = File.ReadAllText(text.FilePath);
                Assert.That(json, Does.Contain("\n"));
                Assert.That(text.TryLoad<Model>(out var loaded, out _), Is.True);
                Assert.That(loaded.Level, Is.EqualTo(7));
                Assert.That(binary.TryLoad<Model>(out var original, out _), Is.True);
                Assert.That(original.Level, Is.EqualTo(3));
            }
            finally
            {
                Directory.Delete(Path.GetDirectoryName(binary.FilePath), recursive: true);
            }
        }

        [Test]
        public void EditorJsonRecoversFromBackupAndChecksSchemaVersion()
        {
            var folder = "saven-editor-json-" + Guid.NewGuid().ToString("N");
            JsonUtility.FromJsonOverwrite(
                "{\"_saveFolderName\":\"" + folder + "\"}", _settings);
            SetEditorOverride(new JsonSavenSerializer());
            var store = _settings.CreateSaveStore("player.dat", schemaVersion: 2);
            try
            {
                store.Save(new Model { Level = 4 });
                store.Save(new Model { Level = 5 });
                var wrongSchema = _settings.CreateSaveStore("player.dat");
                Assert.Throws<NotSupportedException>(() => wrongSchema.TryLoad<Model>(out _, out _));

                File.WriteAllText(store.FilePath, "invalid json");

                Assert.That(store.TryLoad<Model>(out var recovered, out var fromBackup), Is.True);
                Assert.That(fromBackup, Is.True);
                Assert.That(recovered.Level, Is.EqualTo(4));
            }
            finally
            {
                Directory.Delete(Path.GetDirectoryName(store.FilePath), recursive: true);
            }
        }

#if MEMORY_PACK_ENABLED
        [Test]
        public void MemoryPackEditorOverrideUsesBinarySave()
        {
            SetEditorOverride(new MemoryPackSavenSerializer());

            Assert.That(_settings.ResolveSerializer(), Is.TypeOf<MemoryPackSavenSerializer>());
            Assert.That(Path.GetFileName(_settings.CreateSaveStore().FilePath), Is.EqualTo("save.editor.dat"));
        }
#endif

#if NEWTONSOFT_JSON_ENABLED
        [Test]
        public void NewtonsoftEditorOverrideWritesIndentedJsonAndRecoversFromMalformedJson()
        {
            var folder = "saven-editor-json-" + Guid.NewGuid().ToString("N");
            JsonUtility.FromJsonOverwrite("{\"_saveFolderName\":\"" + folder + "\"}", _settings);
            SetEditorOverride(new NewtonsoftJsonSavenSerializer());

            Assert.That(_settings.ResolveSerializer(), Is.TypeOf<NewtonsoftJsonSavenSerializer>());
            var store = _settings.CreateSaveStore("player.dat");
            Assert.That(Path.GetFileName(store.FilePath), Is.EqualTo("player.editor.json"));
            try
            {
                store.Save(new Dictionary<string, int> { ["level"] = 4 });
                store.Save(new Dictionary<string, int> { ["level"] = 5 });
                Assert.That(File.ReadAllText(store.FilePath), Does.Contain("\n"));
                Assert.That(store.TryLoad<Dictionary<string, int>>(out var latest, out _), Is.True);
                Assert.That(latest["level"], Is.EqualTo(5));

                File.WriteAllText(store.FilePath, "{broken");
                Assert.That(store.TryLoad<Dictionary<string, int>>(
                    out var recovered, out var fromBackup), Is.True);
                Assert.That(fromBackup, Is.True);
                Assert.That(recovered["level"], Is.EqualTo(4));
            }
            finally
            {
                if (Directory.Exists(Path.GetDirectoryName(store.FilePath)))
                    Directory.Delete(Path.GetDirectoryName(store.FilePath), recursive: true);
            }
        }
#endif

        void SetEditorOverride(ISavenSerializer serializer)
        {
            using var settings = new SerializedObject(_settings);
            var editorOverride = settings.FindProperty("_editorSerializerOverride");
            editorOverride.managedReferenceValue = serializer;
            settings.ApplyModifiedPropertiesWithoutUndo();
            if (serializer is ISavenJsonSerializer)
            {
                settings.Update();
                settings.FindProperty("_editorSerializerOverride").FindPropertyRelative("_editorTextSaves").boolValue = true;
                settings.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        [Serializable]
        sealed class Model
        {
            public int Level;
        }
    }
}
