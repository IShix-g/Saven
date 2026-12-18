using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Threading.Tasks;
using UnityEngine;

namespace Saven
{
    internal enum SavenSaveTrigger
    {
        Manual,
        AutoSave,
        Pause,
        Quit,
        NamedSnapshot,
        ViewerEdit,
        SnapshotRestore,
        CloudRestore
    }

    /// <summary>Reads and writes one save file and its backups.</summary>
    /// <remarks>Most games register saves through <see cref="SavenManager"/> instead. When a write fails at the primary
    /// location, the store can write to a Recovery subdirectory, and <see cref="FilePath"/> then points there.</remarks>
    public sealed class SaveStore
    {
        internal const string RecoveryDirectoryName = "Recovery";

        internal static bool IsAccessDenied(Exception error)
            => error is UnauthorizedAccessException
                || error is IOException ioError && (ioError.HResult == unchecked((int)0x80070005)
                    || (Path.DirectorySeparatorChar == '/' && ioError.HResult is 1 or 13));

        internal static bool IsWriteFailure(Exception error) => error is IOException || IsAccessDenied(error);

        static readonly char[] s_invalidFileNameChars = Path.GetInvalidFileNameChars();
        static readonly char[] s_disallowedPathChars = { '/', '\\', ':' };

        readonly SaveFileStorage _file;
        readonly CloudSyncStorage _cloudSync;
        readonly bool _allowWorkerDeserialization;
        readonly SaveStore _recoveryStore;
        bool _startOverWritePending;

        /// <summary>Creates a store for an unencrypted save file.</summary>
        /// <param name="directory">The directory that holds the save file.</param>
        /// <param name="serializer">The serializer for the save model.</param>
        /// <param name="schemaVersion">The current schema version, 1 or greater. Older saves need a migration from <see cref="RegisterMigration{TOld, T}"/>.</param>
        /// <param name="fileName">A plain file name without directory separators.</param>
        public SaveStore(string directory, ISavenSerializer serializer, int schemaVersion = 1, string fileName = "save.dat")
            : this(directory, serializer, schemaVersion, fileName, null)
        {
        }

        /// <summary>Creates a store whose new saves are encrypted by a protector.</summary>
        /// <param name="directory">The directory that holds the save file.</param>
        /// <param name="serializer">The serializer for the save model.</param>
        /// <param name="schemaVersion">The current schema version, 1 or greater. Older saves need a migration from <see cref="RegisterMigration{TOld, T}"/>.</param>
        /// <param name="fileName">A plain file name without directory separators.</param>
        /// <param name="protector">Encrypts new saves and decrypts existing ones, or null for unencrypted saves.</param>
        public SaveStore(string directory, ISavenSerializer serializer, int schemaVersion,
            string fileName, ISaveProtector protector)
            : this(directory, serializer, schemaVersion, fileName, protector, editorJson: false)
        {
        }

        internal SaveStore(string directory, ISavenSerializer serializer, int schemaVersion,
            string fileName, ISaveProtector protector, bool editorJson, bool verifyAfterSave = false,
            bool allowWorkerDeserialization = true, bool? encryptWrites = null, ISavenSerializer cloudSerializer = null)
            : this(directory, fileName, CreateFormat(serializer, schemaVersion, protector, editorJson, encryptWrites, cloudSerializer),
                verifyAfterSave, allowWorkerDeserialization && protector == null, allowAlternateFile: true)
        {
        }

        static SaveFileFormat CreateFormat(ISavenSerializer serializer, int schemaVersion, ISaveProtector protector,
            bool editorJson, bool? encryptWrites, ISavenSerializer cloudSerializer)
        {
            if (schemaVersion < 1)
                throw new ArgumentOutOfRangeException(nameof(schemaVersion));
            return new SaveFileFormat(serializer, schemaVersion, protector, editorJson, encryptWrites ?? (protector != null),
                cloudSerializer);
        }

