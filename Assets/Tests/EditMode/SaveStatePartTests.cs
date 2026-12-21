using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using NUnit.Framework;

namespace Saven.Tests
{
    public sealed class SaveStatePartTests
    {
        string _directory;

        [SetUp]
        public void SetUp() => _directory = Path.Combine(Path.GetTempPath(), $"saven-part-{Guid.NewGuid():N}");

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, recursive: true);
        }

        [Test]
        public void SelectsCurrentChildOnEveryRead()
        {
            var service = Open(CreateStore());
            var state = service.GetState<ProgressData>();
            var reads = 0;
            var part = state.GetPart(model =>
            {
                reads++;
                return model.Items;
            });
            var fromService = service.GetStatePart<ProgressData, ItemDatas>(model => model.Items);

            Assert.That(reads, Is.Zero);
            var original = part.Model;
            Assert.That(original, Is.SameAs(state.Model.Items));
            Assert.That(fromService.Model, Is.SameAs(original));
            Assert.That(fromService, Is.Not.SameAs(part));
            Assert.That(service.GetStatePart<ProgressData, ItemDatas>(model => model.Items), Is.Not.SameAs(fromService));
            Assert.That(state.GetPart(model => model.Items), Is.Not.SameAs(part));
            Assert.Throws<InvalidOperationException>(() => service.GetState<ItemDatas>());

            state.Model.Items = new ItemDatas();
            Assert.That(part.Model, Is.SameAs(state.Model.Items).And.Not.SameAs(original));
            Assert.That(fromService.Model, Is.SameAs(state.Model.Items));
            Assert.That(reads, Is.EqualTo(2));
        }

        [Test]
        public void KeepsChildrenOfTheSameTypeDistinct()
        {
            var state = Open(CreateStore()).GetState<ProgressData>();
            var items = state.GetPart(model => model.Items);
            var storedItems = state.GetPart(model => model.StoredItems);
            var originalStoredItems = state.Model.StoredItems;

            Assert.That(items.Model, Is.SameAs(state.Model.Items));
            Assert.That(storedItems.Model, Is.SameAs(originalStoredItems).And.Not.SameAs(items.Model));

            state.Model.Items = new ItemDatas();
            Assert.That(items.Model, Is.SameAs(state.Model.Items));
            Assert.That(storedItems.Model, Is.SameAs(originalStoredItems));
        }

        [Test]
        public void CreatesDistinctHandlesForTheSameSelectorInstance()
        {
            var state = Open(CreateStore()).GetState<ProgressData>();
            Func<ProgressData, ItemDatas> selector = model => model.Items;

            var first = state.GetPart(selector);
            var second = state.GetPart(selector);

            Assert.That(second, Is.Not.SameAs(first));
            Assert.That(first.Model, Is.SameAs(state.Model.Items));
            Assert.That(second.Model, Is.SameAs(first.Model));
        }

        [Test]
        public void ReportsFailedParentSaveExactlyOnce()
        {
            Directory.CreateDirectory(_directory);
            var blockedDirectory = Path.Combine(_directory, "blocked");
            File.WriteAllText(blockedDirectory, "blocks directory creation");
            var service = Open(new SaveStore(blockedDirectory, new JsonSavenSerializer()));
            var part = service.GetState<ProgressData>().GetPart(model => model.Items);
            var completions = new List<bool>();
            part.SaveCompleted += completions.Add;

            Assert.CatchAsync<IOException>(async () => await service.SaveAsync<ProgressData>());
            Assert.That(completions, Is.EqualTo(new[] { false }));
        }

        [Test]
        public void PreservesSelectorResultsAndExceptions()
        {
            var service = Open(CreateStore());
            var state = service.GetState<ProgressData>();
            var part = state.GetPart(model => model.Items);
            state.Model.Items = null;
            Assert.That(part.Model, Is.Null);

            var error = new InvalidOperationException("Selector failed.");
            var throwingPart = state.GetPart<ItemDatas>(_ => throw error);
            Assert.That(Assert.Throws<InvalidOperationException>(() => _ = throwingPart.Model), Is.SameAs(error));

            Assert.That(Assert.Throws<ArgumentNullException>(() => state.GetPart<ItemDatas>(null)).ParamName,
                Is.EqualTo("selector"));
            Assert.That(Assert.Throws<ArgumentNullException>(() =>
                new SavenService().GetStatePart<ProgressData, ItemDatas>(null)).ParamName, Is.EqualTo("selector"));
        }

        [Test]
        public async Task ReportsParentFileAndSaveEventsWithoutChildChanges()
        {
            var service = Open(CreateStore());
            var state = service.GetState<ProgressData>();
            var part = state.GetPart(model => model.Items);
            var original = part.Model;
            var before = 0;
            var completed = 0;
            bool? succeeded = null;
            void Before() => before++;
            void Completed(bool success)
            {
                completed++;
                succeeded = success;
            }

            part.BeforeSave += Before;
            part.SaveCompleted += Completed;
            Assert.That(part.LoadStatus, Is.EqualTo(state.LoadStatus));
            Assert.That(part.FilePath, Is.EqualTo(state.FilePath));
            Assert.That(part.HasSaveFile(), Is.False);

            await service.SaveAsync<ProgressData>();
            if (state.LatestVerification != null)
                await state.LatestVerification;

            Assert.That(part.HasSaveFile(), Is.EqualTo(state.HasSaveFile()).And.True);
            Assert.That(part.Model, Is.SameAs(original));
            Assert.That((before, completed, succeeded), Is.EqualTo((1, 1, (bool?)true)));

            part.BeforeSave -= Before;
            part.SaveCompleted -= Completed;
            await service.SaveAsync<ProgressData>();
            if (state.LatestVerification != null)
                await state.LatestVerification;

            Assert.That((before, completed), Is.EqualTo((1, 1)));
        }

        [Test]
        public async Task ObservesReplacementsDuringResetRecoveryAndCloudRestore()
        {
            var store = CreateStore();
            store.Save(new ProgressData { Items = new ItemDatas { Count = 3 } });
            var goodSave = File.ReadAllBytes(store.FilePath);
            File.WriteAllBytes(store.FilePath, new byte[] { 0 });

            var service = Register(CreateStore());
            await service.InitializeAsync();
            var state = service.GetState<ProgressData>();
            var part = state.GetPart(model => model.Items);
            Assert.That(part.LoadStatus, Is.EqualTo(SavenLoadStatus.RecoveryPending));

            var resetCount = 0;
            var reloadCount = 0;
            ItemDatas childDuringReset = null;
            ItemDatas childDuringReload = null;
            void Reset()
            {
                resetCount++;
                childDuringReset = part.Model;
            }
            void Reload()
            {
                reloadCount++;
                childDuringReload = part.Model;
            }

            part.ResetCompleted += Reset;
            part.Reloaded += Reload;
            var replacement = new ItemDatas { Count = 2 };
            state.Model.Items = replacement;
            Assert.That(part.Model, Is.SameAs(replacement));
            Assert.That((resetCount, reloadCount), Is.EqualTo((0, 0)));

            File.WriteAllBytes(store.FilePath, goodSave);
            Assert.That(await service.RecoverLoadAsync<ProgressData>(SavenLoadRecoveryAction.Retry), Is.True);
            var recovered = part.Model;
            Assert.That(recovered, Is.SameAs(state.Model.Items).And.SameAs(childDuringReload).And.Not.SameAs(replacement));
            Assert.That(recovered.Count, Is.EqualTo(3));
            Assert.That(part.LoadStatus, Is.EqualTo(state.LoadStatus));

            Assert.That(service.TryGetCloudSaveBinary<ProgressData>(out var cloud), Is.True);
            await service.ResetAsync<ProgressData>();
            var reset = part.Model;
            Assert.That(reset, Is.SameAs(state.Model.Items).And.SameAs(childDuringReset).And.Not.SameAs(recovered));

            await service.RestoreFromCloudBinaryAsync<ProgressData>(cloud);
            var restored = part.Model;
            Assert.That(restored, Is.SameAs(state.Model.Items).And.SameAs(childDuringReload).And.Not.SameAs(reset));
            Assert.That(restored.Count, Is.EqualTo(3));
            Assert.That(part.LoadStatus, Is.EqualTo(SavenLoadStatus.RestoredFromCloud));
            Assert.That((resetCount, reloadCount), Is.EqualTo((1, 2)));
            if (state.LatestVerification != null)
                await state.LatestVerification;

            part.ResetCompleted -= Reset;
            part.Reloaded -= Reload;
            await service.ResetAsync<ProgressData>();
            await service.RestoreFromCloudBinaryAsync<ProgressData>(cloud);
            if (state.LatestVerification != null)
                await state.LatestVerification;
            Assert.That((resetCount, reloadCount), Is.EqualTo((1, 2)));
        }

        SaveStore CreateStore() => new SaveStore(_directory, new JsonSavenSerializer());

        static SavenService Open(SaveStore store)
        {
            var service = Register(store);
            service.Initialize();
            return service;
        }

        static SavenService Register(SaveStore store)
        {
            var service = new SavenService();
            service.Register(store, () => new ProgressData());
            return service;
        }

        [Serializable]
        public sealed class ProgressData
        {
            public ItemDatas Items = new ItemDatas();
            public ItemDatas StoredItems = new ItemDatas();
        }

        [Serializable]
        public sealed class ItemDatas
        {
            public int Count;
        }
    }
}
