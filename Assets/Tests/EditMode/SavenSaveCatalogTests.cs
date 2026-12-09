using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using Saven.Editor;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Saven.Tests
{
    public sealed class SavenSaveCatalogTests
    {
        string _directory;
        SavenSaveCatalog _catalog;
        ConcurrentQueue<SaveStoreEditor.EditorSaveObservation> _observations;

        [SetUp]
        public void SetUp()
        {
            _directory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Library",
                "SavenCatalogTests-" + Guid.NewGuid().ToString("N")));
            _catalog = ScriptableObject.CreateInstance<SavenSaveCatalog>();
            _observations = new ConcurrentQueue<SaveStoreEditor.EditorSaveObservation>();
            SaveStoreEditor.EditorSaveObserved += Observe;
        }

        [TearDown]
        public void TearDown()
        {
            SaveStoreEditor.EditorSaveObserved -= Observe;
            if (_catalog != null)
                Object.DestroyImmediate(_catalog);
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, recursive: true);
        }

        [Test]
        public void RecordsTheActualRelativeFileAndOnlyChangesWhenMetadataChanges()
        {
            var store = new SaveStore(_directory, new JsonSavenSerializer(), 2, "progress.editor.json",
                null, editorJson: true);
            store.Save(new Model { value = 7 });
            Assert.That(_catalog.Record(NextObservation()), Is.True);

            store.Save(new Model { value = 8 });
            Assert.That(_catalog.Record(NextObservation()), Is.False);

            var entry = _catalog.Entries[0];
            Assert.That(entry.RelativePath, Is.EqualTo("progress.editor.json"));
            Assert.That(entry.ModelType, Is.EqualTo(typeof(Model).AssemblyQualifiedName));
            Assert.That(entry.SerializerType, Is.EqualTo(typeof(JsonSavenSerializer).AssemblyQualifiedName));
            Assert.That(entry.SerializerId, Is.EqualTo("json"));
            Assert.That(entry.SchemaVersion, Is.EqualTo(2));
            Assert.That(entry.TextJson, Is.True);
            Assert.That(_catalog.Entries, Has.Count.EqualTo(1));

            var nextSchema = new SaveStore(_directory, new JsonSavenSerializer(), 3, "progress.editor.json",
                null, editorJson: true);
            nextSchema.Save(new Model { value = 8 });
            Assert.That(_catalog.Record(NextObservation()), Is.True);
            Assert.That(_catalog.Entries[0].SchemaVersion, Is.EqualTo(3));
        }

        [Test]
        public void RegistersExistingFileAfterSuccessfulLoadAndIgnoresMissingFile()
        {
            var store = new SaveStore(_directory, new JsonSavenSerializer(), fileName: "existing.dat");
            Assert.That(store.TryLoad<Model>(out _, out _), Is.False);
            Assert.That(_observations, Is.Empty);

            store.Save(new Model { value = 7 });
            NextObservation(); // Simulate a save from before the catalog existed.
            Assert.That(store.TryLoad<Model>(out var loaded, out _), Is.True);

            var observation = NextObservation();
            Assert.That(observation.Written, Is.False);
            Assert.That(loaded.value, Is.EqualTo(7));
            Assert.That(_catalog.Record(observation), Is.True);
            Assert.That(_catalog.Entries[0].RelativePath, Is.EqualTo("existing.dat"));
        }

        [Test]
        public void CatalogAssetStoresRelativePathAndKeepsTheSameEntryAfterAValueChange()
        {
            var store = new SaveStore(_directory, new JsonSavenSerializer(), fileName: "shared.dat");
            store.Save(new Model { value = 7 });
            Assert.That(_catalog.Record(NextObservation()), Is.True);

            var assetPath = "Assets/Tests/EditMode/SavenSaveCatalog-" + Guid.NewGuid().ToString("N") + ".asset";
            try
            {
                AssetDatabase.CreateAsset(_catalog, assetPath);
                var projectRoot = Path.GetDirectoryName(Application.dataPath);
                var contents = File.ReadAllText(Path.Combine(projectRoot, assetPath));
                Assert.That(contents, Does.Contain("shared.dat"));
                Assert.That(contents, Does.Not.Contain(_directory));

                store.Save(new Model { value = 18 });
                Assert.That(_catalog.Record(NextObservation()), Is.False);
                Assert.That(EditorUtility.IsDirty(_catalog), Is.False);
            }
            finally
            {
                AssetDatabase.DeleteAsset(assetPath);
            }
        }

        [Test]
        public void SuccessfulLoadDoesNotReplaceTheKnownWriterRegistration()
        {
            var store = new SaveStore(_directory, new JsonSavenSerializer(), fileName: "progress.dat");
            var settings = ScriptableObject.CreateInstance<SavenSettings>();
            try
            {
                store.Save(new Model { value = 7 });
                Assert.That(_catalog.Record(NextObservation(), settings), Is.True);

                Assert.That(store.TryLoad<OtherModel>(out _, out _), Is.True);
                Assert.That(_catalog.Record(NextObservation(), settings), Is.False);
                Assert.That(_catalog.Entries[0].ModelType, Is.EqualTo(typeof(Model).AssemblyQualifiedName));
            }
            finally
            {
                Object.DestroyImmediate(settings);
            }
        }

        [Test]
        public void SuccessfulLoadRepairsAnUnconfiguredCatalogSerializer()
        {
            var store = new SaveStore(_directory, new JsonSavenSerializer(), fileName: "progress.dat");
            var settings = ScriptableObject.CreateInstance<SavenSettings>();
            try
            {
                store.Save(new Model { value = 7 });
                Assert.That(_catalog.Record(NextObservation(), settings), Is.True);
                _catalog.Entries[0].SerializerId = "memorypack";

                Assert.That(store.TryLoad<Model>(out var loaded, out _), Is.True);
                Assert.That(_catalog.Record(NextObservation(), settings), Is.True);
                Assert.That(_catalog.Entries[0].SerializerId, Is.EqualTo("json"));
                Assert.That(loaded.value, Is.EqualTo(7));
            }
            finally
            {
                Object.DestroyImmediate(settings);
            }
        }

        [Test]
        public void LoadOverwritesTheSameIdWhenTheCatalogPathWasEdited()
        {
            var store = new SaveStore(_directory, new JsonSavenSerializer(), fileName: "progress.dat");
            store.Save(new Model { value = 7 });
            Assert.That(_catalog.Record(NextObservation()), Is.True);

            _catalog.Entries[0].RelativePath = "renamed-by-hand.dat";
            Assert.That(_catalog.Entries[0].FileId, Is.EqualTo("progress.dat"));
            Assert.That(store.TryLoad<Model>(out _, out _), Is.True);
            Assert.That(_catalog.Record(NextObservation()), Is.True);

            Assert.That(_catalog.Entries, Has.Count.EqualTo(1));
            Assert.That(_catalog.Entries[0].RelativePath, Is.EqualTo("progress.dat"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MatchingDuplicatesAreRemovedAndTheExistingEntryKeepsItsId(bool hasSavedIds)
        {
            var store = new SaveStore(_directory, new JsonSavenSerializer(), fileName: "progress.dat");
            store.Save(new Model { value = 7 });
            Assert.That(_catalog.Record(NextObservation()), Is.True);

            using (var serialized = new SerializedObject(_catalog))
            {
                var entries = serialized.FindProperty("_entries");
                if (!hasSavedIds)
                    entries.GetArrayElementAtIndex(0).FindPropertyRelative("_fileId").stringValue = string.Empty;
                entries.arraySize = 2;
                var duplicate = entries.GetArrayElementAtIndex(1);
                duplicate.FindPropertyRelative("_fileId").stringValue = hasSavedIds ? "progress.dat" : string.Empty;
                duplicate.FindPropertyRelative("RelativePath").stringValue = hasSavedIds ? "renamed-by-hand.dat" : "progress.dat";
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
            Assert.That(_catalog.Entries[0].HasFileId, Is.EqualTo(hasSavedIds));

            Assert.That(store.TryLoad<Model>(out _, out _), Is.True);
            Assert.That(_catalog.Record(NextObservation()), Is.True);
            Assert.That(_catalog.Entries, Has.Count.EqualTo(1));
            Assert.That(_catalog.Entries[0].HasFileId, Is.True);
            Assert.That(_catalog.Entries[0].FileId, Is.EqualTo("progress.dat"));
        }

        [Test]
        public void DifferentFilesUsingTheSameModelKeepSeparateIds()
        {
            var first = new SaveStore(_directory, new JsonSavenSerializer(), fileName: "slot-a.dat");
            var second = new SaveStore(_directory, new JsonSavenSerializer(), fileName: "slot-b.dat");
            first.Save(new Model { value = 1 });
            Assert.That(_catalog.Record(NextObservation()), Is.True);
            second.Save(new Model { value = 2 });
            Assert.That(_catalog.Record(NextObservation()), Is.True);

            Assert.That(_catalog.Entries.Select(entry => entry.FileId), Is.EqualTo(new[] { "slot-a.dat", "slot-b.dat" }));
        }

        [Test]
        public void PreparedWorkerSaveRegistersItsModelAndCanBeOpenedByTheCatalogStore()
        {
            var model = new Model { value = 42 };
            var store = new SaveStore(_directory, new JsonSavenSerializer(), 2, "worker.dat");
            var payload = store.PrepareSnapshot(model);
            Task.Run(() => store.WritePrepared<Model>(payload)).GetAwaiter().GetResult();

            var observation = NextObservation();
            Assert.That(observation.Written, Is.True);
            Assert.That(_catalog.Record(observation), Is.True);
            var entry = _catalog.Entries[0];
            Assert.That(entry.ModelType, Is.EqualTo(typeof(Model).AssemblyQualifiedName));
            Assert.That(entry.TextJson, Is.False);

            var settings = ScriptableObject.CreateInstance<SavenSettings>();
            try
            {
                var catalogStore = settings.CreateCatalogSaveStore(entry.RelativePath, entry.SchemaVersion,
                    entry.SerializerId, entry.SerializerType, entry.TextJson);
                Assert.That(catalogStore, Is.Not.Null);
                Assert.That(Path.GetFileName(catalogStore.FilePath), Is.EqualTo(entry.RelativePath));
                Assert.That(settings.CreateCatalogSaveStore(entry.RelativePath, entry.SchemaVersion,
                    "unknown-format", entry.SerializerType, entry.TextJson), Is.Null);
            }
            finally
            {
                Object.DestroyImmediate(settings);
            }
        }

        void Observe(SaveStoreEditor.EditorSaveObservation observation)
        {
            if (SavenSaveCatalog.IsInSaveDirectory(observation.Path, _directory))
                _observations.Enqueue(observation);
        }

        SaveStoreEditor.EditorSaveObservation NextObservation()
        {
            Assert.That(_observations.TryDequeue(out var observation), Is.True);
            return observation;
        }

        [Serializable]
        sealed class Model
        {
            public int value;
        }

        [Serializable]
        sealed class OtherModel
        {
            public int value;
        }
    }
}
