using System;
using System.Collections;
using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Saven.Tests
{
    public sealed class SavenRuntimeConfigurationTests
    {
        [SetUp]
        [TearDown]
        public void ResetManager()
        {
            typeof(SavenManager).GetMethod("ResetState", BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, null);
        }

        [Test]
        public void GetsPartOfRegisteredStateThroughManager()
        {
            var directory = Path.Combine(Application.temporaryCachePath, $"saven-part-{Guid.NewGuid():N}");
            var configuration = new SavenConfiguration(directory);
            configuration.Register("progress.dat", () => new PartParent());
            try
            {
                Assert.That(Assert.Throws<ArgumentNullException>(() =>
                    SavenManager.GetStatePart<PartParent, PartChild>(null)).ParamName, Is.EqualTo("selector"));

                SavenManager.Initialize(configuration);
                var part = SavenManager.GetStatePart<PartParent, PartChild>(model => model.Child);
                var parent = SavenManager.GetState<PartParent>();
                Assert.That(part.Model, Is.SameAs(parent.Model.Child));

                parent.Model.Child = new PartChild();
                Assert.That(part.Model, Is.SameAs(parent.Model.Child));
            }
            finally
            {
                ResetManager();
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
            }
        }

        [Serializable]
        public sealed class PartParent
        {
            public PartChild Child = new PartChild();
        }

        [Serializable]
        public sealed class PartChild { }

        [UnityTest]
        public IEnumerator SynchronousInitializationRoundTripsWithCustomProtectionOnUnityMainThread()
            => RunCustomProtectionRoundTrip(useAsync: false);

        [UnityTest]
        public IEnumerator AsynchronousInitializationRoundTripsWithCustomProtectionOnUnityMainThread()
            => RunCustomProtectionRoundTrip(useAsync: true);

        IEnumerator RunCustomProtectionRoundTrip(bool useAsync)
        {
            const string fileName = "progress.dat";
            const uint encryptionId = 0x10000u;
            var mainThread = Thread.CurrentThread.ManagedThreadId;
            var contextType = SynchronizationContext.Current?.GetType();
            Assert.That(contextType?.FullName, Is.EqualTo("UnityEngine.UnitySynchronizationContext"));

            var directory = Path.Combine(Application.temporaryCachePath, $"saven-protection-{Guid.NewGuid():N}");
            var settings = ScriptableObject.CreateInstance<SavenSettings>();
            UseManagerSettings(settings);
            try
            {
                var writer = new RecordingProtector(encryptionId);
                var initialize = InitializeProtectedSave(writer);
                yield return new WaitUntil(() => initialize.IsCompleted);
                initialize.GetAwaiter().GetResult();
                Assert.That(SavenManager.GetState<NewData>().LoadStatus, Is.EqualTo(SavenLoadStatus.NoSave));

                var original = SavenManager.Get<NewData>();
                original.Coins = 42;
                var save = SavenManager.SaveAsync<NewData>();
                yield return new WaitUntil(() => save.IsCompleted);
                save.GetAwaiter().GetResult();
                var verification = SavenManager.GetState<NewData>().LatestVerification;
                if (verification != null)
                {
                    yield return new WaitUntil(() => verification.IsCompleted);
                    Assert.That(verification.GetAwaiter().GetResult(), Is.True);
                }
                Assert.That(writer.EncryptCalls, Is.GreaterThan(1), "The save must use the protector beyond its self-test.");

                using (var file = File.OpenRead(Path.Combine(directory, settings.SaveFolderName, fileName)))
                using (var header = new BinaryReader(file))
                {
                    header.ReadUInt32(); // Magic.
                    header.ReadInt32(); // Format version.
                    Assert.That(header.ReadUInt32(), Is.EqualTo(encryptionId));
                }

                ResetManager();
                UseManagerSettings(settings);
                var reader = new RecordingProtector(encryptionId);
                initialize = InitializeProtectedSave(reader);
                yield return new WaitUntil(() => initialize.IsCompleted);
                initialize.GetAwaiter().GetResult();

                var state = SavenManager.GetState<NewData>();
                Assert.That(state.LoadStatus, Is.EqualTo(SavenLoadStatus.Loaded));
                Assert.That(state.Model, Is.Not.SameAs(original));
                Assert.That(state.Model.Coins, Is.EqualTo(42));
                Assert.That(reader.DecryptCalls, Is.GreaterThan(1), "The load must decrypt the save beyond its self-test.");
                Assert.That(writer.CallSites, Is.All.EqualTo((mainThread, contextType)));
                Assert.That(reader.CallSites, Is.All.EqualTo((mainThread, contextType)));

                Task InitializeProtectedSave(RecordingProtector protector)
                {
                    var configuration = new SavenConfiguration(directory);
                    configuration.SetSaveProtectorFactory(name =>
                    {
                        protector.RecordCallSite();
                        Assert.That(name, Is.EqualTo(fileName));
                        return protector;
                    });
                    configuration.Register<NewData>(fileName);
                    if (useAsync)
                        return SavenManager.InitializeAsync(configuration);
                    SavenManager.Initialize(configuration);
                    return Task.CompletedTask;
                }
            }
            finally
            {
                ResetManager();
                UnityEngine.Object.DestroyImmediate(settings);
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
            }
        }

        [TestCase(false, true, 0x10000u)]
        [TestCase(true, true, 0x10000u)]
        [TestCase(false, false, 0u)]
        [TestCase(true, false, 0u)]
        [TestCase(false, false, 1u)]
        [TestCase(true, false, 1u)]
        [TestCase(false, false, 0xFFFFu)]
        [TestCase(true, false, 0xFFFFu)]
        public async Task ManagerRejectsInvalidCustomProtectionDuringInitialization(
            bool useAsync, bool encryptLocalSaves, uint encryptionId)
        {
            var settings = ScriptableObject.CreateInstance<SavenSettings>();
            typeof(SavenSettings).GetField("_encryptLocalSaves", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(settings, encryptLocalSaves);
            UseManagerSettings(settings);
            try
            {
                var configuration = new SavenConfiguration();
                configuration.Register<NewData>($"saven-invalid-protection-{Guid.NewGuid():N}.dat");
                var protector = new RecordingProtector(encryptionId);
                var factoryCalls = 0;
                configuration.SetSaveProtectorFactory(_ =>
                {
                    factoryCalls++;
                    return protector;
                });
                var ready = SavenManager.WhenInitializedAsync();

                var error = useAsync
                    ? await ObserveFailure(SavenManager.InitializeAsync(configuration))
                    : Assert.Throws<InvalidOperationException>(() => SavenManager.Initialize(configuration));
                Assert.That(error, Is.TypeOf<InvalidOperationException>());
                Assert.That(error.Message, Does.Contain(encryptLocalSaves ? "Encrypt Local Saves" : "65536"));
                Assert.That(ready.Exception?.GetBaseException(), Is.SameAs(error));
                Assert.That(factoryCalls, Is.EqualTo(encryptLocalSaves ? 0 : 1));
                Assert.That(protector.CallSites, Is.Empty);
                Assert.Throws<InvalidOperationException>(() => SavenManager.Get<NewData>());
            }
            finally
            {
                ResetManager();
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

        static void UseManagerSettings(SavenSettings settings)
        {
            typeof(SavenManager).GetField("s_settings", BindingFlags.Static | BindingFlags.NonPublic)
                .SetValue(null, settings);
        }

        sealed class RecordingProtector : ISaveProtector
        {
            public readonly ConcurrentQueue<(int ThreadId, Type ContextType)> CallSites = new();

            public RecordingProtector(uint encryptionId) => EncryptionId = encryptionId;

            public uint EncryptionId { get; }
            public int EncryptCalls { get; private set; }
            public int DecryptCalls { get; private set; }

            public byte[] Encrypt(byte[] plaintext)
            {
                RecordCallSite();
                EncryptCalls++;
                return Transform(plaintext);
            }

            public byte[] Decrypt(byte[] ciphertext)
            {
                RecordCallSite();
                DecryptCalls++;
                return Transform(ciphertext);
            }

            public void RecordCallSite()
                => CallSites.Enqueue((Thread.CurrentThread.ManagedThreadId, SynchronizationContext.Current?.GetType()));

            static byte[] Transform(byte[] data)
            {
                var result = new byte[data.Length];
                for (var i = 0; i < data.Length; i++)
                    result[i] = (byte)(data[i] ^ 0xA5);
                return result;
            }
        }

        [Test]
        public void DuplicateSavePathLeavesExistingRegistrationsIntact()
        {
            var existingFile = $"saven-existing-{Guid.NewGuid():N}.dat";
            var newFile = $"saven-new-{Guid.NewGuid():N}.dat";
            SavenManager.Register<ExistingData>(existingFile);
            var configuration = new SavenConfiguration();
            configuration.Register<NewData>(newFile);
            configuration.Register<OtherData>(existingFile);

            Assert.Throws<InvalidOperationException>(() => SavenManager.Initialize(configuration));

            SavenManager.Register<NewData>(newFile);
            SavenManager.Initialize();
            Assert.That(SavenManager.Get<ExistingData>(), Is.Not.Null);
            Assert.That(SavenManager.Get<NewData>(), Is.Not.Null);
        }

        [Test]
        public void SameConfigurationCanRetryAfterLoadingFails()
        {
            var model = new NewData();
            var attempts = 0;
            var configuration = new SavenConfiguration();
            configuration.Register($"saven-retry-{Guid.NewGuid():N}.dat", () =>
            {
                if (++attempts == 1)
                    throw new InvalidOperationException("Default factory failed.");

                return model;
            });

            Assert.Throws<InvalidOperationException>(() => SavenManager.Initialize(configuration));

            SavenManager.Initialize(configuration);
            SavenManager.Initialize(configuration);
            Assert.That(SavenManager.Get<NewData>(), Is.SameAs(model));
            Assert.That(attempts, Is.EqualTo(2));
        }

        [Test]
        public async Task UnreadableSaveExposesDefaultsAndBlocksWritesUntilRetry()
        {
            var fileName = $"saven-invalid-{Guid.NewGuid():N}.dat";
            var settings = UnityEngine.Object.Instantiate(SavenSettings.LoadFromResources());
            typeof(SavenSettings).GetField("_dialogPresenter", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(settings, null);
            UseManagerSettings(settings);
            var store = settings.CreateSaveStore(fileName);
            var invalid = new byte[] { 0 };
            var model = new NewData();
            var configuration = new SavenConfiguration();
            configuration.Register(fileName, () => model);
            Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath));
            try
            {
                File.WriteAllBytes(store.FilePath, invalid);
                await SavenManager.InitializeAsync(configuration);
                var state = SavenManager.GetState<NewData>();
                Assert.That(state.Model, Is.SameAs(model));
                Assert.That(state.LoadStatus, Is.EqualTo(SavenLoadStatus.RecoveryPending));
                Assert.That(SavenManager.WhenInitializedAsync().IsCompletedSuccessfully, Is.True);
                Assert.That(await ObserveFailure(SavenManager.SaveAsync<NewData>()), Is.InstanceOf<InvalidOperationException>());
                Assert.That(await ObserveFailure(SavenManager.SaveAllAsync()), Is.InstanceOf<InvalidOperationException>());
                Assert.That(await ObserveFailure(SavenManager.ResetAsync<NewData>()), Is.InstanceOf<InvalidOperationException>());
                Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(invalid));

                File.Delete(store.FilePath);
                Assert.That(await SavenManager.RecoverLoadAsync<NewData>(SavenLoadRecoveryAction.Retry), Is.True);
                Assert.That(state.PendingLoadError, Is.Null);
                Assert.That(SavenManager.Get<NewData>(), Is.SameAs(model));
            }
            finally
            {
                ResetManager();
                UnityEngine.Object.DestroyImmediate(settings);
                File.Delete(store.FilePath);
            }
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        public async Task ExplicitRecoveryRunsAfterSavesLoad(bool importFails, bool retry)
        {
            const BindingFlags instanceFields = BindingFlags.Instance | BindingFlags.NonPublic;
            var presenter = new RecoveryPresenter();
            var settings = ScriptableObject.CreateInstance<SavenSettings>();
            typeof(SavenSettings).GetField("_saveFolderName", instanceFields)
                .SetValue(settings, $"saven-recovery-{Guid.NewGuid():N}");
            typeof(SavenSettings).GetField("_dialogPresenter", instanceFields).SetValue(settings, presenter);
            typeof(SavenSettings).GetField("_dialogTexts", instanceFields)
                .SetValue(settings, SavenSettings.LoadFromResources().DialogTexts);
            typeof(SavenSettings).GetField("_allowWorkerDeserialization", instanceFields).SetValue(settings, false);
            typeof(SavenSettings).GetField("_verifyAfterSave", instanceFields).SetValue(settings, false);
            typeof(SavenManager).GetField("s_settings", BindingFlags.Static | BindingFlags.NonPublic)
                .SetValue(null, settings);

            const string fileName = "progress.dat";
            var store = settings.CreateSaveStore(fileName);
            var directory = Path.GetDirectoryName(store.FilePath);
            Directory.CreateDirectory(directory);
            try
            {
                var original = new byte[] { 0 };
                var sourcePath = importFails ? Path.Combine(directory, "legacy.txt") : store.FilePath;
                File.WriteAllBytes(sourcePath, original);
                var configuration = new SavenConfiguration();
                var registration = configuration.Register(fileName, () => new NewData { Coins = 3 });
                if (importFails)
                    registration.WithImporter(new FailingImporter());
                var waiter = SavenManager.WhenInitializedAsync();
                await SavenManager.InitializeAsync(configuration);
                Assert.That(waiter.IsCompletedSuccessfully, Is.True);
                var state = SavenManager.GetState<NewData>();
                Assert.That(state.Model.Coins, Is.EqualTo(3));
                UnityEngine.Object.FindFirstObjectByType<SavenLifecycle>().SendMessage("Update");
                Assert.That(presenter.Calls, Is.Zero);
                var recovery = SavenManager.RecoverPendingLoadsAsync();
                Assert.That(presenter.Calls, Is.EqualTo(1));
                Assert.That(File.ReadAllBytes(sourcePath), Is.EqualTo(original));
                var reloaded = new TaskCompletionSource<bool>();
                state.Reloaded += () => reloaded.TrySetResult(true);
                if (retry)
                {
                    File.Delete(store.FilePath);
                    store.Save(new NewData { Coins = 42 });
                }
                presenter.Choice.SetResult(!retry);
                Assert.That(await Task.WhenAny(reloaded.Task, Task.Delay(5000)), Is.SameAs(reloaded.Task));
                Assert.That(await Task.WhenAny(recovery, Task.Delay(5000)), Is.SameAs(recovery));
                await recovery;
                Assert.That(state.LoadStatus, Is.EqualTo(retry ? SavenLoadStatus.Loaded : SavenLoadStatus.DefaultedAfterInvalidData));
                Assert.That(store.TryLoad<NewData>(out var saved, out _), Is.True);
                Assert.That(saved.Coins, Is.EqualTo(retry ? 42 : 3));
                if (retry)
                    return;
                if (importFails)
                    Assert.That(File.ReadAllBytes(sourcePath), Is.EqualTo(original));
                else
                {
                    var archived = Directory.GetFiles(Path.Combine(directory, "CorruptSaves"), fileName,
                        SearchOption.AllDirectories);
                    Assert.That(archived, Has.Length.EqualTo(1));
                    Assert.That(File.ReadAllBytes(archived[0]), Is.EqualTo(original));
                }
            }
            finally
            {
                ResetManager();
                UnityEngine.Object.DestroyImmediate(settings);
                Directory.Delete(directory, recursive: true);
            }
        }

        [Test]
        public async Task ManagerRejectsAsyncImporterWithoutPublishingOrStartingRecovery()
        {
            var directory = Path.Combine(Path.GetTempPath(), $"saven-import-{Guid.NewGuid():N}");
            var configuration = new SavenConfiguration(directory);
            var importer = new ControlledImporter();
            configuration.Register<NewData>("progress.dat").WithImporter(importer);
            var waiter = SavenManager.WhenInitializedAsync();

            try
            {
                var error = Assert.Throws<InvalidOperationException>(() => SavenManager.Initialize(configuration));
                Assert.That(waiter.Exception?.GetBaseException(), Is.SameAs(error));
                Assert.That(importer.Requested.Task.IsCompleted, Is.False);
                Assert.That(SavenManager.HasPendingLoadRecovery, Is.False);
                Assert.Throws<InvalidOperationException>(() => SavenManager.Get<NewData>());

                importer.Response.SetResult(null);
                await SavenManager.InitializeAsync(configuration);
                Assert.That(SavenManager.WhenInitializedAsync().IsCompletedSuccessfully, Is.True);
                Assert.That(SavenManager.GetState<NewData>().LoadStatus, Is.EqualTo(SavenLoadStatus.NoSave));
                Assert.Throws<InvalidOperationException>(() => SavenManager.Initialize());
                Assert.Throws<InvalidOperationException>(() => SavenManager.Initialize(configuration));
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
            }
        }

        [TestCase(null)]
        [TestCase("read")]
        [TestCase("write")]
        public async Task ManagerImportPublishesDataOrAllowsPostInitializationRetry(string failFirst)
        {
            var settings = UnityEngine.Object.Instantiate(SavenSettings.LoadFromResources());
            typeof(SavenSettings).GetField("_dialogPresenter", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(settings, null);
            typeof(SavenManager).GetField("s_settings", BindingFlags.Static | BindingFlags.NonPublic)
                .SetValue(null, settings);

            var directory = Path.Combine(Path.GetTempPath(), $"saven-import-{Guid.NewGuid():N}");
            Directory.CreateDirectory(directory);
            var legacyPath = Path.Combine(directory, "legacy.txt");
            File.WriteAllText(legacyPath, "42");
            try
            {
                const string fileName = "progress.dat";
                var store = settings.CreateSaveStore(fileName, 1, directory);
                var importer = new ControlledImporter();
                var configuration = new SavenConfiguration(directory);
                configuration.Register<NewData>(fileName).WithImporter(importer);
                var waiter = SavenManager.WhenInitializedAsync();
                var initialize = SavenManager.InitializeAsync(configuration);

                await importer.Requested.Task;
                Assert.That(initialize.IsCompleted, Is.False);
                Assert.That(waiter.IsCompleted, Is.False);
                Assert.That(store.HasSaveFile(), Is.False);
                Assert.Throws<InvalidOperationException>(() => SavenManager.Get<NewData>());

                var model = new NewData { Coins = int.Parse(File.ReadAllText(legacyPath)) };
                if (failFirst != null)
                {
                    if (failFirst == "read")
                        importer.Response.SetException(new IOException("Legacy storage is offline."));
                    else
                    {
                        Directory.CreateDirectory(store.FilePath);
                        importer.Response.SetResult(model);
                    }

                    await initialize;
                    await waiter;
                    Assert.That(SavenManager.GetState<NewData>().PendingLoadError, Is.InstanceOf<IOException>());
                    Assert.That(store.HasSaveFile(), Is.False);
                    Assert.That(File.ReadAllText(legacyPath), Is.EqualTo("42"));

                    if (failFirst == "write")
                        Directory.Delete(store.FilePath);
                    importer.Response = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    initialize = SavenManager.RecoverLoadAsync<NewData>(SavenLoadRecoveryAction.Retry);
                    Assert.That(initialize.IsCompleted, Is.False);
                    Assert.That(await ObserveFailure(SavenManager.RecoverLoadAsync<NewData>(SavenLoadRecoveryAction.StartOver)),
                        Is.InstanceOf<InvalidOperationException>());
                    Assert.That(await ObserveFailure(SavenManager.RestoreFromCloudAsync(model)), Is.InstanceOf<InvalidOperationException>());
                }

                importer.Response.SetResult(model);
                await initialize;
                await waiter;
                Assert.That(store.TryLoad<NewData>(out var imported, out _), Is.True);
                Assert.That(imported.Coins, Is.EqualTo(42));
                Assert.That(SavenManager.Get<NewData>().Coins, Is.EqualTo(42));
                Assert.That(SavenManager.GetState<NewData>().LoadStatus, Is.EqualTo(SavenLoadStatus.Imported));
                Assert.That(File.ReadAllText(legacyPath), Is.EqualTo("42"));
                var verification = SavenManager.GetState<NewData>().LatestVerification;
                if (verification != null)
                    Assert.That(await verification, Is.True);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(settings);
                Directory.Delete(directory, recursive: true);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task CloudRestorePublishesOnlyAfterSuccessfulWrite(bool damaged)
        {
            var directory = Path.Combine(Path.GetTempPath(), $"saven-cloud-{Guid.NewGuid():N}");
            var configuration = new SavenConfiguration(directory);
            configuration.Register<NewData>("progress.dat");
            var store = SavenSettings.LoadFromResources().CreateSaveStore("progress.dat", 1, directory);
            Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath));
            try
            {
                if (damaged)
                    File.WriteAllBytes(store.FilePath, new byte[] { 0 });
                else
                    store.Save(new NewData { Coins = 7 });
                await SavenManager.InitializeAsync(configuration);
                var state = SavenManager.GetState<NewData>();
                var previous = state.Model;
                var original = File.ReadAllBytes(store.FilePath);
                var cloud = new NewData { Coins = 42 };
                var alternate = Path.Combine(Path.GetDirectoryName(store.FilePath), "Recovery",
                    Path.GetFileName(store.TemporaryFilePath));
                Directory.CreateDirectory(store.TemporaryFilePath);
                Directory.CreateDirectory(alternate);
                Assert.That(await ObserveFailure(SavenManager.RestoreFromCloudAsync(cloud)), Is.Not.Null);
                Assert.That(state.Model, Is.SameAs(previous));
                Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(original));
                Directory.Delete(store.TemporaryFilePath);
                Directory.Delete(alternate);

                await SavenManager.RestoreFromCloudAsync(cloud);
                Assert.That(state.Model, Is.SameAs(cloud));
                Assert.That(state.LoadStatus, Is.EqualTo(SavenLoadStatus.RestoredFromCloud));
                Assert.That(state.PendingLoadError, Is.Null);
                Assert.That(store.TryLoad<NewData>(out var restored, out _), Is.True);
                Assert.That(restored.Coins, Is.EqualTo(42));
                if (state.LatestVerification != null)
                    Assert.That(await state.LatestVerification, Is.True);
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        [Test]
        public async Task ManagerExportsFromSaveCompletedAndRestoresTheBinary()
        {
            var settings = UnityEngine.Object.Instantiate(SavenSettings.LoadFromResources());
            typeof(SavenSettings).GetField("_serializer", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(settings, new JsonSavenSerializer());
            typeof(SavenManager).GetField("s_settings", BindingFlags.Static | BindingFlags.NonPublic)
                .SetValue(null, settings);
            var directory = Path.Combine(Path.GetTempPath(), $"saven-cloud-binary-{Guid.NewGuid():N}");
            var configuration = new SavenConfiguration(directory);
            configuration.Register<NewData>("progress.dat");
            byte[] binary = null;
            void Capture(Type type, bool success)
            {
                if (type == typeof(NewData) && success)
                    Assert.That(SavenManager.TryGetCloudSaveBinary<NewData>(out binary), Is.True);
            }

            try
            {
                SavenManager.Initialize(configuration);
                SavenManager.SaveCompleted += Capture;
                SavenManager.Get<NewData>().Coins = 42;
                await SavenManager.SaveAsync<NewData>();
                Assert.That(binary, Is.Not.Null);
                Assert.That(SavenManager.TryGetCloudSaveMetadata(binary, out var count, out var utc), Is.True);
                Assert.That(SavenManager.GetCloudSyncStatus<NewData>(binary), Is.EqualTo(SavenCloudSyncStatus.Conflict));
                Assert.That(SavenManager.MarkCloudSynced<NewData>(binary), Is.True);

                var state = SavenManager.GetState<NewData>();
                var reloaded = 0;
                state.Reloaded += () => reloaded++;
                state.Model.Coins = 15;
                await SavenManager.RestoreFromCloudBinaryAsync<NewData>(binary);

                Assert.That(reloaded, Is.EqualTo(1));
                Assert.That(state.Model.Coins, Is.EqualTo(42));
                Assert.That(SavenManager.GetCloudSyncStatus<NewData>(binary), Is.EqualTo(SavenCloudSyncStatus.InSync));
                Assert.That(SavenManager.TryGetSaveMetadata<NewData>(out var localCount, out var localUtc), Is.True);
                Assert.That((localCount, localUtc), Is.EqualTo((count, utc)));
                if (state.LatestVerification != null)
                    Assert.That(await state.LatestVerification, Is.True);
            }
            finally
            {
                SavenManager.SaveCompleted -= Capture;
                UnityEngine.Object.DestroyImmediate(settings);
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
            }
        }

        static async Task<Exception> ObserveFailure(Task operation)
        {
            try
            {
                await operation;
                return null;
            }
            catch (Exception error)
            {
                return error;
            }
        }

        sealed class FailingImporter : ISavenAsyncImporter<NewData>
        {
            public Task<NewData> TryImportAsync() => Task.FromException<NewData>(new IOException("Legacy save is unavailable."));
        }

        sealed class ControlledImporter : ISavenAsyncImporter<NewData>
        {
            public readonly TaskCompletionSource<bool> Requested = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public TaskCompletionSource<NewData> Response = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public Task<NewData> TryImportAsync()
            {
                Requested.TrySetResult(true);
                return Response.Task;
            }
        }

        sealed class RecoveryPresenter : ISavenDialogPresenter
        {
            public readonly TaskCompletionSource<bool> Choice = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public int Calls { get; private set; }

            public Task<bool> ConfirmAsync(string title, string message, string confirmButtonText, string cancelButtonText,
                CancellationToken cancellationToken = default)
            {
                Calls++;
                return Choice.Task;
            }
        }

        [Test]
        public void DefaultFactoryInvalidDataPropagates()
        {
            var configuration = new SavenConfiguration();
            configuration.Register<NewData>($"saven-factory-{Guid.NewGuid():N}.dat",
                () => throw new InvalidDataException("Factory failed."));

            Assert.Throws<InvalidDataException>(() =>
                SavenManager.Initialize(configuration));
        }

        [Serializable]
        sealed class ExistingData { }

        [Serializable]
        sealed class NewData
        {
            public int Coins;
        }

        [Serializable]
        sealed class OtherData { }
    }
}