        SaveStore(string directory, string fileName, SaveFileFormat format, bool verifyAfterSave,
            bool allowWorkerDeserialization, bool allowAlternateFile)
        {
            if (string.IsNullOrWhiteSpace(directory))
                throw new ArgumentException("A save directory is required.", nameof(directory));
            if (!IsPathSegment(fileName))
                throw new ArgumentException("A plain save file name is required.", nameof(fileName));
#if !UNITY_WEBGL || UNITY_EDITOR
            // Protectors can depend on platform APIs on the calling thread.
            _allowWorkerDeserialization = allowWorkerDeserialization;
#endif
            var fullDirectory = Path.GetFullPath(directory);
            _file = new SaveFileStorage(fullDirectory, fileName, format, verifyAfterSave);
            if (allowAlternateFile)
            {
                _cloudSync = new CloudSyncStorage(_file.FilePath);
                _recoveryStore = new SaveStore(Path.Combine(fullDirectory, RecoveryDirectoryName), fileName, format,
                    verifyAfterSave, allowWorkerDeserialization, allowAlternateFile: false);
            }
        }

        SaveStore ActiveStore => _recoveryStore != null && _recoveryStore.HasSaveFile() ? _recoveryStore : this;

        internal bool PreferWorkerDeserialization
            => _allowWorkerDeserialization && _file.Format.PreferWorkerDeserialization;

        /// <summary>
        /// Registers a conversion from an older schema. Call before loading, using the same serializer
        /// that wrote the older save. Register a direct conversion to the current model for each supported
        /// older version. Saven does not chain conversions. Converted data is written on the next save.
        /// </summary>
        public void RegisterMigration<TOld, T>(int fromSchemaVersion, Func<TOld, T> migrate)
            where TOld : class where T : class
        {
            lock (SaveFileStorage.SyncRoot)
                _file.Format.RegisterMigration(fromSchemaVersion, migrate);
        }

        /// <summary>The path of the save file currently used to read and write.</summary>
        /// <remarks>
        /// After a save fails at the primary location, this can point to a file in the Recovery directory.
        /// The path can change, so retrieve it just before each use.
        /// </remarks>
        public string FilePath => ActiveStore._file.FilePath;

        /// <summary>The path of the backup file kept beside <see cref="FilePath"/>.</summary>
        public string BackupFilePath => ActiveStore._file.BackupPath;

        internal long GetCurrentFileSize()
        {
            try
            {
                return new FileInfo(FilePath).Length;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return 0;
            }
        }

        /// <summary>Use <see cref="HasSaveFile"/> instead. This method is planned for removal in the next major version.</summary>
        [Obsolete("Use HasSaveFile() instead. HasSave() is planned for removal in the next major version.")]
        public bool HasSave() => HasSaveFile();

        /// <summary>Checks for a primary save or backup file without reading or validating its contents.</summary>
        public bool HasSaveFile()
        {
            lock (SaveFileStorage.SyncRoot)
                return (_recoveryStore?.HasSaveFile() ?? false) || _file.HasSaveFile();
        }

        /// <summary>Reads the save count and UTC timestamp from the current on-disk save header.</summary>
        /// <remarks>
        /// Call from the game thread. Uses the backup already selected by load recovery, if any.
        /// For encrypted saves, validates only the header. Use a normal load to validate the body.
        /// Returns false when the selected file is missing. Invalid headers and other read errors are reported as exceptions.
        /// </remarks>
        public bool TryGetSaveMetadata(out long saveCount, out DateTime savedUtc)
        {
            lock (SaveFileStorage.SyncRoot)
                return ActiveStore._file.TryGetSaveMetadata(out saveCount, out savedUtc);
        }

        internal bool TryGetCloudSaveBinary<T>(out byte[] binary) where T : class
        {
            lock (SaveFileStorage.SyncRoot)
            {
                if (_startOverWritePending)
                {
                    binary = null;
                    return false;
                }

                var file = ActiveStore._file;
                using var stream = file.OpenCurrentSave();
                if (stream == null)
                {
                    binary = null;
                    return false;
                }

                binary = file.Format.ExportCloudBinary<T>(stream, out var metadata);
                _cloudSync.RememberExport(binary, (metadata.Count, metadata.SavedUtc.Ticks));
                return true;
            }
        }

