using System;
using System.IO;
using System.Threading.Tasks;
using NUnit.Framework;

namespace Saven.Tests
{
    public sealed class TemporarySaveRecoveryTests
    {
        string _directory;

        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(Path.GetTempPath(), "saven-temp-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_directory, recursive: true);

        [Test]
        public async Task FirstSaveIsRecoveredBeforeDefaultsOrImport(
            [Values] bool useAsync, [Values] bool hasImporter, [Values] bool recoveryDirectory)
        {
            var store = new SaveStore(_directory, new JsonSavenSerializer());
            var destination = recoveryDirectory
                ? new SaveStore(Path.Combine(_directory, SaveStore.RecoveryDirectoryName), new JsonSavenSerializer())
                : store;
            var staged = Stage(destination);
            var service = new SavenService();
            service.Register<Progress>(store, () => throw new AssertionException("Created defaults."),
                asyncImporter: null, importer: hasImporter ? new UnexpectedImporter() : null);

            if (useAsync)
                await service.InitializeAsync(_ => throw new AssertionException("Requested load recovery."));
            else
                service.Initialize();

            Assert.That(service.HasPendingLoadRecovery, Is.False);
            Assert.That(service.GetState<Progress>().LoadStatus, Is.EqualTo(SavenLoadStatus.RecoveredFromTemporary));
            Assert.That(service.Get<Progress>().Level, Is.EqualTo(7));
            Assert.That(File.Exists(staged), Is.False);
            Assert.That(store.FilePath, Is.EqualTo(destination.FilePath));
            await service.SaveAsync<Progress>();

            var reopened = new SavenService();
            reopened.Register<Progress>(new SaveStore(_directory, new JsonSavenSerializer()));
            await reopened.InitializeAsync();
            Assert.That(reopened.GetState<Progress>().LoadStatus, Is.EqualTo(SavenLoadStatus.Loaded));
            Assert.That(reopened.Get<Progress>().Level, Is.EqualTo(7));
        }

        [TestCase("healthy-primary", SavenLoadStatus.Loaded, 3)]
        [TestCase("healthy-backup", SavenLoadStatus.RecoveredFromBackup, 7)]
        [TestCase("no-backup", SavenLoadStatus.RecoveredFromTemporary, 7)]
        [TestCase("invalid-backup", SavenLoadStatus.RecoveredFromTemporary, 7)]
        public void ChecksTemporaryAfterCommittedCandidates(string scenario, SavenLoadStatus status, int level)
        {
            var store = new SaveStore(_directory, new JsonSavenSerializer());
            var staged = Stage(store);
            if (scenario == "healthy-backup")
                File.Copy(staged, store.BackupFilePath);
            if (scenario == "invalid-backup")
                File.WriteAllBytes(store.BackupFilePath, new byte[] { 0 });
            if (scenario == "healthy-primary")
            {
                var bytes = File.ReadAllBytes(staged);
                store.Save(new Progress { Level = 3 });
                File.WriteAllBytes(staged, bytes);
            }
            else
                File.WriteAllBytes(store.FilePath, new byte[] { 0 });

            var result = new SaveSession<Progress>(store, () => new Progress()).Initialize();

            Assert.That(result.Status, Is.EqualTo(status));
            Assert.That(result.Data.Level, Is.EqualTo(level));
            Assert.That(File.Exists(staged), Is.EqualTo(status != SavenLoadStatus.RecoveredFromTemporary));
        }

        [Test]
        public void CommittedNormalSaveTakesPriorityOverOnlyATemporaryRecoveryFile()
        {
            var store = new SaveStore(_directory, new JsonSavenSerializer());
            store.Save(new Progress { Level = 3 });
            var recovery = new SaveStore(Path.Combine(_directory, SaveStore.RecoveryDirectoryName),
                new JsonSavenSerializer());
            var staged = Stage(recovery);

            var result = new SaveSession<Progress>(store, () => new Progress()).Initialize();

            Assert.That(result.Status, Is.EqualTo(SavenLoadStatus.Loaded));
            Assert.That(result.Data.Level, Is.EqualTo(3));
            Assert.That(File.Exists(staged), Is.True);
        }

        [Test]
        public async Task TruncatedFirstSaveIsArchivedBeforeImportOrDefaults([Values] bool hasImporter)
        {
            var store = new SaveStore(_directory, new JsonSavenSerializer());
            var staged = Stage(store);
            var bytes = File.ReadAllBytes(staged);
            Array.Resize(ref bytes, bytes.Length - 1);
            File.WriteAllBytes(staged, bytes);
            var importer = new CountingImporter(() => Assert.That(File.Exists(staged), Is.False));
            var service = new SavenService();
            service.Register<Progress>(store, () => new Progress(), asyncImporter: null,
                importer: hasImporter ? importer : null);

            await service.InitializeAsync();

            Assert.That(service.GetState<Progress>().LoadStatus,
                Is.EqualTo(hasImporter ? SavenLoadStatus.Imported : SavenLoadStatus.NoSave));
            Assert.That(importer.Calls, Is.EqualTo(hasImporter ? 1 : 0));
            Assert.That(File.Exists(staged), Is.False);
            var archives = Directory.GetFiles(Path.Combine(_directory, "CorruptSaves"),
                Path.GetFileName(staged), SearchOption.AllDirectories);
            Assert.That(archives, Has.Length.EqualTo(1));
            Assert.That(File.ReadAllBytes(archives[0]), Is.EqualTo(bytes));
        }

        [Test]
        public void DeserializeEndOfStreamFallsBackToBackup([Values] bool editorJson)
        {
            var serializer = new TestSerializer();
            var store = new SaveStore(_directory, serializer, 1, "save.dat", null, editorJson);
            store.Save(new Progress { Level = 7 });
            store.Save(new Progress { Level = 11 });
            serializer.Reading = () =>
            {
                serializer.Reading = null;
                throw new EndOfStreamException("Payload ended inside the serializer.");
            };

            Assert.That(store.TryLoad<Progress>(out var progress, out var recovered), Is.True);
            Assert.That(recovered, Is.True);
            Assert.That(progress.Level, Is.EqualTo(7));
        }

        [Test]
        public void DeserializeEndOfStreamKeepsOrphanedTemporary([Values] bool editorJson)
        {
            var serializer = new TestSerializer();
            var store = new SaveStore(_directory, serializer, 1, "save.dat", null, editorJson);
            var staged = Stage(store);
            var bytes = File.ReadAllBytes(staged);
            serializer.Reading = () => throw new EndOfStreamException("Payload ended inside the serializer.");
            var session = new SaveSession<Progress>(store, () => new Progress());

            var error = Assert.Throws<InvalidDataException>(() => session.Initialize());

            Assert.That(error.InnerException, Is.TypeOf<EndOfStreamException>());
            Assert.That(File.Exists(store.FilePath), Is.False);
            Assert.That(File.ReadAllBytes(staged), Is.EqualTo(bytes));
            Assert.That(Directory.Exists(Path.Combine(_directory, "CorruptSaves")), Is.False);
        }

        [Test]
        public void EditorJsonReadShorterThanReportedLengthIsInvalidData()
        {
            var format = new SaveFileFormat(new JsonSavenSerializer(), 1, null, editorJson: true, encryptWrites: false);
            using var stream = new ShortReadStream();

            var error = Assert.Throws<InvalidDataException>(() => format.Read<Progress>(stream));

            Assert.That(error.InnerException, Is.InstanceOf<EndOfStreamException>());
        }

        [TestCase("signature")]
        [TestCase("checksum")]
        [TestCase("schema")]
        [TestCase("deserialize")]
        [TestCase("decrypt")]
        [TestCase("encryption-mismatch")]
        public async Task FailedValidationLeavesTemporaryDataUnchanged(string failure)
        {
            var serializer = new TestSerializer();
            ISaveProtector protector = failure is "decrypt" or "encryption-mismatch" ? new TestProtector() : null;
            var writer = new SaveStore(_directory, serializer, failure == "schema" ? 2 : 1, "save.dat", protector);
            var staged = Stage(writer);
            var bytes = File.ReadAllBytes(staged);
            if (failure == "signature")
                bytes[0] ^= 1;
            if (failure == "checksum")
                bytes[bytes.Length - 1] ^= 1;
            File.WriteAllBytes(staged, bytes);

            if (failure == "deserialize")
                serializer.Reading = () => throw new EndOfStreamException();
            if (failure == "decrypt")
                protector = new TestProtector { FailAfterRoundTrip = true };
            if (failure == "encryption-mismatch")
                protector = null;
            var store = new SaveStore(_directory, serializer, 1, "save.dat", protector);
            var service = new SavenService();
            service.Register<Progress>(store, () => new Progress(), asyncImporter: null, importer: new UnexpectedImporter());

            if (failure == "encryption-mismatch")
                Assert.ThrowsAsync<SavenEncryptionMismatchException>(() => service.InitializeAsync());
            else
            {
                await service.InitializeAsync();
                Assert.That(service.HasPendingLoadRecovery, Is.True);
            }

            Assert.That(File.Exists(store.FilePath), Is.False);
            Assert.That(File.ReadAllBytes(staged), Is.EqualTo(bytes));
            Assert.That(Directory.Exists(Path.Combine(_directory, "CorruptSaves")), Is.False);
        }

        [Test]
        public async Task InaccessibleTemporarySaveIsNotTreatedAsIncomplete([Values] bool recoveryDirectory)
        {
            var store = new SaveStore(_directory, new JsonSavenSerializer());
            var destination = recoveryDirectory
                ? new SaveStore(Path.Combine(_directory, SaveStore.RecoveryDirectoryName), new JsonSavenSerializer())
                : store;
            var staged = Stage(destination);
            var bytes = File.ReadAllBytes(staged);
            var service = new SavenService();
            service.Register<Progress>(store, () => new Progress(), asyncImporter: null, importer: new UnexpectedImporter());

            using (new FileStream(staged, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                await service.InitializeAsync();

            Assert.That(service.HasPendingLoadRecovery, Is.True);
            Assert.That(File.Exists(destination.FilePath), Is.False);
            Assert.That(File.ReadAllBytes(staged), Is.EqualTo(bytes));
            Assert.That(Directory.Exists(Path.Combine(Path.GetDirectoryName(staged), "CorruptSaves")), Is.False);
        }

        [Test]
        public async Task FailedPromotionDoesNotOverwriteANewPrimaryOrRemoveStagedData([Values] bool corruptPrimary)
        {
            var serializer = new TestSerializer();
            var store = new SaveStore(_directory, serializer);
            var staged = Stage(store);
            var stagedBytes = File.ReadAllBytes(staged);
            var otherStore = new SaveStore(_directory, serializer, fileName: "other.dat");
            otherStore.Save(new Progress { Level = 12 });
            var primaryBytes = File.ReadAllBytes(otherStore.FilePath);
            if (corruptPrimary)
                File.WriteAllBytes(store.FilePath, new byte[] { 0 });
            serializer.Reading = () =>
            {
                if (corruptPrimary)
                    File.Replace(otherStore.FilePath, store.FilePath, null);
                else
                    File.Move(otherStore.FilePath, store.FilePath);
            };
            var service = new SavenService();
            service.Register<Progress>(store);

            await service.InitializeAsync();

            Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(primaryBytes));
            Assert.That(Directory.Exists(Path.Combine(_directory, "CorruptSaves")), Is.False);
            Assert.That(File.ReadAllBytes(staged), Is.EqualTo(stagedBytes));
            Assert.That(service.HasPendingLoadRecovery, Is.True);
        }

        [Test]
        public async Task CorruptPrimaryMustBeArchivedBeforeTemporaryPromotion()
        {
            var store = new SaveStore(_directory, new JsonSavenSerializer());
            var staged = Stage(store);
            var stagedBytes = File.ReadAllBytes(staged);
            var corrupt = new byte[] { 0 };
            File.WriteAllBytes(store.FilePath, corrupt);
            var archive = Path.Combine(_directory, "CorruptSaves");
            File.WriteAllText(archive, "blocked");
            var service = new SavenService();
            service.Register<Progress>(store);

            await service.InitializeAsync();

            Assert.That(service.HasPendingLoadRecovery, Is.True);
            Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(corrupt));
            Assert.That(File.ReadAllBytes(staged), Is.EqualTo(stagedBytes));

            File.Delete(archive);
            var retry = new SavenService();
            retry.Register<Progress>(new SaveStore(_directory, new JsonSavenSerializer()));
            await retry.InitializeAsync();

            Assert.That(retry.Get<Progress>().Level, Is.EqualTo(7));
            Assert.That(File.Exists(staged), Is.False);
            var archived = Directory.GetFiles(archive, Path.GetFileName(store.FilePath), SearchOption.AllDirectories);
            Assert.That(archived, Has.Length.EqualTo(1));
            Assert.That(File.ReadAllBytes(archived[0]), Is.EqualTo(corrupt));
        }

        static string Stage(SaveStore store)
        {
            store.Save(new Progress { Level = 7 });
            File.Move(store.FilePath, store.TemporaryFilePath);
            return store.TemporaryFilePath;
        }

        [Serializable]
        public sealed class Progress
        {
            public int Level;
        }

        sealed class CountingImporter : ISavenImporter<Progress>
        {
            readonly Action _beforeImport;

            internal CountingImporter(Action beforeImport) => _beforeImport = beforeImport;

            public int Calls { get; private set; }

            public Progress TryImport()
            {
                _beforeImport();
                Calls++;
                return new Progress { Level = 12 };
            }
        }

        sealed class ShortReadStream : MemoryStream
        {
            public override long Length => 1;
        }

        sealed class UnexpectedImporter : ISavenImporter<Progress>
        {
            public Progress TryImport() => throw new AssertionException("Ran the importer.");
        }

        sealed class TestSerializer : ISavenJsonSerializer
        {
            readonly JsonSavenSerializer _json = new();
            internal Action Reading;
            public string FormatId => _json.FormatId;
            public bool Minify => _json.Minify;
            public bool EditorJsonSaves => _json.EditorJsonSaves;
            public byte[] Serialize<T>(T value) => _json.Serialize(value);
            public byte[] SerializeIndented<T>(T value) => _json.SerializeIndented(value);

            public T Deserialize<T>(byte[] data)
            {
                Reading?.Invoke();
                return _json.Deserialize<T>(data);
            }
        }

        sealed class TestProtector : ISaveProtector
        {
            int _decryptionCount;
            internal bool FailAfterRoundTrip;
            public uint EncryptionId => SaveFileFormat.MinimumCustomEncryptionId;
            public byte[] Encrypt(byte[] plaintext) => (byte[])plaintext.Clone();
            public byte[] Decrypt(byte[] ciphertext)
            {
                _decryptionCount++;
                if (FailAfterRoundTrip && _decryptionCount > 1)
                    throw new InvalidDataException("Could not decrypt.");
                return (byte[])ciphertext.Clone();
            }
        }
    }
}
