using System;
using System.Collections.Generic;
using System.IO;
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
        public void WorkerDeserializationIsEnabledByDefaultAndCanBeDisabled()
        {
            Assert.That(_settings.AllowWorkerDeserialization, Is.True);
            Assert.That(_settings.CreateSaveStore().PreferWorkerDeserialization, Is.True);

            JsonUtility.FromJsonOverwrite("{\"_allowWorkerDeserialization\":false}", _settings);
            Assert.That(_settings.AllowWorkerDeserialization, Is.False);
            Assert.That(_settings.CreateSaveStore().PreferWorkerDeserialization, Is.False);
        }

        [Test]
        public void NewSettingsUseDefaultSaveFolder()
        {
            Assert.That(_settings.SaveFolderName, Is.EqualTo("Saven"));
        }

        [Test]
        public void SaveFolderNameSurvivesSerialization()
        {
            JsonUtility.FromJsonOverwrite("{\"_saveFolderName\":\"TestSaves\"}", _settings);
            var json = JsonUtility.ToJson(_settings);
            var restored = ScriptableObject.CreateInstance<SavenSettings>();

            try
            {
                JsonUtility.FromJsonOverwrite(json, restored);
                Assert.That(restored.SaveFolderName, Is.EqualTo("TestSaves"));
            }
            finally
            {
                Object.DestroyImmediate(restored);
            }
        }

        [Test]
        public void JsonEditorOverrideEnablesTextByDefaultAndAllowsOptOut()
        {
            Assert.That(Path.GetFileName(_settings.CreateSaveStore().FilePath), Is.EqualTo("save.dat"));

            using var serialized = new SerializedObject(_settings);
            var editorOverride = serialized.FindProperty("_editorSerializerOverride");
            editorOverride.managedReferenceValue = new JsonSavenSerializer();
            serialized.ApplyModifiedPropertiesWithoutUndo();
            Assert.That(Path.GetFileName(_settings.CreateSaveStore().FilePath), Is.EqualTo("save.editor.json"));

            var editorTextSaves = editorOverride.FindPropertyRelative("_editorTextSaves");
            Assert.That(editorTextSaves.displayName, Is.EqualTo("Editor Text Saves"));
            editorTextSaves.boolValue = false;
            editorOverride.FindPropertyRelative("_minify").boolValue = true;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            Assert.That(((ISavenJsonSerializer)_settings.ResolveSerializer()).EditorJsonSaves, Is.False);
            Assert.That(((ISavenJsonSerializer)_settings.ResolveSerializer()).Minify, Is.True);
            Assert.That(Path.GetFileName(_settings.CreateSaveStore().FilePath), Is.EqualTo("save.editor.dat"));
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
                Assert.That(json, Does.StartWith("{").And.Contain("\n").And.Contain("\"schemaVersion\""));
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
                Assert.That(File.ReadAllText(store.FilePath), Does.Contain("\n").And.Contain("\"level\": 5"));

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
            settings.FindProperty("_editorSerializerOverride").managedReferenceValue = serializer;
            settings.ApplyModifiedPropertiesWithoutUndo();
        }

        [Serializable]
        sealed class Model
        {
            public int Level;
        }
    }
}