        internal SavenCloudSyncStatus GetCloudSyncStatus<T>(byte[] cloudBinary) where T : class
        {
            (long Count, long SavedUtcTicks)? cloud = cloudBinary == null ? null : _file.Format.ReadCloudIdentity<T>(cloudBinary);
            lock (SaveFileStorage.SyncRoot)
            {
                if (_startOverWritePending)
                    return SavenCloudSyncStatus.RecoveryPending;

                var sync = _cloudSync.Read();
                if (sync.WasReset)
                    return SavenCloudSyncStatus.Reset;
                if (sync.StartedOver && cloud.HasValue)
                    return SavenCloudSyncStatus.Conflict;

                var hasLocal = TryGetSaveMetadata(out var count, out var utc);
                var localMatches = hasLocal && (count, utc.Ticks) == sync.Base;
                var cloudMatches = cloud.HasValue && cloud == sync.Base;
                if (_cloudSync.IsRestorePending())
                    return localMatches && cloudMatches ? SavenCloudSyncStatus.InSync : SavenCloudSyncStatus.Conflict;

                if (!hasLocal)
                    return cloud.HasValue ? SavenCloudSyncStatus.CloudOnly : SavenCloudSyncStatus.NoData;
                if (!cloud.HasValue)
                    return SavenCloudSyncStatus.LocalOnly;

                if (localMatches && cloudMatches)
                    return SavenCloudSyncStatus.InSync;
                if (cloudMatches)
                    return SavenCloudSyncStatus.LocalAhead;
                return localMatches ? SavenCloudSyncStatus.CloudAhead : SavenCloudSyncStatus.Conflict;
            }
        }

        internal bool MarkCloudSynced<T>(byte[] uploadedBinary) where T : class
        {
            var identity = _file.Format.ReadCloudIdentity<T>(uploadedBinary);
            lock (SaveFileStorage.SyncRoot)
            {
                if (_startOverWritePending)
                    return false;

                var previous = _cloudSync.Read();
                if (!_cloudSync.CanConfirm(previous, uploadedBinary, identity))
                    return false;

                _cloudSync.ConfirmUpload(previous, identity);
                return true;
            }
        }

        internal (T Model, long Count, DateTime SavedUtc) ReadCloudBinary<T>(byte[] binary) where T : class
            => _file.Format.ReadCloudBinary<T>(binary);

        internal void SaveCloudBinary<T>(T model, long count, DateTime savedUtc, bool archive) where T : class
        {
            lock (SaveFileStorage.SyncRoot)
            {
                var active = archive ? ActiveStore : WritableStore();
                var bytes = _file.Format.Encode(PrepareSnapshot(model), count, savedUtc);
                var previous = _cloudSync.Read();
                var next = new CloudSyncStorage.State(previous.ResetGeneration, (count, savedUtc.Ticks));
                _cloudSync.Restore(previous, next, () =>
                {
                    if (archive)
                    {
                        active._file.ArchiveAndWrite(bytes, count, preserveOnFailure: true);
                        if (active != this)
                            _file.LoadFailureBlockingSave = null;
                    }
                    else
                        active = Publish(active, bytes, count, createOnly: false, readFailure: null, preserveOnFailure: true);
                });
                _startOverWritePending = false;
#if UNITY_EDITOR
                try
                {
                    SaveStoreEditor.ObserveWrite<T>(active._file, SavenSaveTrigger.CloudRestore);
                }
                catch (Exception error)
                {
                    Debug.LogException(error);
                }
#endif
            }
        }

        /// <summary>The latest file verification task, or null if none is available.</summary>
        /// <remarks>Enable Verify After Save in Saven Settings to check files after writing.
        /// Await the task for the result. False indicates a verification or filesystem failure. A superseded pending result is canceled.</remarks>
        public Task<bool> LatestVerification
        {
            get
            {
                lock (SaveFileStorage.SyncRoot)
                    return SaveVerification.Find(ActiveStore._file.FilePath)?.Result;
            }
        }

        internal string TemporaryFilePath => ActiveStore._file.TemporaryPath;

        internal string FindRegistrationConflict(SaveStore other)
        {
            foreach (var path in RegistrationPaths)
                if (other.ClaimsRegistrationPath(path))
                    return path;

            foreach (var path in other.RegistrationPaths)
                if (ClaimsRegistrationPath(path))
                    return path;

            return null;
        }

        bool ClaimsRegistrationPath(string path)
            => _file.ClaimsRegistrationPath(path) || _cloudSync?.ClaimsRegistrationPath(path) == true
                || _recoveryStore?.ClaimsRegistrationPath(path) == true;

