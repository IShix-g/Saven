using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace Saven.Tests
{
    public sealed class SavenCustomEncryptionTests
    {
        const uint CustomId = 65536;
        const uint DeviceId = DeviceSaveProtector.DeviceEncryptionId;
        const string FileName = "progress.dat";
        const int EncryptionIdOffset = sizeof(uint) + sizeof(int);
        const int HeaderLengthOffset = EncryptionIdOffset + sizeof(uint);
        const int HeaderOffset = HeaderLengthOffset + sizeof(int);

        readonly Dictionary<FieldInfo, object> _savedSettings = new();
        SavenSettings _settings;
        string _root;
        string SavePath => Path.Combine(_root, _settings.SaveFolderName, FileName);
        string BackupPath => SavePath + ".bak";
        string StagedPath => SavePath + ".saven.tmp";

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "saven-custom-protection-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _settings = SavenSettings.LoadFromResources();
            Assert.That(_settings, Is.Not.Null);
            SetSetting("_serializer", new JsonSavenSerializer());
            SetSetting("_editorSerializerOverride", null);
            SetSetting("_encryptLocalSaves", false);
            SetSetting("_verifyAfterSave", false);
            SetSetting("_allowWorkerDeserialization", true);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var entry in _savedSettings)
                entry.Key.SetValue(_settings, entry.Value);
            _savedSettings.Clear();
            Directory.Delete(_root, recursive: true);
        }

        [Test]
        public async Task ConfiguredProtectorRoundTripsEachRegisteredFileInEditor()
        {
            var thread = Thread.CurrentThread.ManagedThreadId;
            var factoryCalls = new List<(string Name, int Thread)>();
            var progress = new TestProtector(marker: 41);
            var inventory = new TestProtector(marker: 52);

            var configuration = CreateConfiguration(name =>
            {
                factoryCalls.Add((name, Thread.CurrentThread.ManagedThreadId));
                return name == FileName ? progress : inventory;
            });
            configuration.Register<Inventory>("inventory.dat");
            var service = await SavenInitializer.InitializeAsync(configuration);
            Assert.That(factoryCalls, Is.EqualTo(new[] { (FileName, thread), ("inventory.dat", thread) }));
            Assert.That(progress.EncryptCalls + inventory.EncryptCalls, Is.Zero);
            Assert.Throws<InvalidOperationException>(() => configuration.SetSaveProtectorFactory(_ => inventory));

            service.Get<Progress>().Level = 21;
            service.Get<Inventory>().Items = 5;
            await service.SaveAsync<Progress>();
            await service.SaveAsync<Inventory>();
            Assert.That(progress.EncryptCalls, Is.EqualTo(3), "probe, header and body");
            Assert.That(progress.DecryptCalls, Is.EqualTo(1), "probe only");
            Assert.That(ReadEncryptionId(SavePath), Is.EqualTo(CustomId));
            Assert.That(File.ReadAllBytes(SavePath)[HeaderOffset], Is.EqualTo(41));
            Assert.That(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(SavePath), "inventory.dat"))[HeaderOffset], Is.EqualTo(52));

            var loaded = await SavenInitializer.InitializeAsync(configuration);
            Assert.That(loaded.Get<Progress>().Level, Is.EqualTo(21));
            Assert.That(loaded.Get<Inventory>().Items, Is.EqualTo(5));
            Assert.That(progress.Threads, Is.All.EqualTo(thread));
            Assert.That(inventory.Threads, Is.All.EqualTo(thread));
            Assert.That(loaded.TryGetSaveMetadata<Progress>(out var count, out var utc), Is.True);
            Assert.That(count, Is.EqualTo(1));
            Assert.That(utc.Kind, Is.EqualTo(DateTimeKind.Utc));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ConflictingDeviceEncryptionFailsBeforeOpeningTheStore(bool editorJson)
        {
            SetSetting("_encryptLocalSaves", true);
            if (editorJson)
                SetSetting("_editorSerializerOverride", new JsonSavenSerializer());
            var configuration = CreateConfiguration(_ => throw new AssertionException("The factory must not run."));

            var error = Assert.Throws<InvalidOperationException>(() => SavenInitializer.Initialize(configuration));
            Assert.That(error.Message, Does.Contain("Encrypt Local Saves"));
            Assert.That(Directory.GetFileSystemEntries(_root), Is.Empty);
        }

        [TestCase(0u, false)]
        [TestCase(0u, true)]
        [TestCase(1u, false)]
        [TestCase(32768u, false)]
        [TestCase(65535u, false)]
        public void ReservedEncryptionIdsFailDuringInitialization(uint encryptionId, bool editorJson)
        {
            if (editorJson)
                SetSetting("_editorSerializerOverride", new JsonSavenSerializer());
            var protector = new TestProtector(encryptionId);

            var error = Assert.Throws<InvalidOperationException>(() => Open(protector));
            Assert.That(error.Message, Does.Contain("65536"));
            Assert.That(protector.EncryptCalls + protector.DecryptCalls, Is.Zero);
            Assert.That(Directory.GetFileSystemEntries(_root), Is.Empty);
        }

        [Test]
        public void NullFactoryResultFailsDuringInitialization()
        {
            var configuration = CreateConfiguration(_ => null);
            Assert.Throws<InvalidOperationException>(() => SavenInitializer.Initialize(configuration));
            Assert.That(Directory.GetFileSystemEntries(_root), Is.Empty);
        }

        [Test]
        public async Task EditorJsonOverrideTakesPriorityOverEncryption()
        {
            SetSetting("_editorSerializerOverride", new JsonSavenSerializer());
            var protector = new TestProtector(uint.MaxValue)
            {
                EncryptOverride = _ => throw new AssertionException("Editor JSON must not be encrypted.")
            };
            var service = Open(protector);
            service.Get<Progress>().Level = 17;

            await service.SaveAsync<Progress>();
            Assert.That(File.ReadAllText(Path.ChangeExtension(SavePath, ".editor.json")), Does.Contain("\"Level\": 17"));
            Assert.That(Open(protector).Get<Progress>().Level, Is.EqualTo(17));
            Assert.That(protector.EncryptCalls + protector.DecryptCalls, Is.Zero);
            Assert.That(File.Exists(SavePath), Is.False);
        }

        [TestCase(DeviceId, CustomId)]
        [TestCase(CustomId, DeviceId)]
        [TestCase(CustomId, CustomId + 1)]
        public void IncompatibleIdSwitchDoesNotTryAReadableBackup(uint savedId, uint configuredId)
        {
            SeedEncryptedRecord("backup-seed.dat", configuredId, marker: 7, level: 11);
            SeedEncryptedRecord(FileName, savedId, marker: 8, level: 22);
            File.Move(Path.Combine(Path.GetDirectoryName(SavePath), "backup-seed.dat"), BackupPath);
            File.WriteAllBytes(StagedPath, new byte[] { 1, 2, 3 });
            var before = ReadSaveFiles();
            var protector = new TestProtector(configuredId, marker: 7);

            var error = Assert.Throws<SavenEncryptionMismatchException>(() => OpenForId(protector));
            Assert.That(error.SavedEncryptionId, Is.EqualTo(savedId));
            Assert.That(error.ConfiguredEncryptionId, Is.EqualTo(configuredId));
            Assert.That(protector.EncryptCalls + protector.DecryptCalls, Is.Zero);
            Assert.That(ReadSaveFiles(), Is.EqualTo(before));
        }

        [TestCase("wrong plaintext")]
        [TestCase("empty ciphertext")]
        [TestCase("null plaintext")]
        [TestCase("invalid data from probe")]
        public async Task FirstUseValidationLeavesLoadedModelAndFilesIntact(string failure)
        {
            await SeedPlaintextSaves();
            var before = ReadSaveFiles();
            var protector = new TestProtector();
            switch (failure)
            {
                case "wrong plaintext":
                    protector.DecryptOverride = ciphertext => new byte[ciphertext.Length - TestProtector.PrefixLength];
                    break;
                case "empty ciphertext":
                    protector.EncryptOverride = _ => Array.Empty<byte>();
                    break;
                case "null plaintext":
                    protector.DecryptOverride = _ => null;
                    break;
                case "invalid data from probe":
                    protector.DecryptOverride = _ => throw new InvalidDataException("Probe failed.");
                    break;
            }
            var service = Open(protector);
            var state = service.GetState<Progress>();
            var model = state.Model;
            model.Level = 63;

            Assert.ThrowsAsync<SaveFileFormat.SaveProtectorValidationException>(() => service.SaveAsync<Progress>());
            Assert.That(state.Model, Is.SameAs(model));
            Assert.That(model.Level, Is.EqualTo(63));
            Assert.That(state.LoadStatus, Is.EqualTo(SavenLoadStatus.Loaded));
            Assert.That(ReadSaveFiles(), Is.EqualTo(before));

            protector.EncryptOverride = null;
            protector.DecryptOverride = null;
            await service.SaveAsync<Progress>();
            Assert.That(Open(new TestProtector()).Get<Progress>().Level, Is.EqualTo(63));
        }

        [Test]
        public void FirstUseValidationFailureWhileLoadingPreservesEncryptedFiles()
        {
            SeedEncryptedRecord(FileName, CustomId, marker: 2, level: 22);
            File.Copy(SavePath, BackupPath);
            File.Copy(SavePath, StagedPath);
            var before = ReadSaveFiles();
            var protector = new TestProtector(marker: 2)
            {
                DecryptOverride = _ => throw new InvalidDataException("Probe failed.")
            };
            var configured = 0;
            var configuration = new SavenConfiguration(_root);
            configuration.SetSaveProtectorFactory(_ => protector);
            configuration.Register(FileName, () => { configured++; return new Progress(); });

            var initializer = new SavenInitializer(configuration);
            Assert.Throws<SaveFileFormat.SaveProtectorValidationException>(() => initializer.Initialize());
            Assert.That(configured, Is.Zero);
            Assert.That(protector.DecryptCalls, Is.EqualTo(1));
            Assert.That(ReadSaveFiles(), Is.EqualTo(before));

            protector.DecryptOverride = null;
            Assert.That(initializer.Initialize().Get<Progress>().Level, Is.EqualTo(22));
        }

        [Test]
        public void FailedFirstUseImportCanBeRetriedWithoutPublishingDefaults()
        {
            var protector = new TestProtector { DecryptOverride = _ => Array.Empty<byte>() };
            var defaults = 0;
            var configuration = new SavenConfiguration(_root);
            configuration.SetSaveProtectorFactory(_ => protector);
            configuration.Register(FileName, () => { defaults++; return new Progress(); })
                .WithImporter(new ProgressImporter());

            var initializer = new SavenInitializer(configuration);
            Assert.Throws<SaveFileFormat.SaveProtectorValidationException>(() => initializer.Initialize());
            Assert.That(defaults, Is.Zero);
            Assert.That(Directory.GetFileSystemEntries(_root), Is.Empty);

            protector.DecryptOverride = null;
            var state = initializer.Initialize().GetState<Progress>();
            Assert.That(state.LoadStatus, Is.EqualTo(SavenLoadStatus.Imported));
            Assert.That(state.Model.Level, Is.EqualTo(52));
        }

        [TestCase(0)]
        [TestCase(sizeof(long))]
        public async Task HeaderChecksumRejectsUnauthenticatedCbcTampering(int ivByte)
        {
            using var protector = new UnauthenticatedCbc();
            var service = Open(protector);
            service.Get<Progress>().Level = 15;
            await service.SaveAsync<Progress>();
            Assert.That(service.TryGetSaveMetadata<Progress>(out var count, out _), Is.True);
            Assert.That(count, Is.EqualTo(1));

            var bytes = File.ReadAllBytes(SavePath);
            var headerLength = BitConverter.ToInt32(bytes, HeaderLengthOffset);
            // CBC IV tampering changes a valid count or timestamp without changing the remaining plaintext.
            bytes[HeaderOffset + ivByte] ^= 2;
            var plaintext = protector.Decrypt(bytes.Skip(HeaderOffset).Take(headerLength).ToArray());
            Assert.That(BitConverter.ToInt64(plaintext, 0), Is.GreaterThan(0));
            Assert.That(BitConverter.ToInt64(plaintext, sizeof(long)), Is.InRange(1L, DateTime.MaxValue.Ticks));
            File.WriteAllBytes(SavePath, bytes.Take(HeaderOffset + headerLength).ToArray());

            var error = Assert.Throws<InvalidDataException>(() => service.TryGetSaveMetadata<Progress>(out _, out _));
            Assert.That(error.Message, Does.Contain("header checksum"));
        }

        [Test]
        public async Task HeaderChecksumRejectsPlaintextFromWrongCbcKey()
        {
            using var writer = new UnauthenticatedCbc();
            using var wrongKey = new UnauthenticatedCbc();
            var service = Open(wrongKey);
            await Open(writer).SaveAsync<Progress>();

            var error = Assert.Throws<InvalidDataException>(() => service.TryGetSaveMetadata<Progress>(out _, out _));
            Assert.That(error.Message, Does.Contain("header checksum"));
        }

        [Test]
        public void SynchronousStartOverPreservesUnreadableEncryptedHeader()
        {
            SeedEncryptedRecord(FileName, CustomId, marker: 8, level: 22);
            var original = File.ReadAllBytes(SavePath);
            var protector = new TestProtector(marker: 7) { WrongKey = () => new EndOfStreamException() };
            UnityEngine.TestTools.LogAssert.Expect(UnityEngine.LogType.Error,
                new System.Text.RegularExpressions.Regex("Starting over automatically"));
            var service = Open(protector);
            Assert.That(service.GetState<Progress>().LoadStatus, Is.EqualTo(SavenLoadStatus.DefaultedAfterInvalidData));
            var archive = Path.Combine(Path.GetDirectoryName(SavePath), "CorruptSaves");
            Assert.That(File.ReadAllBytes(Directory.GetFiles(archive, FileName, SearchOption.AllDirectories).Single()),
                Is.EqualTo(original));
            Assert.That(Open(protector).GetState<Progress>().LoadStatus, Is.EqualTo(SavenLoadStatus.Loaded));
        }

        [TestCase(typeof(InvalidDataException))]
        [TestCase(typeof(EndOfStreamException))]
        [TestCase(typeof(FileNotFoundException))]
        public async Task InvalidDataRecoversButTemporaryFailureDoesNotTryBackup(Type readError)
        {
            SeedEncryptedRecord("backup-seed.dat", CustomId, marker: 7, level: 11);
            SeedEncryptedRecord(FileName, CustomId, marker: 8, level: 22);
            File.Move(Path.Combine(Path.GetDirectoryName(SavePath), "backup-seed.dat"), BackupPath);
            var before = ReadSaveFiles();
            var protector = new TestProtector(marker: 7)
            {
                WrongKey = () => (Exception)Activator.CreateInstance(readError)
            };

            var service = await SavenInitializer.InitializeAsync(CreateConfiguration(_ => protector));
            var state = service.GetState<Progress>();
            if (readError == typeof(InvalidDataException))
            {
                Assert.That(state.LoadStatus, Is.EqualTo(SavenLoadStatus.RecoveredFromBackup));
                Assert.That(state.Model.Level, Is.EqualTo(11));
                Assert.That(service.TryGetSaveMetadata<Progress>(out var count, out _), Is.True);
                Assert.That(count, Is.EqualTo(1));
            }
            else
            {
                Assert.That(state.LoadStatus, Is.EqualTo(SavenLoadStatus.RecoveryPending));
                Assert.That(protector.DecryptCalls, Is.EqualTo(2), "probe and failed primary header only");
                Assert.That(state.PendingLoadError, Is.TypeOf<SaveFileFormat.SaveProtectorReadException>());
                Assert.That(state.PendingLoadError.InnerException, Is.TypeOf(readError));
                Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveAsync<Progress>());
            }
            Assert.That(ReadSaveFiles(), Is.EqualTo(before));
        }

        [TestCase(4096)]
        [TestCase(4097)]
        public async Task EncryptedHeaderSizeIsBoundedBeforePublication(int headerLength)
        {
            var protector = new TestProtector { PaddedLength = headerLength };
            var service = Open(protector);
            if (headerLength == 4096)
            {
                await service.SaveAsync<Progress>();
                Assert.That(BitConverter.ToInt32(File.ReadAllBytes(SavePath), HeaderLengthOffset), Is.EqualTo(headerLength));
                Assert.That(service.TryGetSaveMetadata<Progress>(out var count, out _), Is.True);
                Assert.That(count, Is.EqualTo(1));
            }
            else
            {
                Assert.ThrowsAsync<InvalidDataException>(() => service.SaveAsync<Progress>());
                Assert.That(Directory.GetFileSystemEntries(_root), Is.Empty);
            }
        }

        [Test]
        public async Task BackgroundWriteKeepsProtectorOnCallingThread()
        {
            var thread = Thread.CurrentThread.ManagedThreadId;
            var protector = new TestProtector();
            var store = _settings.CreateSaveStore(FileName, 1, _root, _ => protector);

            var write = store.StartBackgroundWrite<Progress>(store.PrepareSnapshot(new Progress { Level = 12 }),
                SavenSaveTrigger.Manual);
            Assert.That(await write, Is.True);
            Assert.That(protector.EncryptCalls, Is.EqualTo(3));
            Assert.That(protector.DecryptCalls, Is.EqualTo(1));
            Assert.That(protector.Threads, Is.All.EqualTo(thread));
            Assert.That(ReadEncryptionId(SavePath), Is.EqualTo(CustomId));
        }

        [Test]
        public async Task FailedFirstUseCloudRestoreDoesNotPublishStateOrChangeFiles()
        {
            var source = await SeedPlaintextSaves();
            Assert.That(source.TryGetCloudSaveBinary<Progress>(out var cloud), Is.True);
            var before = ReadSaveFiles();
            var target = Open(new TestProtector { DecryptOverride = _ => Array.Empty<byte>() });
            var state = target.GetState<Progress>();
            var model = state.Model;
            model.Level = 47;
            var reloads = 0;
            state.Reloaded += () => reloads++;

            Assert.ThrowsAsync<SaveFileFormat.SaveProtectorValidationException>(() => target.RestoreFromCloudBinaryAsync<Progress>(cloud));
            Assert.That(state.Model, Is.SameAs(model));
            Assert.That(model.Level, Is.EqualTo(47));
            Assert.That(reloads, Is.Zero);
            Assert.That(ReadSaveFiles(), Is.EqualTo(before));
        }

        [Test]
        public async Task CloudSyncUsesTheSameIdentityAcrossDifferentCustomProtectors()
        {
            var source = Open(new TestProtector(marker: 41));
            source.Get<Progress>().Level = 83;
            await source.SaveAsync<Progress>();
            Assert.That(source.TryGetCloudSaveBinary<Progress>(out var binary), Is.True);
            Assert.That(source.MarkCloudSynced<Progress>(binary), Is.True);

            const string targetName = "cloud-target.dat";
            var target = Open(new TestProtector(marker: 52), targetName);
            await target.RestoreFromCloudBinaryAsync<Progress>(binary);
            Assert.That(Open(new TestProtector(marker: 52), targetName).GetCloudSyncStatus<Progress>(binary),
                Is.EqualTo(SavenCloudSyncStatus.InSync));
            Assert.That(source.GetCloudSyncStatus<Progress>(binary), Is.EqualTo(SavenCloudSyncStatus.InSync));
            Assert.That(target.Get<Progress>().Level, Is.EqualTo(83));
            var targetPath = Path.Combine(Path.GetDirectoryName(SavePath), targetName);
            Assert.That(ReadEncryptionId(targetPath), Is.EqualTo(CustomId));
            Assert.That(File.ReadAllBytes(targetPath)[HeaderOffset], Is.EqualTo(52));
        }

        void SetSetting(string name, object value)
        {
            var field = typeof(SavenSettings).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            _savedSettings.TryAdd(field, field.GetValue(_settings));
            field.SetValue(_settings, value);
        }

        SavenConfiguration CreateConfiguration(Func<string, ISaveProtector> factory = null, string fileName = FileName)
        {
            var configuration = new SavenConfiguration(_root);
            if (factory != null)
                configuration.SetSaveProtectorFactory(factory);
            configuration.Register<Progress>(fileName);
            return configuration;
        }

        SavenService Open(ISaveProtector protector, string fileName = FileName)
            => SavenInitializer.Initialize(CreateConfiguration(_ => protector, fileName));

        // Exercise the device file layout in Editor without requiring a Keychain or Keystore.
        SavenService OpenForId(TestProtector protector, string fileName = FileName) => protector.EncryptionId == DeviceId
            ? SavenInitializer.Initialize(CreateConfiguration(fileName: fileName), (name, schema) =>
                new SaveStore(Path.GetDirectoryName(SavePath), new JsonSavenSerializer(), schema, name, protector))
            : Open(protector, fileName);

        void SeedEncryptedRecord(string fileName, uint id, byte marker, int level)
        {
            var service = OpenForId(new TestProtector(id, marker), fileName);
            service.Get<Progress>().Level = level;
            service.SaveAsync<Progress>().GetAwaiter().GetResult();
        }

        async Task<SavenService> SeedPlaintextSaves()
        {
            var service = SavenInitializer.Initialize(CreateConfiguration());
            service.Get<Progress>().Level = 13;
            await service.SaveAsync<Progress>();
            service.Get<Progress>().Level = 26;
            await service.SaveAsync<Progress>();
            File.WriteAllBytes(StagedPath, new byte[] { 4, 5, 6 });
            return service;
        }

        (string Path, string Bytes)[] ReadSaveFiles() => Directory.GetFiles(_root, "*", SearchOption.AllDirectories)
            .OrderBy(path => path, StringComparer.Ordinal)
            .Select(path => (path, Convert.ToBase64String(File.ReadAllBytes(path)))).ToArray();

        static uint ReadEncryptionId(string path) => BitConverter.ToUInt32(File.ReadAllBytes(path), EncryptionIdOffset);

        [Serializable]
        sealed class Progress { public int Level; }

        [Serializable]
        sealed class Inventory { public int Items; }

        sealed class ProgressImporter : ISavenImporter<Progress>
        {
            public Progress TryImport() => new() { Level = 52 };
        }

        sealed class TestProtector : ISaveProtector
        {
            internal const int PrefixLength = sizeof(byte) + sizeof(int);
            readonly byte _marker;

            public uint EncryptionId { get; }
            public int EncryptCalls { get; private set; }
            public int DecryptCalls { get; private set; }
            public List<int> Threads { get; } = new();
            public Func<byte[], byte[]> EncryptOverride { get; set; }
            public Func<byte[], byte[]> DecryptOverride { get; set; }
            public Func<Exception> WrongKey { get; set; } = () => new InvalidDataException("Wrong test key.");
            public int PaddedLength { get; set; }

            public TestProtector(uint id = CustomId, byte marker = 1) => (EncryptionId, _marker) = (id, marker);

            public byte[] Encrypt(byte[] plaintext)
            {
                EncryptCalls++;
                Threads.Add(Thread.CurrentThread.ManagedThreadId);
                if (EncryptOverride != null)
                    return EncryptOverride(plaintext);

                var ciphertext = new byte[Math.Max(PrefixLength + plaintext.Length, PaddedLength)];
                ciphertext[0] = _marker;
                BitConverter.GetBytes(plaintext.Length).CopyTo(ciphertext, 1);
                plaintext.CopyTo(ciphertext, PrefixLength);
                return ciphertext;
            }

            public byte[] Decrypt(byte[] ciphertext)
            {
                DecryptCalls++;
                Threads.Add(Thread.CurrentThread.ManagedThreadId);
                if (DecryptOverride != null)
                    return DecryptOverride(ciphertext);
                if (ciphertext[0] != _marker)
                    throw WrongKey();
                return ciphertext.Skip(PrefixLength).Take(BitConverter.ToInt32(ciphertext, 1)).ToArray();
            }
        }

        // An intentionally unauthenticated test construction. The clear length just removes zero padding.
        sealed class UnauthenticatedCbc : ISaveProtector, IDisposable
        {
            const int IvSize = 16;
            const int PrefixSize = IvSize + sizeof(int);
            readonly Aes _aes = Aes.Create();

            public UnauthenticatedCbc() => _aes.Padding = PaddingMode.Zeros;
            public uint EncryptionId => CustomId;

            public byte[] Encrypt(byte[] plaintext)
            {
                _aes.GenerateIV();
                using var cipher = _aes.CreateEncryptor();
                var encrypted = cipher.TransformFinalBlock(plaintext, 0, plaintext.Length);
                var bytes = new byte[PrefixSize + encrypted.Length];
                _aes.IV.CopyTo(bytes, 0);
                BitConverter.GetBytes(plaintext.Length).CopyTo(bytes, IvSize);
                encrypted.CopyTo(bytes, PrefixSize);
                return bytes;
            }

            public byte[] Decrypt(byte[] ciphertext)
            {
                _aes.IV = ciphertext.Take(IvSize).ToArray();
                using var cipher = _aes.CreateDecryptor();
                var plaintext = cipher.TransformFinalBlock(ciphertext, PrefixSize, ciphertext.Length - PrefixSize);
                return plaintext.Take(BitConverter.ToInt32(ciphertext, IvSize)).ToArray();
            }

            public void Dispose() => _aes.Dispose();
        }
    }
}
