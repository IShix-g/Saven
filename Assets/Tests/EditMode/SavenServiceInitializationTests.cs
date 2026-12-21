using System;
using System.Collections.Generic;
using System.Threading;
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
            var states = new List<(bool Saving, int Thread)>();
            var mainThread = Thread.CurrentThread.ManagedThreadId;
            service.SavingStateChanged += saving => states.Add((saving, Thread.CurrentThread.ManagedThreadId));
            await service.RetryPendingStorageSavesAsync();
            Assert.That(states, Is.EqualTo(new[] { (true, mainThread), (false, mainThread) }));
            Assert.That(service.HasPendingStorageSave(), Is.False);
            Assert.That(pending.TryLoad<PendingModel>(out var saved, out _), Is.True);
            Assert.That(saved.Value, Is.EqualTo(2));
            Assert.That(File.ReadAllBytes(Path.Combine(_directory, "pending.dat")), Is.EqualTo(original));
        }

        [Test]
        public void SavingStateQueuesReentrantTransitionsAndIsolatesHandlersAndServices()
        {
            var service = new SavenService();
            var other = new SavenService();
            service.Register<PendingModel>(CreateStore("first.dat"));
            other.Register<PendingModel>(CreateStore("second.dat"));
            service.Initialize();
            other.Initialize();

            var first = new List<bool>();
            var second = new List<bool>();
            var otherNotifications = 0;
            var completionStates = new List<bool>();
            var thread = Thread.CurrentThread.ManagedThreadId;
            var threads = new List<int>();
            Task reentrant = null;
            other.SavingStateChanged += _ => otherNotifications++;
            service.SaveCompleted += (_, _) => completionStates.Add(service.IsSaving);
            service.GetState<PendingModel>().SaveCompleted += _ => completionStates.Add(service.IsSaving);
            service.SavingStateChanged += saving =>
            {
                first.Add(saving);
                if (!saving && first.Count == 2)
                    reentrant = service.SaveAsync<PendingModel>();
            };
            service.SavingStateChanged += saving =>
            {
                if (saving && first.Count == 1)
                    throw new InvalidOperationException();
            };
            service.SavingStateChanged += saving =>
            {
                threads.Add(Thread.CurrentThread.ManagedThreadId);
                second.Add(saving);
            };

            LogAssert.Expect(LogType.Warning, "Saven: SavingStateChanged handler threw InvalidOperationException.");
            Assert.That(service.SaveAsync<PendingModel>().IsCompletedSuccessfully, Is.True);
            Assert.That(reentrant?.IsCompletedSuccessfully, Is.True);
            Assert.That(first, Is.EqualTo(new[] { true, false, true, false }));
            Assert.That(second, Is.EqualTo(first));
            Assert.That(threads, Is.All.EqualTo(thread));
            Assert.That(completionStates, Is.EqualTo(new[] { true, true, true, true }));
            Assert.That(service.IsSaving || other.IsSaving, Is.False);
            Assert.That(otherNotifications, Is.Zero);
        }

        [Test]
        public async Task RejectedSavesAndNonSaveOperationsDoNotChangeSavingState()
        {
            var service = new SavenService();
            service.Register<PendingModel>(CreateCorruptStore());
            service.Register<FinalModel>(CreateStore("healthy.dat"));
            var states = new List<bool>();
            service.SavingStateChanged += states.Add;
            Assert.That(service.IsSaving, Is.False);
            Assert.Throws<InvalidOperationException>(() => service.SaveAsync<PendingModel>());
            await service.InitializeAsync();
            Assert.That(service.HasPendingLoadRecovery, Is.True);
            Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveAsync<PendingModel>());
            Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveAllAsync());
            await service.RetryPendingStorageSavesAsync();
            await service.ResetAsync<FinalModel>();
            await service.RestoreFromCloudAsync(new FinalModel());
            Assert.That(states, Is.Empty);
            Assert.That(service.IsSaving, Is.False);
        }

        [Test]
        public async Task DeferredRetryKeepsSavingStateUntilThePendingWriteCompletes()
        {
            var blockedDirectory = Path.Combine(_directory, "blocked");
            var store = new SaveStore(blockedDirectory, new JsonSavenSerializer());
            var service = new SavenService();
            service.Register<PendingModel>(store);
            service.Initialize();
            File.WriteAllText(blockedDirectory, "blocks directory creation");
            service.Get<PendingModel>().Value = 12;
            Assert.CatchAsync<IOException>(() => service.SaveAsync<PendingModel>());
            Assert.That(service.HasPendingStorageSave(), Is.True);
            File.Delete(blockedDirectory);

            var states = new List<bool>();
            var completionStates = new List<(bool Succeeded, bool Saving)>();
            var main = Thread.CurrentThread.ManagedThreadId;
            var notificationThreads = new List<int>();
            service.SavingStateChanged += saving =>
            {
                states.Add(saving);
                notificationThreads.Add(Thread.CurrentThread.ManagedThreadId);
            };
            service.SaveCompleted += (_, succeeded) => completionStates.Add((succeeded, service.IsSaving));

            Task retry = null;
            var wasDeferred = false;
            var batchFailure = new InvalidOperationException("Do not replace the pending snapshot.");
            service.BeforeSaveAll += () =>
            {
                retry = service.RetryPendingStorageSavesAsync();
                wasDeferred = !retry.IsCompleted;
                throw batchFailure;
            };
            service.Get<PendingModel>().Value = 99;

            Assert.That(Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveAllAsync()), Is.SameAs(batchFailure));
            Assert.That(wasDeferred, Is.True);
            Assert.That(retry, Is.Not.Null);
            await retry;
            Assert.That(states, Is.EqualTo(new[] { true, false }));
            Assert.That(notificationThreads, Is.EqualTo(new[] { main, main }));
            Assert.That(completionStates, Is.EqualTo(new[] { (false, true), (true, true) }));
            Assert.That(service.IsSaving || service.HasPendingStorageSave(), Is.False);
            Assert.That(store.TryLoad<PendingModel>(out var saved, out _), Is.True);
            Assert.That(saved.Value, Is.EqualTo(12));

            states.Clear();
            await service.RetryPendingStorageSavesAsync();
            Assert.That(states, Is.Empty);
        }

        [Test]
        public async Task NamedSnapshotSavingStateCoversDirectAndDeferredRequests()
        {
            var store = CreateStore("named.dat");
            var service = new SavenService();
            service.Register<PendingModel>(store);
            service.Register<FinalModel>(CreateCorruptStore());
            await service.InitializeAsync();
            var archive = new NamedSaveSnapshots(store.FilePath);
            var states = new List<bool>();
            service.SavingStateChanged += states.Add;

            Assert.Throws<ArgumentException>(() => service.SaveSnapshotAsync<PendingModel>(" "));
            Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveSnapshotAsync<FinalModel>("Blocked"));
            Assert.That(states, Is.Empty);

            await service.SaveSnapshotAsync<PendingModel>("Direct");
            Assert.That(states, Is.EqualTo(new[] { true, false }));
            Assert.That(archive.List(), Has.Length.EqualTo(1));

            Assert.That(await service.RecoverLoadAsync<FinalModel>(SavenLoadRecoveryAction.StartOver), Is.True);
            states.Clear();
            var completionStates = new List<bool>();
            service.SaveCompleted += (_, _) => completionStates.Add(service.IsSaving);
            Task snapshot = null, invalid = null;
            var wasDeferred = false;
            service.BeforeSaveAll += () =>
            {
                invalid = service.SaveSnapshotAsync<PendingModel>(" ");
                snapshot = service.SaveSnapshotAsync<PendingModel>("Deferred");
                wasDeferred = !snapshot.IsCompleted;
            };

            await service.SaveAllAsync();
            Assert.ThrowsAsync<ArgumentException>(() => invalid);
            Assert.That(wasDeferred, Is.True);
            Assert.That(snapshot, Is.Not.Null);
            await snapshot;
            Assert.That(states, Is.EqualTo(new[] { true, false }));
            Assert.That(completionStates, Is.EqualTo(new[] { true, true, true }));
            Assert.That(archive.List(), Has.Length.EqualTo(2));
            Assert.That(service.IsSaving, Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task DeferredSaveSettlesAfterFailureOrCancellationWithoutAnIdleTransition(bool cancel)
        {
            var service = new SavenService();
            service.Register<PendingModel>(CreateStore("first.dat"));
            service.Register<FinalModel>(CreateStore("second.dat"));
            service.Initialize();
            var states = new List<bool>();
            var reentryRejected = false;
            var fail = false;
            Task deferred = null, duplicate = null;
            service.SavingStateChanged += states.Add;
            service.BeforeSaveAll += () =>
            {
                try
                {
                    _ = service.SaveAllAsync();
                }
                catch (InvalidOperationException)
                {
                    reentryRejected = true;
                }
                deferred = service.SaveAsync<PendingModel>();
                duplicate = service.SaveAsync<PendingModel>();
            };
            service.GetState<PendingModel>().BeforeSave += () =>
            {
                if (fail)
                    throw cancel ? new OperationCanceledException() : new InvalidOperationException();
                fail = true;
            };

            await service.SaveAllAsync();
            Assert.That(reentryRejected, Is.True);
            Assert.That(deferred, Is.SameAs(duplicate));
            Assert.That(deferred.IsCanceled, Is.EqualTo(cancel));
            Assert.That(deferred.IsFaulted, Is.EqualTo(!cancel));
            Assert.That(states, Is.EqualTo(new[] { true, false }));
            Assert.That(service.IsSaving, Is.False);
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