        IEnumerable<string> RegistrationPaths
        {
            get
            {
                yield return _file.FilePath;
                yield return _file.BackupPath;
                yield return _file.TemporaryPath;
                if (_recoveryStore != null)
                    foreach (var path in _recoveryStore.RegistrationPaths)
                        yield return path;
            }
        }

        internal void Delete()
        {
            lock (SaveFileStorage.SyncRoot)
            {
                _file.Delete();
                _recoveryStore?.Delete();
            }
        }

        internal void Reset()
        {
            lock (SaveFileStorage.SyncRoot)
            {
                _cloudSync.Reset(RemoveSaveFilesForReset);
                _startOverWritePending = false;
            }
        }

        void RemoveSaveFilesForReset()
        {
            var paths = _file.GetDeletePaths();
            if (_recoveryStore != null)
                paths = paths.Concat(_recoveryStore._file.GetDeletePaths());

            // Move within each directory so a failed Reset can restore the entire save set.
            var moved = new List<(string Original, string Staged)>();
            try
            {
                foreach (var path in paths)
                {
                    if (Directory.Exists(path))
                        throw new IOException("A directory occupies a save file path during Reset.");

                    var staged = Path.Combine(Path.GetDirectoryName(path), ".saven-reset-" + Guid.NewGuid().ToString("N"));
                    try
                    {
                        File.Move(path, staged);
                        moved.Add((path, staged));
                    }
                    catch (FileNotFoundException) { }
                    catch (DirectoryNotFoundException) { }
                }
            }
            catch (Exception resetError)
            {
                var errors = new List<Exception> { resetError };
                for (int i = moved.Count - 1; i >= 0; i--)
                {
                    try { File.Move(moved[i].Staged, moved[i].Original); }
                    catch (Exception error) when (IsWriteFailure(error)) { errors.Add(error); }
                }
                if (errors.Count > 1)
                    throw new IOException("Could not roll back all save files after Reset failed.", new AggregateException(errors));
                throw;
            }

            _file.ClearAfterDelete();
            _recoveryStore?._file.ClearAfterDelete();
            foreach (var (_, staged) in moved)
            {
                try { File.Delete(staged); }
                catch (Exception error) when (IsWriteFailure(error))
                {
                    Debug.LogWarning($"Saven: Could not remove a staged Reset file ({error.GetType().Name}).");
                }
            }
        }

        /// <summary>Writes the data synchronously on the calling thread.</summary>
        /// <remarks>Failures are logged and rethrown. If an earlier load failed in a way that leaves the existing save
        /// unreadable but intact, saving throws that load error to protect the save.</remarks>
        public void Save<T>(T data) where T : class
        {
            try
            {
                Save(data, SavenSaveTrigger.Manual);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                LogSaveFailure(error);
                throw;
            }
        }

        internal void LogSaveFailure(Exception error, bool pending = false)
        {
            var reason = error is SavenStorageFullException ? "storage is full" : error.GetType().Name;
            var message = $"Saven: Save failed for '{Path.GetFileName(_file.FilePath)}' ({reason}).";
            Debug.LogWarning(pending ? message + " The save is pending." : message);
        }

        internal void LogPendingLoadRecovery()
            => Debug.LogWarning($"Saven: '{Path.GetFileName(_file.FilePath)}' is awaiting load recovery. " +
                "Saving this model is blocked to protect the existing save. Call SavenManager.RecoverPendingLoadsAsync() for standard load recovery.");

        internal void LogImportFailure(string operation, Exception error)
            => Debug.LogWarning($"Saven: Import failed for '{Path.GetFileName(_file.FilePath)}' while {operation}.\n{error}");

        internal void Save<T>(T data, SavenSaveTrigger trigger) where T : class
        {
            if (data == null)
                throw new ArgumentNullException(nameof(data));

            lock (SaveFileStorage.SyncRoot)
            {
                _file.ThrowIfLoadBlocksSave();
                WritePrepared<T>(PrepareSnapshot(data), trigger);
            }
        }

        internal byte[] PrepareSnapshot<T>(T data) where T : class => _file.Format.PrepareSnapshot(data);

