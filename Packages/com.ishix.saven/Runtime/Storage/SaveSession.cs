using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace Saven
{
    /// <summary>How a model was obtained when it was loaded, recovered, reset, or restored.</summary>
    public enum SavenLoadStatus
    {
        /// <summary>No save was found, so the model starts from its defaults. Also set after a reset.</summary>
        NoSave,
        /// <summary>The primary save file was loaded.</summary>
        Loaded,
        /// <summary>The primary save could not be read, so a backup was loaded.</summary>
        RecoveredFromBackup,
        /// <summary>An interrupted write was recovered from a temporary file. This can also happen before
        /// an import when the first save was interrupted and only the temporary file exists.</summary>
        RecoveredFromTemporary,
        /// <summary>Recovery started over with defaults. A failed storage write can still be pending.</summary>
        DefaultedAfterInvalidData,
        /// <summary>No save existed, so the model was imported from a legacy source by an importer and saved.</summary>
        Imported,
        /// <summary>Loading failed and the save awaits a recovery choice. The model holds defaults and saving is blocked.</summary>
        RecoveryPending,
        /// <summary>The model was replaced by a restored cloud save.</summary>
        RestoredFromCloud
    }

    internal readonly struct PreparedBatchSave
    {
        public (byte[] Payload, long Version, Exception Error) Snapshot { get; }
        public ExceptionDispatchInfo Failure { get; }

        public PreparedBatchSave(byte[] payload, long version) : this() => Snapshot = (payload, version, null);
        public PreparedBatchSave(Exception error) : this() => Failure = ExceptionDispatchInfo.Capture(error);
    }

    /// <summary>Loads and saves one model through a <see cref="SaveStore"/>, queuing save requests and optionally saving at intervals.</summary>
    /// <remarks>Call members on the game thread. <see cref="SavenService"/> creates a session for each registered save.</remarks>
    public sealed class SaveSession<T> where T : class
    {
        /// <summary>Raised before snapshot capture. In a batch, all models receive this notification before any batch snapshot is captured.</summary>
        public event Action BeforeSave;

        /// <summary>
        /// Raised with <c>true</c> after the snapshot is written, or with <c>false</c>
        /// if a <see cref="BeforeSave"/> handler, snapshot capture, or the write throws.
        /// </summary>
        public event Action<bool> SaveCompleted;

        /// <summary>Raised on the game thread with the original exception for each failed save attempt.</summary>
        public event Action<Exception> SaveFailed;

        /// <inheritdoc cref="SaveStore.LatestVerification"/>
        public Task<bool> LatestVerification => _store.LatestVerification;

        /// <summary>Whether data from a failed write is available to retry.</summary>
        public bool HasPendingStorageSave => _pendingStorageSave.HasValue;

        internal string FilePath => _store.FilePath;

        internal Exception PendingStorageSaveError => _pendingStorageSave?.Error;

        internal bool HasSaveFile() => _store.HasSaveFile();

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
        Action _finishBackgroundWrite;
        long? _backgroundWriteVersion;
        (byte[] Payload, long Version, Exception Error)? _pendingStorageSave;

        /// <summary>Creates a session for a store.</summary>
        /// <param name="store">The store to read and write.</param>
        /// <param name="captureSnapshot">Returns the model to write. Called on the game thread for each save.</param>
        /// <param name="autoSaveInterval">How long <see cref="TickAutoSave"/> waits after a change before saving.</param>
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

        /// <summary>Loads the save synchronously, recovering from a backup when needed.</summary>
        /// <returns>The load status and the model. The model is null when the status is <see cref="SavenLoadStatus.NoSave"/>.</returns>
        /// <remarks>Later calls return the first result. Throws the load error when no copy of the save can be read,
        /// and <see cref="InvalidOperationException"/> while another operation on this session is running.</remarks>
        public (SavenLoadStatus Status, T Data) Initialize()
            => InitializeAsync(prepareModel: null, useWorker: false).GetAwaiter().GetResult();

        internal bool PreferWorkerDeserialization => _store.PreferWorkerDeserialization;

        /// <summary>
        /// Loads the save or creates a default model if no save exists. On a recoverable read failure,
        /// asks whether to retry or archive the original files and save fresh defaults.
        /// </summary>
        /// <param name="createDefault">Creates the model for a new save.</param>
        /// <param name="startOver">Return true to start over or false to retry. Each failed retry can prompt another choice.</param>
        /// <exception cref="SavenEncryptionMismatchException">The encryption format differs. The callback is skipped.</exception>
        /// <exception cref="NotSupportedException">A registered schema conversion failed. The callback is skipped.</exception>
        public Task<(SavenLoadStatus Status, T Data)> InitializeWithRecoveryAsync(
            Func<T> createDefault, Func<Exception, Task<bool>> startOver)
        {
            if (createDefault == null)
                throw new ArgumentNullException(nameof(createDefault));
            if (startOver == null)
                throw new ArgumentNullException(nameof(startOver));

            return InitializeAsync(data => data ?? createDefault(), useWorker: false, startOver);
        }

        internal enum LoadFailurePolicy
        {
            ThrowOrPrompt,
            Defer,
            StartOver
        }

        internal Exception PendingLoadError { get; private set; }
        bool _failedImport;
        bool _pendingStartOver;

        internal async Task<(SavenLoadStatus Status, T Data)> InitializeAsync(Func<T, T> prepareModel, bool useWorker,
            Func<Exception, Task<bool>> startOver = null, ISavenAsyncImporter<T> asyncImporter = null,
            ISavenImporter<T> importer = null, LoadFailurePolicy failurePolicy = LoadFailurePolicy.ThrowOrPrompt)
        {
            BeginOperation();
            try
            {
                if (_initialLoad.HasValue)
                    return _initialLoad.Value;

                var retriedRead = false;
                while (true)
                {
                    var (status, data, error, importFailed) = await ReadAsync(prepareModel, useWorker, asyncImporter, importer);
                    if (status.HasValue)
                    {
                        _store.LogLoadResult(status, error);
                        if (status != SavenLoadStatus.Imported && prepareModel != null)
                            data = prepareModel(data);
                        PendingLoadError = null;
                        _initialLoad = (status.Value, data);
                        return _initialLoad.Value;
                    }

                    if (!importFailed)
                        _store.LogLoadResult(null, error, recoveryAvailable: failurePolicy != LoadFailurePolicy.ThrowOrPrompt || startOver != null);

                    if (error is SavenEncryptionMismatchException)
                        ExceptionDispatchInfo.Capture(error).Throw();

                    if (failurePolicy == LoadFailurePolicy.StartOver)
                    {
                        if (!importFailed && !retriedRead && SaveStore.IsWriteFailure(error))
                        {
                            retriedRead = true;
                            continue;
                        }

                        StartOverAutomatically(prepareModel(null), importFailed, error);
                        return _initialLoad.Value;
                    }

                    if (failurePolicy == LoadFailurePolicy.Defer)
                    {
                        // Leave the session uninitialized for writes until recovery publishes a model.
                        _failedImport = importFailed;
                        PendingLoadError = error;
                        return (SavenLoadStatus.RecoveryPending, null);
                    }

                    if (startOver == null || error is SaveFileFormat.SchemaMigrationException)
                        ExceptionDispatchInfo.Capture(error).Throw();
                    if (await startOver(error))
                    {
                        var model = prepareModel(null);
                        if (TryStartOver(model, importFailed, error))
                            return _initialLoad.Value;
                    }
                    await Task.Yield();
                }
            }
            finally
            {
                FinishOperation();
            }
        }

        async Task<(SavenLoadStatus? Status, T Data, Exception Error, bool ImportFailed)> ReadAsync(
            Func<T, T> prepareModel, bool useWorker, ISavenAsyncImporter<T> asyncImporter,
            ISavenImporter<T> importer)
        {
            var hasImporter = importer != null || asyncImporter != null;
            var importAttempted = false;
            while (true)
            {
                var (status, data, error) = useWorker
                    ? await Task.Run(Load)
                    : Load();
                if (status != SavenLoadStatus.NoSave || !hasImporter)
                    return (status, data, error, false);

                (status, data, error) = await ImportAsync(asyncImporter, importer, prepareModel, importAttempted);
                if (status.HasValue || error != null)
                    return (status, data, error, error != null);
                // A destination appeared during import. Read it through normal recovery.
                importAttempted = true;
            }
        }

        void StartOverAutomatically(T defaults, bool importFailed, Exception error)
        {
            _failedImport = importFailed;
            var payload = _store.PrepareSnapshot(defaults);
            try
            {
                CompleteStorageWrite(() => WriteStartOver(payload), (payload, _changeVersion, null), ownsPayload: false);
            }
            catch (Exception writeError) when (ReferenceEquals(_pendingStorageSave?.Error, writeError))
            {
                // Even a later manual save must preserve the original before publishing new data.
                _pendingStartOver = true;
            }

            Debug.LogError($"Saven: Starting over automatically for '{Path.GetFileName(_store.FilePath)}' after load failure ({error.GetType().Name}).");
            PendingLoadError = null;
            _initialLoad = (SavenLoadStatus.DefaultedAfterInvalidData, defaults);
        }

        void WriteStartOver(byte[] payload)
        {
            if (!_store.TryWriteStartOver<T>(payload, _failedImport, allowRecovery: true))
                throw new IOException("The destination save changed during import.");
            _pendingStartOver = false;
        }

        internal bool StartOver(Func<T> createDefault, out T model)
        {
            BeginOperation();
            try
            {
                if (_failedImport && _store.HasImportDestination())
                {
                    model = null;
                    return false;
                }
                model = createDefault();
                return TryStartOver(model, _failedImport, PendingLoadError);
            }
            finally
            {
                FinishOperation();
            }
        }

        bool TryStartOver(T model, bool importFailed, Exception error)
        {
            if (!_store.TryWriteStartOver<T>(_store.PrepareSnapshot(model), importFailed, allowRecovery: false))
                return false;

            _initialLoad = (SavenLoadStatus.DefaultedAfterInvalidData, model);
            PendingLoadError = null;
            _store.LogLoadResult(SavenLoadStatus.DefaultedAfterInvalidData, error);
            return true;
        }

        internal Task RestoreFromCloudAsync(T model, Func<T, T> prepareModel, Action<T> publish)
        {
            return RestoreFromCloudAsync(archive =>
            {
                var restored = prepareModel(model);
                if (archive)
                    _store.ArchiveAndSave(restored, SavenSaveTrigger.CloudRestore);
                else
                    _store.Save(restored, SavenSaveTrigger.CloudRestore);
                return restored;
            }, publish);
        }

        internal Task RestoreFromCloudBinaryAsync(byte[] binary, Func<T, T> prepareModel, Action<T> publish)
        {
            return RestoreFromCloudAsync(archive =>
            {
                var (model, count, savedUtc) = _store.ReadCloudBinary<T>(binary);
                var restored = prepareModel(model);
                _store.SaveCloudBinary(restored, count, savedUtc, archive);
                _savedVersion = _changeVersion;
                _elapsed = 0;
                return restored;
            }, publish);
        }

        Task RestoreFromCloudAsync(Func<bool, T> restore, Action<T> publish)
        {
            _lastQueuedSave = null;
            return EnqueueRequest(() =>
            {
                if (HasPendingStorageSave)
                    throw new InvalidOperationException("Finish the pending storage save before restoring from cloud.");
                var restored = restore(PendingLoadError != null);
                _initialLoad = (SavenLoadStatus.RestoredFromCloud, restored);
                PendingLoadError = null;
                _failedImport = false;
                publish(restored);
            }, new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously));
        }

        async Task<(SavenLoadStatus? Status, T Data, Exception Error)> ImportAsync(ISavenAsyncImporter<T> asyncImporter,
            ISavenImporter<T> importer, Func<T, T> prepareModel, bool importAttempted)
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
                var data = importer != null ? importer.TryImport() : await asyncImporter.TryImportAsync();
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
            catch (SaveFileFormat.SaveProtectorValidationException)
            {
                throw;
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

        (SavenLoadStatus? Status, T Data, Exception Error) Load()
        {
            var status = _store.Load<T>(out var data, out var error, recoverOrphanedTemporary: true);
            return (status, data, error);
        }

        /// <summary>Call on the game thread when the game state changes.</summary>
        public void MarkDirty() => _changeVersion++;

        /// <summary>
        /// Advances interval saving on the game thread. Observe the result through
        /// <see cref="SaveCompleted"/> and <see cref="SaveFailed"/>.
        /// </summary>
        public void TickAutoSave(double unscaledDeltaSeconds)
        {
            // Once a snapshot is in flight, only later changes start the next interval.
            if (_autoSaveSeconds == 0 || !_initialLoad.HasValue ||
                _changeVersion == (_backgroundWriteVersion ?? _savedVersion))
                return;

            _elapsed += unscaledDeltaSeconds;
            if (_elapsed < _autoSaveSeconds || Interlocked.CompareExchange(ref _operationInProgress, 1, 0) != 0)
                return;

            try
            {
                WriteSnapshot(SavenSaveTrigger.AutoSave, autoSaveTick: true);
            }
            finally
            {
                if (_finishBackgroundWrite == null)
                    RunPendingRequests();
            }
        }

        internal bool SynchronousWrites { get; set; }
        internal Action<bool> SaveRequestStateChanged { get; set; }

        bool CanWriteInBackground()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return false;
#else
            return !SynchronousWrites && Application.isPlaying && SynchronizationContext.Current != null;
#endif
        }

        /// <summary>
        /// Requests a save on the game thread. Consecutive requests during a save share a queued write.
        /// Captures the model on the game thread. In Play Mode, the file can be written on a worker thread.
        /// Await the returned task for write completion or failure.
        /// </summary>
        public Task RequestSaveAsync() => RequestSaveAsync(SavenSaveTrigger.Manual);

        /// <summary>Retries writing the data captured when saving failed. Later changes are excluded.</summary>
        /// <remarks>Await the task to detect write failures. It completes immediately if no retry is pending.</remarks>
        public Task RetryPendingStorageSaveAsync() => HasPendingStorageSave
            ? RequestSaveAsync(SavenSaveTrigger.Manual, retryPending: true)
            : Task.CompletedTask;

        internal Task RequestSaveAsync(SavenSaveTrigger trigger, bool retryPending = false)
        {
            if (!_initialLoad.HasValue)
                return Task.FromException(SaveUnavailableError());

            if (_lastQueuedSave is { } queued && queued.RetryPending == retryPending)
                return queued.Completion.Task;

            var request = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _lastQueuedSave = (request, retryPending);
            return EnqueueRequest(() =>
            {
                if (_lastQueuedSave?.Completion == request)
                    _lastQueuedSave = null;

                if (!retryPending || HasPendingStorageSave)
                    WriteSnapshot(trigger, request, retryPending: retryPending);
            }, request, trackSave: true);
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
                WriteSnapshot(trigger, request, batchSave: batchSave),
                request, trackSave: true);
        }

