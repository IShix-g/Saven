using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace Saven.Tests
{
    public sealed class SavenCloudSaveTests
    {
        const string FileName = "progress.dat";
        string _root;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "saven-cloud-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_root, recursive: true);

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public async Task TransfersTheCommittedSaveAcrossLocalStorageFormats(bool encrypted, bool editorJson)
        {
            var source = Open(CreateStore("source", encrypted: encrypted, editorJson: editorJson));
            var destinationStore = CreateStore("destination", encrypted: editorJson, editorJson: encrypted);
            var destination = Open(destinationStore);
            Assert.That(source.TryGetCloudSaveBinary<Progress>(out var binary), Is.False);
            Assert.That(binary, Is.Null);

            var completions = 0;
            source.SaveCompleted += (type, succeeded) =>
            {
                Assert.That(type, Is.EqualTo(typeof(Progress)));
                Assert.That(succeeded, Is.True);
                // A change to the in-memory model at notification time must not enter the export.
                source.Get<Progress>().Coins = 99;
                Assert.That(source.TryGetCloudSaveBinary<Progress>(out binary), Is.True);
                completions++;
            };
            source.Get<Progress>().Coins = 42;
            await source.SaveAsync<Progress>();
            Assert.That(completions, Is.EqualTo(1));
            Assert.That(Encoding.UTF8.GetString(binary), Does.Contain("\"Coins\""));
            var cloud = ReadMetadata(binary);
            Assert.That(cloud.Count, Is.EqualTo(1));
            Assert.That(cloud.SavedUtc.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(LocalMetadata(source), Is.EqualTo(cloud));

            destination.Get<Progress>().Coins = 3;
            await destination.SaveAsync<Progress>();
            await destination.SaveAsync<Progress>(); // Binary restoration adopts even an older count when asked.
            var state = destination.GetState<Progress>();
            var original = state.Model;
            var notifications = 0;
            var saveCompletions = 0;
            destination.SaveCompleted += (_, _) => saveCompletions++;
            state.Reloaded += () =>
            {
                Assert.That(state.Model.Coins, Is.EqualTo(42));
                Assert.That(LocalMetadata(destination), Is.EqualTo(cloud));
                Assert.That(destination.GetCloudSyncStatus<Progress>(binary), Is.EqualTo(SavenCloudSyncStatus.InSync));
                notifications++;
            };

            await destination.RestoreFromCloudBinaryAsync<Progress>(binary);

            Assert.That(state.Model, Is.Not.SameAs(original));
            Assert.That(state.LoadStatus, Is.EqualTo(SavenLoadStatus.RestoredFromCloud));
            Assert.That(notifications, Is.EqualTo(1));
            Assert.That(saveCompletions, Is.Zero);
            Assert.That(destination.TryGetCloudSaveBinary<Progress>(out var restored), Is.True);
            Assert.That(restored, Is.EqualTo(binary));
            if (editorJson)
                Assert.That(Encoding.UTF8.GetString(File.ReadAllBytes(destinationStore.FilePath)), Does.Not.Contain("\"Coins\""));
            var reopened = Open(destinationStore);
            Assert.That(reopened.Get<Progress>().Coins, Is.EqualTo(42));
            Assert.That(LocalMetadata(reopened), Is.EqualTo(cloud));
            await reopened.SaveAsync<Progress>();
            Assert.That(LocalMetadata(reopened).Count, Is.EqualTo(cloud.Count + 1));
        }

        [Test]
        public async Task ReadsAConflictWithoutChangingLocalStateAndRestoresTheOriginalBinary()
        {
            var binary = await MakeBinary();
            var originalBinary = (byte[])binary.Clone();
            var metadata = ReadMetadata(binary);
            var store = CreateStore("target");
            var target = Open(store);
            var state = target.GetState<Progress>();
            var local = state.Model;
            local.Coins = 17;
            await target.SaveAsync<Progress>();
            await target.SaveAsync<Progress>();
            Assert.That(target.TryGetCloudSaveBinary<Progress>(out var shared), Is.True);
            Assert.That(target.MarkCloudSynced<Progress>(shared), Is.True);
            local.Coins = 25;
            await target.SaveAsync<Progress>();
            var localMetadata = LocalMetadata(target);
            var localStatus = state.LoadStatus;
            var before = CaptureFiles();
            var reloads = 0;
            state.Reloaded += () => reloads++;
            Assert.That(target.GetCloudSyncStatus<Progress>(binary), Is.EqualTo(SavenCloudSyncStatus.Conflict));

            var cloud = target.ReadCloudSave<Progress>(binary);

            Assert.That(cloud.Model, Is.Not.SameAs(local));
            Assert.That(cloud.Model.Coins, Is.EqualTo(42));
            Assert.That(cloud.SaveCount, Is.EqualTo(metadata.Count));
            Assert.That(cloud.SavedUtc, Is.EqualTo(metadata.SavedUtc));
            Assert.That(cloud.SavedUtc.Kind, Is.EqualTo(DateTimeKind.Utc));
            cloud.Model.Coins = 99;
            Array.Clear(binary, 0, binary.Length);
            Assert.That(state.Model, Is.SameAs(local));
            Assert.That(state.Model.Coins, Is.EqualTo(25));
            Assert.That(state.LoadStatus, Is.EqualTo(localStatus));
            Assert.That(LocalMetadata(target), Is.EqualTo(localMetadata));
            Assert.That(CaptureFiles(), Is.EqualTo(before));
            Assert.That(reloads, Is.Zero);
            Assert.That(target.GetCloudSyncStatus<Progress>(originalBinary), Is.EqualTo(SavenCloudSyncStatus.Conflict));

            await target.RestoreFromCloudAsync(cloud);

            Assert.That(state.Model, Is.Not.SameAs(cloud.Model));
            Assert.That(state.Model.Coins, Is.EqualTo(42));
            Assert.That(state.LoadStatus, Is.EqualTo(SavenLoadStatus.RestoredFromCloud));
            Assert.That(LocalMetadata(target), Is.EqualTo(metadata));
            Assert.That(target.TryGetCloudSaveBinary<Progress>(out var restored), Is.True);
            Assert.That(restored, Is.EqualTo(originalBinary));
            Assert.That(reloads, Is.EqualTo(1));
            var reopened = Open(store);
            Assert.That(reopened.Get<Progress>().Coins, Is.EqualTo(42));
            Assert.That(reopened.GetCloudSyncStatus<Progress>(originalBinary), Is.EqualTo(SavenCloudSyncStatus.InSync));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task MigratesAnOldCloudSchemaUsingThePrimarySerializer(bool editorJson)
        {
            var oldStore = CreateStore("old", editorJson: editorJson);
            var old = Open(oldStore);
            old.Get<Progress>().Coins = 23;
            await old.SaveAsync<Progress>();
            var migrationCalls = 0;
            Progress Migrate(OldProgress model)
            {
                migrationCalls++;
                return new Progress { Coins = model.Coins * 2 };
            }

            // The saved bytes still use schema 1 after the app opens and migrates them in memory.
            var upgraded = Open(CreateStore("old", schema: 2, editorJson: editorJson), Migrate, schema: 2);
            Assert.That(upgraded.Get<Progress>().Coins, Is.EqualTo(46));
            Assert.That(upgraded.TryGetCloudSaveBinary<Progress>(out var binary), Is.True);
            Assert.That(migrationCalls, Is.EqualTo(1));
            var cloud = ReadMetadata(binary);
            var destination = Open(CreateStore("new", schema: 2, editorJson: !editorJson), Migrate, schema: 2);
            Assert.That(destination.GetCloudSyncStatus<Progress>(binary), Is.EqualTo(SavenCloudSyncStatus.CloudOnly));
            Assert.That(migrationCalls, Is.EqualTo(1));
            var before = CaptureFiles();
            var preview = destination.ReadCloudSave<Progress>(binary);
            Assert.That(CaptureFiles(), Is.EqualTo(before));
            Assert.That(preview.Model.Coins, Is.EqualTo(46));
            Assert.That(preview.SaveCount, Is.EqualTo(cloud.Count));
            Assert.That(preview.SavedUtc, Is.EqualTo(cloud.SavedUtc));
            Assert.That(migrationCalls, Is.EqualTo(2));
            preview.Model.Coins = 100;

            await destination.RestoreFromCloudAsync(preview);

            Assert.That(destination.GetCloudSyncStatus<Progress>(binary), Is.EqualTo(SavenCloudSyncStatus.InSync));
            Assert.That(migrationCalls, Is.EqualTo(3));
            Assert.That(destination.Get<Progress>().Coins, Is.EqualTo(46));
            Assert.That(LocalMetadata(destination), Is.EqualTo(cloud));
            Assert.That(destination.TryGetCloudSaveBinary<Progress>(out var migrated), Is.True);
            await Open(CreateStore("same-schema", schema: 2), schema: 2).RestoreFromCloudBinaryAsync<Progress>(migrated);

            var reopened = Open(CreateStore("new", schema: 2, editorJson: !editorJson), Migrate, schema: 2);
            Assert.That(reopened.GetCloudSyncStatus<Progress>(binary), Is.EqualTo(SavenCloudSyncStatus.InSync));
            await reopened.SaveAsync<Progress>();
            Assert.That(reopened.GetCloudSyncStatus<Progress>(binary), Is.EqualTo(SavenCloudSyncStatus.LocalAhead));
        }

        [TestCase("payload")]
        [TestCase("metadata")]
        [TestCase("truncated")]
        [TestCase("model")]
        [TestCase("serializer")]
        [TestCase("schema")]
        [TestCase("migration")]
        public async Task RejectedBinaryLeavesTheModelAndEveryLocalFileUnchanged(string failure)
        {
            var migrationFailure = failure == "migration";
            var destinationSchema = migrationFailure ? 2 : 1;
            var sourceSchema = failure == "schema" ? 2 : 1;
            var sourceConfiguration = new SavenConfiguration();
            sourceConfiguration.Register<Progress>(FileName, sourceSchema);
            sourceConfiguration.Register<OtherProgress>("other.dat");
            var source = SavenInitializer.Initialize(sourceConfiguration, (name, schema) =>
                CreateStore("source", schema, name: name, cloudFormat: failure == "serializer" ? "foreign" : "cloud-json"));
            await source.SaveAsync<Progress>();
            await source.SaveAsync<OtherProgress>();
            var found = failure == "model" ? source.TryGetCloudSaveBinary<OtherProgress>(out var binary)
                : source.TryGetCloudSaveBinary<Progress>(out binary);
            Assert.That(found, Is.True);
            if (failure == "payload")
                binary[binary.Length - 33] ^= 1;
            if (failure == "metadata")
                binary[8] ^= 1;
            if (failure == "truncated")
                Array.Resize(ref binary, 7);
            if (failure is "payload" or "metadata" or "truncated")
                Assert.Throws<InvalidDataException>(() => ReadMetadata(binary));

            var targetStore = CreateStore("target", destinationSchema);
            var destination = Open(targetStore, migrationFailure ? _ => throw new FormatException() : null, destinationSchema);
            destination.Get<Progress>().Coins = 10;
            await destination.SaveAsync<Progress>();
            await destination.SaveAsync<Progress>();
            var before = CaptureFiles();
            var previous = destination.Get<Progress>();
            var metadata = LocalMetadata(destination);
            var notifications = 0;
            destination.GetState<Progress>().Reloaded += () => notifications++;

            if (failure is "payload" or "metadata" or "truncated")
            {
                Assert.Throws<InvalidDataException>(() => destination.ReadCloudSave<Progress>(binary));
                Assert.Throws<InvalidDataException>(() => destination.GetCloudSyncStatus<Progress>(binary));
                Assert.Throws<InvalidDataException>(() => destination.MarkCloudSynced<Progress>(binary));
                Assert.ThrowsAsync<InvalidDataException>(async () => await destination.RestoreFromCloudBinaryAsync<Progress>(binary));
            }
            else if (migrationFailure)
            {
                Assert.Throws<SaveFileFormat.SchemaMigrationException>(() => destination.ReadCloudSave<Progress>(binary));
                Assert.ThrowsAsync<SaveFileFormat.SchemaMigrationException>(
                    async () => await destination.RestoreFromCloudBinaryAsync<Progress>(binary));
            }
            else
            {
                Assert.Throws<NotSupportedException>(() => destination.ReadCloudSave<Progress>(binary));
                Assert.Throws<NotSupportedException>(() => destination.GetCloudSyncStatus<Progress>(binary));
                Assert.Throws<NotSupportedException>(() => destination.MarkCloudSynced<Progress>(binary));
                Assert.ThrowsAsync<NotSupportedException>(async () => await destination.RestoreFromCloudBinaryAsync<Progress>(binary));
            }

            Assert.That(CaptureFiles(), Is.EqualTo(before));
            Assert.That(destination.Get<Progress>(), Is.SameAs(previous));
            Assert.That(LocalMetadata(destination), Is.EqualTo(metadata));
            Assert.That(notifications, Is.Zero);
        }

        [TestCase(false, false, false)]
        [TestCase(false, false, true)]
        [TestCase(false, true, false)]
        [TestCase(false, true, true)]
        [TestCase(true, false, false)]
        [TestCase(true, false, true)]
        [TestCase(true, true, false)]
        [TestCase(true, true, true)]
        public async Task StartOverRequiresACloudChoiceEvenAfterRestart(bool manual, bool confirmLocal, bool confirmedBeforeFailure)
        {
            var store = CreateStore("target");
            var source = Open(store);
            source.Get<Progress>().Coins = 100;
            await source.SaveAsync<Progress>();
            Assert.That(source.TryGetCloudSaveBinary<Progress>(out var cloud), Is.True);
            if (confirmedBeforeFailure)
                Assert.That(source.MarkCloudSynced<Progress>(cloud), Is.True);
            File.WriteAllBytes(store.FilePath, new byte[] { 0 });
            if (!manual && confirmLocal)
                File.WriteAllText(Path.Combine(_root, "target", "CorruptSaves"), "archive blocked");

            SavenService fresh;
            if (manual)
            {
                fresh = await OpenForRecovery(CreateStore("target"));
                Assert.That(fresh.GetCloudSyncStatus<Progress>(cloud), Is.EqualTo(SavenCloudSyncStatus.RecoveryPending));
                Assert.That(await fresh.RecoverLoadAsync<Progress>(SavenLoadRecoveryAction.StartOver), Is.True);
            }
            else
            {
                LogAssert.Expect(UnityEngine.LogType.Error, new Regex("Starting over automatically"));
                fresh = Open(CreateStore("target"));
            }
            Assert.That(fresh.GetCloudSyncStatus<Progress>(cloud), Is.EqualTo(SavenCloudSyncStatus.Conflict));
            Assert.That(fresh.GetCloudSyncStatus<Progress>(null), Is.EqualTo(SavenCloudSyncStatus.LocalOnly));
            Assert.That(source.MarkCloudSynced<Progress>(cloud), Is.False);
            await fresh.SaveAsync<Progress>();

            var reopened = Open(CreateStore("target"));
            Assert.That(reopened.GetCloudSyncStatus<Progress>(cloud), Is.EqualTo(SavenCloudSyncStatus.Conflict));
            if (confirmLocal)
            {
                Assert.That(reopened.TryGetCloudSaveBinary<Progress>(out var local), Is.True);
                Assert.That(reopened.MarkCloudSynced<Progress>(local), Is.True);
                Assert.That(reopened.GetCloudSyncStatus<Progress>(local), Is.EqualTo(SavenCloudSyncStatus.InSync));
            }
            else
            {
                await reopened.RestoreFromCloudBinaryAsync<Progress>(cloud);
                Assert.That(reopened.Get<Progress>().Coins, Is.EqualTo(100));
                Assert.That(reopened.GetCloudSyncStatus<Progress>(cloud), Is.EqualTo(SavenCloudSyncStatus.InSync));
            }
        }

        [TestCase(false, "archive")]
        [TestCase(false, "sidecar")]
        [TestCase(true, "archive")]
        [TestCase(true, "sidecar")]
        [TestCase(true, "new-save")]
        public async Task FailedStartOverPreservesCloudProtectionAcrossRetryAndRestart(bool manual, string failure)
        {
            var store = CreateStore("target");
            var source = Open(store);
            source.Get<Progress>().Coins = 100;
            await source.SaveAsync<Progress>();
            Assert.That(source.TryGetCloudSaveBinary<Progress>(out var cloud), Is.True);
            Assert.That(source.MarkCloudSynced<Progress>(cloud), Is.True);

            var corrupt = new byte[] { 0 };
            var primary = store.FilePath;
            var syncPath = SyncRecordPath(store);
            var archivePath = Path.Combine(Path.GetDirectoryName(primary), "CorruptSaves");
            var recoveryPath = Path.Combine(Path.GetDirectoryName(primary), "Recovery");
            var importer = failure == "new-save" ? new ControlledImporter() : null;
            SavenService fresh = null;
            if (importer != null)
            {
                File.Delete(primary);
                fresh = await OpenForRecovery(CreateStore("target"), importer);
                Directory.CreateDirectory(primary); // Block publishing after the importer has already failed.
            }
            else
            {
                File.WriteAllBytes(primary, corrupt);
                if (manual)
                    fresh = await OpenForRecovery(CreateStore("target"));
            }

            if (failure == "sidecar")
            {
                File.Move(syncPath, syncPath + ".blocked");
                Directory.CreateDirectory(syncPath);
            }
            else if (failure == "archive")
            {
                File.WriteAllText(archivePath, "archive blocked");
                File.WriteAllText(recoveryPath, "alternate save blocked");
            }

            if (manual)
            {
                Assert.CatchAsync<IOException>(async () => await fresh.RecoverLoadAsync<Progress>(SavenLoadRecoveryAction.StartOver));
            }
            else
            {
                LogAssert.Expect(UnityEngine.LogType.Error, new Regex("Starting over automatically"));
                fresh = Open(CreateStore("target"));
                Assert.That(fresh.HasPendingStorageSave(), Is.True);
            }

            Assert.That(fresh.GetCloudSyncStatus<Progress>(cloud), Is.EqualTo(SavenCloudSyncStatus.RecoveryPending));
            Assert.That(fresh.TryGetCloudSaveBinary<Progress>(out _), Is.False);
            Assert.That(fresh.MarkCloudSynced<Progress>(cloud), Is.False);
            if (importer == null)
                Assert.That(File.ReadAllBytes(primary), Is.EqualTo(corrupt));

            if (failure == "sidecar")
            {
                Directory.Delete(syncPath);
                File.Move(syncPath + ".blocked", syncPath);
            }
            else
            {
                Assert.That(source.MarkCloudSynced<Progress>(cloud), Is.False);
                if (importer != null)
                    Directory.Delete(primary);
                else
                {
                    File.Delete(archivePath);
                    File.Delete(recoveryPath);
                }
            }

            if (manual)
            {
                // Recreate the recovery-pending service before retrying.
                fresh = await OpenForRecovery(CreateStore("target"), importer);
                Assert.That(fresh.GetCloudSyncStatus<Progress>(cloud), Is.EqualTo(SavenCloudSyncStatus.RecoveryPending));
                Assert.That(await fresh.RecoverLoadAsync<Progress>(SavenLoadRecoveryAction.StartOver), Is.True);
            }
            else
            {
                await fresh.RetryPendingStorageSavesAsync();
                Assert.That(fresh.HasPendingStorageSave(), Is.False);
            }

            Assert.That(source.MarkCloudSynced<Progress>(cloud), Is.False);
            await fresh.SaveAsync<Progress>();
            Assert.That(Open(CreateStore("target")).GetCloudSyncStatus<Progress>(cloud), Is.EqualTo(SavenCloudSyncStatus.Conflict));
        }

        [Test]
        public async Task AutomaticStartOverPreservesAnUnreadableSyncRecordForOfflinePlay()
        {
            var store = CreateStore("target");
            var source = Open(store);
            await source.SaveAsync<Progress>();
            Assert.That(source.TryGetCloudSaveBinary<Progress>(out var cloud), Is.True);
            Assert.That(source.MarkCloudSynced<Progress>(cloud), Is.True);
            var record = SyncRecordPath(store);
            File.WriteAllBytes(record, new byte[] { 1 });
            File.WriteAllBytes(store.FilePath, new byte[] { 0 });

            LogAssert.Expect(UnityEngine.LogType.Error, new Regex("Starting over automatically"));
            var fresh = Open(CreateStore("target"));
            await fresh.SaveAsync<Progress>();
            Assert.That(File.ReadAllBytes(record), Is.EqualTo(new byte[] { 1 }));
            Assert.Throws<InvalidDataException>(() => fresh.GetCloudSyncStatus<Progress>(cloud));
        }

        [Test]
        public async Task PendingStorageSaveBlocksRestoreAndRetryExportsTheCapturedSnapshot()
        {
            var binary = await MakeBinary();
            var store = CreateStore("target");
            var target = Open(store);
            var state = target.GetState<Progress>();
            state.Model.Coins = 5;
            await target.SaveAsync<Progress>();
            Assert.That(target.TryGetCloudSaveBinary<Progress>(out var previous), Is.True);

            var alternate = Path.Combine(Path.GetDirectoryName(store.FilePath), SaveStore.RecoveryDirectoryName);
            Directory.CreateDirectory(Path.Combine(alternate, Path.GetFileName(store.TemporaryFilePath)));
            Directory.CreateDirectory(store.TemporaryFilePath);
            state.Model.Coins = 17;
            Assert.That(Assert.CatchAsync<Exception>(async () => await target.SaveAsync<Progress>()),
                Is.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>());
            state.Model.Coins = 99;
            var before = CaptureFiles();

            Assert.ThrowsAsync<InvalidOperationException>(async () => await target.RestoreFromCloudBinaryAsync<Progress>(binary));
            Assert.That(CaptureFiles(), Is.EqualTo(before));
            Assert.That(state.Model.Coins, Is.EqualTo(99));
            Assert.That(target.TryGetCloudSaveBinary<Progress>(out var pending), Is.True);
            Assert.That(pending, Is.EqualTo(previous));

            Directory.Delete(store.TemporaryFilePath);
            Directory.Delete(alternate, recursive: true);
            var retryTarget = Open(CreateStore("retry"));
            byte[] retried = null;
            target.SaveCompleted += (_, succeeded) =>
            {
                Assert.That(succeeded, Is.True);
                Assert.That(target.TryGetCloudSaveBinary<Progress>(out retried), Is.True);
            };
            await target.RetryPendingStorageSavesAsync();
            await retryTarget.RestoreFromCloudBinaryAsync<Progress>(retried);
            Assert.That(retryTarget.Get<Progress>().Coins, Is.EqualTo(17));
            Assert.That(ReadMetadata(retried).Count, Is.EqualTo(2));
            await target.RestoreFromCloudBinaryAsync<Progress>(binary);
            Assert.That(state.Model.Coins, Is.EqualTo(42));
        }

        [Test]
        public async Task FailedLoadRemainsPendingUntilAValidBinaryIsArchivedAndWritten()
        {
            var binary = await MakeBinary();
            var store = CreateStore("target");
            var badFile = new byte[] { 7, 8, 9 };
            Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath));
            File.WriteAllBytes(store.FilePath, badFile);
            var configuration = new SavenConfiguration();
            configuration.Register<Progress>(FileName);
            var target = await SavenInitializer.InitializeAsync(configuration, (_, _) => store);
            var state = target.GetState<Progress>();
            var previous = state.Model;
            var error = state.PendingLoadError;
            Assert.That(error, Is.Not.Null);
            var before = CaptureFiles();
            Assert.ThrowsAsync<InvalidDataException>(async () => await target.RestoreFromCloudBinaryAsync<Progress>(new byte[1]));
            Assert.That(CaptureFiles(), Is.EqualTo(before));
            Assert.That(state.PendingLoadError, Is.SameAs(error));

            var archiveRoot = Path.Combine(Path.GetDirectoryName(store.FilePath), "CorruptSaves");
            File.WriteAllText(archiveRoot, "blocks archiving");
            before = CaptureFiles();
            Assert.CatchAsync<IOException>(async () => await target.RestoreFromCloudBinaryAsync<Progress>(binary));
            Assert.That(CaptureFiles(), Is.EqualTo(before));
            Assert.That(state.Model, Is.SameAs(previous));
            Assert.That(state.PendingLoadError, Is.SameAs(error));
            File.Delete(archiveRoot);

            await target.RestoreFromCloudBinaryAsync<Progress>(binary);
            Assert.That(state.PendingLoadError, Is.Null);
            Assert.That(state.Model.Coins, Is.EqualTo(42));
            Assert.That(LocalMetadata(target), Is.EqualTo(ReadMetadata(binary)));
            Assert.That(target.GetCloudSyncStatus<Progress>(binary), Is.EqualTo(SavenCloudSyncStatus.InSync));
            Assert.That(File.ReadAllBytes(Directory.GetFiles(archiveRoot, FileName, SearchOption.AllDirectories).Single()),
                Is.EqualTo(badFile));
        }

        [Test]
        public async Task RestoreIsRejectedWhileLoadRecoveryIsRunning()
        {
            var binary = await MakeBinary();
            var pending = new TaskCompletionSource<Progress>(TaskCreationOptions.RunContinuationsAsynchronously);
            var configuration = new SavenConfiguration();
            var importer = new ControlledImporter();
            configuration.Register<Progress>(FileName).WithImporter(importer);
            var target = await SavenInitializer.InitializeAsync(configuration, (_, _) => CreateStore("target"));
            var state = target.GetState<Progress>();
            var previous = state.Model;
            var error = state.PendingLoadError;
            Assert.That(error, Is.Not.Null);
            importer.Response = pending.Task;
            var recovery = target.RecoverLoadAsync<Progress>(SavenLoadRecoveryAction.Retry);
            try
            {
                Assert.That(recovery.IsCompleted, Is.False);
                var before = CaptureFiles();
                Assert.ThrowsAsync<InvalidOperationException>(async () => await target.RestoreFromCloudBinaryAsync<Progress>(binary));
                Assert.That(CaptureFiles(), Is.EqualTo(before));
                Assert.That(state.Model, Is.SameAs(previous));
                Assert.That(state.PendingLoadError, Is.SameAs(error));
            }
            finally
            {
                pending.SetResult(new Progress { Coins = 19 });
                await recovery;
            }
            Assert.That(state.Model.Coins, Is.EqualTo(19));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task FailedBinaryWriteKeepsThePreviousSaveAndCanBeRetried(bool restoreFromRead)
        {
            var binary = await MakeBinary();
            var store = CreateStore("target");
            var target = Open(store);
            target.Get<Progress>().Coins = 31;
            await target.SaveAsync<Progress>();
            Assert.That(target.TryGetCloudSaveBinary<Progress>(out var previousBinary), Is.True);
            Assert.That(target.MarkCloudSynced<Progress>(previousBinary), Is.True);
            var previousBytes = File.ReadAllBytes(store.FilePath);
            var previous = target.Get<Progress>();
            var state = target.GetState<Progress>();
            var reloads = 0;
            state.Reloaded += () => reloads++;
            var cloud = restoreFromRead ? target.ReadCloudSave<Progress>(binary) : null;
            Task Restore() => restoreFromRead ? target.RestoreFromCloudAsync(cloud) : target.RestoreFromCloudBinaryAsync<Progress>(binary);

            Directory.CreateDirectory(store.BackupFilePath);
            var alternate = Path.Combine(Path.GetDirectoryName(store.FilePath), SaveStore.RecoveryDirectoryName);
            File.WriteAllText(alternate, "blocks fallback");
            File.WriteAllText(store.TemporaryFilePath, "an existing staged file");
            var before = CaptureFiles();
            Assert.CatchAsync<IOException>(async () => await Restore());
            Assert.That(CaptureFiles(), Is.EqualTo(before));
            Assert.That(state.Model, Is.SameAs(previous));
            Assert.That(reloads, Is.Zero);
            Assert.That(target.GetCloudSyncStatus<Progress>(previousBinary), Is.EqualTo(SavenCloudSyncStatus.InSync));

            Directory.Delete(store.BackupFilePath);
            File.Delete(alternate);
            await Restore();
            Assert.That(state.Model.Coins, Is.EqualTo(42));
            Assert.That(reloads, Is.EqualTo(1));
            Assert.That(target.GetCloudSyncStatus<Progress>(binary), Is.EqualTo(SavenCloudSyncStatus.InSync));
            Assert.That(File.Exists(store.TemporaryFilePath), Is.False);
            Assert.That(File.ReadAllBytes(store.BackupFilePath), Is.EqualTo(previousBytes));
        }

        [Test]
        public async Task RecoveryPendingBlocksSyncEvenWhenTheLocalHeaderCanBeRead()
        {
            var binary = await MakeBinary();
            var store = CreateStore("target", encrypted: true);
            var writer = Open(store);
            writer.Get<Progress>().Coins = 18;
            await writer.SaveAsync<Progress>();
            Assert.That(writer.TryGetCloudSaveBinary<Progress>(out var shared), Is.True);
            Assert.That(writer.MarkCloudSynced<Progress>(shared), Is.True);
            await writer.SaveAsync<Progress>();
            var localMetadata = LocalMetadata(writer);
            // Keep the authenticated header intact but make the body unreadable in both candidates.
            File.WriteAllBytes(store.FilePath, File.ReadAllBytes(store.FilePath)[..^1]);
            File.WriteAllBytes(store.BackupFilePath, File.ReadAllBytes(store.BackupFilePath)[..^1]);
            var before = CaptureFiles();

            var configuration = new SavenConfiguration();
            configuration.Register<Progress>(FileName);
            var target = await SavenInitializer.InitializeAsync(configuration, (_, _) => store);
            Assert.That(target.GetState<Progress>().LoadStatus, Is.EqualTo(SavenLoadStatus.RecoveryPending));
            Assert.That(LocalMetadata(target), Is.EqualTo(localMetadata));
            Assert.That(target.Get<Progress>().Coins, Is.Zero);
            target.Get<Progress>().Coins = 99;
            Assert.That(target.GetCloudSyncStatus<Progress>(binary), Is.EqualTo(SavenCloudSyncStatus.RecoveryPending));
            Assert.That(target.GetCloudSyncStatus<Progress>(null), Is.EqualTo(SavenCloudSyncStatus.RecoveryPending));
            Assert.That(target.TryGetCloudSaveBinary<Progress>(out var unavailable), Is.False);
            Assert.That(unavailable, Is.Null);
            Assert.That(target.MarkCloudSynced<Progress>(binary), Is.False);
            Assert.That(target.MarkCloudSynced<Progress>(null), Is.False);
            Assert.That(target.ReadCloudSave<Progress>(binary).Model.Coins, Is.EqualTo(42));
            Assert.That(CaptureFiles(), Is.EqualTo(before));

            await target.RestoreFromCloudBinaryAsync<Progress>(binary);
            Assert.That(target.GetState<Progress>().PendingLoadError, Is.Null);
            Assert.That(target.Get<Progress>().Coins, Is.EqualTo(42));
            Assert.That(target.GetCloudSyncStatus<Progress>(binary), Is.EqualTo(SavenCloudSyncStatus.InSync));
            Assert.That(LocalMetadata(target), Is.EqualTo(ReadMetadata(binary)));
        }

        [Test]
        public async Task ExportsTheBackupSelectedByLoadRecovery()
        {
            var store = CreateStore("source", encrypted: true);
            var source = Open(store);
            source.Get<Progress>().Coins = 27;
            await source.SaveAsync<Progress>();
            var metadata = LocalMetadata(source);
            source.Get<Progress>().Coins = 11;
            await source.SaveAsync<Progress>();
            File.WriteAllBytes(store.FilePath, new byte[] { 1, 2, 3 });
            var recovered = Open(store);
            Assert.That(recovered.GetState<Progress>().LoadStatus, Is.EqualTo(SavenLoadStatus.RecoveredFromBackup));
            Assert.That(recovered.TryGetCloudSaveBinary<Progress>(out var binary), Is.True);
            Assert.That(ReadMetadata(binary), Is.EqualTo(metadata));

            var target = Open(CreateStore("target"));
            await target.RestoreFromCloudBinaryAsync<Progress>(binary);
            Assert.That(target.Get<Progress>().Coins, Is.EqualTo(27));
        }

        [Test]
        public async Task LegacyDataCanBeImportedAsANewSaveAndTransferred()
        {
            var source = Open(CreateStore("source"));
            await source.SaveAsync<Progress>();
            var older = LocalMetadata(source);
            Assert.That(source.TryGetCloudSaveBinary<Progress>(out var shared), Is.True);
            Assert.That(source.MarkCloudSynced<Progress>(shared), Is.True);
            var legacy = Encoding.UTF8.GetBytes("38");
            Assert.That(SavenManager.TryGetCloudSaveMetadata(legacy, out _, out _), Is.False);
            Assert.That(SavenManager.TryGetCloudSaveMetadata(null, out _, out _), Is.False);

            var beforeRestore = DateTime.UtcNow;
            await source.RestoreFromCloudAsync(new Progress { Coins = int.Parse(Encoding.UTF8.GetString(legacy)) });
            Assert.That(source.GetCloudSyncStatus<Progress>(shared), Is.EqualTo(SavenCloudSyncStatus.LocalAhead));
            Assert.That(source.TryGetCloudSaveBinary<Progress>(out var newest), Is.True);
            var cloud = ReadMetadata(newest);
            Assert.That(cloud.Count, Is.EqualTo(older.Count + 1));
            Assert.That(cloud.SavedUtc, Is.InRange(beforeRestore, DateTime.UtcNow));
            var destination = Open(CreateStore("destination"));
            await destination.RestoreFromCloudBinaryAsync<Progress>(newest);
            Assert.That(destination.Get<Progress>().Coins, Is.EqualTo(38));
            Assert.That(LocalMetadata(destination), Is.EqualTo(cloud));
        }

        [TestCase("missing", "missing", SavenCloudSyncStatus.NoData)]
        [TestCase("missing", "untracked", SavenCloudSyncStatus.CloudOnly)]
        [TestCase("untracked", "missing", SavenCloudSyncStatus.LocalOnly)]
        [TestCase("untracked", "identical", SavenCloudSyncStatus.Conflict)]
        [TestCase("missing", "base", SavenCloudSyncStatus.CloudOnly)]
        [TestCase("base", "missing", SavenCloudSyncStatus.LocalOnly)]
        [TestCase("base", "base", SavenCloudSyncStatus.InSync)]
        [TestCase("changed", "base", SavenCloudSyncStatus.LocalAhead)]
        [TestCase("base", "changed", SavenCloudSyncStatus.CloudAhead)]
        [TestCase("changed", "changed", SavenCloudSyncStatus.Conflict)]
        [TestCase("changed", "identical", SavenCloudSyncStatus.Conflict)]
        public async Task SyncStatusComparesBothSavesWithLastSharedIdentity(string local, string cloud,
            SavenCloudSyncStatus expected)
        {
            var common = await MakeBinary();
            var store = CreateStore("target");
            var target = Open(store);
            if (local is "base" or "changed" || cloud == "base")
                await target.RestoreFromCloudBinaryAsync<Progress>(common);
            if (local is "changed" or "untracked")
                await target.SaveAsync<Progress>();
            if (local == "missing" && cloud == "base")
                File.Delete(store.FilePath);

            byte[] downloaded = null;
            if (cloud is "base" or "untracked")
                downloaded = common;
            else if (cloud == "identical")
                Assert.That(target.TryGetCloudSaveBinary<Progress>(out downloaded), Is.True);
            else if (cloud == "changed")
            {
                var source = Open(CreateStore("source"));
                await source.SaveAsync<Progress>();
                await source.SaveAsync<Progress>();
                Assert.That(source.TryGetCloudSaveBinary<Progress>(out downloaded), Is.True);
            }

            Assert.That(target.GetCloudSyncStatus<Progress>(downloaded), Is.EqualTo(expected));
        }

        [Test]
        public async Task SameCountWithEarlierUtcTicksIsAChangedCloudSave()
        {
            var baseline = await MakeBinary();
            var store = CreateStore("target");
            var target = Open(store);
            await target.RestoreFromCloudBinaryAsync<Progress>(baseline);
            var downloaded = (byte[])baseline.Clone();
            // Change the timestamp alone, keeping a valid cloud envelope.
            using (var writer = new BinaryWriter(new MemoryStream(downloaded)))
            {
                writer.BaseStream.Position = 2 * sizeof(int) + sizeof(long);
                writer.Write(ReadMetadata(baseline).SavedUtc.Ticks - 1);
            }
            var checksum = SaveFileFormat.ComputeHash(downloaded.Take(downloaded.Length - 32).ToArray());
            checksum.CopyTo(downloaded, downloaded.Length - checksum.Length);

            Assert.That(target.GetCloudSyncStatus<Progress>(downloaded), Is.EqualTo(SavenCloudSyncStatus.CloudAhead));
        }

        [Test]
        public async Task UploadConfirmationUsesTheSentSaveWhileNewerLocalProgressExists()
        {
            var store = CreateStore("target", encrypted: true);
            var target = Open(store);
            await target.SaveAsync<Progress>();
            Assert.That(target.TryGetCloudSaveBinary<Progress>(out var uploaded), Is.True);

            target.Get<Progress>().Coins = 92;
            await target.SaveAsync<Progress>();
            var before = File.ReadAllBytes(store.FilePath);
            Assert.That(target.MarkCloudSynced<Progress>(uploaded), Is.True);

            Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(before));
            Assert.That(target.GetCloudSyncStatus<Progress>(uploaded), Is.EqualTo(SavenCloudSyncStatus.LocalAhead));
            Assert.That(Open(CreateStore("target", encrypted: true)).GetCloudSyncStatus<Progress>(uploaded),
                Is.EqualTo(SavenCloudSyncStatus.LocalAhead));
        }

        [Test]
        public async Task ResetPersistsAndRejectsAnOlderUploadEvenAfterNewProgressIsConfirmed()
        {
            var target = Open(CreateStore("target"));
            var baseline = await MakeBinary();
            await target.RestoreFromCloudBinaryAsync<Progress>(baseline);
            Assert.That(target.TryGetCloudSaveBinary<Progress>(out var oldUpload), Is.True);
            await target.SaveAsync<Progress>();
            var resetNotifications = 0;
            target.GetState<Progress>().ResetCompleted += () =>
            {
                Assert.That(target.GetCloudSyncStatus<Progress>(baseline), Is.EqualTo(SavenCloudSyncStatus.Reset));
                resetNotifications++;
            };

            await target.ResetAsync<Progress>();
            Assert.That(resetNotifications, Is.EqualTo(1));
            Assert.That(target.MarkCloudSynced<Progress>(oldUpload), Is.False);
            var reopened = Open(CreateStore("target"));
            Assert.That(reopened.GetCloudSyncStatus<Progress>(null), Is.EqualTo(SavenCloudSyncStatus.Reset));
            Assert.That(reopened.GetCloudSyncStatus<Progress>(baseline), Is.EqualTo(SavenCloudSyncStatus.Reset));
            Assert.That(reopened.TryGetCloudSaveBinary<Progress>(out _), Is.False);

            reopened.Get<Progress>().Coins = 8;
            await reopened.SaveAsync<Progress>();
            Assert.That(reopened.GetCloudSyncStatus<Progress>(baseline), Is.EqualTo(SavenCloudSyncStatus.Reset));
            Assert.That(reopened.TryGetCloudSaveBinary<Progress>(out var currentUpload), Is.True);
            await reopened.SaveAsync<Progress>();
            Assert.That(reopened.MarkCloudSynced<Progress>(currentUpload), Is.True);
            Assert.That(target.MarkCloudSynced<Progress>(oldUpload), Is.False);
            Assert.That(reopened.GetCloudSyncStatus<Progress>(currentUpload), Is.EqualTo(SavenCloudSyncStatus.LocalAhead));

            await reopened.ResetAsync<Progress>();

            Assert.That(reopened.MarkCloudSynced<Progress>(currentUpload), Is.False);
            Assert.That(reopened.GetCloudSyncStatus<Progress>(currentUpload), Is.EqualTo(SavenCloudSyncStatus.Reset));
        }

        [Test]
        public async Task ExplicitRestoreClearsResetAndPublishesTheBaseWithTheModel()
        {
            var binary = await MakeBinary();
            var target = Open(CreateStore("target"));
            await target.ResetAsync<Progress>();
            var reloads = 0;
            target.GetState<Progress>().Reloaded += () =>
            {
                Assert.That(target.Get<Progress>().Coins, Is.EqualTo(42));
                Assert.That(target.GetCloudSyncStatus<Progress>(binary), Is.EqualTo(SavenCloudSyncStatus.InSync));
                reloads++;
            };

            await target.RestoreFromCloudBinaryAsync<Progress>(binary);

            Assert.That(reloads, Is.EqualTo(1));
            Assert.That(Open(CreateStore("target")).GetCloudSyncStatus<Progress>(binary), Is.EqualTo(SavenCloudSyncStatus.InSync));
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public async Task InterruptedRestoreUsesThePersistedMarkerOnReopen(bool afterReset, bool bodyPublished)
        {
            var store = CreateStore("target");
            var target = Open(store);
            if (afterReset)
                await target.ResetAsync<Progress>();
            target.Get<Progress>().Coins = 13;
            await target.SaveAsync<Progress>();
            Assert.That(target.TryGetCloudSaveBinary<Progress>(out var previousBinary), Is.True);
            if (!afterReset)
                Assert.That(target.MarkCloudSynced<Progress>(previousBinary), Is.True);

            var sourceStore = CreateStore("source");
            var source = Open(sourceStore);
            source.Get<Progress>().Coins = 42;
            await source.SaveAsync<Progress>();
            await source.SaveAsync<Progress>();
            Assert.That(source.TryGetCloudSaveBinary<Progress>(out var downloaded), Is.True);
            var identity = ReadMetadata(downloaded);

            // Recreate the on-disk state after publishing the new base, before removing the restore marker.
            var sync = new CloudSyncStorage(store.FilePath);
            sync.ConfirmUpload(sync.Read(), (identity.Count, identity.SavedUtc.Ticks));
            File.WriteAllBytes(RestorePendingPath(store), Array.Empty<byte>());
            if (bodyPublished)
                File.Copy(sourceStore.FilePath, store.FilePath, overwrite: true);

            var reopened = Open(CreateStore("target"));
            Assert.That(reopened.Get<Progress>().Coins, Is.EqualTo(bodyPublished ? 42 : 13));
            var expected = bodyPublished ? SavenCloudSyncStatus.InSync : SavenCloudSyncStatus.Conflict;
            Assert.That(reopened.GetCloudSyncStatus<Progress>(downloaded), Is.EqualTo(expected));
            Assert.That(reopened.GetCloudSyncStatus<Progress>(null), Is.EqualTo(SavenCloudSyncStatus.Conflict));

            await reopened.RestoreFromCloudBinaryAsync<Progress>(downloaded);

            Assert.That(reopened.Get<Progress>().Coins, Is.EqualTo(42));
            Assert.That(reopened.GetCloudSyncStatus<Progress>(downloaded), Is.EqualTo(SavenCloudSyncStatus.InSync));
            await reopened.SaveAsync<Progress>();
            Assert.That(reopened.GetCloudSyncStatus<Progress>(downloaded), Is.EqualTo(SavenCloudSyncStatus.LocalAhead));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task ConfirmingLocalUploadResolvesAnInterruptedRestore(bool saveBeforeConfirmation)
        {
            var downloaded = await MakeBinary();
            var store = CreateStore("target");
            var target = Open(store);
            await target.RestoreFromCloudBinaryAsync<Progress>(downloaded);
            target.Get<Progress>().Coins = 13;
            await target.SaveAsync<Progress>();
            if (!saveBeforeConfirmation)
            {
                // Leave the marker with a base that already identifies the chosen local save.
                Assert.That(target.TryGetCloudSaveBinary<Progress>(out var shared), Is.True);
                Assert.That(target.MarkCloudSynced<Progress>(shared), Is.True);
            }
            var pendingPath = RestorePendingPath(store);
            File.WriteAllBytes(pendingPath, Array.Empty<byte>());

            var reopened = Open(CreateStore("target"));
            Assert.That(reopened.GetCloudSyncStatus<Progress>(downloaded), Is.EqualTo(SavenCloudSyncStatus.Conflict));
            Assert.That(reopened.TryGetCloudSaveBinary<Progress>(out var uploaded), Is.True);
            reopened.Get<Progress>().Coins = 14;
            if (saveBeforeConfirmation)
                await reopened.SaveAsync<Progress>();
            var before = File.ReadAllBytes(store.FilePath);
            Assert.That(File.Exists(pendingPath), Is.True);
            Assert.That(reopened.MarkCloudSynced<Progress>(uploaded), Is.True);

            Assert.That(File.Exists(pendingPath), Is.False);
            Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(before));
            if (!saveBeforeConfirmation)
            {
                Assert.That(reopened.GetCloudSyncStatus<Progress>(uploaded), Is.EqualTo(SavenCloudSyncStatus.InSync));
                await reopened.SaveAsync<Progress>();
            }
            Assert.That(Open(CreateStore("target")).GetCloudSyncStatus<Progress>(uploaded),
                Is.EqualTo(SavenCloudSyncStatus.LocalAhead));
        }

        [Test]
        public async Task InterruptedRestoreSurvivesRejectedUploadAndConfirmationIoFailure()
        {
            var downloaded = await MakeBinary();
            var store = CreateStore("target");
            var target = Open(store);
            await target.SaveAsync<Progress>();
            Assert.That(target.TryGetCloudSaveBinary<Progress>(out var stale), Is.True);
            await target.ResetAsync<Progress>();
            await target.RestoreFromCloudBinaryAsync<Progress>(downloaded);
            target.Get<Progress>().Coins = 13;
            await target.SaveAsync<Progress>();
            var pendingPath = RestorePendingPath(store);
            Directory.CreateDirectory(pendingPath);

            var reopened = Open(CreateStore("target"));
            Assert.That(reopened.TryGetCloudSaveBinary<Progress>(out var uploaded), Is.True);
            var before = CaptureFiles();
            Assert.That(reopened.MarkCloudSynced<Progress>(stale), Is.False);
            Assert.That(Directory.Exists(pendingPath), Is.True);
            Assert.That(CaptureFiles(), Is.EqualTo(before));

            var failure = Assert.Catch<Exception>(() => reopened.MarkCloudSynced<Progress>(uploaded));
            Assert.That(SaveStore.IsWriteFailure(failure), Is.True);
            Assert.That(Directory.Exists(pendingPath), Is.True);
            Assert.That(CaptureFiles(), Is.EqualTo(before));
            Assert.That(reopened.GetCloudSyncStatus<Progress>(downloaded), Is.EqualTo(SavenCloudSyncStatus.Conflict));

            Directory.Delete(pendingPath);
            File.WriteAllBytes(pendingPath, Array.Empty<byte>());
            await reopened.SaveAsync<Progress>();
            Assert.That(reopened.MarkCloudSynced<Progress>(uploaded), Is.True);
            Assert.That(File.Exists(pendingPath), Is.False);
            Assert.That(reopened.GetCloudSyncStatus<Progress>(uploaded), Is.EqualTo(SavenCloudSyncStatus.LocalAhead));
        }

        [TestCase("mark", false)]
        [TestCase("restore", false)]
        [TestCase("reset", false)]
        [TestCase("mark", true)]
        [TestCase("restore", true)]
        [TestCase("reset", true)]
        public async Task SyncRecordFailurePreservesTheSaveSetAndModelAndCanBeRetried(string operation, bool corruptRecord)
        {
            var binary = await MakeBinary();
            var store = CreateStore("target");
            var target = Open(store);
            target.Get<Progress>().Coins = 13;
            await target.SaveAsync<Progress>();
            await target.SaveAsync<Progress>();
            File.WriteAllText(store.TemporaryFilePath, "existing staged save");
            var syncPath = SyncRecordPath(store);
            if (corruptRecord)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(syncPath));
                File.WriteAllText(syncPath, "existing unknown record");
            }
            else
                Directory.CreateDirectory(syncPath);

            async Task ChangeSync()
            {
                if (operation == "mark")
                    Assert.That(target.MarkCloudSynced<Progress>(binary), Is.True);
                else if (operation == "restore")
                    await target.RestoreFromCloudBinaryAsync<Progress>(binary);
                else
                    await target.ResetAsync<Progress>();
            }

            var before = CaptureFiles();
            var state = target.GetState<Progress>();
            var original = state.Model;
            var notifications = 0;
            state.Reloaded += () => notifications++;
            state.ResetCompleted += () => notifications++;
            var failure = Assert.CatchAsync<Exception>(async () => await ChangeSync());
            if (corruptRecord)
                Assert.That(failure, Is.TypeOf<InvalidDataException>());
            else
                Assert.That(failure, Is.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>());
            Assert.That(CaptureFiles(), Is.EqualTo(before));
            Assert.That(state.Model, Is.SameAs(original));
            Assert.That(notifications, Is.Zero);
            Assert.That(target.TryGetCloudSaveBinary<Progress>(out _), Is.True);

            if (corruptRecord)
                File.Delete(syncPath);
            else
                Directory.Delete(syncPath);
            await ChangeSync();
            var expected = operation == "mark" ? SavenCloudSyncStatus.LocalAhead
                : operation == "restore" ? SavenCloudSyncStatus.InSync : SavenCloudSyncStatus.Reset;
            Assert.That(target.GetCloudSyncStatus<Progress>(binary), Is.EqualTo(expected));
            Assert.That(notifications, Is.EqualTo(operation == "mark" ? 0 : 1));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task ResetRecoversCorruptVersionOneSidecar(bool truncated)
        {
            var store = CreateStore("target");
            var target = Open(store);
            target.Get<Progress>().Coins = 13;
            await target.SaveAsync<Progress>();
            Assert.That(target.TryGetCloudSaveBinary<Progress>(out var oldUpload), Is.True);
            Assert.That(target.MarkCloudSynced<Progress>(oldUpload), Is.True);
            var syncPath = SyncRecordPath(store);
            var record = File.ReadAllBytes(syncPath);
            Array.Clear(record, 8, record.Length - 8);
            File.WriteAllBytes(syncPath, truncated ? record.Take(8).ToArray() : record);

            Assert.Throws<InvalidDataException>(() => target.GetCloudSyncStatus<Progress>(oldUpload));
            await target.ResetAsync<Progress>();

            Assert.That(target.MarkCloudSynced<Progress>(oldUpload), Is.False);
            var reopened = Open(CreateStore("target"));
            Assert.That(reopened.TryGetCloudSaveBinary<Progress>(out _), Is.False);
            Assert.That(reopened.GetCloudSyncStatus<Progress>(oldUpload), Is.EqualTo(SavenCloudSyncStatus.Reset));
            Assert.That(reopened.MarkCloudSynced<Progress>(oldUpload), Is.False);
            reopened.Get<Progress>().Coins = 11;
            await reopened.SaveAsync<Progress>();
            Assert.That(reopened.TryGetCloudSaveBinary<Progress>(out var newUpload), Is.True);
            var newService = Open(CreateStore("target"));
            Assert.That(newService.MarkCloudSynced<Progress>(newUpload), Is.False);
            Assert.That(reopened.MarkCloudSynced<Progress>(newUpload), Is.True);
            Assert.That(newService.GetCloudSyncStatus<Progress>(newUpload), Is.EqualTo(SavenCloudSyncStatus.InSync));
            Assert.That(target.MarkCloudSynced<Progress>(oldUpload), Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task ResetPreservesAnUnknownSidecarVersion(bool differentLength)
        {
            var store = CreateStore("target");
            var target = Open(store);
            target.Get<Progress>().Coins = 13;
            await target.SaveAsync<Progress>();
            Assert.That(target.TryGetCloudSaveBinary<Progress>(out var binary), Is.True);
            Assert.That(target.MarkCloudSynced<Progress>(binary), Is.True);
            using (var stream = File.OpenWrite(SyncRecordPath(store)))
            using (var writer = new BinaryWriter(stream))
            {
                stream.Position = sizeof(uint);
                writer.Write(2);
                if (differentLength)
                    stream.SetLength(stream.Length + 1);
            }
            var before = CaptureFiles();
            var original = target.Get<Progress>();

            Assert.ThrowsAsync<NotSupportedException>(async () => await target.ResetAsync<Progress>());

            Assert.That(CaptureFiles(), Is.EqualTo(before));
            Assert.That(target.Get<Progress>(), Is.SameAs(original));
            var reopened = Open(CreateStore("target"));
            Assert.That(reopened.Get<Progress>().Coins, Is.EqualTo(13));
            Assert.Throws<NotSupportedException>(() => reopened.GetCloudSyncStatus<Progress>(binary));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task FailedResetRestoresTheSaveSetAndPreviousSidecar(bool corruptRecord)
        {
            var store = CreateStore("target");
            var target = Open(store);
            await target.SaveAsync<Progress>();
            await target.SaveAsync<Progress>();
            Assert.That(target.TryGetCloudSaveBinary<Progress>(out var binary), Is.True);
            Assert.That(target.MarkCloudSynced<Progress>(binary), Is.True);
            if (corruptRecord)
            {
                using var stream = File.OpenWrite(SyncRecordPath(store));
                stream.SetLength(8);
            }
            File.WriteAllText(store.TemporaryFilePath, "existing staged save");
            var recovery = Path.Combine(Path.GetDirectoryName(store.FilePath), SaveStore.RecoveryDirectoryName);
            var blocker = Path.Combine(recovery, Path.GetFileName(store.BackupFilePath));
            Directory.CreateDirectory(blocker);
            var before = CaptureFiles();
            var original = target.Get<Progress>();

            Assert.ThrowsAsync<IOException>(async () => await target.ResetAsync<Progress>());

            Assert.That(CaptureFiles(), Is.EqualTo(before));
            Assert.That(target.Get<Progress>(), Is.SameAs(original));
            if (corruptRecord)
                Assert.Throws<InvalidDataException>(() => target.GetCloudSyncStatus<Progress>(binary));
            else
                Assert.That(target.GetCloudSyncStatus<Progress>(binary), Is.EqualTo(SavenCloudSyncStatus.InSync));
            Directory.Delete(blocker);
            await target.ResetAsync<Progress>();
            Assert.That(target.GetCloudSyncStatus<Progress>(binary), Is.EqualTo(SavenCloudSyncStatus.Reset));
        }

        [Test]
        public async Task RecoveryLocationSharesTheBaseAndDoesNotExposeSyncDataAsSaveFiles()
        {
            var store = CreateStore("target");
            var target = Open(store);
            await target.SaveAsync<Progress>();
            Assert.That(target.TryGetCloudSaveBinary<Progress>(out var first), Is.True);
            Assert.That(target.MarkCloudSynced<Progress>(first), Is.True);
            var primary = store.FilePath;
            var syncPath = SyncRecordPath(store);
            Directory.CreateDirectory(store.TemporaryFilePath);
            await target.SaveAsync<Progress>();
            Assert.That(store.FilePath, Is.Not.EqualTo(primary));
            Assert.That(target.GetCloudSyncStatus<Progress>(first), Is.EqualTo(SavenCloudSyncStatus.LocalAhead));
            Assert.That(target.TryGetCloudSaveBinary<Progress>(out var recovered), Is.True);
            Assert.That(target.MarkCloudSynced<Progress>(recovered), Is.True);

            var root = Path.GetDirectoryName(primary);
            var viewerFiles = (string[])typeof(Editor.SavenSaveFileViewerTarget)
                .GetMethod("GetSaveFiles", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                .Invoke(null, new object[] { root });
            Assert.That(viewerFiles, Is.EqualTo(new[] { store.FilePath }));
            Assert.That(new SaveBackupFiles(root, FileName, primary + ".bak").GetCandidates(), Is.Empty);
            Assert.That(File.Exists(syncPath), Is.True);
            Assert.That(Open(CreateStore("target")).GetCloudSyncStatus<Progress>(recovered), Is.EqualTo(SavenCloudSyncStatus.InSync));

            await target.SaveSnapshotAsync<Progress>("snapshot");
            var snapshot = new NamedSaveSnapshots(store.FilePath).List().Single();
            Assert.That(NamedSaveSnapshots.Read(snapshot), Is.EqualTo(File.ReadAllBytes(store.FilePath)));
        }

        [Test]
        public async Task SyncRecordsAndResetAreIsolatedByRegisteredType()
        {
            var config = new SavenConfiguration();
            config.Register<Progress>(FileName);
            config.Register<OtherProgress>("other.dat");
            var service = SavenInitializer.Initialize(config, (name, schema) => CreateStore("shared", schema, name: name));
            await service.SaveAsync<Progress>();
            await service.SaveAsync<OtherProgress>();
            Assert.That(service.TryGetCloudSaveBinary<Progress>(out var progress), Is.True);
            Assert.That(service.TryGetCloudSaveBinary<OtherProgress>(out var other), Is.True);
            Assert.That(service.MarkCloudSynced<Progress>(progress), Is.True);
            Assert.That(service.GetCloudSyncStatus<OtherProgress>(other), Is.EqualTo(SavenCloudSyncStatus.Conflict));
            Assert.That(service.MarkCloudSynced<OtherProgress>(other), Is.True);

            await service.ResetAsync<Progress>();

            Assert.That(service.GetCloudSyncStatus<Progress>(progress), Is.EqualTo(SavenCloudSyncStatus.Reset));
            Assert.That(service.GetCloudSyncStatus<OtherProgress>(other), Is.EqualTo(SavenCloudSyncStatus.InSync));
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void RegistrationRejectsNormalSavePathsThatOverlapTheSyncDirectory(bool candidateFirst, bool nested)
        {
            var store = CreateStore("target");
            var candidate = nested
                ? CreateStore("target/.saven-cloud-sync/" + FileName, name: "state")
                : CreateStore("target", name: ".SAVEN-CLOUD-SYNC");
            var service = new SavenService();
            if (candidateFirst)
            {
                service.Register<OtherProgress>(candidate);
                Assert.Throws<InvalidOperationException>(() => service.Register<Progress>(store));
            }
            else
            {
                service.Register<Progress>(store);
                Assert.Throws<InvalidOperationException>(() => service.Register<OtherProgress>(candidate));
            }
        }

        [Test]
        public async Task LegacyBytesAreNotTreatedAsAnEmptyCloudSave()
        {
            var target = Open(CreateStore("target"));
            await target.SaveAsync<Progress>();
            var before = CaptureFiles();
            var legacy = Encoding.UTF8.GetBytes("legacy");
            Assert.Throws<InvalidDataException>(() => target.GetCloudSyncStatus<Progress>(legacy));
            Assert.Throws<InvalidDataException>(() => target.MarkCloudSynced<Progress>(legacy));
            Assert.Throws<ArgumentNullException>(() => target.MarkCloudSynced<Progress>(null));
            Assert.That(CaptureFiles(), Is.EqualTo(before));
        }

        static string SyncRecordPath(SaveStore store)
            => Path.Combine(Path.GetDirectoryName(store.FilePath), ".saven-cloud-sync", FileName, "state");

        static string RestorePendingPath(SaveStore store)
            => Path.Combine(Path.GetDirectoryName(SyncRecordPath(store)), "restore-pending");

        async Task<byte[]> MakeBinary()
        {
            var source = Open(CreateStore("source"));
            source.Get<Progress>().Coins = 42;
            await source.SaveAsync<Progress>();
            Assert.That(source.TryGetCloudSaveBinary<Progress>(out var binary), Is.True);
            return binary;
        }

        SaveStore CreateStore(string directory, int schema = 1, bool encrypted = false, bool editorJson = false,
            string name = FileName, string cloudFormat = "cloud-json")
        {
            var primary = new JsonSerializer(cloudFormat);
            return new SaveStore(Path.Combine(_root, directory), editorJson ? new JsonSerializer("editor-json") : primary,
                schema, name, encrypted ? new TestProtector() : null, editorJson, cloudSerializer: editorJson ? primary : null);
        }

        static SavenService Open(SaveStore store, Func<OldProgress, Progress> migrate = null, int schema = 1)
        {
            var configuration = new SavenConfiguration();
            configuration.Register<Progress>(FileName, schema);
            if (migrate != null)
                configuration.RegisterMigration(migrate);
            return SavenInitializer.Initialize(configuration, (_, _) => store);
        }

        static Task<SavenService> OpenForRecovery(SaveStore store, ControlledImporter importer = null)
        {
            var configuration = new SavenConfiguration();
            var registration = configuration.Register<Progress>(FileName);
            if (importer != null)
                registration.WithImporter(importer);
            return SavenInitializer.InitializeAsync(configuration, (_, _) => store);
        }

        string[] CaptureFiles() => Directory.GetFiles(_root, "*", SearchOption.AllDirectories)
            .OrderBy(path => path, StringComparer.Ordinal)
            .Select(path => path + "=" + Convert.ToBase64String(File.ReadAllBytes(path))).ToArray();

        static (long Count, DateTime SavedUtc) ReadMetadata(byte[] binary)
        {
            Assert.That(SavenManager.TryGetCloudSaveMetadata(binary, out var count, out var utc), Is.True);
            return (count, utc);
        }

        static (long Count, DateTime SavedUtc) LocalMetadata(SavenService service)
        {
            Assert.That(service.TryGetSaveMetadata<Progress>(out var count, out var utc), Is.True);
            return (count, utc);
        }

        [Serializable]
        public sealed class Progress { public int Coins; }

        [Serializable]
        public sealed class OldProgress { public int Coins; }

        [Serializable]
        public sealed class OtherProgress { public int Coins; }

        sealed class ControlledImporter : ISavenAsyncImporter<Progress>
        {
            public Task<Progress> Response = Task.FromException<Progress>(new IOException("Offline"));
            public Task<Progress> TryImportAsync() => Response;
        }

        sealed class JsonSerializer : ISavenJsonSerializer
        {
            readonly JsonSavenSerializer _serializer = new();
            public JsonSerializer(string formatId) => FormatId = formatId;
            public string FormatId { get; }
            public bool EditorJsonSaves => true;
            public bool Minify => _serializer.Minify;
            public byte[] Serialize<T>(T value) => _serializer.Serialize(value);
            public byte[] SerializeIndented<T>(T value) => _serializer.SerializeIndented(value);
            public T Deserialize<T>(byte[] data) => _serializer.Deserialize<T>(data);
        }

        sealed class TestProtector : ISaveProtector
        {
            public uint EncryptionId => 3;
            public byte[] Encrypt(byte[] plaintext) => plaintext.Select(value => (byte)(value ^ 0xa5)).ToArray();
            public byte[] Decrypt(byte[] ciphertext) => Encrypt(ciphertext);
        }
    }
}