        internal bool HasImportDestination()
        {
            lock (SaveFileStorage.SyncRoot)
                return HasSaveFile() || HasStagedFile() || _recoveryStore?.HasStagedFile() == true;
        }

        bool HasStagedFile() => File.Exists(_file.TemporaryPath);

        internal bool TryCreateImportDestination<T>(T data) where T : class
        {
            lock (SaveFileStorage.SyncRoot)
            {
                if (HasImportDestination())
                    return false;

                try
                {
                    WritePrepared<T>(PrepareSnapshot(data), createOnly: true);
                    return true;
                }
                catch (IOException)
                {
                    // Check after the writer has cleaned up its own temporary file.
                    if (HasImportDestination())
                        return false;

                    throw;
                }
            }
        }

        long NextStartOverCount()
        {
            try
            {
                var count = _file.CurrentCount(out var readFailure);
                readFailure?.Throw();
                return checked(count + 1);
            }
            catch (SaveFileFormat.SaveProtectorReadException)
            {
                // The unreadable encrypted header is archived with the file. Start a new count.
                return 1;
            }
        }

        // Both start-over paths protect cloud progress before publishing defaults.
        internal bool TryWriteStartOver<T>(byte[] payload, bool importFailed, bool allowRecovery) where T : class
        {
            lock (SaveFileStorage.SyncRoot)
            {
                if (importFailed && HasImportDestination())
                    return false;

                var active = ActiveStore;
                // Automatic recovery can expose defaults even when their storage write fails.
                // Explicit load recovery already blocks cloud operations until it resolves.
                _startOverWritePending |= allowRecovery;
                _file.Format.ValidateProtector();
                _cloudSync.InvalidateForStartOver();
                long count = 1;
                try
                {
                    try
                    {
                        count = active.NextStartOverCount();
                        var bytes = _file.Format.Encode(payload, count);
                        if (importFailed)
                            active._file.Write(bytes, count, createOnly: true, validateBeforePublishing: true);
                        else
                            active._file.ArchiveAndWrite(bytes, count, preserveOnFailure: true);
                    }
                    catch (Exception error) when (allowRecovery && active == this && _recoveryStore != null &&
                        IsWriteFailure(error) && error is not SavenStorageFullException &&
                        !(error is IOException io && SavenStorageFullException.IsDiskFull(io)))
                    {
                        if (_recoveryStore.HasSaveFile() || _recoveryStore.HasStagedFile() ||
                            (importFailed && HasImportDestination()))
                            throw;

                        active = _recoveryStore;
                        active._file.Write(_file.Format.Encode(payload, count), count, createOnly: true,
                            validateBeforePublishing: true, preserveOnFailure: true);
                        Debug.LogWarning($"Saven: Started over in the recovery directory for '{Path.GetFileName(_file.FilePath)}' ({error.GetType().Name}).");
                    }
                }
                catch (IOException) when (importFailed)
                {
                    // Check after the writer has cleaned up its own temporary file.
                    if (!HasImportDestination())
                        throw;

                    // Another writer published the destination. Let the caller load it.
                    _startOverWritePending = false;
                    return false;
                }

                _file.LoadFailureBlockingSave = null;
                _startOverWritePending = false;
#if UNITY_EDITOR
                SaveStoreEditor.ObserveWrite<T>(active._file, SavenSaveTrigger.Manual);
                SaveStoreEditor.ObserveLoadOutcome(active._file, SaveStoreEditor.EditorLoadOutcome.StartedWithDefaults);
#endif
                return true;
            }
        }

        internal void ArchiveAndSave<T>(T data, SavenSaveTrigger trigger = SavenSaveTrigger.Manual) where T : class
        {
            if (data == null)
                throw new ArgumentNullException(nameof(data));

            lock (SaveFileStorage.SyncRoot)
            {
                var active = ActiveStore;
                if (active != this)
                {
                    active.ArchiveAndSave(data, trigger);
                    _file.LoadFailureBlockingSave = null;
                    return;
                }

                _file.Format.ValidateProtector();
                var count = checked(_file.CurrentCount(out var readFailure) + 1);
                readFailure?.Throw();
                _file.ArchiveAndWrite(_file.Format.Encode(PrepareSnapshot(data), count), count);
#if UNITY_EDITOR
                SaveStoreEditor.ObserveWrite<T>(_file, trigger);
                if (trigger != SavenSaveTrigger.CloudRestore)
                    SaveStoreEditor.ObserveLoadOutcome(_file, SaveStoreEditor.EditorLoadOutcome.StartedWithDefaults);
#endif
            }
        }

