using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace Saven
{
    public enum SavenLoadStatus
    {
        NoSave,
        Loaded,
        RecoveredFromBackup,
        RecoveredFromTemporary,
        DefaultedAfterInvalidData,
        Imported
    }

    internal readonly struct PreparedBatchSave
    {
        public (byte[] Payload, long Version, Exception Error) Snapshot { get; }
        public ExceptionDispatchInfo Failure { get; }

        public PreparedBatchSave(byte[] payload, long version) : this() => Snapshot = (payload, version, null);
        public PreparedBatchSave(Exception error) : this() => Failure = ExceptionDispatchInfo.Capture(error);
    }

    public sealed class SaveSession<T> where T : class
    {
        /// <summary>Raised before snapshot capture. In a batch, all models receive this notification before any batch snapshot is captured.</summary>
        public event Action BeforeSave;

        /// <summary>
        /// Raised with <c>true</c> after the snapshot is written, or with <c>false</c>
        /// if a <see cref="BeforeSave"/> handler, snapshot capture, or the write throws.
        /// </summary>
        public event Action<bool> SaveCompleted;

        /// <inheritdoc cref="SaveStore.LatestVerification"/>
        public Task<bool> LatestVerification => _store.LatestVerification;

        /// <summary>Whether a snapshot is held after a storage write failure.</summary>
        public bool HasPendingStorageSave => _pendingStorageSave.HasValue;

        internal Exception PendingStorageSaveError => _pendingStorageSave?.Error;

        internal bool HasSave() => _store.HasSave();

        readonly SaveStore _store;
        readonly Func<T> _captureSnapshot;

        (SavenLoadStatus Status, T Data)? _initialLoad;
        int _operationInProgress;
        Action _onIdle;

        readonly int _autoSaveSeconds;
        long _changeVersion;
        long _savedVersion;
        double _elapsed;
        readonly Queue<Action> _requests = new();
        (TaskCompletionSource<bool> Completion, bool RetryPending)? _lastQueuedSave;
        Task _activeAutoSave;
        (byte[] Payload, long Version, Exception Error)? _pendingStorageSave;

        public SaveSession(
            SaveStore store,
            Func<T> captureSnapshot,
            SavenAutoSaveInterval autoSaveInterval = SavenAutoSaveInterval.Off)
        {
            if (!Enum.IsDefined(typeof(SavenAutoSaveInterval), autoSaveInterval))
                throw new ArgumentOutOfRangeException(nameof(autoSaveInterval));

            _autoSaveSeconds = (int)autoSaveInterval;
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _captureSnapshot = captureSnapshot ?? throw new ArgumentNullException(nameof(captureSnapshot));
        }

        public (SavenLoadStatus Status, T Data) Initialize()
            => InitializeAsync(prepareModel: null, useWorker: false).GetAwaiter().GetResult();

        internal bool PreferWorkerDeserialization => _store.PreferWorkerDeserialization;

        /// <summary>
        /// Retries failed reads until the callback approves a fresh save. The original files are archived
        /// and the new data is saved before initialization completes.
        /// </summary>
        /// <param name="createDefault">Creates the model for a new save.</param>
        /// <param name="startOver">Returns true to start over or false to retry the read.</param>
        public Task<(SavenLoadStatus Status, T Data)> InitializeWithRecoveryAsync(
            Func<T> createDefault, Func<Exception, Task<bool>> startOver)
        {
            if (createDefault == null)
                throw new ArgumentNullException(nameof(createDefault));
            if (startOver == null)
                throw new ArgumentNullException(nameof(startOver));

            return InitializeAsync(data => data ?? createDefault(), useWorker: false, startOver);
        }

        internal async Task<(SavenLoadStatus Status, T Data)> InitializeAsync(Func<T, T> prepareModel, bool useWorker,
            Func<Exception, Task<bool>> startOver = null, ISavenImporter<T> importer = null, bool allowImport = false)
        {
            BeginOperation();
            try
            {
                if (_initialLoad.HasValue)
                    return _initialLoad.Value;

                var retrying = false;
                var importAttempted = false;
                var recoverOrphanedTemporary = allowImport && importer != null;
                while (true)
                {
                    var (status, data, loadError) = useWorker
                        ? await Task.Run(() => Load(recoverOrphanedTemporary))
                        : Load(recoverOrphanedTemporary);
                    var importFailed = false;
                    if (status == SavenLoadStatus.NoSave && importer != null)
                    {
                        if (!allowImport)
                            throw new InvalidOperationException("Use InitializeAsync() to import a legacy save.");

                        (status, data, loadError) = await ImportAsync(importer, prepareModel, importAttempted);
                        importAttempted = true;
                        if (status == SavenLoadStatus.Imported)
                        {
                            _initialLoad = (status.Value, data);
                            return _initialLoad.Value;
                        }

                        // A destination appeared during import. Read it through normal recovery.
                        if (!status.HasValue && loadError == null)
                            continue;

                        importFailed = loadError != null;
                    }

                    if (status.HasValue)
                    {
                        _store.LogLoadResult(status, loadError);
                        _initialLoad = (status.Value, prepareModel == null ? data : prepareModel(data));
                        if (retrying && status is SavenLoadStatus.Loaded or SavenLoadStatus.NoSave)
                            Debug.Log($"Saven: Load retry for '{Path.GetFileName(_store.FilePath)}' completed with {status}.");
                        return _initialLoad.Value;
                    }

                    if (!retrying && !importFailed)
                        _store.LogLoadResult(status, loadError, recoveryAvailable: startOver != null && loadError is not SaveFileFormat.SchemaMigrationException);
                    if (startOver == null || (!importFailed && loadError is SaveFileFormat.SchemaMigrationException))
                        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(loadError).Throw();
                    if (!await startOver(loadError))
                    {
                        importAttempted = false;
                        retrying = true;
                        await Task.Yield();
                        continue;
                    }

                    T initialData;
                    try
                    {
                        if (importFailed && _store.HasImportDestination())
                            continue;

                        initialData = prepareModel(null);
                        if (importFailed)
                        {
                            if (!_store.TryCreateImportDestination(initialData))
                                continue;
                        }
                        else
                            _store.ArchiveAndSave(initialData);
                    }
                    catch (Exception error)
                    {
                        if (importFailed)
                            _store.LogImportFailure("saving the initial data after Start Over", error);
                        else
                            Debug.LogWarning($"Saven: Could not start with default data for '{Path.GetFileName(_store.FilePath)}' ({error.GetType().Name}).");
                        throw;
                    }
                    _initialLoad = (SavenLoadStatus.DefaultedAfterInvalidData, initialData);
                    _store.LogLoadResult(_initialLoad.Value.Status, loadError);
                    return _initialLoad.Value;
                }
            }
            finally
            {
                Volatile.Write(ref _operationInProgress, 0);
            }
        }

        async Task<(SavenLoadStatus? Status, T Data, Exception Error)> ImportAsync(ISavenImporter<T> importer,
            Func<T, T> prepareModel, bool importAttempted)
        {
            if (importAttempted)
            {
                var error = new IOException("The destination save changed during import. Retry initialization.");
                _store.LogImportFailure("checking the destination", error);
                return (null, null, error);
            }

            var operation = "reading or converting the legacy save";
            try
            {
                var data = await importer.TryImportAsync();
                if (_store.HasImportDestination())
                    return default;
                if (data == null)
                    return (SavenLoadStatus.NoSave, null, null);

                operation = "preparing the imported model";
                data = prepareModel == null ? data : prepareModel(data);
                operation = "saving the imported data";
                return _store.TryCreateImportDestination(data)
                    ? (SavenLoadStatus.Imported, data, null)
                    : default;
            }
            catch (Exception error) when (error is not OutOfMemoryException && _store.HasImportDestination())
            {
                _store.LogImportFailure(operation, error);
                return default;
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                _store.LogImportFailure(operation, error);
                return (null, null, error);
            }
        }

        (SavenLoadStatus? Status, T Data, Exception Error) Load(bool recoverOrphanedTemporary)
        {
            var status = _store.Load<T>(out var data, out var error, recoverOrphanedTemporary);
            return (status, data, error);
        }

        /// <summary>Call on the game thread when the game state changes.</summary>
        public void MarkDirty() => _changeVersion++;

        /// <summary>Call on the game thread with unscaled elapsed seconds during play.</summary>
        public Task UpdateAutoSave(double unscaledDeltaSeconds)
        {
            if (_autoSaveSeconds == 0 || !_initialLoad.HasValue || _changeVersion == _savedVersion)
                return Task.CompletedTask;

            _elapsed += unscaledDeltaSeconds;
            if (_elapsed < _autoSaveSeconds)
                return Task.CompletedTask;

#if UNITY_WEBGL && !UNITY_EDITOR
            return RequestSaveAsync(SavenSaveTrigger.AutoSave);
#else
            if (!Application.isPlaying || SynchronizationContext.Current == null)
                return RequestSaveAsync(SavenSaveTrigger.AutoSave);

            if (_activeAutoSave != null && !_activeAutoSave.IsCompleted)
                return _activeAutoSave;
            if (Interlocked.CompareExchange(ref _operationInProgress, 1, 0) != 0)
                return Task.CompletedTask;

            _activeAutoSave = RunAutoSaveAsync();
            return _activeAutoSave;
#endif
        }

        async Task RunAutoSaveAsync()
        {
            try
            {
                await WriteSnapshotAsync(backgroundWrite: true, SavenSaveTrigger.AutoSave);
            }
            finally
            {
                try
                {
                    RunPendingRequests();
                }
                finally
                {
                    FinishOperation();
                }
            }
        }

        /// <summary>
        /// Requests a save on the game thread. Consecutive save requests during a save share a queued write.
        /// The task completes after writing. An idle session writes synchronously.
        /// </summary>
        public Task RequestSaveAsync() => RequestSaveAsync(SavenSaveTrigger.Manual);

        /// <summary>Retries the held snapshot without recapturing game state.</summary>
        public Task RetryPendingStorageSaveAsync() => HasPendingStorageSave
            ? RequestSaveAsync(SavenSaveTrigger.Manual, retryPending: true)
            : Task.CompletedTask;

        internal Task RequestSaveAsync(SavenSaveTrigger trigger, bool retryPending = false)
        {
            if (!_initialLoad.HasValue)
                return Task.FromException(new InvalidOperationException("Initialize the save session before saving."));

            if (_lastQueuedSave is { } queued && queued.RetryPending == retryPending)
                return queued.Completion.Task;

            var request = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _lastQueuedSave = (request, retryPending);
            return EnqueueRequest(() =>
            {
                if (_lastQueuedSave?.Completion == request)
                    _lastQueuedSave = null;

                if (!retryPending || HasPendingStorageSave)
                    WriteSnapshot(trigger, retryPending);
            }, request);
        }

        internal void RunWhenIdle(Action continuation)
        {
            if (Volatile.Read(ref _operationInProgress) == 0)
                continuation();
            else
                _onIdle += continuation;
        }

        internal Exception InvokeBeforeBatchSave()
        {
            try
            {
                BeforeSave?.Invoke();
                return null;
            }
            catch (Exception error)
            {
                return error;
            }
        }

        internal PreparedBatchSave CaptureBatchSave(Exception callbackError)
        {
            if (callbackError != null)
                return new PreparedBatchSave(callbackError);

            try
            {
                var save = CaptureStorageSave();
                // A custom serializer may reuse its buffer when another model is captured.
                return new PreparedBatchSave((byte[])save.Payload.Clone(), save.Version);
            }
            catch (Exception error)
            {
                return new PreparedBatchSave(error);
            }
        }

        internal Task RequestBatchSaveAsync(SavenSaveTrigger trigger, PreparedBatchSave batchSave)
        {
            _lastQueuedSave = null;
            var request = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            return EnqueueRequest(() =>
                WriteSnapshotAsync(backgroundWrite: false, trigger, batchSave: batchSave).GetAwaiter().GetResult(),
                request);
        }

#if UNITY_EDITOR
        internal Task RequestNamedSnapshotAsync(string title)
        {
            if (!_initialLoad.HasValue)
                return Task.FromException(new InvalidOperationException("Initialize the save session before saving."));

            title = NamedSaveSnapshots.NormalizeTitle(title);
            // Save requests on either side of a named snapshot must keep their queue order.
            _lastQueuedSave = null;
            var request = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            return EnqueueRequest(() => WriteSnapshotAsync(backgroundWrite: false, SavenSaveTrigger.NamedSnapshot, title).GetAwaiter().GetResult(), request);
        }
#endif

        internal Task RequestResetAsync(Func<T> createDefault, Action<T> applyReset, Func<Exception> getResetBlockError)
        {
            // A reset separates save requests on either side of it.
            _lastQueuedSave = null;
            var request = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            return EnqueueRequest(() =>
            {
                if (getResetBlockError?.Invoke() is { } error)
                    throw error;

                var model = createDefault();
                _store.Delete();
                _pendingStorageSave = null;
                _initialLoad = (SavenLoadStatus.NoSave, null);
                _savedVersion = _changeVersion;
                _elapsed = 0;
                applyReset(model);
            }, request);
        }

        Task EnqueueRequest(Action operation, TaskCompletionSource<bool> request)
        {
            _requests.Enqueue(() =>
            {
                try
                {
                    operation();
                    request.SetResult(true);
                }
                catch (Exception error)
                {
                    request.SetException(error);
                }
            });

            if (Interlocked.CompareExchange(ref _operationInProgress, 1, 0) == 0)
            {
                try
                {
                    RunPendingRequests();
                }
                finally
                {
                    FinishOperation();
                }
            }

            return request.Task;
        }

        public void Save() => Save(SavenSaveTrigger.Manual);

        internal void Save(SavenSaveTrigger trigger)
        {
            BeginOperation();
            try
            {
                if (!_initialLoad.HasValue)
                    throw new InvalidOperationException("Initialize the save session before saving.");

                try
                {
                    WriteSnapshot(trigger);
                }
                finally
                {
                    RunPendingRequests();
                }
            }
            finally
            {
                FinishOperation();
            }
        }

        void RunPendingRequests()
        {
            while (_requests.Count != 0)
                _requests.Dequeue()();
        }

        void FinishOperation()
        {
            Volatile.Write(ref _operationInProgress, 0);
            var continuation = _onIdle;
            _onIdle = null;
            continuation?.Invoke();
        }

        void WriteSnapshot(SavenSaveTrigger trigger, bool retryPending = false)
            => WriteSnapshotAsync(backgroundWrite: false, trigger, retryPending: retryPending).GetAwaiter().GetResult();

#if UNITY_EDITOR
        async Task WriteSnapshotAsync(bool backgroundWrite, SavenSaveTrigger trigger, string title = null,
            bool retryPending = false, PreparedBatchSave? batchSave = null)
#else
        async Task WriteSnapshotAsync(bool backgroundWrite, SavenSaveTrigger trigger, bool retryPending = false,
            PreparedBatchSave? batchSave = null)
#endif
        {
            _elapsed = 0;
            try
            {
#if UNITY_EDITOR
                if (title != null)
                {
                    BeforeSave?.Invoke();
                    var version = _changeVersion;
                    _store.SaveWithNamedSnapshot(_captureSnapshot(), title);
                    _savedVersion = version;
                }
                else
#endif
                {
                    var usePending = _pendingStorageSave.HasValue && retryPending;
                    var save = usePending ? _pendingStorageSave.Value : ResolveSnapshot(batchSave);
                    try
                    {
                        if (backgroundWrite)
                            await Task.Run(() => _store.WritePrepared<T>(save.Payload, trigger));
                        else
                            _store.WritePrepared<T>(save.Payload, trigger);
                    }
                    catch (Exception error) when (SaveStore.IsWriteFailure(error))
                    {
                        var firstFailure = !_pendingStorageSave.HasValue;
                        // A custom serializer may reuse its output buffer on the next save.
                        _pendingStorageSave = (usePending || batchSave.HasValue ? save.Payload : (byte[])save.Payload.Clone(),
                            save.Version, error);
                        if (firstFailure)
                            _store.LogSaveFailure(error, pending: true);
                        throw;
                    }

                    var recoveredSave = _pendingStorageSave.HasValue;
                    _pendingStorageSave = null;
                    _savedVersion = save.Version;
                    if (recoveredSave)
                        Debug.Log($"Saven: Pending save written for '{Path.GetFileName(_store.FilePath)}'.");
                }
            }
            catch (Exception saveError)
            {
                if (!ReferenceEquals(_pendingStorageSave?.Error, saveError))
                    _store.LogSaveFailure(saveError);
                try
                {
                    SaveCompleted?.Invoke(false);
                }
                catch (Exception notificationError)
                {
                    throw new AggregateException(saveError, notificationError);
                }

                throw;
            }

            SaveCompleted?.Invoke(true);
        }

        (byte[] Payload, long Version, Exception Error) ResolveSnapshot(PreparedBatchSave? batchSave)
        {
            if (batchSave is { } prepared)
            {
                prepared.Failure?.Throw();
                return prepared.Snapshot;
            }

            BeforeSave?.Invoke();
            return CaptureStorageSave();
        }

        (byte[] Payload, long Version, Exception Error) CaptureStorageSave()
        {
            var version = _changeVersion;
            return (_store.PrepareSnapshot(_captureSnapshot()), version, null);
        }

        void BeginOperation()
        {
            if (Interlocked.CompareExchange(ref _operationInProgress, 1, 0) != 0)
                throw new InvalidOperationException("A save session operation is already in progress.");
        }
    }
}
