using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Saven.Editor;
using UnityEditor;
using UnityEngine;

namespace Saven.Tests
{
    public sealed class SavenSaveFileViewerDraftTests
    {
        [Test]
        public void ExitingEditModeBeforeGuiRebuildIgnoresStaleSelection()
        {
            var window = ScriptableObject.CreateInstance<SavenSaveFileViewerWindow>();
            try
            {
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var type = typeof(SavenSaveFileViewerWindow);
                type.GetField("_loadedIndex", flags).SetValue(window, 0);
                var change = type.GetMethod("OnPlayModeChanged", flags);

                Assert.DoesNotThrow(() => change.Invoke(window, new object[] { PlayModeStateChange.ExitingEditMode }));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
            }
        }

        [Test]
        public void RestoresNestedEditAfterSerializationWithoutChangingModel()
        {
            var original = CreateModel();
            var root = MakeRoot(original);
            var row = GetCountRow(root);
            row.Text = "7";
            var draft = SavenSaveFileViewerDraft.Capture("preview.dat", new byte[] { 1 },
                new[] { "inventory", "inventory[0]" }, new[] { row });
            var retained = JsonUtility.FromJson<SavenSaveFileViewerDraft>(JsonUtility.ToJson(draft));
            var reloaded = CreateModel();
            var restoredRoot = MakeRoot(reloaded);
            var edits = new HashSet<SavenSaveDataRow>();

            Assert.That(retained.TryRestore(new byte[] { 1 }, restoredRoot, edits), Is.True);

            Assert.That(edits.Single().Path, Is.EqualTo("inventory[0].count"));
            Assert.That(edits.Single().Text, Is.EqualTo("7"));
            Assert.That(reloaded.inventory[0].count, Is.EqualTo(3));
            Assert.That(retained.FilePath, Is.EqualTo("preview.dat"));
            Assert.That(retained.ExpandedPaths, Is.EqualTo(new[] { "inventory", "inventory[0]" }));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void KeepsDraftWhenOriginalFileIsChangedOrMissing(bool exists)
        {
            var root = MakeRoot(CreateModel());
            var row = GetCountRow(root);
            row.Text = "7";
            var draft = SavenSaveFileViewerDraft.Capture("preview.dat", new byte[] { 1 },
                Array.Empty<string>(), new[] { row });
            var reloaded = MakeRoot(CreateModel());
            var edits = new HashSet<SavenSaveDataRow>();

            Assert.That(draft.TryRestore(exists ? new byte[] { 2 } : null, reloaded, edits), Is.False);
            Assert.That(draft.HasEdits, Is.True);
            Assert.That(draft.Edits.Single().Value, Is.EqualTo("7"));
            Assert.That(edits, Is.Empty);
            Assert.That(GetCountRow(reloaded).Text, Is.EqualTo("3"));
        }

        [Test]
        public void DoesNotPartiallyRestoreWhenAFieldIsMissing()
        {
            var draft = SavenSaveFileViewerDraft.Capture("preview.dat", new byte[] { 1 },
                Array.Empty<string>(), Array.Empty<SavenSaveDataRow>());
            draft.Edits.Add(new SavenSaveFileViewerDraft.Edit { Path = "inventory[0].count", Value = "7", TypeName = "int" });
            draft.Edits.Add(new SavenSaveFileViewerDraft.Edit { Path = "inventory[1].count", Value = "8", TypeName = "int" });
            var root = MakeRoot(CreateModel());
            var edits = new HashSet<SavenSaveDataRow>();

            Assert.That(draft.TryRestore(new byte[] { 1 }, root, edits), Is.False);
            Assert.That(edits, Is.Empty);
            Assert.That(GetCountRow(root).Text, Is.EqualTo("3"));
        }

        [Test]
        public void DictionaryDraftAndWriteFindTheSameKeyAfterReordering()
        {
            const string key = "a\"].count";
            var original = new DictionaryModel
            {
                inventory = new Dictionary<string, Item> { [key] = new Item { count = 3 }, ["other"] = new Item { count = 4 } }
            };
            var root = SavenSaveDataRow.CreateRoot(typeof(DictionaryModel), original, usesUnityJson: false);
            var dictionary = root.GetChildren().Single();
            var count = dictionary.GetChildren()[0].GetChildren().Single();
            Assert.That(dictionary.CollectionCount, Is.EqualTo(2));
            Assert.That(count.Editable, Is.True);
            count.Text = "7";
            var draft = SavenSaveFileViewerDraft.Capture("preview.dat", new byte[] { 1 },
                new[] { dictionary.Path }, new[] { count });

            var reloaded = new DictionaryModel
            {
                inventory = new Dictionary<string, Item> { ["other"] = new Item { count = 4 }, [key] = new Item { count = 3 } }
            };
            var reloadedRoot = SavenSaveDataRow.CreateRoot(typeof(DictionaryModel), reloaded, usesUnityJson: false);
            var edits = new HashSet<SavenSaveDataRow>();
            Assert.That(draft.TryRestore(new byte[] { 1 }, reloadedRoot, edits), Is.True);

            var edit = edits.Single();
            edit.SetValue(reloaded, edit.Parse());
            Assert.That(edit.GetValue(reloaded), Is.EqualTo(7));
            Assert.That(reloaded.inventory[key].count, Is.EqualTo(7));
            Assert.That(reloaded.inventory["other"].count, Is.EqualTo(4));

            reloaded.inventory.Remove(key);
            Assert.Throws<InvalidOperationException>(() => edit.SetValue(reloaded, 9));
            Assert.That(reloaded.inventory.ContainsKey(key), Is.False);
        }

        [Test]
        public void DictionaryKeysWithTheSameDisplayTextHaveDistinctReadOnlyRows()
        {
            var model = new Dictionary<object, int> { ["1"] = 3, [1] = 4 };
            var root = SavenSaveDataRow.CreateRoot(model.GetType(), model, usesUnityJson: false);
            var entries = root.GetChildren();

            Assert.That(entries.Select(entry => entry.Path), Is.Unique);
            Assert.That(entries.Select(entry => entry.Text), Is.EquivalentTo(new[] { "3", "4" }));
            Assert.That(entries.All(entry => !entry.Editable), Is.True);
        }

        [Test]
        public void UnityJsonDictionaryStaysUnsupported()
        {
            var model = new DictionaryModel { inventory = new Dictionary<string, Item> { ["potion"] = new Item() } };
            var root = SavenSaveDataRow.CreateRoot(typeof(DictionaryModel), model, usesUnityJson: true);
            var dictionary = root.GetChildren().Single();

            Assert.That(dictionary.CanExpand, Is.False);
            Assert.That(dictionary.Editable, Is.False);
        }

#if NEWTONSOFT_JSON_ENABLED
        [Test]
        public void ViewerSavesDictionaryValueAndReadsItBack()
        {
            var directory = Path.Combine(Path.GetTempPath(), "saven-preview-" + Guid.NewGuid().ToString("N"));
            var store = new SaveStore(directory, new NewtonsoftJsonSavenSerializer());
            try
            {
                store.Save(new DictionaryModel
                {
                    inventory = new Dictionary<string, Item> { ["potion"] = new Item { count = 3 } }
                });
                var document = SavenSaveFileViewerDocument.Open(typeof(DictionaryModel), store);
                var count = document.CreateRoot().GetChildren().Single().GetChildren().Single().GetChildren().Single();
                count.Text = "7";
                document.Save(new[] { count });

                var (saved, _) = store.ReadForEditor<DictionaryModel>();
                Assert.That(saved.inventory["potion"].count, Is.EqualTo(7));
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
            }
        }
#endif

        [Test]
        public void EditorSaveDoesNotRecreateADeletedFile()
        {
            var directory = Path.Combine(Path.GetTempPath(), "saven-preview-" + Guid.NewGuid().ToString("N"));
            var store = new SaveStore(directory, new JsonSavenSerializer());
            try
            {
                store.Save(CreateModel());
                var (model, fingerprint) = store.ReadForEditor<Model>();
                File.Delete(store.FilePath);

                Assert.Throws<FileNotFoundException>(() => store.SaveFromEditor(model, fingerprint, _ => { }));
                Assert.That(File.Exists(store.FilePath), Is.False);
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
            }
        }

        static Model CreateModel() => new Model { inventory = new List<Item> { new Item { count = 3 } } };

        static SavenSaveDataRow MakeRoot(Model model) =>
            SavenSaveDataRow.CreateRoot(typeof(Model), model, usesUnityJson: false);

        static SavenSaveDataRow GetCountRow(SavenSaveDataRow root) =>
            root.GetChildren().Single().GetChildren().Single().GetChildren().Single();

        [Serializable]
        sealed class Model
        {
            public List<Item> inventory;
        }

        [Serializable]
        sealed class DictionaryModel
        {
            public Dictionary<string, Item> inventory;
        }

        [Serializable]
        struct Item
        {
            public int count;
        }
    }
}