        internal void WritePrepared<T>(byte[] payload, SavenSaveTrigger trigger = SavenSaveTrigger.Manual,
            bool createOnly = false) where T : class
        {
            lock (SaveFileStorage.SyncRoot)
            {
                var active = WritableStore();
                _file.Format.ValidateProtector();
                var count = checked(active._file.CurrentCount(out var readFailure) + 1);
                Publish<T>(active, _file.Format.Encode(payload, count), count, trigger, createOnly, readFailure);
            }
        }

        SaveStore WritableStore()
        {
            _file.ThrowIfLoadBlocksSave();
            var active = ActiveStore;
            active._file.ThrowIfLoadBlocksSave();
            return active;
        }

        // Protectors and Editor serializers can require the game thread. Only the file I/O runs on the worker.
        internal Task<bool> StartBackgroundWrite<T>(byte[] payload, SavenSaveTrigger trigger) where T : class
        {
            if (!_file.Format.RequiresCallerThread)
                return Task.Run(() =>
                {
                    WritePrepared<T>(payload, trigger);
                    return true;
                });

            lock (SaveFileStorage.SyncRoot)
            {
                var active = WritableStore();
                _file.Format.ValidateProtector();
                var count = checked(active._file.CurrentCount(out var readFailure) + 1);
                var bytes = _file.Format.Encode(payload, count);
                var ticket = active._file.MarkPendingWrite();
                return Task.Run(() =>
                {
                    lock (SaveFileStorage.SyncRoot)
                    {
                        if (!active._file.TakePendingWrite(ticket) || active != WritableStore())
                            return false;
                        Publish<T>(active, bytes, count, trigger, createOnly: false, readFailure);
                        return true;
                    }
                });
            }
        }

        void Publish<T>(SaveStore active, byte[] bytes, long count, SavenSaveTrigger trigger, bool createOnly,
            ExceptionDispatchInfo readFailure) where T : class
        {
            active = Publish(active, bytes, count, createOnly, readFailure);
#if UNITY_EDITOR
            SaveStoreEditor.ObserveWrite<T>(active._file, trigger);
#endif
        }

        SaveStore Publish(SaveStore active, byte[] bytes, long count, bool createOnly,
            ExceptionDispatchInfo readFailure, bool preserveOnFailure = false)
        {
            try
            {
                readFailure?.Throw();
                active._file.Write(bytes, count, validateBeforePublishing: createOnly || preserveOnFailure,
                    allowRenameRecovery: !preserveOnFailure, createOnly: createOnly, preserveOnFailure: preserveOnFailure);
            }
            catch (Exception error) when (!createOnly && active == this && _recoveryStore != null &&
                IsWriteFailure(error) && error is not SavenStorageFullException)
            {
                try
                {
                    _recoveryStore._file.Write(bytes, count, validateBeforePublishing: true,
                        allowRenameRecovery: !preserveOnFailure, preserveOnFailure: preserveOnFailure);
                    active = _recoveryStore;
                }
                catch (Exception alternateError) when (IsWriteFailure(alternateError))
                {
                }
                if (active == this)
                    throw;

                Debug.LogWarning($"Saven: Saved '{Path.GetFileName(_file.FilePath)}' in the recovery directory after the primary write failed ({error.GetType().Name}).");
            }
            return active;
        }

#if UNITY_EDITOR
        internal bool UsesUnityJson => _file.Format.UsesUnityJson;

        internal (T Model, byte[] Fingerprint) ReadForEditor<T>() where T : class
        {
            lock (SaveFileStorage.SyncRoot)
                return SaveStoreEditor.Read<T>(ActiveStore._file);
        }

        internal T ReadSnapshotForEditor<T>(byte[] bytes) where T : class
            => SaveStoreEditor.ReadSnapshot<T>(_file, bytes);

        internal void SaveWithNamedSnapshot<T>(T data, string title) where T : class
        {
            lock (SaveFileStorage.SyncRoot)
            {
                Save(data, SavenSaveTrigger.NamedSnapshot);
                var savedPath = ActiveStore._file.FilePath;
                using var savedFile = File.OpenRead(savedPath);
                new NamedSaveSnapshots(savedPath).Create(title, savedFile);
            }
        }

