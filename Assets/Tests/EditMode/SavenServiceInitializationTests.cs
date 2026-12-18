using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Saven.Tests
{
    public sealed class SavenServiceInitializationTests
    {
        string _directory;

        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(Path.GetTempPath(), $"saven-initialization-{Guid.NewGuid():N}");
            Directory.CreateDirectory(_directory);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_directory, recursive: true);

        [Test]
        public async Task SynchronousRetryReadsRepairedSaveWithoutRepeatingResolvedRegistrations()
        {
            var pending = CreateCorruptStore();
            var loaded = CreateStore("loaded.dat");
            var recovered = CreateStore("recovered.dat");
            var imported = CreateStore("imported.dat");
            loaded.Save(new ResolvedModel<Loaded> { Value = 2 });
            recovered.Save(new ResolvedModel<Recovered> { Value = 3 });
            File.Move(recovered.FilePath, recovered.BackupFilePath);

            var service = new SavenService();
            service.Register<PendingModel>(pending);
            service.Register<ResolvedModel<Loaded>>(loaded);
            service.Register<ResolvedModel<Recovered>>(recovered);
            var importer = new CountingImporter();
            service.Register(imported, () => new ResolvedModel<Imported>(), asyncImporter: null, importer: importer);
            var failure = new InvalidOperationException("Final registration failed.");
            var fail = true;
            service.Register(CreateStore("last.dat"), () => fail ? throw failure : new FinalModel());

            await AssertInitializationFailsAsync(service, failure);
            Assert.That(service.IsInitialized, Is.False);
            pending.Save(new PendingModel { Value = 8 });
            fail = false;
            service.Initialize();

            Assert.That(service.HasPendingLoadRecovery, Is.False);
            Assert.That(service.GetState<PendingModel>().LoadStatus, Is.EqualTo(SavenLoadStatus.Loaded));
            Assert.That(service.Get<PendingModel>().Value, Is.EqualTo(8));
            AssertResolved<Loaded>(service, SavenLoadStatus.Loaded, 2);
            AssertResolved<Recovered>(service, SavenLoadStatus.RecoveredFromBackup, 3);
            AssertResolved<Imported>(service, SavenLoadStatus.Imported, 4);
            Assert.That(importer.Calls, Is.EqualTo(1));

            var pendingModel = service.Get<PendingModel>();
            service.Initialize();
            await service.InitializeAsync();
            Assert.That(service.Get<PendingModel>(), Is.SameAs(pendingModel));
        }

        [Test]
        public async Task SynchronousRetryPreservesPendingStartOverWriteAcrossAnotherFailure()
        {
            var pending = CreateCorruptStore();
            var original = File.ReadAllBytes(pending.FilePath);
            var recovery = Path.Combine(_directory, "Recovery");
            File.WriteAllText(Path.Combine(_directory, "CorruptSaves"), "archive blocked");
            File.WriteAllText(recovery, "recovery blocked");

            var service = new SavenService();
            var defaults = 0;
            var failure = new InvalidOperationException("Final registration failed.");
            var fail = true;
            service.Register(pending, () => new PendingModel { Value = ++defaults });
            service.Register(CreateStore("last.dat"), () => fail ? throw failure : new FinalModel());

            await AssertInitializationFailsAsync(service, failure);
            LogAssert.Expect(LogType.Error, new Regex("Starting over automatically.*pending"));
            Assert.That(Assert.Throws<InvalidOperationException>(service.Initialize), Is.SameAs(failure));
            Assert.That(service.HasPendingStorageSave(), Is.True);
            Assert.That(File.ReadAllBytes(pending.FilePath), Is.EqualTo(original));

            fail = false;
            service.Initialize();
            Assert.That(service.HasPendingLoadRecovery, Is.False);
            Assert.That(service.HasPendingStorageSave(), Is.True);
            Assert.That(service.Get<PendingModel>().Value, Is.EqualTo(2));
            Assert.That(defaults, Is.EqualTo(2));
            Assert.That(File.ReadAllBytes(pending.FilePath), Is.EqualTo(original));

            File.Delete(recovery);
            await service.RetryPendingStorageSavesAsync();
            Assert.That(service.HasPendingStorageSave(), Is.False);
            Assert.That(pending.TryLoad<PendingModel>(out var saved, out _), Is.True);
            Assert.That(saved.Value, Is.EqualTo(2));
            Assert.That(File.ReadAllBytes(Path.Combine(_directory, "pending.dat")), Is.EqualTo(original));
        }

        static async Task AssertInitializationFailsAsync(SavenService service, InvalidOperationException expected)
        {
            try
            {
                await service.InitializeAsync();
                Assert.Fail("The final registration should fail.");
            }
            catch (InvalidOperationException error)
            {
                Assert.That(error, Is.SameAs(expected));
            }
        }

        SaveStore CreateStore(string fileName) => new(_directory, new JsonSavenSerializer(), fileName: fileName);

        SaveStore CreateCorruptStore()
        {
            var store = CreateStore("pending.dat");
            File.WriteAllBytes(store.FilePath, new byte[] { 1, 2, 3 });
            return store;
        }

        static void AssertResolved<T>(SavenService service, SavenLoadStatus status, int value)
        {
            var state = service.GetState<ResolvedModel<T>>();
            Assert.That(state.LoadStatus, Is.EqualTo(status));
            Assert.That(state.Model.Value, Is.EqualTo(value));
            Assert.That(state.Model.Initializations, Is.EqualTo(1));
        }

        sealed class CountingImporter : ISavenImporter<ResolvedModel<Imported>>
        {
            public int Calls { get; private set; }

            public ResolvedModel<Imported> TryImport()
            {
                Calls++;
                return new ResolvedModel<Imported> { Value = 4 };
            }
        }

        public sealed class Loaded { }
        public sealed class Recovered { }
        public sealed class Imported { }

        [Serializable]
        public sealed class ResolvedModel<T> : ISavenInitialize
        {
            public int Value;
            [NonSerialized] public int Initializations;

            public void OnSavenInitialize() => Initializations++;
        }

        [Serializable]
        public sealed class PendingModel
        {
            public int Value;
        }

        [Serializable]
        public sealed class FinalModel { }
    }
}
