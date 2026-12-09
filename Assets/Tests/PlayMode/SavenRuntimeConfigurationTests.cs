using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;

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
        public void InvalidSaveLeavesManagerUninitializedUntilReadingSucceeds()
        {
            var fileName = $"saven-invalid-{Guid.NewGuid():N}.dat";
            var store = SavenSettings.LoadFromResources().CreateSaveStore(fileName);
            var invalid = new byte[] { 0 };
            var model = new NewData();
            var configuration = new SavenConfiguration();
            configuration.Register(fileName, () => model);
            Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath));
            try
            {
                File.WriteAllBytes(store.FilePath, invalid);
                Assert.Throws<InvalidDataException>(() => SavenManager.Initialize(configuration));
                Assert.That(SavenManager.WhenInitializedAsync().IsFaulted, Is.True);
                Assert.Throws<InvalidOperationException>(() => SavenManager.Get<NewData>());
                Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(invalid));

                File.Delete(store.FilePath);
                SavenManager.Initialize(configuration);
                Assert.That(SavenManager.Get<NewData>(), Is.SameAs(model));
            }
            finally
            {
                File.Delete(store.FilePath);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task AsyncInitializationWaitsForStartOverAndSavesBeforeReleasingModels(bool importFails)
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
                var initialize = SavenManager.InitializeAsync(configuration);

                Assert.That(presenter.Calls, Is.EqualTo(1));
                Assert.That(initialize.IsCompleted, Is.False);
                Assert.That(waiter.IsCompleted, Is.False);
                Assert.Throws<InvalidOperationException>(() => SavenManager.Get<NewData>());
                Assert.Throws<InvalidOperationException>(() => { _ = SavenManager.SaveAllAsync(); });
                Assert.That(File.ReadAllBytes(sourcePath), Is.EqualTo(original));

                presenter.Choice.SetResult(true);
                await waiter;
                Assert.That(store.TryLoad<NewData>(out var saved, out _), Is.True);
                Assert.That(saved.Coins, Is.EqualTo(3));
                await initialize;

                Assert.That(SavenManager.GetState<NewData>().LoadStatus,
                    Is.EqualTo(SavenLoadStatus.DefaultedAfterInvalidData));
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
                UnityEngine.Object.DestroyImmediate(settings);
                Directory.Delete(directory, recursive: true);
            }
        }

        [TestCase(null)]
        [TestCase("read")]
        [TestCase("write")]
        public async Task ManagerImportWaitsForDataAndSaveAndReportsFailureToBothWaiters(string failFirst)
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
                Assert.That(store.HasSave(), Is.False);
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

                    var failure = await ObserveFailure(initialize);
                    Assert.That(failure, Is.InstanceOf<IOException>());
                    Assert.That(await ObserveFailure(waiter), Is.SameAs(failure));
                    Assert.That(store.HasSave(), Is.False);
                    Assert.That(File.ReadAllText(legacyPath), Is.EqualTo("42"));

                    if (failFirst == "write")
                        Directory.Delete(store.FilePath);
                    importer.Response = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    initialize = SavenManager.InitializeAsync(configuration);
                    waiter = SavenManager.WhenInitializedAsync();
                }

                importer.Response.SetResult(model);
                await waiter;
                Assert.That(store.TryLoad<NewData>(out var imported, out _), Is.True);
                Assert.That(imported.Coins, Is.EqualTo(42));
                await initialize;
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

        sealed class FailingImporter : ISavenImporter<NewData>
        {
            public Task<NewData> TryImportAsync() => Task.FromException<NewData>(new IOException("Legacy save is unavailable."));
        }

        sealed class ControlledImporter : ISavenImporter<NewData>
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