        internal void CreateSnapshotForEditor(string name, byte[] fingerprint)
        {
            lock (SaveFileStorage.SyncRoot)
                SaveStoreEditor.CreateSnapshot(ActiveStore._file, name, fingerprint);
        }

        internal void RestoreSnapshotForEditor<T>(byte[] bytes, byte[] fingerprint) where T : class
        {
            lock (SaveFileStorage.SyncRoot)
                SaveStoreEditor.RestoreSnapshot<T>(ActiveStore._file, bytes, fingerprint);
        }

        internal void SaveFromEditor<T>(T model, byte[] fingerprint, Action<T> validate) where T : class
        {
            lock (SaveFileStorage.SyncRoot)
                SaveStoreEditor.Save(ActiveStore._file, model, fingerprint, validate);
        }
#endif

        /// <summary>Loads the save, falling back to backups when the primary file cannot be read.</summary>
        /// <param name="data">The loaded data, or null when the method returns false.</param>
        /// <param name="recoveredFromBackup">True when the data came from a backup.</param>
        /// <returns>True when a save was loaded. False when there is no save or the device encryption key is missing.</returns>
        /// <remarks>Throws when no copy of the save can be read, for example <see cref="InvalidDataException"/> for corrupt data.</remarks>
        public bool TryLoad<T>(out T data, out bool recoveredFromBackup) where T : class
        {
            SavenLoadStatus? status;
            Exception error;
            try
            {
                status = Load(out data, out error, reportFailure: false);
            }
            catch (Exception loadError) when (loadError is not OutOfMemoryException)
            {
                LogLoadResult(null, loadError, recoveryAvailable: true);
                throw;
            }
            LogLoadResult(status, error);
            recoveredFromBackup = status == SavenLoadStatus.RecoveredFromBackup;
            return data != null;
        }

        // A null status pairs with the error when no save could be read.
        internal SavenLoadStatus? Load<T>(out T data, out Exception loadError, bool recoverOrphanedTemporary = false)
            where T : class
            => Load(out data, out loadError, reportFailure: true, recoverOrphanedTemporary);

        SavenLoadStatus? Load<T>(out T data, out Exception loadError, bool reportFailure,
            bool recoverOrphanedTemporary = false) where T : class
        {
            lock (SaveFileStorage.SyncRoot)
            {
                try
                {
                    var active = ActiveStore;
                    Exception alternateError = null;
                    if (active != this)
                    {
                        var alternateStatus = active.Load(out data, out alternateError, recoverOrphanedTemporary);
                        if (data != null)
                        {
                            _file.LoadFailureBlockingSave = null;
                            loadError = alternateError;
                            return alternateStatus;
                        }

                        if (alternateError != null && alternateError is not InvalidDataException)
                            ExceptionDispatchInfo.Capture(alternateError).Throw();
                    }

                    data = _file.ReadWithRecovery<T>(out var status, out var recoveryError, out var recoveryPath,
                        out var migrated, out var count, recoverOrphanedTemporary);
                    if (status == SavenLoadStatus.NoSave)
                    {
                        if (alternateError != null)
                            ExceptionDispatchInfo.Capture(alternateError).Throw();
                        if (recoverOrphanedTemporary && active == this && _recoveryStore != null)
                        {
                            var alternateStatus = _recoveryStore.Load(out data, out alternateError, recoverOrphanedTemporary: true);
                            if (alternateError != null)
                                ExceptionDispatchInfo.Capture(alternateError).Throw();
                            if (data != null)
                            {
                                _file.LoadFailureBlockingSave = null;
                                loadError = null;
                                return alternateStatus;
                            }
                        }
                    }

                    var recoveredFromBackup = status == SavenLoadStatus.RecoveredFromBackup;
                    var metadataPath = recoveredFromBackup ? recoveryPath : _file.FilePath;
                    _file.RememberCount(data == null ? null : count, recoveredFromBackup,
                        recoveredFromBackup ? metadataPath : null);
                    // The next save still targets the recovery directory if its files exist but failed to load.
                    if (active != this && data != null)
                        active._file.RememberCount(count, fromBackup: true, metadataPath: metadataPath);
                    _file.LoadFailureBlockingSave = null;
#if UNITY_EDITOR
                    // The on-disk file still uses the older model until the next write.
                    if (data != null && !migrated)
                        SaveStoreEditor.ObserveSave<T>(_file, written: false);
                    if (status == SavenLoadStatus.RecoveredFromBackup)
                        SaveStoreEditor.ObserveLoadOutcome(_file, SaveStoreEditor.EditorLoadOutcome.RecoveredFromBackup, recoveryPath);
                    else if (status == SavenLoadStatus.RecoveredFromTemporary)
                        SaveStoreEditor.ObserveLoadOutcome(_file, SaveStoreEditor.EditorLoadOutcome.RecoveredFromTemporary, recoveryPath);
#endif
                    loadError = recoveryError;
                    return status;
                }
                catch (Exception error) when (error is not (OutOfMemoryException or SaveFileFormat.SaveProtectorValidationException) &&
                    (reportFailure || error is InvalidDataException or NotSupportedException or CryptographicException
                        or SaveFileFormat.SaveProtectorReadException))
                {
                    _file.LoadFailureBlockingSave = error is InvalidDataException ? null : ExceptionDispatchInfo.Capture(error);
                    var throwError = !reportFailure && error.InnerException is not DeviceSaveProtector.MissingKeyException;
                    if (!throwError || error is SavenEncryptionMismatchException)
                        _file.ClearRecoverySelection();
                    if (throwError)
                        throw;

                    data = null;
                    loadError = error;
#if UNITY_EDITOR
                    if (!reportFailure)
                        SaveStoreEditor.ObserveLoadOutcome(_file, SaveStoreEditor.EditorLoadOutcome.MissingDeviceKey);
#endif
                    return null;
                }
            }
        }

