using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Saven.Tests
{
    public sealed class SaveStoreTests
    {
        const int EncryptionIdOffset = sizeof(uint) + sizeof(int);
        const int EncryptedHeaderLengthOffset = EncryptionIdOffset + sizeof(uint);

        string _directory;
        TestSerializer _serializer;
        SaveStore _store;

        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(Path.GetTempPath(), "saven-tests-" + Guid.NewGuid().ToString("N"));
            _serializer = new TestSerializer();
            _store = new SaveStore(_directory, _serializer);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, recursive: true);
        }

        static (long Count, DateTime SavedUtc) Metadata(string path, ISaveProtector protector = null, bool text = false)
        {
            var format = new SaveFileFormat(new JsonSavenSerializer(), 1, protector, text, protector != null);
            using var stream = File.OpenRead(path);
            return format.ReadMetadata(stream);
        }

        static void AssertMetadata(string path, long count, DateTime earliest, ISaveProtector protector = null, bool text = false)
        {
            var metadata = Metadata(path, protector, text);
            Assert.That(metadata.Count, Is.EqualTo(count));
            Assert.That(metadata.SavedUtc.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(metadata.SavedUtc, Is.InRange(earliest, DateTime.UtcNow));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HeaderCountsOnlySuccessfulPublicationsAcrossStores(bool encrypted)
        {
            var protector = encrypted ? new TestProtector() : null;
            var store = new SaveStore(_directory, _serializer, 1, "save.dat", protector);
            var now = DateTime.UtcNow;
            store.Save(new SaveData { Level = 1 });
            AssertMetadata(store.FilePath, 1, now, protector);
            var first = Metadata(store.FilePath, protector);

            var reopened = new SaveStore(_directory, _serializer, 1, "save.dat", protector);
            var pending = reopened.PrepareSnapshot(new SaveData { Level = 3 });
            _serializer.FailOnWrite = true;
            Assert.Throws<InvalidOperationException>(() => store.Save(new SaveData()));
            _serializer.FailOnWrite = false;
            Assert.That(Metadata(store.FilePath, protector), Is.EqualTo(first));
            now = DateTime.UtcNow;
            store.Save(new SaveData { Level = 2 });
            AssertMetadata(store.FilePath, 2, now, protector);
            now = DateTime.UtcNow;
            reopened.WritePrepared<SaveData>(pending);
            AssertMetadata(reopened.FilePath, 3, now, protector);
            AssertLoad(reopened, 3, recovered: false);
        }

        [Test]
        public void EditorJsonArraySurvivesCaptureEditAndNamedSnapshotRestore()
        {
            var store = CreateEditorStore(text: true);
            var start = DateTime.UtcNow;
            store.SaveWithNamedSnapshot(new[] { 3, 1, 4 }, "Array");
            var snapshot = new NamedSaveSnapshots(store.FilePath).List().Single();
            AssertMetadata(store.FilePath, 1, start, text: true);
            Assert.That(store.TryLoad<int[]>(out var loaded, out var recovered), Is.True);
            Assert.That(recovered, Is.False);
            Assert.That(loaded, Is.EqualTo(new[] { 3, 1, 4 }));

            var captured = store.PrepareSnapshot(loaded);
            loaded[0] = 99;
            store.WritePrepared<int[]>(captured);
            var current = store.ReadForEditor<int[]>();
            Assert.That(current.Model, Is.EqualTo(new[] { 3, 1, 4 }));
            store.SaveFromEditor(Array.Empty<int>(), current.Fingerprint, values => Assert.That(values, Is.Empty));
            current = store.ReadForEditor<int[]>();
            Assert.That(current.Model, Is.Empty);
            AssertMetadata(store.FilePath, 3, start, text: true);

            start = DateTime.UtcNow;
            store.RestoreSnapshotForEditor<int[]>(NamedSaveSnapshots.Read(snapshot), current.Fingerprint);
            AssertMetadata(store.FilePath, 4, start, text: true);
            Assert.That(CreateEditorStore(text: true).ReadForEditor<int[]>().Model, Is.EqualTo(new[] { 3, 1, 4 }));
        }

        [Test]
        public void EmptyEditorJsonFileRecoversArrayAndContinuesBackupCount()
        {
            var store = CreateEditorStore(text: true);
            store.Save(new[] { 8, 5 });
            var original = Metadata(store.FilePath, text: true);
            store.Save(Array.Empty<int>());
            File.WriteAllBytes(store.FilePath, Array.Empty<byte>());

            Assert.That(store.TryLoad<int[]>(out var loaded, out var recovered), Is.True);
            Assert.That(recovered, Is.True);
            Assert.That(loaded, Is.EqualTo(new[] { 8, 5 }));
            Assert.Throws<ArgumentNullException>(() => store.Save<int[]>(null));
            Assert.That(Metadata(store.BackupFilePath, text: true), Is.EqualTo(original));
            var now = DateTime.UtcNow;
            store.Save(Array.Empty<int>());
            AssertMetadata(store.FilePath, original.Count + 1, now, text: true);
            Assert.That(store.ReadForEditor<int[]>().Model, Is.Empty);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void LockedPrimaryContinuesKnownCountInRecoveryDirectory(bool protectedBackgroundWrite)
        {
            var protector = protectedBackgroundWrite ? new TestProtector() : null;
            SaveStore Open() => new(_directory, _serializer, 1, "locked.dat", protector);
            var store = Open();
            store.Save(new SaveData { Level = 1 });
            store.Save(new SaveData { Level = 2 });
            var primary = store.FilePath;
            var before = File.ReadAllBytes(primary);
            var recovery = Path.Combine(_directory, SaveStore.RecoveryDirectoryName, "locked.dat");
            using (new FileStream(primary, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                var reopened = Open();
                var now = DateTime.UtcNow;
                var next = new SaveData { Level = 3 };
                if (protectedBackgroundWrite)
                    Assert.That(reopened.StartBackgroundWrite<SaveData>(reopened.PrepareSnapshot(next),
                        SavenSaveTrigger.Manual).GetAwaiter().GetResult(), Is.True);
                else
                    reopened.Save(next);

                Assert.That(reopened.FilePath, Is.EqualTo(recovery));
                AssertMetadata(recovery, 3, now, protector);
                AssertLoad(reopened, 3, recovered: false);
                now = DateTime.UtcNow;
                Open().Save(new SaveData { Level = 4 });
                AssertMetadata(recovery, 4, now, protector);
                AssertLoad(Open(), 4, recovered: false);
            }
            Assert.That(File.ReadAllBytes(primary), Is.EqualTo(before));
        }

        [Test]
        public void FailedRecoveryWriteLeavesTheLockedPrimaryAndDoesNotConsumeACount()
        {
            Save(1);
            Save(2);
            var store = new SaveStore(_directory, _serializer, 1, "retry.dat");
            var primary = store.FilePath;
            var before = File.ReadAllBytes(_store.FilePath);
            File.WriteAllBytes(primary, before);
            File.Copy(_store.BackupFilePath, store.BackupFilePath);
            AssertLoad(store, 2, recovered: false);
            var recovery = Path.Combine(_directory, SaveStore.RecoveryDirectoryName, "retry.dat");
            var blockedStagingPath = recovery + ".saven.tmp";
            Directory.CreateDirectory(blockedStagingPath);
            using (new FileStream(primary, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.Throws<IOException>(() => store.Save(new SaveData { Level = 3 }));
                Assert.That(File.Exists(recovery), Is.False);
                Directory.Delete(blockedStagingPath);
                // The loaded primary count still applies when both files are locked.
                using var blockedBackup = new FileStream(store.BackupFilePath, FileMode.Open, FileAccess.Read, FileShare.None);
                var now = DateTime.UtcNow;
                store.Save(new SaveData { Level = 4 });
                AssertMetadata(recovery, 3, now);
                AssertLoad(store, 4, recovered: false);
            }
            Assert.That(File.ReadAllBytes(primary), Is.EqualTo(before));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void LockedUnknownPrimaryRequiresRetryAfterUnlock(bool hasOlderBackup)
        {
            Save(1);
            Save(2);
            var store = new SaveStore(_directory, _serializer, 1, "unknown.dat");
            var primary = store.FilePath;
            var backup = store.BackupFilePath;
            var original = File.ReadAllBytes(_store.FilePath);
            var older = File.ReadAllBytes(_store.BackupFilePath);
            File.WriteAllBytes(primary, original);
            Assert.That(Metadata(primary).Count, Is.EqualTo(2));
            if (hasOlderBackup)
            {
                File.WriteAllBytes(backup, older);
                Assert.That(Metadata(backup).Count, Is.EqualTo(1));
            }

            using (new FileStream(primary, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.Throws<IOException>(() => store.Save(new SaveData { Level = 7 }));
                Assert.That(Directory.Exists(Path.Combine(_directory, SaveStore.RecoveryDirectoryName)), Is.False);
                Assert.That(File.Exists(store.TemporaryFilePath), Is.False);
            }

            Assert.That(File.ReadAllBytes(primary), Is.EqualTo(original));
            if (hasOlderBackup)
                Assert.That(File.ReadAllBytes(backup), Is.EqualTo(older));
            else
                Assert.That(File.Exists(backup), Is.False);

            var now = DateTime.UtcNow;
            store.Save(new SaveData { Level = 7 });
            Assert.That(store.FilePath, Is.EqualTo(primary));
            AssertMetadata(primary, 3, now);
            AssertLoad(store, 7, recovered: false);
        }

        [TestCase(0)] // Count is first in the encrypted header.
        [TestCase(8)] // UTC ticks follow the count.
        public void EncryptedMetadataTamperingFailsAuthentication(int plaintextOffset)
        {
            var protector = new TestProtector();
            var store = new SaveStore(_directory, _serializer, 1, "save.dat", protector);
            store.Save(new SaveData { Level = 9 });
            var bytes = File.ReadAllBytes(store.FilePath);
            // The test protector stores a digest followed by the reversed plaintext.
            bytes[EncryptedBodyOffset(bytes) - 1 - plaintextOffset] ^= 1;
            File.WriteAllBytes(store.FilePath, bytes);
            Assert.That(Assert.Throws<InvalidDataException>(() => Metadata(store.FilePath, protector)).Message,
                Is.EqualTo("Test ciphertext was modified."));
            var error = Assert.Throws<InvalidDataException>(() => store.TryLoad<SaveData>(out _, out _));
            Assert.That(error.Message, Is.EqualTo("Test ciphertext was modified."));
        }

        [Test]
        public void WritesDeviceEncryptionIdAndLoadsWithTheSameId()
        {
            var deviceId = new DeviceSaveProtector("test-slot").EncryptionId;
            Assert.That(deviceId, Is.EqualTo(1u));
            var writer = CreateSwitchableStore(new TestProtector { EncryptionId = deviceId }, encryptWrites: true);
            writer.Save(new SaveData { Level = 9 });

            using var header = new BinaryReader(File.OpenRead(writer.FilePath));
            Assert.That(header.ReadUInt32(), Is.EqualTo(0x4E455653u));
            Assert.That(header.ReadInt32(), Is.EqualTo(5));
            Assert.That(header.ReadUInt32(), Is.EqualTo(deviceId));

            var protector = new TestProtector { EncryptionId = deviceId };
            var reader = CreateSwitchableStore(protector, encryptWrites: false);
            Assert.That(reader.TryGetSaveMetadata(out var count, out _), Is.True);
            Assert.That(count, Is.EqualTo(1));
            AssertLoad(reader, 9, recovered: false);
            Assert.That(protector.DecryptionCount, Is.EqualTo(3));
        }

        [TestCase("primary")]
        [TestCase("backup")]
        [TestCase("temporary")]
        public void MismatchedEncryptionPreservesLocalFiles(string location)
        {
            var writer = CreateSwitchableStore(new TestProtector(), encryptWrites: true);
            writer.Save(new SaveData { Level = 9 });
            var protector = new TestProtector { EncryptionId = 2 };
            var store = CreateSwitchableStore(protector, encryptWrites: true);
            var compatible = new SaveFileFormat(_serializer, 1, protector, false, true)
                .Encode(store.PrepareSnapshot(new SaveData { Level = 3 }), 1);

            if (location == "primary")
                File.WriteAllBytes(store.BackupFilePath, compatible);
            else
                File.Move(store.FilePath, location == "backup" ? store.BackupFilePath : store.TemporaryFilePath);
            if (location != "temporary")
                File.WriteAllBytes(store.TemporaryFilePath, compatible);

            var paths = Directory.GetFiles(_directory);
            var originalBytes = paths.Select(File.ReadAllBytes).ToArray();
            if (location != "temporary")
            {
                AssertMismatch(Assert.Throws<SavenEncryptionMismatchException>(() => store.Save(new SaveData())));
                AssertMismatch(Assert.Throws<SavenEncryptionMismatchException>(() => store.TryLoad<SaveData>(out _, out _)));
            }

            if (location == "primary")
            {
                AssertMismatch(Assert.Throws<SavenEncryptionMismatchException>(() => store.TryGetSaveMetadata(out _, out _)));
                AssertMismatch(Assert.Throws<SavenEncryptionMismatchException>(() => store.TryGetCloudSaveBinary<SaveData>(out _)));
                var session = new SaveSession<SaveData>(store, () => new SaveData());
                AssertMismatch(Assert.ThrowsAsync<SavenEncryptionMismatchException>(() => session.InitializeWithRecoveryAsync(
                    () => throw new AssertionException("Created defaults after an encryption mismatch."),
                    _ => throw new AssertionException("Offered recovery after an encryption mismatch."))));
            }

            var service = new SavenService();
            service.Register<SaveData>(store, () => throw new AssertionException("Created defaults after an encryption mismatch."),
                asyncImporter: null, importer: new UnexpectedImporter());
            AssertMismatch(Assert.Throws<SavenEncryptionMismatchException>(() => service.Initialize()));
            Assert.That(service.IsInitialized, Is.False);
            Assert.That(service.HasPendingLoadRecovery, Is.False);
            AssertMismatch(Assert.Throws<SavenEncryptionMismatchException>(() => store.Save(new SaveData())));

            Assert.That(protector.DecryptionCount, Is.Zero);
            Assert.That(_serializer.DeserializationCount, Is.Zero);
            Assert.That(Directory.GetDirectories(_directory), Is.Empty);
            Assert.That(Directory.GetFiles(_directory), Is.EquivalentTo(paths));
            for (var i = 0; i < paths.Length; i++)
                Assert.That(File.ReadAllBytes(paths[i]), Is.EqualTo(originalBytes[i]));
        }

        static void AssertMismatch(SavenEncryptionMismatchException error)
        {
            Assert.That(error.SavedEncryptionId, Is.EqualTo(DeviceSaveProtector.DeviceEncryptionId));
            Assert.That(error.ConfiguredEncryptionId, Is.EqualTo(2u));
        }

        [Test]
        public void EncryptedSaveWithoutAProtectorReportsAnEncryptionMismatch()
        {
            var writer = CreateSwitchableStore(new TestProtector(), encryptWrites: true);
            writer.Save(new SaveData { Level = 9 });
            var original = File.ReadAllBytes(writer.FilePath);

            var error = Assert.Throws<SavenEncryptionMismatchException>(() => _store.TryLoad<SaveData>(out _, out _));
            Assert.That(error.SavedEncryptionId, Is.EqualTo(DeviceSaveProtector.DeviceEncryptionId));
            Assert.That(error.ConfiguredEncryptionId, Is.Null);
            Assert.That(File.ReadAllBytes(writer.FilePath), Is.EqualTo(original));
        }

        [Test]
        public void TruncatedEncryptionIdIsInvalidDataBeforeDecryption()
        {
            var protector = new TestProtector();
            var format = new SaveFileFormat(_serializer, 1, protector, false, true);
            var bytes = format.Encode(format.PrepareSnapshot(new SaveData { Level = 9 }), 1);

            AssertInvalidHeader(format, bytes.Take(EncryptedHeaderLengthOffset - 1).ToArray());
            Assert.That(protector.DecryptionCount, Is.Zero);
        }

        [Test]
        public void MismatchedPrimaryClearsThePreviouslySelectedBackup()
        {
            var protector = new TestProtector { EncryptionId = 2 };
            var store = CreateSwitchableStore(protector, encryptWrites: true);
            store.Save(new SaveData { Level = 3 });
            store.Save(new SaveData { Level = 7 });
            File.WriteAllBytes(store.FilePath, new byte[] { 0 });
            AssertLoad(store, 3, recovered: true);

            var other = new SaveFileFormat(_serializer, 1, new TestProtector(), false, true);
            File.WriteAllBytes(store.FilePath, other.Encode(store.PrepareSnapshot(new SaveData { Level = 9 }), 3));
            var decryptions = protector.DecryptionCount;

            AssertMismatch(Assert.Throws<SavenEncryptionMismatchException>(() => store.TryLoad<SaveData>(out _, out _)));
            AssertMismatch(Assert.Throws<SavenEncryptionMismatchException>(() => store.TryGetSaveMetadata(out _, out _)));
            AssertMismatch(Assert.Throws<SavenEncryptionMismatchException>(() => store.TryGetCloudSaveBinary<SaveData>(out _)));
            Assert.That(protector.DecryptionCount, Is.EqualTo(decryptions));
        }

        [Test]
        public void EncryptedMetadataOnlyNeedsTheHeaderPrefix()
        {
            var protector = new TestProtector();
            var format = new SaveFileFormat(_serializer, 1, protector, false, true);
            var now = DateTime.UtcNow;
            var bytes = format.Encode(format.PrepareSnapshot(new SaveData { Level = 9 }), 12);

            using var prefix = new MemoryStream(bytes, 0, EncryptedBodyOffset(bytes), writable: false);
            var metadata = format.ReadMetadata(prefix);

            Assert.That(metadata.Count, Is.EqualTo(12));
            Assert.That(metadata.SavedUtc.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(metadata.SavedUtc, Is.InRange(now, DateTime.UtcNow));
            Assert.That(prefix.Position, Is.EqualTo(prefix.Length));
            Assert.That(protector.DecryptionCount, Is.EqualTo(1));
            Assert.That(_serializer.DeserializationCount, Is.Zero);
        }

        [Test]
        public void LoadRejectsAnAuthenticHeaderFromADifferentSave()
        {
            var protector = new TestProtector();
            var format = new SaveFileFormat(_serializer, 1, protector, false, true);
            var first = format.Encode(format.PrepareSnapshot(new SaveData { Level = 7 }), 1);
            var second = format.Encode(format.PrepareSnapshot(new SaveData { Level = 9 }), 2);
            var swapped = first.Take(EncryptedBodyOffset(first))
                .Concat(second.Skip(EncryptedBodyOffset(second))).ToArray();

            using var stream = new MemoryStream(swapped);
            Assert.That(format.ReadMetadata(stream).Count, Is.EqualTo(1));
            stream.Position = 0;
            var error = Assert.Throws<InvalidDataException>(() => format.Read<SaveData>(stream));
            Assert.That(error.Message, Does.Contain("different save IDs"));
            Assert.That(_serializer.DeserializationCount, Is.Zero);
        }

        [Test]
        public void PublicMetadataQueryAuthenticatesOnlyTheEncryptedHeader()
        {
            var protector = new TestProtector();
            var store = new SaveStore(_directory, _serializer, 1, "metadata.dat", protector);
            Assert.That(store.TryGetSaveMetadata(out _, out _), Is.False);

            var earliest = DateTime.UtcNow;
            store.Save(new SaveData { Level = 9 });
            var bytes = File.ReadAllBytes(store.FilePath);
            var prefix = bytes.Take(EncryptedBodyOffset(bytes)).ToArray();
            File.WriteAllBytes(store.FilePath, prefix);

            Assert.That(store.TryGetSaveMetadata(out var count, out var savedUtc), Is.True);
            Assert.That(count, Is.EqualTo(1));
            Assert.That(savedUtc.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(savedUtc, Is.InRange(earliest, DateTime.UtcNow));
            Assert.That(protector.DecryptionCount, Is.EqualTo(1));
            Assert.That(_serializer.DeserializationCount, Is.Zero);

            prefix[^1] ^= 1;
            File.WriteAllBytes(store.FilePath, prefix);
            Assert.Throws<InvalidDataException>(() => store.TryGetSaveMetadata(out _, out _));
        }

        [TestCase(-1)]
        [TestCase(0)]
        [TestCase(4097)]
        public void InvalidEncryptedHeaderLengthIsRejectedBeforeDecryption(int length)
        {
            var protector = new TestProtector();
            var format = new SaveFileFormat(_serializer, 1, protector, false, true);
            var bytes = format.Encode(format.PrepareSnapshot(new SaveData { Level = 9 }), 1);
            using (var writer = new BinaryWriter(new MemoryStream(bytes)))
            {
                writer.BaseStream.Position = EncryptedHeaderLengthOffset;
                writer.Write(length);
            }

            AssertInvalidHeader(format, bytes);
            Assert.That(protector.DecryptionCount, Is.Zero);
        }

        [Test]
        public void TruncatedEncryptedHeaderIsRejectedBeforeDecryption()
        {
            var protector = new TestProtector();
            var format = new SaveFileFormat(_serializer, 1, protector, false, true);
            var bytes = format.Encode(format.PrepareSnapshot(new SaveData { Level = 9 }), 1);
            var truncated = bytes.Take(EncryptedBodyOffset(bytes) - 1).ToArray();

            AssertInvalidHeader(format, truncated);
            Assert.That(protector.DecryptionCount, Is.Zero);
        }

        [Test]
        public void AuthenticatedHeaderWithWrongPlaintextLengthIsRejected()
        {
            var protector = new TestProtector();
            var format = new SaveFileFormat(_serializer, 1, protector, false, true);
            var bytes = format.Encode(format.PrepareSnapshot(new SaveData { Level = 9 }), 1);
            var headerWithMissingByte = protector.Encrypt(new byte[31]);
            using var envelope = new MemoryStream();
            using var writer = new BinaryWriter(envelope);
            writer.Write(bytes, 0, EncryptedHeaderLengthOffset);
            writer.Write(headerWithMissingByte.Length);
            writer.Write(headerWithMissingByte);

            AssertInvalidHeader(format, envelope.ToArray());
            Assert.That(protector.DecryptionCount, Is.EqualTo(2));
        }

        [Test]
        public void MissingEncryptedBodyIsRejectedWithoutDecryptingIt()
        {
            var protector = new TestProtector();
            var format = new SaveFileFormat(_serializer, 1, protector, false, true);
            var bytes = format.Encode(format.PrepareSnapshot(new SaveData { Level = 9 }), 1);

            using var prefix = new MemoryStream(bytes, 0, EncryptedBodyOffset(bytes), writable: false);
            Assert.Throws<InvalidDataException>(() => format.Read<SaveData>(prefix));
            Assert.That(protector.DecryptionCount, Is.EqualTo(1));
            Assert.That(_serializer.DeserializationCount, Is.Zero);
        }

        static void AssertInvalidHeader(SaveFileFormat format, byte[] bytes)
        {
            using var stream = new MemoryStream(bytes);
            Assert.Throws<InvalidDataException>(() => format.ReadMetadata(stream));
            stream.Position = 0;
            Assert.Throws<InvalidDataException>(() => format.Read<SaveData>(stream));
        }

        static int EncryptedBodyOffset(byte[] bytes)
            => EncryptedHeaderLengthOffset + sizeof(int) + BitConverter.ToInt32(bytes, EncryptedHeaderLengthOffset);

        [TestCase(false)]
        [TestCase(true)]
        public void BackupRecoveryUsesTheSelectedHeadersCountAndTime(bool encrypted)
        {
            var protector = encrypted ? new TestProtector() : null;
            var store = new SaveStore(_directory, _serializer, 1, "save.dat", protector);
            store.Save(new SaveData { Level = 4 });
            var original = Metadata(store.FilePath, protector);
            store.Save(new SaveData { Level = 5 });
            var damaged = File.ReadAllBytes(store.FilePath);
            damaged[damaged.Length - 1] ^= 1;
            File.WriteAllBytes(store.FilePath, damaged);
            var reopened = new SaveStore(_directory, _serializer, 1, "save.dat", protector);
            AssertLoad(reopened, 4, recovered: true);
            Assert.That(reopened.TryGetSaveMetadata(out var recoveredCount, out var recoveredUtc), Is.True);
            Assert.That((recoveredCount, recoveredUtc), Is.EqualTo(original));
            Assert.That(Metadata(store.BackupFilePath, protector), Is.EqualTo(original));
            var now = DateTime.UtcNow;
            store.Save(new SaveData { Level = 6 });
            AssertMetadata(store.FilePath, original.Count + 1, now, protector);
            Assert.That(reopened.TryGetSaveMetadata(out var currentCount, out var currentUtc), Is.True);
            Assert.That(currentCount, Is.EqualTo(original.Count + 1));
            Assert.That(currentUtc, Is.InRange(now, DateTime.UtcNow));
            Assert.That(Metadata(store.BackupFilePath, protector), Is.EqualTo(original));
        }

        [Test]
        public void RecoveryDirectoryWriteContinuesTheCountOfThePrimaryBackupActuallyLoaded()
        {
            Save(1);
            Save(2);
            Save(3);
            var backup = Metadata(_store.BackupFilePath);
            var recoveryDirectory = Path.Combine(_directory, SaveStore.RecoveryDirectoryName);
            Directory.CreateDirectory(recoveryDirectory);
            var recovery = Path.Combine(recoveryDirectory, "save.dat");
            File.WriteAllBytes(recovery, new byte[] { 0 });
            File.WriteAllBytes(Path.Combine(_directory, "save.dat"), new byte[] { 0 });
            AssertLoad(_store, 2, recovered: true);
            var now = DateTime.UtcNow;
            Save(4);
            AssertMetadata(recovery, backup.Count + 1, now);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RestoringANewerSnapshotContinuesItsCount(bool encrypted)
        {
            var protector = encrypted ? new TestProtector() : null;
            var store = new SaveStore(_directory, _serializer, 1, "save.dat", protector);
            store.Save(new SaveData { Level = 1 });
            var old = File.ReadAllBytes(store.FilePath);
            store.SaveWithNamedSnapshot(new SaveData { Level = 2 }, "newer");
            var snapshot = new NamedSaveSnapshots(store.FilePath).List().Single();
            File.WriteAllBytes(store.FilePath, old);
            var (_, fingerprint) = store.ReadForEditor<SaveData>();
            var now = DateTime.UtcNow;
            store.RestoreSnapshotForEditor<SaveData>(NamedSaveSnapshots.Read(snapshot), fingerprint);
            AssertMetadata(store.FilePath, 3, now, protector);
            AssertLoad(store, 2, recovered: false);
            Assert.That(File.ReadAllBytes(store.FilePath + ".before-restore.bak"), Is.EqualTo(old));
        }

        [Test]
        public void PostSaveVerificationKeepsTheLastVerifiedPredecessor()
        {
            var store = CreateVerifyingStore();
            store.Save(new SaveData { Level = 1 });
            AssertVerified(store);
            store.Save(new SaveData { Level = 2 });
            AssertVerified(store);
            store.Save(new SaveData { Level = 3 });
            AssertVerified(store);

            Assert.That(Directory.GetFiles(_directory, "*.saven.backup.*"), Has.Length.EqualTo(1));
            File.WriteAllBytes(store.FilePath, new byte[] { 0 });
            AssertLoad(CreateVerifyingStore(), 2, recovered: true);
        }

        [Test]
        public void VerificationDoesNotDeserializeOrDecryptAndRapidSavesConverge()
        {
            var protector = new TestProtector();
            var store = CreateVerifyingStore(protector);
            store.Save(new SaveData { Level = 1 });
            AssertVerified(store);
            for (var level = 2; level <= 12; level++)
                store.Save(new SaveData { Level = level });

            AssertVerified(store);
            Assert.That(Directory.GetFiles(_directory, "*.saven.backup.*"), Has.Length.EqualTo(1));
            Assert.That(_serializer.DeserializationCount, Is.Zero);
            Assert.That(protector.DecryptionCount, Is.Zero);
            AssertLoad(store, 12, recovered: false);
        }

        [Test]
        public async Task FailedPostSaveVerificationLogsAndReturnsFalse()
        {
            Save(7);
            var path = _store.FilePath;
            var backups = new SaveBackupFiles(_directory, Path.GetFileName(path), _store.BackupFilePath);
            LogAssert.Expect(LogType.Warning, new Regex(@"(?i)verification.*checksum"));
            try
            {
                lock (SaveFileStorage.SyncRoot)
                    SaveVerification.Start(path, new byte[32], backups, previous: null);

                Assert.That(await _store.LatestVerification, Is.False);
                AssertLoad(_store, 7, recovered: false);
            }
            finally
            {
                lock (SaveFileStorage.SyncRoot)
                    SaveVerification.Cancel(path);
            }
        }

        [Test]
        public void LoadTriesInterruptedBackupCandidatesNewestFirst()
        {
            Save(1);
            var prefix = _store.FilePath + ".saven.backup.";
            File.Move(_store.FilePath, prefix + "0000000000000000001.verified");
            Save(2);
            File.Move(_store.FilePath, prefix + "0000000000000000002");
            File.WriteAllBytes(prefix + "0000000000000000003", new byte[] { 0 });
            File.WriteAllBytes(_store.FilePath, new byte[] { 0 });

            var reopened = CreateVerifyingStore();
            AssertLoad(reopened, 2, recovered: true);
            reopened.Delete();
            Assert.That(Directory.GetFiles(_directory), Is.Empty);
        }

        SaveStore CreateVerifyingStore(ISaveProtector protector = null) =>
            new(_directory, _serializer, 1, "save.dat", protector, editorJson: false, verifyAfterSave: true);

        static void AssertVerified(SaveStore store)
        {
            var result = store.LatestVerification;
            Assert.That(result, Is.Not.Null);
            Assert.That(result.Wait(TimeSpan.FromSeconds(5)), Is.True);
            Assert.That(result.Result, Is.True);
        }

        [Test]
        public void MissingSaveReturnsFalse()
        {
            Assert.That(_store.HasSaveFile(), Is.False);
#pragma warning disable CS0618 // Verify compatibility with the deprecated API.
            Assert.That(_store.HasSave(), Is.EqualTo(_store.HasSaveFile()));
#pragma warning restore CS0618
            Assert.That(_store.TryLoad<SaveData>(out var data, out var recovered), Is.False);
            Assert.That(data, Is.Null);
            Assert.That(recovered, Is.False);
        }

        [TestCase("", true)]
        [TestCase(".bak", true)]
        [TestCase(".saven.backup.0000000000000000001", true)]
        [TestCase(".saven.tmp", false)]
        public void HasSaveFileChecksFilePresenceWithoutReadingContents(string suffix, bool expected)
        {
            Directory.CreateDirectory(_directory);
            File.WriteAllBytes(_store.FilePath + suffix, new byte[] { 0 });

            Assert.That(_store.HasSaveFile(), Is.EqualTo(expected));
#pragma warning disable CS0618 // Verify compatibility with the deprecated API.
            Assert.That(_store.HasSave(), Is.EqualTo(_store.HasSaveFile()));
#pragma warning restore CS0618
        }

        [Test]
        public void SavePersistsAndKeepsOnlyPreviousGeneration()
        {
            Save(1);
            Assert.That(File.Exists(Path.Combine(_directory, "save.dat.bak")), Is.False);
            Save(2);
            Save(3);
            Assert.That(_serializer.DeserializationCount, Is.Zero);

            var reopened = new SaveStore(_directory, _serializer);
            AssertLoad(reopened, 3, recovered: false);
            Assert.That(Directory.GetFiles(_directory, "*.bak"), Has.Length.EqualTo(1));
            Assert.That(Directory.GetFiles(_directory, "*.tmp"), Is.Empty);
            File.Delete(Path.Combine(_directory, "save.dat"));
            AssertLoad(reopened, 2, recovered: true);
        }

        [Test]
        public void CorruptionRecoversBackupAndNextSavePreservesIt()
        {
            Save(1);
            Save(2);
            var path = Path.Combine(_directory, "save.dat");
            var bytes = File.ReadAllBytes(path);
            bytes[bytes.Length - 1] ^= 1;
            File.WriteAllBytes(path, bytes);

            var reopened = new SaveStore(_directory, _serializer);
            AssertLoad(reopened, 1, recovered: true);
            var backup = File.ReadAllBytes(_store.BackupFilePath);

            _serializer.FailOnWrite = true;
            Assert.Throws<InvalidOperationException>(() => Save(3));
            _serializer.FailOnWrite = false;
            Assert.That(File.ReadAllBytes(_store.BackupFilePath), Is.EqualTo(backup));

            Save(3);
            Assert.That(File.ReadAllBytes(_store.BackupFilePath), Is.EqualTo(backup));
            AssertLoad(_store, 3, recovered: false);
            File.Delete(path);
            AssertLoad(_store, 1, recovered: true);
        }

        [Test]
        public void FailedSerializationLeavesPreviousFilesUntouched()
        {
            Save(1);
            Save(2);
            var primary = Path.Combine(_directory, "save.dat");
            var backup = primary + ".bak";
            var originalPrimary = File.ReadAllBytes(primary);
            var originalBackup = File.ReadAllBytes(backup);
            _serializer.FailOnWrite = true;

            Assert.Throws<InvalidOperationException>(() => Save(3));
            Assert.That(File.ReadAllBytes(primary), Is.EqualTo(originalPrimary));
            Assert.That(File.ReadAllBytes(backup), Is.EqualTo(originalBackup));
            Assert.That(Directory.GetFiles(_directory, "*.tmp"), Is.Empty);
        }

        [Test]
        public void FailedReplacementAndAlternateSaveLeavePrimaryAndCleanStagedFile()
        {
            Save(1);
            Directory.CreateDirectory(_store.BackupFilePath);
            Directory.CreateDirectory(Path.Combine(_directory, "save.dat.saven.backup.0000000000000000001"));
            var alternateTemporary = Path.Combine(_directory, "Recovery", "save.dat.saven.tmp");
            Directory.CreateDirectory(Path.GetDirectoryName(alternateTemporary));
            File.WriteAllText(alternateTemporary, "read-only");
            try
            {
                File.SetAttributes(alternateTemporary, File.GetAttributes(alternateTemporary) | FileAttributes.ReadOnly);
                Assert.That(() => Save(2), Throws.Exception);
                AssertLoad(_store, 1, recovered: false);
                Assert.That(Directory.GetFiles(_directory, "*.tmp"), Is.Empty);
                Assert.That(File.ReadAllText(alternateTemporary), Is.EqualTo("read-only"));
            }
            finally
            {
                File.SetAttributes(alternateTemporary, File.GetAttributes(alternateTemporary) & ~FileAttributes.ReadOnly);
            }
        }

        [TestCase("")]
        [TestCase(".bak")]
        public async Task ImporterIsSkippedWhenSavenCanLoadAnExistingSave(string suffix)
        {
            var destination = new SaveStore(_directory, new JsonSavenSerializer());
            destination.Save(new ProgressV2 { Coins = 9 });
            if (suffix.Length != 0)
                File.Move(destination.FilePath, destination.FilePath + suffix);
            var importer = new ProgressImporter(() => throw new AssertionException("Importer must not run."));
            var configuration = new SavenConfiguration();
            configuration.Register<ProgressV2>("save.dat").WithImporter(importer);

            var service = await SavenInitializer.InitializeAsync(configuration, (_, _) => destination);

            Assert.That(service.Get<ProgressV2>().Coins, Is.EqualTo(9));
        }

        [Test]
        public async Task MissingImportFallsBackToDefaultsWithoutSaving()
        {
            var destination = new SaveStore(_directory, new JsonSavenSerializer());
            var importer = new ProgressImporter(() => Task.FromResult<ProgressV2>(null));
            var configuration = new SavenConfiguration();
            configuration.Register("save.dat", () => new ProgressV2 { Coins = 3 }).WithImporter(importer);

            var service = await SavenInitializer.InitializeAsync(configuration, (_, _) => destination);

            Assert.That(service.Get<ProgressV2>().Coins, Is.EqualTo(3));
            Assert.That(service.GetState<ProgressV2>().LoadStatus, Is.EqualTo(SavenLoadStatus.NoSave));
            Assert.That(destination.HasSaveFile(), Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task SynchronousInitializationRejectsAsyncImporterBeforeOpeningAnyStore(bool hasSave)
        {
            var destination = new SaveStore(_directory, new JsonSavenSerializer());
            if (hasSave)
                destination.Save(new ProgressV2 { Coins = 9 });

            var importCalls = 0;
            var configuration = new SavenConfiguration();
            configuration.Register<ProgressV1>("first.dat");
            configuration.Register<ProgressV2>("save.dat").WithImporter(new ProgressImporter(() =>
            {
                importCalls++;
                return Task.FromResult(new ProgressV2 { Coins = 42 });
            }));
            var openedStores = 0;
            var initializer = new SavenInitializer(configuration, (file, version) =>
            {
                openedStores++;
                return new SaveStore(_directory, new JsonSavenSerializer(), version, file);
            });

            var error = Assert.Throws<InvalidOperationException>(() => initializer.Initialize());
            Assert.That(error.Message, Does.Contain("ISavenImporter<T>").And.Contain("InitializeAsync()"));
            Assert.That(openedStores, Is.Zero);
            Assert.That(importCalls, Is.Zero);
            Assert.That(destination.HasSaveFile(), Is.EqualTo(hasSave));

            var service = await initializer.InitializeAsync();
            Assert.That(service.HasPendingLoadRecovery, Is.False);
            Assert.That(service.GetState<ProgressV2>().LoadStatus,
                Is.EqualTo(hasSave ? SavenLoadStatus.Loaded : SavenLoadStatus.Imported));
            Assert.That(service.Get<ProgressV2>().Coins, Is.EqualTo(hasSave ? 9 : 42));
            Assert.That(importCalls, Is.EqualTo(hasSave ? 0 : 1));
            Assert.Throws<InvalidOperationException>(() => service.Initialize());
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task ImportDoesNotReplaceSaveCreatedWhileItWasWaiting(bool importerFails)
        {
            var destination = new SaveStore(_directory, new JsonSavenSerializer());
            var response = new TaskCompletionSource<ProgressV2>(TaskCreationOptions.RunContinuationsAsynchronously);
            var requested = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var configuration = new SavenConfiguration();
            configuration.Register<ProgressV2>("save.dat").WithImporter(new ProgressImporter(() =>
            {
                requested.TrySetResult(true);
                return response.Task;
            }));

            var initialization = SavenInitializer.InitializeAsync(configuration, (_, _) => destination);
            await requested.Task;
            Assert.That(initialization.IsCompleted, Is.False);
            destination.Save(new ProgressV2 { Coins = 9 });
            if (importerFails)
                response.SetException(new IOException("Legacy source is offline."));
            else
                response.SetResult(new ProgressV2 { Coins = 42 });
            var service = await initialization;

            Assert.That(service.Get<ProgressV2>().Coins, Is.EqualTo(9));
            Assert.That(service.GetState<ProgressV2>().LoadStatus, Is.EqualTo(SavenLoadStatus.Loaded));
            Assert.That(destination.TryLoad<ProgressV2>(out var saved, out _), Is.True);
            Assert.That(saved.Coins, Is.EqualTo(9));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task ImportRecoversAnOrphanedTemporarySaveFirst(bool recoveryDirectory)
        {
            var serializer = new JsonSavenSerializer();
            var destination = new SaveStore(_directory, serializer);
            var stagedStore = recoveryDirectory
                ? new SaveStore(Path.Combine(_directory, SaveStore.RecoveryDirectoryName), serializer)
                : destination;
            stagedStore.Save(new ProgressV2 { Coins = 9 });
            File.Move(stagedStore.FilePath, stagedStore.TemporaryFilePath);
            var configuration = new SavenConfiguration();
            configuration.Register<ProgressV2>("save.dat")
                .WithImporter(new ProgressImporter(() => throw new AssertionException("Importer must not run.")));

            var service = await SavenInitializer.InitializeAsync(configuration, (_, _) => destination);

            Assert.That(service.Get<ProgressV2>().Coins, Is.EqualTo(9));
            Assert.That(service.GetState<ProgressV2>().LoadStatus, Is.EqualTo(SavenLoadStatus.RecoveredFromTemporary));
            Assert.That(File.Exists(destination.FilePath), Is.True);
            Assert.That(File.Exists(destination.TemporaryFilePath), Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task SynchronousStartOverUsesRecoveryWithoutReplacingUnarchivedData(bool blockRecovery)
        {
            Directory.CreateDirectory(_directory);
            var primary = _store.FilePath;
            var original = new byte[] { 1, 2, 3 };
            File.WriteAllBytes(primary, original);
            File.WriteAllText(Path.Combine(_directory, "CorruptSaves"), "archive blocked");
            var recovery = Path.Combine(_directory, "Recovery");
            if (blockRecovery)
                File.WriteAllText(recovery, "recovery blocked");

            var service = new SavenService();
            service.Register(_store, () => new SaveData { Level = 5 });
            LogAssert.Expect(LogType.Error, new Regex("Starting over automatically"));
            service.Initialize();
            Assert.That(service.HasPendingLoadRecovery, Is.False);
            Assert.That(service.Get<SaveData>().Level, Is.EqualTo(5));
            Assert.That(service.HasPendingStorageSave(), Is.EqualTo(blockRecovery));
            if (blockRecovery)
            {
                Assert.That(File.ReadAllBytes(primary), Is.EqualTo(original));
                File.Delete(recovery);
                await service.RetryPendingStorageSavesAsync();
            }

            Assert.That(service.HasPendingStorageSave(), Is.False);
            Assert.That(_store.FilePath, Is.EqualTo(Path.Combine(recovery, "save.dat")));
            Assert.That(_store.TryLoad<SaveData>(out var data, out _), Is.True);
            Assert.That(data.Level, Is.EqualTo(5));
            service.Get<SaveData>().Level = 9;
            await service.SaveAsync<SaveData>();
            var reopened = new SaveStore(_directory, _serializer);
            Assert.That(reopened.TryLoad<SaveData>(out data, out _), Is.True);
            Assert.That(data.Level, Is.EqualTo(9));
            Assert.That(File.ReadAllBytes(primary), Is.EqualTo(original));
        }

        [Test]
        public async Task InvalidPrimaryDataIsKeptAndDoesNotInvokeImporter()
        {
            var destination = new SaveStore(_directory, new JsonSavenSerializer());
            Directory.CreateDirectory(_directory);
            var original = new byte[] { 1, 2, 3, 4 };
            File.WriteAllBytes(destination.FilePath, original);
            var configuration = new SavenConfiguration();
            configuration.Register<ProgressV2>("save.dat")
                .WithImporter(new ProgressImporter(() => throw new AssertionException("Importer must not run.")));

            var service = await SavenInitializer.InitializeAsync(configuration, (_, _) => destination);
            Assert.That(service.GetState<ProgressV2>().PendingLoadError, Is.InstanceOf<InvalidDataException>());
            Assert.That(File.ReadAllBytes(destination.FilePath), Is.EqualTo(original));
        }

        [TestCase(0)]
        [TestCase(3)]
        public async Task IncompleteOrphanedTemporarySaveIsArchivedBeforeImport(int length)
        {
            var destination = new SaveStore(_directory, new JsonSavenSerializer());
            Directory.CreateDirectory(_directory);
            var original = new byte[length];
            File.WriteAllBytes(destination.TemporaryFilePath, original);
            var configuration = new SavenConfiguration();
            configuration.Register<ProgressV2>("save.dat")
                .WithImporter(new ProgressImporter(() => Task.FromResult(new ProgressV2 { Coins = 42 })));

            var service = await SavenInitializer.InitializeAsync(configuration, (_, _) => destination);

            Assert.That(service.GetState<ProgressV2>().LoadStatus, Is.EqualTo(SavenLoadStatus.Imported));
            Assert.That(destination.TryLoad<ProgressV2>(out var saved, out _), Is.True);
            Assert.That(saved.Coins, Is.EqualTo(42));
            Assert.That(File.Exists(destination.TemporaryFilePath), Is.False);
            var archived = Directory.GetFiles(Path.Combine(_directory, "CorruptSaves"), "save.dat.saven.tmp",
                SearchOption.AllDirectories);
            Assert.That(archived, Has.Length.EqualTo(1));
            Assert.That(File.ReadAllBytes(archived[0]), Is.EqualTo(original));
        }

        [Test]
        public async Task TemporarySaveCreatedWhileImportWaitsIsRecoveredWhenLegacyDataIsMissing()
        {
            var destination = new SaveStore(_directory, new JsonSavenSerializer());
            var response = new TaskCompletionSource<ProgressV2>(TaskCreationOptions.RunContinuationsAsynchronously);
            var requested = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var configuration = new SavenConfiguration();
            configuration.Register<ProgressV2>("save.dat").WithImporter(new ProgressImporter(() =>
            {
                requested.TrySetResult(true);
                return response.Task;
            }));

            var initialization = SavenInitializer.InitializeAsync(configuration, (_, _) => destination);
            await requested.Task;
            destination.Save(new ProgressV2 { Coins = 9 });
            File.Move(destination.FilePath, destination.TemporaryFilePath);
            response.SetResult(null);

            var service = await initialization;
            Assert.That(service.GetState<ProgressV2>().LoadStatus, Is.EqualTo(SavenLoadStatus.RecoveredFromTemporary));
            Assert.That(service.Get<ProgressV2>().Coins, Is.EqualTo(9));
        }

        [Test]
        public async Task StartOverArchivesInvalidDestinationDataWithoutImportingLegacyData()
        {
            var destination = new SaveStore(_directory, new JsonSavenSerializer());
            Directory.CreateDirectory(_directory);
            var original = new byte[] { 1, 2, 3, 4 };
            File.WriteAllBytes(destination.FilePath, original);
            File.WriteAllBytes(destination.TemporaryFilePath, original);
            var configuration = new SavenConfiguration();
            configuration.Register("save.dat", () => new ProgressV2 { Coins = 3 })
                .WithImporter(new ProgressImporter(() => throw new AssertionException("Importer must not run.")));
            var service = new SavenService();
            service.ApplyConfiguration(configuration, (_, _) => destination);

            await service.InitializeAsync(error =>
            {
                Assert.That(error, Is.InstanceOf<InvalidDataException>());
                return Task.FromResult(true);
            });

            Assert.That(service.GetState<ProgressV2>().LoadStatus, Is.EqualTo(SavenLoadStatus.DefaultedAfterInvalidData));
            Assert.That(destination.TryLoad<ProgressV2>(out var current, out _), Is.True);
            Assert.That(current.Coins, Is.EqualTo(3));
            Assert.That(File.Exists(destination.TemporaryFilePath), Is.False);
            var archived = Directory.GetFiles(Path.Combine(_directory, "CorruptSaves"), "save.dat.saven.tmp",
                SearchOption.AllDirectories);
            Assert.That(archived, Has.Length.EqualTo(1));
            Assert.That(File.ReadAllBytes(archived[0]), Is.EqualTo(original));
        }

        [Test]
        public void ImporterCannotBeAddedAfterTheConfigurationIsApplied()
        {
            var destination = new SaveStore(_directory, new JsonSavenSerializer());
            var configuration = new SavenConfiguration();
            var registration = configuration.Register<ProgressV2>("save.dat");
            SavenInitializer.Initialize(configuration, (_, _) => destination);

            Assert.Throws<InvalidOperationException>(() =>
                registration.WithImporter(new ProgressImporter(() => Task.FromResult<ProgressV2>(null))));
        }

        [Test]
        public async Task FailedImportWritePreservesLegacyFileAndCanBeRetried()
        {
            Directory.CreateDirectory(_directory);
            var legacyPath = Path.Combine(_directory, "legacy.txt");
            File.WriteAllText(legacyPath, "42");
            var destination = new SaveStore(_directory, new JsonSavenSerializer());
            var blockWrite = true;
            var configuration = new SavenConfiguration();
            configuration.Register<ProgressV2>("save.dat").WithImporter(new ProgressImporter(() =>
            {
                if (blockWrite)
                    Directory.CreateDirectory(destination.FilePath);
                return Task.FromResult(new ProgressV2 { Coins = int.Parse(File.ReadAllText(legacyPath)) });
            }));
            var initializer = new SavenInitializer(configuration, (_, _) => destination);

            var service = await initializer.InitializeAsync();
            Assert.That(service.GetState<ProgressV2>().PendingLoadError, Is.InstanceOf<IOException>());

            Assert.That(File.ReadAllText(legacyPath), Is.EqualTo("42"));
            Assert.That(File.Exists(destination.FilePath), Is.False);
            Assert.That(File.Exists(destination.TemporaryFilePath), Is.False);
            Directory.Delete(destination.FilePath);
            blockWrite = false;
            Assert.That(await service.RecoverLoadAsync<ProgressV2>(SavenLoadRecoveryAction.Retry), Is.True);
            Assert.That(service.GetState<ProgressV2>().LoadStatus, Is.EqualTo(SavenLoadStatus.Imported));
            Assert.That(destination.TryLoad<ProgressV2>(out var imported, out _), Is.True);
            Assert.That(imported.Coins, Is.EqualTo(42));
        }

        [Test]
        public async Task ImportRecoveryRetriesFromTheSourceAndLogsEachCause()
        {
            var destination = new SaveStore(_directory, new JsonSavenSerializer());
            var first = new IOException("Legacy storage is offline.");
            var second = new InvalidDataException("Legacy model is invalid.", new FormatException("Unexpected version."));
            var attempts = 0;
            var handled = new List<Exception>();
            var configuration = new SavenConfiguration();
            configuration.Register<ProgressV2>("save.dat").WithImporter(new ProgressImporter(() =>
            {
                attempts++;
                return attempts switch
                {
                    1 => Task.FromException<ProgressV2>(first),
                    2 => Task.FromException<ProgressV2>(second),
                    _ => Task.FromResult(new ProgressV2 { Coins = 42 })
                };
            }));
            var service = new SavenService();
            service.ApplyConfiguration(configuration, (_, _) => destination);
            var destinationName = Regex.Escape(Path.GetFileName(destination.FilePath));
            LogAssert.Expect(LogType.Warning, new Regex(
                $@"(?s){destinationName}.*{nameof(IOException)}.*{Regex.Escape(first.Message)}"));
            LogAssert.Expect(LogType.Warning, new Regex(
                $@"(?s){destinationName}.*{nameof(InvalidDataException)}.*{Regex.Escape(second.Message)}.*{nameof(FormatException)}.*{Regex.Escape(second.InnerException.Message)}"));

            await service.InitializeAsync(error =>
            {
                Assert.That(destination.HasSaveFile(), Is.False);
                handled.Add(error);
                return Task.FromResult(false);
            });

            Assert.That(handled, Is.EqualTo(new Exception[] { first, second }));
            Assert.That(attempts, Is.EqualTo(3));
            Assert.That(service.GetState<ProgressV2>().LoadStatus, Is.EqualTo(SavenLoadStatus.Imported));
            Assert.That(destination.TryLoad<ProgressV2>(out var saved, out _), Is.True);
            Assert.That(saved.Coins, Is.EqualTo(42));
        }

        [TestCase("success")]
        [TestCase("existing")]
        [TestCase("write failure")]
        public async Task ImportStartOverPreservesLegacyDataAndWaitsForTheSave(string outcome)
        {
            Directory.CreateDirectory(_directory);
            var legacyPath = Path.Combine(_directory, "legacy.txt");
            File.WriteAllText(legacyPath, "42");
            var destination = new SaveStore(_directory, new JsonSavenSerializer());
            var prompted = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
            var choice = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var failure = new IOException("Legacy storage is offline.");
            var configuration = new SavenConfiguration();
            configuration.Register("save.dat", () => new ProgressV2 { Coins = 3 })
                .WithImporter(new ProgressImporter(() => Task.FromException<ProgressV2>(failure)));
            var service = new SavenService();
            service.ApplyConfiguration(configuration, (_, _) => destination);

            var initialization = service.InitializeAsync(error =>
            {
                prompted.SetResult(error);
                return choice.Task;
            });

            Assert.That(await Task.WhenAny(prompted.Task, initialization), Is.SameAs(prompted.Task));
            Assert.That(await prompted.Task, Is.SameAs(failure));
            Assert.That(initialization.IsCompleted, Is.False);
            Assert.That(destination.HasSaveFile(), Is.False);
            if (outcome == "existing")
                destination.Save(new ProgressV2 { Coins = 9 });
            else if (outcome == "write failure")
                Directory.CreateDirectory(destination.FilePath);
            choice.SetResult(true);

            if (outcome == "write failure")
            {
                try
                {
                    await initialization;
                    Assert.Fail("The initial data should not be published when its save fails.");
                }
                catch (IOException)
                {
                    Assert.That(service.IsInitialized, Is.True);
                    Assert.That(service.HasPendingLoadRecovery, Is.True);
                    Assert.That(destination.HasSaveFile(), Is.False);
                }
            }
            else
            {
                await initialization;
                var existing = outcome == "existing";
                Assert.That(service.GetState<ProgressV2>().LoadStatus,
                    Is.EqualTo(existing ? SavenLoadStatus.Loaded : SavenLoadStatus.DefaultedAfterInvalidData));
                Assert.That(destination.TryLoad<ProgressV2>(out var saved, out _), Is.True);
                Assert.That(saved.Coins, Is.EqualTo(existing ? 9 : 3));
            }

            Assert.That(File.ReadAllText(legacyPath), Is.EqualTo("42"));
        }

        [Test]
        public async Task ImportWriteFailureCanBeRetriedThroughRecovery()
        {
            var destination = new SaveStore(_directory, new JsonSavenSerializer());
            var attempts = 0;
            var configuration = new SavenConfiguration();
            configuration.Register<ProgressV2>("save.dat").WithImporter(new ProgressImporter(() =>
            {
                if (++attempts == 1)
                    Directory.CreateDirectory(destination.FilePath);

                return Task.FromResult(new ProgressV2 { Coins = 42 });
            }));
            var service = new SavenService();
            service.ApplyConfiguration(configuration, (_, _) => destination);
            await service.InitializeAsync(error =>
            {
                Assert.That(error, Is.InstanceOf<IOException>());
                Assert.That(File.Exists(destination.TemporaryFilePath), Is.False);
                Directory.Delete(destination.FilePath);
                return Task.FromResult(false);
            });

            Assert.That(attempts, Is.EqualTo(2));
            Assert.That(destination.TryLoad<ProgressV2>(out var saved, out _), Is.True);
            Assert.That(saved.Coins, Is.EqualTo(42));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task SyncImporterPersistsBeforePublishingFromEitherInitializer(bool useAsync)
        {
            var store = new SaveStore(_directory, new JsonSavenSerializer());
            var configuration = new SavenConfiguration();
            configuration.Register<ProgressV2>("save.dat").WithImporter(new SyncProgressImporter());
            var initializer = new SavenInitializer(configuration, (_, _) => store);
            var service = useAsync ? await initializer.InitializeAsync() : initializer.Initialize();
            Assert.That(service.GetState<ProgressV2>().LoadStatus, Is.EqualTo(SavenLoadStatus.Imported));
            Assert.That(store.TryLoad<ProgressV2>(out var saved, out _), Is.True);
            Assert.That(saved.Coins, Is.EqualTo(42));
        }

        [Test]
        public void SynchronousFailedImportStartsOverWithoutChangingLegacyData()
        {
            Directory.CreateDirectory(_directory);
            var legacy = Path.Combine(_directory, "legacy.txt");
            File.WriteAllText(legacy, "original");
            var configuration = new SavenConfiguration();
            configuration.Register("save.dat", () => new ProgressV2 { Coins = 5 })
                .WithImporter(new FailedSyncImporter());
            var store = new SaveStore(_directory, new JsonSavenSerializer());
            LogAssert.Expect(LogType.Error, new Regex("Starting over automatically"));
            var service = SavenInitializer.Initialize(configuration, (_, _) => store);
            Assert.That(service.GetState<ProgressV2>().LoadStatus, Is.EqualTo(SavenLoadStatus.DefaultedAfterInvalidData));
            Assert.That(store.TryLoad<ProgressV2>(out var saved, out _), Is.True);
            Assert.That(saved.Coins, Is.EqualTo(5));
            Assert.That(File.ReadAllText(legacy), Is.EqualTo("original"));
        }

        sealed class FailedSyncImporter : ISavenImporter<ProgressV2>
        {
            public ProgressV2 TryImport() => throw new InvalidDataException("Legacy save is invalid.");
        }

        sealed class SyncProgressImporter : ISavenImporter<ProgressV2>
        {
            public ProgressV2 TryImport() => new() { Coins = 42 };
        }

        sealed class ProgressImporter : ISavenAsyncImporter<ProgressV2>
        {
            readonly Func<Task<ProgressV2>> _load;

            public ProgressImporter(Func<Task<ProgressV2>> load) => _load = load;

            public Task<ProgressV2> TryImportAsync() => _load();
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        public async Task RegisteredSchemaMigrationReadsOldModelAndWritesCurrentSchema(bool editorJson, bool encrypted)
        {
            var serializer = new JsonSavenSerializer();
            var protector = encrypted ? new TestProtector() : null;
            SaveStore CreateStore(string name, int version) =>
                new(_directory, serializer, version, name, protector, editorJson);
            var old = CreateStore("progress.dat", 1);
            old.Save(new ProgressV1 { Gold = 42 });
            var original = File.ReadAllBytes(old.FilePath);
            var configuration = new SavenConfiguration();
            configuration.Register<ProgressV2>("progress.dat", schemaVersion: 2);
            configuration.RegisterMigration<ProgressV1, ProgressV2>(data => new ProgressV2 { Coins = data.Gold });

            var reportedCurrentModel = false;
            void ObserveSave(SaveStoreEditor.EditorSaveObservation observation)
            {
                if (observation.Path == old.FilePath && observation.ModelType == typeof(ProgressV2))
                    reportedCurrentModel = true;
            }

            SavenService service;
            SaveStoreEditor.EditorSaveObserved += ObserveSave;
            try
            {
                service = await SavenInitializer.InitializeAsync(configuration, CreateStore);
                Assert.That(reportedCurrentModel, Is.False);
            }
            finally
            {
                SaveStoreEditor.EditorSaveObserved -= ObserveSave;
            }

            Assert.That(service.Get<ProgressV2>().Coins, Is.EqualTo(42));
            Assert.That(File.ReadAllBytes(old.FilePath), Is.EqualTo(original));

            service.Get<ProgressV2>().Coins = 55;
            await service.SaveAsync<ProgressV2>();
            var current = CreateStore("progress.dat", 2);
            Assert.That(current.TryLoad<ProgressV2>(out var data, out _), Is.True);
            Assert.That(data.Coins, Is.EqualTo(55));
            Assert.That(File.ReadAllBytes(current.BackupFilePath), Is.EqualTo(original));

            File.WriteAllBytes(current.FilePath, new byte[] { 0 });
            var recovered = await SavenInitializer.InitializeAsync(configuration, CreateStore);
            Assert.That(recovered.GetState<ProgressV2>().LoadStatus, Is.EqualTo(SavenLoadStatus.RecoveredFromBackup));
            Assert.That(recovered.Get<ProgressV2>().Coins, Is.EqualTo(42));
        }

        [Test]
        public void SynchronousFailedMigrationArchivesBothFilesBeforeStartingOver()
        {
            var serializer = new JsonSavenSerializer();
            var old = new SaveStore(_directory, serializer);
            old.Save(new ProgressV1 { Gold = 7 });
            old.Save(new ProgressV1 { Gold = 42 });
            var original = File.ReadAllBytes(old.FilePath);
            var backup = File.ReadAllBytes(old.BackupFilePath);
            var configuration = new SavenConfiguration();
            configuration.Register<ProgressV2>("save.dat", schemaVersion: 2);
            configuration.RegisterMigration<ProgressV1, ProgressV2>(_ => throw new InvalidOperationException());
            var current = new SaveStore(_directory, serializer, schemaVersion: 2);
            LogAssert.Expect(LogType.Error, new Regex("Starting over automatically"));
            var service = SavenInitializer.Initialize(configuration, (_, _) => current);

            var archive = Directory.GetDirectories(Path.Combine(_directory, "CorruptSaves")).Single();
            Assert.That(File.ReadAllBytes(Path.Combine(archive, Path.GetFileName(old.FilePath))), Is.EqualTo(original));
            Assert.That(File.ReadAllBytes(Path.Combine(archive, Path.GetFileName(old.BackupFilePath))), Is.EqualTo(backup));
            Assert.That(service.HasPendingLoadRecovery, Is.False);
            Assert.That(current.TryLoad<ProgressV2>(out var saved, out _), Is.True);
            Assert.That(saved.Coins, Is.Zero);
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task FailedSchemaMigrationPreservesFilesAndCanBeRetried(bool returnsNull)
        {
            var serializer = new JsonSavenSerializer();
            var old = new SaveStore(_directory, serializer, schemaVersion: 1);
            old.Save(new ProgressV1 { Gold = 7 });
            old.Save(new ProgressV1 { Gold = 42 });
            var original = File.ReadAllBytes(old.FilePath);
            var backup = File.ReadAllBytes(old.BackupFilePath);

            var current = new SaveStore(_directory, serializer, schemaVersion: 2);
            var canMigrate = false;
            var configuration = new SavenConfiguration();
            configuration.Register<ProgressV2>("save.dat", schemaVersion: 2);
            configuration.RegisterMigration<ProgressV1, ProgressV2>(data =>
            {
                if (canMigrate)
                    return new ProgressV2 { Coins = data.Gold };
                if (returnsNull)
                    return null;
                throw new InvalidOperationException("Test migration failed.");
            });
            var service = new SavenService();
            service.ApplyConfiguration(configuration, (_, _) => current);

            await service.InitializeAsync();
            var error = service.GetState<ProgressV2>().PendingLoadError;
            Assert.That(error, Is.TypeOf<SaveFileFormat.SchemaMigrationException>());
            Assert.That(error.InnerException, Is.TypeOf(returnsNull ? typeof(InvalidDataException) : typeof(InvalidOperationException)));
            Assert.That(service.IsInitialized, Is.True);
            Assert.Throws<SaveFileFormat.SchemaMigrationException>(() => current.Save(new ProgressV2()));
            Assert.That(File.ReadAllBytes(current.FilePath), Is.EqualTo(original));
            Assert.That(File.ReadAllBytes(current.BackupFilePath), Is.EqualTo(backup));

            canMigrate = true;
            Assert.That(await service.RecoverLoadAsync<ProgressV2>(SavenLoadRecoveryAction.Retry), Is.True);
            Assert.That(service.Get<ProgressV2>().Coins, Is.EqualTo(42));
        }

        [TestCase(1, 42)]
        [TestCase(2, 15)]
        public void SchemaMigrationSelectsTheRegisteredSourceVersion(int savedVersion, int expectedCoins)
        {
            var serializer = new JsonSavenSerializer();
            SaveStore CreateStore(string name, int version) => new(_directory, serializer, version, name);
            var old = CreateStore("progress.dat", savedVersion);
            if (savedVersion == 1)
                old.Save(new ProgressV1 { Gold = 42 });
            else
                old.Save(new ProgressV2 { Coins = 5 });

            var configuration = new SavenConfiguration();
            configuration.Register<ProgressV2>("progress.dat", schemaVersion: 3);
            configuration.RegisterMigration<ProgressV1, ProgressV2>(
                data => new ProgressV2 { Coins = data.Gold }, fromSchemaVersion: 1);
            configuration.RegisterMigration<ProgressV2, ProgressV2>(data => new ProgressV2 { Coins = data.Coins + 10 });

            var service = SavenInitializer.Initialize(configuration, CreateStore);
            Assert.That(service.Get<ProgressV2>().Coins, Is.EqualTo(expectedCoins));
        }

        [Test]
        public void SchemaMigrationRegistrationRequiresAKnownModelAndAnOlderUniqueVersion()
        {
            var configuration = new SavenConfiguration();
            ProgressV2 Migrate(ProgressV1 data) => new() { Coins = data.Gold };

            Assert.Throws<InvalidOperationException>(() =>
                configuration.RegisterMigration<ProgressV1, ProgressV2>(Migrate));

            configuration.Register<ProgressV2>("progress.dat", schemaVersion: 3);
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                configuration.RegisterMigration<ProgressV1, ProgressV2>(Migrate, fromSchemaVersion: 3));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                configuration.RegisterMigration<ProgressV1, ProgressV2>(Migrate, fromSchemaVersion: 0));

            configuration.RegisterMigration<ProgressV1, ProgressV2>(Migrate);
            Assert.Throws<InvalidOperationException>(() =>
                configuration.RegisterMigration<ProgressV1, ProgressV2>(Migrate, fromSchemaVersion: 2));
        }

        [Test]
        public void RegisteredSchemaMigrationRequiresTheOriginalSerializer()
        {
            Save(42);
            var current = new SaveStore(_directory, new JsonSavenSerializer(), schemaVersion: 2);
            var migrationCalled = false;
            current.RegisterMigration<SaveData, ProgressV2>(1, data =>
            {
                migrationCalled = true;
                return new ProgressV2 { Coins = data.Level };
            });

            Assert.Throws<NotSupportedException>(() => current.TryLoad<ProgressV2>(out _, out _));
            Assert.That(migrationCalled, Is.False);
        }

        [Serializable]
        sealed class ProgressV1
        {
            public int Gold;
        }

        [Serializable]
        sealed class ProgressV2
        {
            public int Coins;
        }

        [Test]
        public void IncompatibleSchemaBlocksWritesAndBackupFallback()
        {
            var newer = new SaveStore(_directory, _serializer, schemaVersion: 2);
            newer.Save(new SaveData { Level = 2 });
            Save(1);
            var primary = File.ReadAllBytes(newer.FilePath);
            var backup = File.ReadAllBytes(newer.BackupFilePath);

            Assert.Throws<NotSupportedException>(() => newer.TryLoad<SaveData>(out _, out _));
            Assert.Throws<NotSupportedException>(() => newer.Save(new SaveData { Level = 3 }));
            Assert.That(File.ReadAllBytes(newer.FilePath), Is.EqualTo(primary));
            Assert.That(File.ReadAllBytes(newer.BackupFilePath), Is.EqualTo(backup));
        }

        [Test]
        public void ExplicitSaveReplacesCorruptPrimaryWithoutBackup()
        {
            Save(1);
            var path = Path.Combine(_directory, "save.dat");
            var bytes = new byte[] { 0, 1, 2 };
            File.WriteAllBytes(path, bytes);

            Assert.Throws<InvalidDataException>(() => _store.TryLoad<SaveData>(out _, out _));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));

            Save(2);

            AssertLoad(_store, 2, recovered: false);
            Assert.That(File.ReadAllBytes(_store.BackupFilePath), Is.EqualTo(bytes));
        }

        [Test]
        public void AccessDeniedUsesRecoveryFileAfterRestart()
        {
            Save(3);
            var originalPath = _store.FilePath;
            var temporaryPath = _store.TemporaryFilePath;
            try
            {
                File.WriteAllText(temporaryPath, "read-only");
                File.SetAttributes(temporaryPath, File.GetAttributes(temporaryPath) | FileAttributes.ReadOnly);
                Save(7);

                var recoveryPath = Path.Combine(_directory, "Recovery", Path.GetFileName(originalPath));
                Assert.That(_store.FilePath, Is.EqualTo(recoveryPath));
                Assert.That(File.Exists(originalPath), Is.True);
                Assert.That(File.Exists(recoveryPath), Is.True);

                var reopened = new SaveStore(_directory, _serializer);
                AssertLoad(reopened, 7, recovered: false);
                reopened.Save(new SaveData { Level = 9 });
                Assert.That(reopened.FilePath, Is.EqualTo(recoveryPath));
                AssertLoad(new SaveStore(_directory, _serializer), 9, recovered: false);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                    File.SetAttributes(temporaryPath, File.GetAttributes(temporaryPath) & ~FileAttributes.ReadOnly);
            }
        }

        [Test]
        public void CorruptRecoveryWithoutAnOriginalStillReportsInvalidData()
        {
            var directory = Path.Combine(_directory, SaveStore.RecoveryDirectoryName);
            Directory.CreateDirectory(directory);
            File.WriteAllBytes(Path.Combine(directory, "save.dat"), new byte[] { 0 });

            Assert.Throws<InvalidDataException>(() => _store.TryLoad<SaveData>(out _, out _));
        }

        [Test]
        public void FailedReplacementMovesOriginalToARecoveryCandidateBeforePublishing()
        {
            Save(3);
            var originalPath = _store.FilePath;
            var original = File.ReadAllBytes(originalPath);
            Directory.CreateDirectory(_store.BackupFilePath);

            Save(7);

            Assert.That(_store.FilePath, Is.EqualTo(originalPath));
            AssertLoad(_store, 7, recovered: false);
            var archived = Directory.GetFiles(_directory, "*.saven.backup.*");
            Assert.That(archived, Has.Length.EqualTo(1));
            Assert.That(File.ReadAllBytes(archived[0]), Is.EqualTo(original));
        }

        [Test]
        public void DamagedPrimaryAndBackupRecoverEncryptedTemporarySave()
        {
            var store = new SaveStore(_directory, _serializer, 1, "save.dat", new TestProtector());
            store.Save(new SaveData { Level = 7 });
            var primary = store.FilePath;
            var temporary = primary + ".saven.tmp";
            var original = File.ReadAllBytes(primary);
            File.Move(primary, temporary);
            var corrupt = new byte[] { 0 };
            File.WriteAllBytes(primary, corrupt);
            File.WriteAllBytes(store.BackupFilePath, corrupt);

            var session = new SaveSession<SaveData>(store, () => new SaveData { Level = 8 });
            var (status, loaded) = session.Initialize();

            Assert.That(status, Is.EqualTo(SavenLoadStatus.RecoveredFromTemporary));
            Assert.That(loaded.Level, Is.EqualTo(7));
            Assert.That(File.ReadAllBytes(primary), Is.EqualTo(original));
            Assert.That(File.ReadAllBytes(store.BackupFilePath), Is.EqualTo(corrupt));
            Assert.That(File.Exists(temporary), Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MissingOrHealthyBackupDoesNotTriggerTemporaryRecovery(bool hasBackup)
        {
            if (hasBackup)
                Save(8);
            Save(7);
            var primary = _store.FilePath;
            var temporary = primary + ".saven.tmp";
            File.Move(primary, temporary);
            File.WriteAllBytes(primary, new byte[] { 0 });

            if (hasBackup)
                AssertLoad(_store, 8, recovered: true);
            else
                Assert.Throws<InvalidDataException>(() => _store.TryLoad<SaveData>(out _, out _));
            Assert.That(File.Exists(temporary), Is.True);
        }

        [Test]
        public void IncompatibleTemporarySavePreventsInitializationAndOverwrite()
        {
            var newer = new SaveStore(_directory, _serializer, schemaVersion: 2);
            newer.Save(new SaveData { Level = 8 });
            var temporary = _store.FilePath + ".saven.tmp";
            File.Move(_store.FilePath, temporary);
            var original = File.ReadAllBytes(temporary);
            File.WriteAllBytes(_store.FilePath, new byte[] { 0 });
            File.WriteAllBytes(_store.BackupFilePath, new byte[] { 0 });

            var session = new SaveSession<SaveData>(_store, () => new SaveData());
            Assert.Throws<NotSupportedException>(() => session.Initialize());
            Assert.Throws<NotSupportedException>(() => Save(9));
            Assert.That(File.ReadAllBytes(temporary), Is.EqualTo(original));
        }

        [Test]
        public void CorruptTemporarySaveDoesNotReplaceDamagedPrimaryOrBackup()
        {
            var files = new[] { _store.FilePath, _store.BackupFilePath, _store.FilePath + ".saven.tmp" };
            Directory.CreateDirectory(_directory);
            var corrupt = new byte[] { 0 };
            foreach (var file in files)
                File.WriteAllBytes(file, corrupt);

            Assert.Throws<InvalidDataException>(() => _store.TryLoad<SaveData>(out _, out _));
            foreach (var file in files)
                Assert.That(File.ReadAllBytes(file), Is.EqualTo(corrupt));
        }

        [Test]
        public void ProtectedPrimaryAndBackupRecoverPreviousSaveAfterTampering()
        {
            var protector = new TestProtector();
            var store = new SaveStore(_directory, _serializer, 1, "save.dat", protector);
            store.Save(new SaveData { Level = 7 });
            store.Save(new SaveData { Level = 11 });
            Assert.That(protector.DecryptionCount, Is.Zero);

            foreach (var path in new[] { store.FilePath, store.BackupFilePath })
                Assert.That(ReadFormatVersion(path), Is.EqualTo(5));

            var reopened = new SaveStore(_directory, _serializer, 1, "save.dat", protector);
            AssertLoad(reopened, 11, recovered: false);
            var bytes = File.ReadAllBytes(store.FilePath);
            bytes[bytes.Length - 1] ^= 1;
            File.WriteAllBytes(store.FilePath, bytes);

            AssertLoad(reopened, 7, recovered: true);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ReadsPreviousFormatAndWritesConfiguredFormat(bool encryptWrites)
        {
            var protector = new TestProtector();
            var previous = CreateSwitchableStore(protector, !encryptWrites);
            previous.Save(new SaveData { Level = 7 });

            var current = CreateSwitchableStore(protector, encryptWrites);
            AssertLoad(current, 7, recovered: false);
            current.Save(new SaveData { Level = 11 });
            Assert.That(ReadFormatVersion(current.FilePath), Is.EqualTo(encryptWrites ? 5 : 3));
            Assert.That(ReadFormatVersion(current.BackupFilePath), Is.EqualTo(encryptWrites ? 3 : 5));

            File.WriteAllBytes(current.FilePath, new byte[] { 0 });
            AssertLoad(current, 7, recovered: true);

            current.Save(new SaveData { Level = 13 });
            AssertLoad(current, 13, recovered: false);
            Assert.That(ReadFormatVersion(current.BackupFilePath), Is.EqualTo(encryptWrites ? 3 : 5));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MissingDeviceKeyReportsBackupRecoveryOrLoadFailure(bool hasPlainBackup)
        {
            var protector = new TestProtector();
            if (hasPlainBackup)
                Save(7);
            var store = CreateSwitchableStore(protector, encryptWrites: true);
            store.Save(new SaveData { Level = 11 });
            var original = File.ReadAllBytes(store.FilePath);

            protector.KeyMissing = true;
            LogAssert.Expect(LogType.Warning, new Regex(@"(?i)\bkey\b.*\bmissing\b"));
            var events = new List<SaveStoreEditor.EditorSaveActivity>();
            SaveData data;
            bool recovered;
            SaveStoreEditor.EditorActivityObserved += events.Add;
            try
            {
                Assert.That(store.TryLoad(out data, out recovered), Is.EqualTo(hasPlainBackup));
            }
            finally
            {
                SaveStoreEditor.EditorActivityObserved -= events.Add;
            }
            Assert.That(events.Single().LoadOutcome, Is.EqualTo(hasPlainBackup
                ? SaveStoreEditor.EditorLoadOutcome.RecoveredFromBackup
                : SaveStoreEditor.EditorLoadOutcome.MissingDeviceKey));
            Assert.That(recovered, Is.EqualTo(hasPlainBackup));
            Assert.That(store.HasSaveFile(), Is.True);
            if (hasPlainBackup)
                Assert.That(data.Level, Is.EqualTo(7));
            else
            {
                Assert.That(data, Is.Null);
            }
            Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(original));

            store.Save(new SaveData { Level = 13 });
            AssertLoad(store, 13, recovered: false);
        }

        SaveStore CreateSwitchableStore(ISaveProtector protector, bool encryptWrites)
            => new SaveStore(_directory, _serializer, 1, "save.dat", protector, editorJson: false,
                encryptWrites: encryptWrites);

        static int ReadFormatVersion(string path) => BitConverter.ToInt32(File.ReadAllBytes(path), 4);

        [Test]
        public void SaveWithoutPriorLoadRotatesExistingIncompatiblePrimary()
        {
            Save(7);
            var original = File.ReadAllBytes(_store.FilePath);
            var newer = new SaveStore(_directory, _serializer, schemaVersion: 2);

            newer.Save(new SaveData { Level = 11 });

            Assert.That(_serializer.DeserializationCount, Is.Zero);
            Assert.That(File.ReadAllBytes(newer.BackupFilePath), Is.EqualTo(original));
            AssertLoad(newer, 11, recovered: false);
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void SerializerMismatchReportsSpecificErrorAndPreventsInitialization(bool encrypted, bool backupOnly)
        {
            var protector = encrypted ? new TestProtector() : null;
            var originalStore = new SaveStore(_directory, _serializer, 1, "save.dat", protector);
            originalStore.Save(new SaveData { Level = 7 });
            if (backupOnly)
                File.Move(originalStore.FilePath, originalStore.BackupFilePath);

            var serializer = new TestSerializer { FormatId = "different-int" };
            var store = new SaveStore(_directory, serializer, 1, "save.dat", protector);
            var diagnostic = new Regex($@"(?i)serializer.*{Regex.Escape(_serializer.FormatId)}.*{Regex.Escape(serializer.FormatId)}");
            LogAssert.Expect(LogType.Warning, diagnostic);
            var error = Assert.Throws<NotSupportedException>(() => store.TryLoad<SaveData>(out _, out _));
            Assert.That(error.Message, Does.Match(diagnostic.ToString()));

            var session = new SaveSession<SaveData>(store, () => new SaveData { Level = 11 });
            LogAssert.Expect(LogType.Error, diagnostic);
            Assert.That(Assert.Throws<NotSupportedException>(() => session.Initialize()).Message, Does.Match(diagnostic.ToString()));
            Assert.That(serializer.DeserializationCount, Is.Zero);
            Assert.Throws<InvalidOperationException>(() => session.Save());
            AssertLoad(originalStore, 7, recovered: backupOnly);
        }

        [Test]
        public void UnexpectedReadFailurePreventsInitialization()
        {
            Save(7);
            var original = File.ReadAllBytes(_store.FilePath);
            _serializer.FailOnRead = true;
            var session = new SaveSession<SaveData>(_store, () => new SaveData { Level = 11 });

            LogAssert.Expect(LogType.Error, new Regex(nameof(FormatException)));
            Assert.Throws<FormatException>(() => session.Initialize());
            Assert.Throws<InvalidOperationException>(() => session.Save());
            Assert.That(File.ReadAllBytes(_store.FilePath), Is.EqualTo(original));
        }

        [Test]
        public void UnavailableKeyPreservesBothFiles()
        {
            var protector = new TestProtector();
            var store = new SaveStore(_directory, _serializer, 1, "save.dat", protector);
            store.Save(new SaveData { Level = 7 });
            store.Save(new SaveData { Level = 11 });
            var primary = File.ReadAllBytes(store.FilePath);
            var backup = File.ReadAllBytes(store.BackupFilePath);
            var encryptionAttempts = protector.EncryptionAttempts;
            protector.KeyAvailable = false;

            Assert.Throws<CryptographicException>(() => store.TryLoad<SaveData>(out _, out _));
            Assert.Throws<CryptographicException>(() => store.Save(new SaveData { Level = 13 }));
            Assert.That(protector.EncryptionAttempts, Is.EqualTo(encryptionAttempts));

            var reopened = new SaveStore(_directory, _serializer, 1, "save.dat", protector);
            Assert.Throws<CryptographicException>(() => reopened.Save(new SaveData { Level = 13 }));
            // The reopened writer needs the protected predecessor count before it can encrypt a new file.
            Assert.That(protector.DecryptionCount, Is.EqualTo(2));
            Assert.That(protector.EncryptionAttempts, Is.EqualTo(encryptionAttempts));
            Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(primary));
            Assert.That(File.ReadAllBytes(store.BackupFilePath), Is.EqualTo(backup));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EditorSaveKeepsFormatAndBacksUpPreviousBytes(bool text)
        {
            var store = CreateEditorStore(text);
            store.Save(new SaveData { Level = 7 });
            var original = File.ReadAllBytes(store.FilePath);
            var (model, fingerprint) = store.ReadForEditor<SaveData>();
            model.Level = 12;

            store.SaveFromEditor(model, fingerprint, restored => Assert.That(restored.Level, Is.EqualTo(12)));

            AssertLoad(store, 12, recovered: false);
            Assert.That(File.ReadAllBytes(store.FilePath + ".before-edit.bak"), Is.EqualTo(original));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EditorSaveRejectsChangedFilesAndFailedValidation(bool text)
        {
            var store = CreateEditorStore(text);
            store.Save(new SaveData { Level = 7 });
            var (model, fingerprint) = store.ReadForEditor<SaveData>();

            Assert.Throws<InvalidOperationException>(() => store.SaveFromEditor(model, fingerprint,
                _ => throw new InvalidOperationException("Edited value did not round-trip.")));
            AssertLoad(store, 7, recovered: false);

            store.Save(new SaveData { Level = 20 });
            Assert.Throws<InvalidOperationException>(() => store.SaveFromEditor(model, fingerprint,
                _ => Assert.Fail("A stale save should stop before validation.")));
            AssertLoad(store, 20, recovered: false);
            Assert.That(File.Exists(store.FilePath + ".before-edit.bak"), Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EditorSnapshotRestoresDataAsANewSaveAndBacksUpTheCurrentFile(bool text)
        {
            var store = CreateEditorStore(text);
            store.Save(new SaveData { Level = 7 });
            var original = File.ReadAllBytes(store.FilePath);
            var (_, initialFingerprint) = store.ReadForEditor<SaveData>();
            store.CreateSnapshotForEditor("Before boss / ボス戦前", initialFingerprint);

            var entries = new NamedSaveSnapshots(store.FilePath).List();
            Assert.That(entries, Has.Length.EqualTo(1));
            Assert.That(entries[0].Name, Is.EqualTo("Before boss / ボス戦前"));
            var snapshot = NamedSaveSnapshots.Read(entries[0]);

            store.Save(new SaveData { Level = 12 });
            var current = File.ReadAllBytes(store.FilePath);
            var (_, currentFingerprint) = store.ReadForEditor<SaveData>();
            Assert.That(store.ReadSnapshotForEditor<SaveData>(snapshot).Level, Is.EqualTo(7));
            Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(current));

            var beforeRestore = DateTime.UtcNow;
            store.RestoreSnapshotForEditor<SaveData>(snapshot, currentFingerprint);

            AssertMetadata(store.FilePath, 3, beforeRestore, text: text);
            Assert.That(snapshot, Is.EqualTo(original));
            Assert.That(File.ReadAllBytes(store.FilePath + ".before-restore.bak"), Is.EqualTo(current));
            AssertLoad(store, 7, recovered: false);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EditorSnapshotRefusesStaleOrIncompatibleRestores(bool text)
        {
            var store = CreateEditorStore(text);
            store.Save(new SaveData { Level = 7 });
            var (_, staleFingerprint) = store.ReadForEditor<SaveData>();
            store.CreateSnapshotForEditor("Before update", staleFingerprint);
            var snapshot = NamedSaveSnapshots.Read(new NamedSaveSnapshots(store.FilePath).List().Single());

            var updated = new SaveStore(_directory, new JsonSavenSerializer(), 2,
                Path.GetFileName(store.FilePath), null, editorJson: text);
            updated.Save(new SaveData { Level = 12 });
            var current = File.ReadAllBytes(store.FilePath);
            var (_, currentFingerprint) = updated.ReadForEditor<SaveData>();

            Assert.Throws<InvalidOperationException>(() => updated.CreateSnapshotForEditor("Stale", staleFingerprint));
            Assert.Throws<InvalidOperationException>(() => updated.RestoreSnapshotForEditor<SaveData>(snapshot, staleFingerprint));
            Assert.Throws<NotSupportedException>(() => updated.RestoreSnapshotForEditor<SaveData>(snapshot, currentFingerprint));
            Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(current));
            Assert.That(File.Exists(store.FilePath + ".before-restore.bak"), Is.False);
        }

        [TestCase(".bak", SavenLoadStatus.RecoveredFromBackup)]
        [TestCase(".saven.backup.0000000000000000001.verified", SavenLoadStatus.RecoveredFromBackup)]
        [TestCase(".saven.tmp", SavenLoadStatus.RecoveredFromTemporary)]
        public void ReportsTheExactFileUsedForRecovery(string suffix, SavenLoadStatus expected)
        {
            Save(7);
            var source = _store.FilePath + suffix;
            File.Copy(_store.FilePath, source);
            File.WriteAllBytes(_store.FilePath, new byte[] { 0 });
            if (expected == SavenLoadStatus.RecoveredFromTemporary)
                File.WriteAllBytes(_store.BackupFilePath, new byte[] { 0 });

            var events = new List<SaveStoreEditor.EditorSaveActivity>();
            SaveStoreEditor.EditorActivityObserved += events.Add;
            try
            {
                Assert.That(_store.Load<SaveData>(out var data, out _), Is.EqualTo(expected));
                var activity = events.Single();
                Assert.That(data.Level, Is.EqualTo(7));
                Assert.That(activity.Path, Is.EqualTo(_store.FilePath));
                Assert.That(activity.LoadOutcome, Is.EqualTo(expected == SavenLoadStatus.RecoveredFromBackup
                    ? SaveStoreEditor.EditorLoadOutcome.RecoveredFromBackup
                    : SaveStoreEditor.EditorLoadOutcome.RecoveredFromTemporary));
                Assert.That(activity.RecoveryFile, Is.EqualTo(Path.GetFileName(source)));
                Assert.That(activity.UtcTicks, Is.GreaterThan(0));
                Assert.That(activity.Trigger, Is.Null);
            }
            finally
            {
                SaveStoreEditor.EditorActivityObserved -= events.Add;
            }
        }

        [Test]
        public void RecordsManualAutomaticPauseAndSnapshotSaveTriggers()
        {
            var session = new SaveSession<SaveData>(_store, () => new SaveData { Level = 7 },
                SavenAutoSaveInterval.ThirtySeconds);
            session.Initialize();
            var events = new List<SaveStoreEditor.EditorSaveActivity>();
            SaveStoreEditor.EditorActivityObserved += events.Add;
            try
            {
                Save(3);
                session.MarkDirty();
                session.TickAutoSave(30);
                Assert.That(new SaveOnPause<SaveData>(session).HandlePause(true), Is.True);
                session.RequestNamedSnapshotAsync("Checkpoint").GetAwaiter().GetResult();

                Assert.That(events.Select(item => item.Trigger), Is.EqualTo(new[]
                {
                    SavenSaveTrigger.Manual, SavenSaveTrigger.AutoSave, SavenSaveTrigger.Pause, SavenSaveTrigger.NamedSnapshot
                }));
                Assert.That(events.All(item => item.Path == _store.FilePath && item.UtcTicks > 0), Is.True);
            }
            finally
            {
                SaveStoreEditor.EditorActivityObserved -= events.Add;
            }
        }

        [Test]
        public void DeletingSnapshotRemovesOnlyTheSelectedEntry()
        {
            var store = CreateEditorStore(text: false);
            store.Save(new SaveData { Level = 7 });
            var (_, fingerprint) = store.ReadForEditor<SaveData>();
            store.CreateSnapshotForEditor("Checkpoint", fingerprint);
            store.CreateSnapshotForEditor("Checkpoint", fingerprint);
            var archive = new NamedSaveSnapshots(store.FilePath);
            var snapshots = archive.List();
            var otherArchive = new NamedSaveSnapshots(Path.Combine(_directory, "other.dat"));

            Assert.That(snapshots, Has.Length.EqualTo(2));
            Assert.Throws<InvalidOperationException>(() => otherArchive.Delete(snapshots[0]));
            archive.Delete(snapshots[0]);

            Assert.That(archive.List().Select(entry => entry.Path), Is.EqualTo(new[] { snapshots[1].Path }));
            AssertLoad(store, 7, recovered: false);
        }

        SaveStore CreateEditorStore(bool text)
        {
            return new SaveStore(_directory, new JsonSavenSerializer(), 1,
                text ? "save.editor.json" : "save.dat", null, editorJson: text);
        }

        void Save(int level)
        {
            _store.Save(new SaveData { Level = level });
        }

        static void AssertLoad(SaveStore store, int level, bool recovered)
        {
            Assert.That(store.TryLoad<SaveData>(out var data, out var recoveredFromBackup), Is.True);
            Assert.That(data.Level, Is.EqualTo(level));
            Assert.That(recoveredFromBackup, Is.EqualTo(recovered));
        }

        [Serializable]
        sealed class SaveData
        {
            public int Level;
        }

        sealed class UnexpectedImporter : ISavenImporter<SaveData>
        {
            public SaveData TryImport() => throw new AssertionException("Imported after an encryption mismatch.");
        }

        // Exercises the store's protection contract without accessing a device key.
        sealed class TestProtector : ISaveProtector
        {
            public uint EncryptionId { get; set; } = DeviceSaveProtector.DeviceEncryptionId;
            public bool KeyAvailable { get; set; } = true;
            public bool KeyMissing { get; set; }
            public int EncryptionAttempts { get; private set; }
            public int DecryptionCount { get; private set; }

            public byte[] Encrypt(byte[] plaintext)
            {
                EncryptionAttempts++;
                if (!KeyAvailable)
                    throw new CryptographicException("Test key is unavailable.");

                using var hash = SHA256.Create();
                KeyMissing = false;
                return hash.ComputeHash(plaintext).Concat(plaintext.Reverse()).ToArray();
            }

            public byte[] Decrypt(byte[] ciphertext)
            {
                DecryptionCount++;
                if (KeyMissing)
                    throw new DeviceSaveProtector.MissingKeyException();
                if (!KeyAvailable)
                    throw new CryptographicException("Test key is unavailable.");

                var plain = ciphertext.Skip(32).Reverse().ToArray();
                using var hash = SHA256.Create();
                if (!hash.ComputeHash(plain).SequenceEqual(ciphertext.Take(32)))
                    throw new InvalidDataException("Test ciphertext was modified.");

                return plain;
            }
        }

        sealed class TestSerializer : ISavenSerializer
        {
            public string FormatId { get; set; } = "test-int";

            public bool FailOnWrite { get; set; }
            public bool FailOnRead { get; set; }
            public int DeserializationCount { get; private set; }

            public byte[] Serialize<T>(T value)
            {
                if (FailOnWrite)
                    throw new InvalidOperationException("Injected serialization failure.");

                return BitConverter.GetBytes(((SaveData)(object)value).Level);
            }

            public T Deserialize<T>(byte[] data)
            {
                DeserializationCount++;
                if (FailOnRead)
                    throw new FormatException("Test serializer read failed.");
                return (T)(object)new SaveData { Level = BitConverter.ToInt32(data, 0) };
            }
        }
    }
}