#if UNITY_EDITOR
        internal Task RequestNamedSnapshotAsync(string title)
        {
            if (!_initialLoad.HasValue)
                return Task.FromException(SaveUnavailableError());

            title = NamedSaveSnapshots.NormalizeTitle(title);
            // Save requests on either side of a named snapshot must keep their queue order.
            _lastQueuedSave = null;
            var request = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            return EnqueueRequest(() => WriteSnapshot(SavenSaveTrigger.NamedSnapshot, title: title), request, trackSave: true);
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
                _store.Reset();
                _pendingStorageSave = null;
                _pendingStartOver = false;
                _initialLoad = (SavenLoadStatus.NoSave, null);
                _savedVersion = _changeVersion;
                _elapsed = 0;
                applyReset(model);
            }, request);
        }

        Task EnqueueRequest(Action operation, TaskCompletionSource<bool> request, bool trackSave = false)
        {
            _requests.Enqueue(() =>
            {
                try
                {
                    operation();
                    if (_finishBackgroundWrite == null)
                        request.SetResult(true);
                }
                catch (Exception error)
                {
                    request.SetException(error);
                }
                finally
                {
                    if (trackSave && request.Task.IsCompleted)
                        SaveRequestStateChanged?.Invoke(false);
                }
            });

            var start = Interlocked.CompareExchange(ref _operationInProgress, 1, 0) == 0;
            // Reserve the queue position before notifying a handler that can request another save.
            if (trackSave)
                SaveRequestStateChanged?.Invoke(true);
            if (start)
                RunPendingRequests();

            return request.Task;
        }

        /// <summary>Captures and writes a snapshot synchronously on the calling thread.</summary>
        /// <remarks>Raises the save events and rethrows a failed write. Throws <see cref="InvalidOperationException"/>
        /// before initialization or while another operation on this session is running.</remarks>
        public void Save() => Save(SavenSaveTrigger.Manual);

        internal void Save(SavenSaveTrigger trigger)
        {
            if (trigger != SavenSaveTrigger.Pause)
            {
                SaveImmediately(trigger);
                return;
            }

            var previous = SynchronousWrites;
            SynchronousWrites = true;
            try
            {
                FlushBackgroundWrites();
                SaveImmediately(trigger);
            }
            finally
            {
                SynchronousWrites = previous;
            }
        }

        void SaveImmediately(SavenSaveTrigger trigger)
        {
            BeginOperation();
            try
            {
                if (!_initialLoad.HasValue)
                    throw new InvalidOperationException("Initialize the save session before saving.");

                WriteSnapshot(trigger);
            }
            finally
            {
                RunPendingRequests();
            }
        }

        void RunPendingRequests()
        {
            while (_finishBackgroundWrite == null)
            {
                if (_requests.Count == 0)
                {
                    FinishOperation();
                    return;
                }
                _requests.Dequeue()();
            }
        }

        // Join only file I/O. Its normal Unity continuation may not run before suspension.
        internal bool FlushBackgroundWrites()
        {
            if (_finishBackgroundWrite == null)
                return false;
            while (_finishBackgroundWrite != null)
                _finishBackgroundWrite();
            return true;
        }

        void FinishOperation()
        {
            Volatile.Write(ref _operationInProgress, 0);
            var continuation = _onIdle;
            _onIdle = null;
            continuation?.Invoke();
        }

        void WriteSnapshot(SavenSaveTrigger trigger, TaskCompletionSource<bool> request = null,
#if UNITY_EDITOR
            string title = null,
#endif
            bool retryPending = false, PreparedBatchSave? batchSave = null, bool autoSaveTick = false)
        {
            _elapsed = 0;
            try
            {
#if UNITY_EDITOR
                if (title != null)
                {
                    if (_pendingStartOver)
                        throw new InvalidOperationException("Retry the pending start-over write before creating a snapshot.");
                    BeforeSave?.Invoke();
                    var version = _changeVersion;
                    _store.SaveWithNamedSnapshot(_captureSnapshot(), title);
                    _savedVersion = version;
                }
                else
#endif
                {
                    var usePending = retryPending && HasPendingStorageSave;
                    var save = usePending ? _pendingStorageSave.Value : ResolveSnapshot(batchSave);
                    // Interval batches write on the game thread, even when they start after a queued save.
                    // A session's own interval save has no prepared batch and can use the worker.
                    if (!_pendingStartOver && (autoSaveTick || (request != null && trigger == SavenSaveTrigger.Manual)) &&
                        CanWriteInBackground())
                    {
                        // The next capture (even for another store) can reuse the serializer's buffer.
                        if (!usePending && !batchSave.HasValue)
                            save.Payload = (byte[])save.Payload.Clone();
                        StartBackgroundWrite(save, trigger, request);
                        return;
                    }

                    CompleteStorageWrite(() =>
                    {
                        if (_pendingStartOver)
                            WriteStartOver(save.Payload);
                        else
                            _store.WritePrepared<T>(save.Payload, trigger);
                    }, save, ownsPayload: usePending || batchSave.HasValue);
                }
            }
            catch (Exception error)
            {
                NotifySaveFailed(error);
                if (!autoSaveTick)
                    throw;
                return;
            }
            NotifySaveHandlers(SaveCompleted, true, nameof(SaveCompleted));
        }

        void StartBackgroundWrite((byte[] Payload, long Version, Exception Error) save, SavenSaveTrigger trigger,
            TaskCompletionSource<bool> request)
        {
            Task<bool> worker;
            try
            {
                worker = _store.StartBackgroundWrite<T>(save.Payload, trigger);
            }
            catch (Exception error)
            {
                // Preparation can fail before dispatch, and follows the same pending-save path as failed I/O.
                worker = Task.FromException<bool>(error);
            }
            _backgroundWriteVersion = save.Version;
            _finishBackgroundWrite = Finish;
            worker.GetAwaiter().OnCompleted(Finish);

            void Finish()
            {
                // Pause can join the worker before its posted main-thread callback runs.
                if (_finishBackgroundWrite != Finish)
                    return;
                _finishBackgroundWrite = null;
                _backgroundWriteVersion = null;
                try
                {
                    CompleteStorageWrite(() =>
                    {
                        if (!worker.GetAwaiter().GetResult())
                            _store.WritePrepared<T>(save.Payload, trigger);
                    }, save, ownsPayload: true);
                    NotifySaveHandlers(SaveCompleted, true, nameof(SaveCompleted));
                    request?.SetResult(true);
                }
                catch (Exception error)
                {
                    NotifySaveFailed(error);
                    request?.SetException(error);
                }
                finally
                {
                    // A null request is the standalone session's interval save.
                    if (request != null)
                        SaveRequestStateChanged?.Invoke(false);
                    RunPendingRequests();
                }
            }
        }

        void CompleteStorageWrite(Action write, (byte[] Payload, long Version, Exception Error) save, bool ownsPayload)
        {
            try
            {
                write();
            }
            catch (Exception error) when (SaveStore.IsWriteFailure(error))
            {
                var firstFailure = !HasPendingStorageSave;
                _pendingStorageSave = (ownsPayload ? save.Payload : (byte[])save.Payload.Clone(), save.Version, error);
                if (firstFailure)
                    _store.LogSaveFailure(error, pending: true);
                throw;
            }

            var recoveredSave = HasPendingStorageSave;
            _pendingStorageSave = null;
            _savedVersion = save.Version;
            if (recoveredSave)
                Debug.Log($"Saven: Pending save written for '{Path.GetFileName(_store.FilePath)}'.");
        }

        void NotifySaveFailed(Exception error)
        {
            // Schedule the next interval from the failure, even if the write took several frames.
            _elapsed = 0;
            if (!ReferenceEquals(_pendingStorageSave?.Error, error))
                _store.LogSaveFailure(error);
            NotifySaveHandlers(SaveCompleted, false, nameof(SaveCompleted));
            NotifySaveHandlers(SaveFailed, error, nameof(SaveFailed));
        }

        static void NotifySaveHandlers<TValue>(Action<TValue> handlers, TValue value, string eventName)
        {
            if (handlers == null)
                return;

            foreach (Action<TValue> handler in handlers.GetInvocationList())
            {
                try
                {
                    handler(value);
                }
                catch (Exception notificationError)
                {
                    Debug.LogWarning($"Saven: {eventName} handler threw {notificationError.GetType().Name}.");
                }
            }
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

        InvalidOperationException SaveUnavailableError() => PendingLoadError != null
            ? new InvalidOperationException("Resolve load recovery before saving this model.", PendingLoadError)
            : new InvalidOperationException("Initialize the save session before saving.");

        void BeginOperation()
        {
            if (Interlocked.CompareExchange(ref _operationInProgress, 1, 0) != 0)
                throw new InvalidOperationException("A save session operation is already in progress.");
        }
    }
}