        internal void LogLoadResult(SavenLoadStatus? status, Exception error, bool recoveryAvailable = false)
        {
            var outcome = status switch
            {
                SavenLoadStatus.RecoveredFromBackup => "Recovered from a backup",
                SavenLoadStatus.RecoveredFromTemporary => "Recovered from a temporary save",
                SavenLoadStatus.DefaultedAfterInvalidData => "Started with default data",
                null => "Load failed",
                _ => null
            };
            if (outcome == null)
                return;

            if (error is NotSupportedException { InnerException: SaveFileFormat.SerializerMismatchException mismatch })
            {
                var mismatchMessage = $"Saven: {outcome} for '{Path.GetFileName(_file.FilePath)}'. {mismatch.Message}";
                if (recoveryAvailable || status == SavenLoadStatus.DefaultedAfterInvalidData)
                    Debug.LogWarning(mismatchMessage);
                else
                    Debug.LogError(mismatchMessage);
                return;
            }

            var reason = error switch
            {
                null => "primary save was missing",
                InvalidDataException { InnerException: DeviceSaveProtector.MissingKeyException } => "device save key was missing",
                InvalidDataException { InnerException: DeviceSaveProtector.AuthenticationException } => "encrypted save authentication failed",
                InvalidDataException => "save data was invalid",
                PlatformNotSupportedException => "save format is unavailable on this platform",
                SaveFileFormat.SchemaMigrationException migration => migration.Message,
                SavenEncryptionMismatchException => "the save encryption format differs",
                NotSupportedException => "save format or schema is incompatible",
                CryptographicException => "device save key could not be used",
                UnauthorizedAccessException => "access to the save was denied",
                IOException => "a storage I/O error occurred",
                _ => error.GetType().Name
            };

            var message = $"Saven: {outcome} for '{Path.GetFileName(_file.FilePath)}' because {reason}.";
            if (recoveryAvailable || status == SavenLoadStatus.DefaultedAfterInvalidData ||
                error is null or InvalidDataException or NotSupportedException or CryptographicException)
                Debug.LogWarning(message);
            else
                Debug.LogError(message);
        }

        internal static bool IsPathSegment(string value)
        {
            return !string.IsNullOrWhiteSpace(value) && value != "." && value != ".."
                && value.IndexOfAny(s_invalidFileNameChars) < 0
                && value.IndexOfAny(s_disallowedPathChars) < 0;
        }
    }
}
