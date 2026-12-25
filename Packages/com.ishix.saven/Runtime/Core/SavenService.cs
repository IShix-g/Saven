using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Saven
{
    /// <summary>Owns registered saves. Call from the game thread.</summary>
    public sealed class SavenService
    {
        /// <summary>Raised after each save attempt for a registered model, with the model type and whether the write succeeded.</summary>
        public event Action<Type, bool> SaveCompleted;
        /// <summary>Raised on the Unity main thread when <see cref="IsSaving"/> changes.</summary>
        /// <remarks>
        /// Receives <c>true</c> when the first save is accepted and <c>false</c> when the last save request settles,
        /// after the per-model completion notifications. The end notification can arrive before awaiting
        /// <see cref="SaveAllAsync()"/> resumes. Both notifications can occur in one synchronous call.
        /// A save requested by a subscriber queues its state notifications behind the current notification.
        /// Use the event argument to handle each transition. <see cref="IsSaving"/> may already reflect a later transition.
        /// Subscribe and read <see cref="IsSaving"/> on the Unity main thread.
        /// </remarks>
        public event Action<bool> SavingStateChanged;

        internal event Action BeforeSaveAll;
        internal event Action StorageSavePending;

        readonly Func<Exception> _getResetBlockError;
        Dictionary<Type, Entry> _entries = new();
        bool _registrationClosed;
        bool _initializing;
        readonly Queue<Action> _afterBatchPreparation = new();
        bool _preparingBatch;
        bool _drainingDeferred;
        bool ShouldDefer => _preparingBatch || _drainingDeferred;
        (Type ModelType, Task Task) _lastDeferredSave;
        bool _capturingBatch;
        Task _queuedManualBatch;
        SavenConfiguration _configuration;
        int _saveRequestCount;
        readonly Queue<bool> _savingStateNotifications = new();
        bool _notifyingSavingState;

        /// <summary>Whether this service has accepted saves waiting to start or finish.</summary>
        /// <remarks>
        /// Includes individual and batch saves, auto-saves, write retries, pause and quit saves, and Editor named
        /// snapshots. Initialization, resets, cloud restores, rejected requests, and retries with no pending
        /// writes are excluded. An accepted batch with no registered models still counts while it is prepared.
        /// Read on the Unity main thread.
        /// </remarks>
        public bool IsSaving => _saveRequestCount > 0;

        /// <summary>True after initialization completes.</summary>
        public bool IsInitialized { get; private set; }

        /// <summary>Creates an empty service. Register saves, then initialize it.</summary>
        public SavenService() { }

        internal SavenService(Func<Exception> getResetBlockError) => _getResetBlockError = getResetBlockError;

        /// <summary>Registers a save for <typeparamref name="T"/> that starts from <c>new T()</c> when no save exists.</summary>
        /// <remarks>Register before initialization. Throws <see cref="InvalidOperationException"/> after initialization starts,
        /// when <typeparamref name="T"/> is already registered, or when another registered store uses the same files.</remarks>
        public void Register<T>(SaveStore store) where T : class, new()
            => Register(store, () => new T());

        /// <summary>Registers a save for <typeparamref name="T"/> with a factory for the default model.</summary>
        /// <param name="store">The store to read and write.</param>
        /// <param name="createDefault">Creates the model when there is no save, after a reset, and while the save awaits load recovery. Must not return null.</param>
        /// <remarks>Register before initialization. Throws <see cref="InvalidOperationException"/> after initialization starts,
        /// when <typeparamref name="T"/> is already registered, or when another registered store uses the same files.</remarks>
        public void Register<T>(SaveStore store, Func<T> createDefault) where T : class
            => Register(store, createDefault, asyncImporter: null);

        internal void Register<T>(SaveStore store, Func<T> createDefault, ISavenAsyncImporter<T> asyncImporter,
            ISavenImporter<T> importer = null) where T : class
        {
            if (_registrationClosed)
                throw new InvalidOperationException("Register saves before calling Initialize.");
            if (store == null)
                throw new ArgumentNullException(nameof(store));
            if (createDefault == null)
                throw new ArgumentNullException(nameof(createDefault));
            if (_entries.ContainsKey(typeof(T)))
                throw new InvalidOperationException($"A save for {typeof(T)} is already registered.");

            foreach (var entry in _entries.Values)
            {
                if (store.FindRegistrationConflict(entry.Store) is { } path)
                    throw new InvalidOperationException($"A registered save already uses {path}.");
            }

            _entries.Add(typeof(T), new Entry<T>(store, createDefault, asyncImporter, importer, NotifySaveCompleted, UpdateSavingState));
        }

        internal void ApplyConfiguration(SavenConfiguration configuration, Func<string, int, SaveStore> createStore,
            bool synchronous = false)
        {
            if (configuration == null)
                throw new ArgumentNullException(nameof(configuration));
            if (synchronous)
                ValidateSynchronousInitialization(configuration);
            if (_configuration == configuration)
                return;

            if (_registrationClosed)
                throw new InvalidOperationException("Register saves before calling Initialize.");

            var previousEntries = _entries;
            _entries = new Dictionary<Type, Entry>(previousEntries);

            try
            {
                configuration.Apply(this, createStore);
                _configuration = configuration;
            }
            catch
            {
                _entries = previousEntries;
                throw;
            }
        }

        internal void ValidateSynchronousInitialization(SavenConfiguration configuration = null)
        {
            if (configuration?.RequiresAsyncInitialization == true || _entries.Values.Any(entry => entry.HasAsyncImporter))
                throw new InvalidOperationException("An asynchronous importer is registered. Use ISavenImporter<T> with Initialize() or call InitializeAsync().");
            if (HasPendingLoadRecovery)
                throw new InvalidOperationException("Resolve pending load recovery before calling Initialize().");
        }

        /// <summary>Loads registered saves. After automatic recovery fails, preserves the original files and starts over with defaults.</summary>
        /// <exception cref="InvalidOperationException">An asynchronous importer is registered, initialization is in progress,
        /// or a completed asynchronous initialization is awaiting load recovery.</exception>
        /// <exception cref="SavenEncryptionMismatchException">A save uses a different encryption format.</exception>
        public void Initialize() => InitializeCoreAsync(useAsync: false).GetAwaiter().GetResult();

        /// <summary>Loads registered saves asynchronously. Saves awaiting recovery expose defaults.</summary>
        /// <remarks>On the Unity main thread, supported saves can be deserialized on a worker thread. Completes at once when already initialized.</remarks>
        /// <exception cref="SavenEncryptionMismatchException">A save uses a different encryption format.</exception>
        public Task InitializeAsync() => InitializeCoreAsync(useAsync: true);

        /// <summary>Loads registered saves, then asks how to recover each failed load or import.</summary>
        /// <param name="startOver">Return true to start over and save fresh defaults, or false to retry.
        /// Starting over archives unreadable Saven files and leaves legacy import sources untouched.
        /// The callback runs again if recovery is still pending. Pass null to defer recovery.</param>
        /// <remarks>Models are accessible during the callback. Saves awaiting recovery expose defaults.</remarks>
        public async Task InitializeAsync(Func<Exception, Task<bool>> startOver)
        {
            await InitializeAsync();
            if (startOver != null)
                await ResolvePendingLoadsAsync(startOver);
        }

        async Task InitializeCoreAsync(bool useAsync)
        {
            if (!useAsync)
                ValidateSynchronousInitialization();
            if (IsInitialized)
                return;

            if (_initializing)
                throw new InvalidOperationException("Saven initialization is already in progress.");

            var allowWorker = useAsync && System.Threading.SynchronizationContext.Current != null;
            _registrationClosed = true;
            _initializing = true;
            try
            {
                foreach (var entry in _entries.Values)
                    await entry.InitializeAsync(allowWorker, autoStartOver: !useAsync);

                IsInitialized = true;
            }
            finally
            {
                _initializing = false;
            }
        }

        /// <summary>True while any registered save awaits a load recovery choice.</summary>
        public bool HasPendingLoadRecovery
        {
            get
            {
                if (!IsInitialized)
                    return false;
                foreach (var entry in _entries.Values)
                    if (entry.PendingLoadError != null)
                        return true;
                return false;
            }
        }

        internal async Task ResolvePendingLoadsAsync(Func<Exception, Task<bool>> chooseStartOver,
            CancellationToken cancellationToken = default)
        {
            foreach (var entry in _entries.Values)
            {
                while (entry.PendingLoadError is { } error)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var startOver = await chooseStartOver(error);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (entry.PendingLoadError == error)
                        await entry.RecoverAsync(startOver);
                    if (entry.PendingLoadError != null)
                        await Task.Yield();
                }
            }
        }

        /// <summary>Retries the read or archives the failed save and writes fresh defaults.</summary>
        /// <returns>True once recovery is complete. Inspect the state's PendingLoadError after a failed retry.</returns>
        public async Task<bool> RecoverLoadAsync<T>(SavenLoadRecoveryAction action) where T : class
        {
            var entry = GetEntry<T>();
            if (action != SavenLoadRecoveryAction.Retry && action != SavenLoadRecoveryAction.StartOver)
                throw new ArgumentOutOfRangeException(nameof(action));
            if (entry.PendingLoadError != null)
                await entry.RecoverAsync(action == SavenLoadRecoveryAction.StartOver);
            return entry.PendingLoadError == null;
        }

        /// <summary>Saves the downloaded model locally, then makes it the current model.</summary>
        /// <remarks>Successful restoration clears pending load recovery for this model.</remarks>
        public Task RestoreFromCloudAsync<T>(T model) where T : class
        {
            if (model == null)
                throw new ArgumentNullException(nameof(model));
            if (ShouldDefer)
                return DeferUntilBatchPrepared(() => GetEntry<T>().RestoreFromCloudAsync(model));
            return GetEntry<T>().RestoreFromCloudAsync(model);
        }

        /// <summary>Restores the original download and uses it as the baseline for future sync comparisons.</summary>
        /// <remarks>Call on the game thread. Changes to the comparison model do not affect the restored save.
        /// Successful restoration retains the binary's save count and UTC timestamp and clears pending load recovery.</remarks>
        public Task RestoreFromCloudAsync<T>(SavenCloudSave<T> cloudSave) where T : class
        {
            if (cloudSave == null)
                throw new ArgumentNullException(nameof(cloudSave));
            return RestoreCloudSnapshotAsync<T>(cloudSave.Binary);
        }

        /// <summary>Validates and restores a cloud save and uses it as the baseline for future sync comparisons.</summary>
        /// <remarks>Call on the game thread. Once the local save and sync information are written,
        /// Saven replaces the current model and raises <see cref="SaveState{T}.Reloaded"/>.
        /// Successful restoration retains the binary's save count and UTC timestamp and clears pending load recovery.</remarks>
        public Task RestoreFromCloudBinaryAsync<T>(byte[] binary) where T : class
        {
            if (binary == null)
                throw new ArgumentNullException(nameof(binary));
            // The caller can reuse the download buffer while this operation is queued.
            return RestoreCloudSnapshotAsync<T>((byte[])binary.Clone());
        }

        Task RestoreCloudSnapshotAsync<T>(byte[] snapshot) where T : class => ShouldDefer
            ? DeferUntilBatchPrepared(() => GetEntry<T>().RestoreFromCloudBinaryAsync(snapshot))
            : GetEntry<T>().RestoreFromCloudBinaryAsync(snapshot);

        /// <summary>Validates a cloud binary and reads its model, save count and UTC timestamp.</summary>
        /// <remarks>
        /// Call on the game thread after initialization. Applies the registered schema migration and leaves
        /// the local model, files and sync point untouched. Available while the model is awaiting load recovery.
        /// Invalid or unsupported binaries report exceptions.
        /// </remarks>
        public SavenCloudSave<T> ReadCloudSave<T>(byte[] binary) where T : class
        {
            if (binary == null)
                throw new ArgumentNullException(nameof(binary));
            var store = GetEntry<T>().Store;
            var snapshot = (byte[])binary.Clone();
            var (model, count, savedUtc) = store.ReadCloudBinary<T>(snapshot);
            return new SavenCloudSave<T>(model, count, savedUtc, snapshot);
        }

        /// <summary>Exports the latest committed save as an unencrypted, portable binary.</summary>
        /// <remarks>Call on the game thread. Returns false with a null binary when there is no local save or
        /// the model is awaiting load recovery. Other local read failures report exceptions.</remarks>
        public bool TryGetCloudSaveBinary<T>(out byte[] binary) where T : class
        {
            var entry = GetEntry<T>();
            if (entry.PendingLoadError != null)
            {
                binary = null;
                return false;
            }
            return entry.Store.TryGetCloudSaveBinary<T>(out binary);
        }

        /// <summary>Compares the committed local and cloud saves with the last confirmed shared save.</summary>
        /// <param name="cloudBinary">A Saven cloud binary, or null when the cloud has no data.</param>
        /// <remarks>Call on the game thread. Returns <see cref="SavenCloudSyncStatus.RecoveryPending"/> without
        /// comparing saves while the model is awaiting load recovery. Otherwise, invalid or unsupported
        /// binaries and file read failures report exceptions.</remarks>
        public SavenCloudSyncStatus GetCloudSyncStatus<T>(byte[] cloudBinary) where T : class
        {
            var entry = GetEntry<T>();
            return entry.PendingLoadError != null ? SavenCloudSyncStatus.RecoveryPending
                : entry.Store.GetCloudSyncStatus<T>(cloudBinary);
        }

        /// <summary>Records a successful upload as the baseline for future sync comparisons.</summary>
        /// <param name="uploadedBinary">The original byte array returned by <c>TryGetCloudSaveBinary</c> for this upload.</param>
        /// <returns>True if recorded, even if newer local progress has been saved since the export.
        /// Returns false during load recovery or if, after a reset or automatic start-over, this service
        /// cannot recognize the array as an export made since that operation.</returns>
        /// <remarks>Call on the game thread after the cloud confirms the upload. Newer local progress is preserved.
        /// Invalid binaries and file errors can raise exceptions.</remarks>
        public bool MarkCloudSynced<T>(byte[] uploadedBinary) where T : class
        {
            var entry = GetEntry<T>();
            if (entry.PendingLoadError != null)
                return false;
            if (uploadedBinary == null)
                throw new ArgumentNullException(nameof(uploadedBinary));
            return entry.Store.MarkCloudSynced<T>(uploadedBinary);
        }

        /// <inheritdoc cref="SaveStore.TryGetSaveMetadata"/>
        public bool TryGetSaveMetadata<T>(out long saveCount, out DateTime savedUtc) where T : class
            => GetEntry<T>().Store.TryGetSaveMetadata(out saveCount, out savedUtc);

        /// <summary>Returns the current model for <typeparamref name="T"/>.</summary>
        /// <remarks>Throws <see cref="InvalidOperationException"/> before initialization or when <typeparamref name="T"/> is not registered.
        /// Reset, load recovery, and cloud restoration replace the instance.</remarks>
        public T Get<T>() where T : class => GetState<T>().Model;

        /// <summary>Returns the state that holds the current model, load status, and save events for <typeparamref name="T"/>.</summary>
        /// <remarks>Throws <see cref="InvalidOperationException"/> before initialization or when <typeparamref name="T"/> is not registered.</remarks>
        public SaveState<T> GetState<T>() where T : class => GetEntry<T>().State;

        /// <summary>Creates a handle to a child model of the registered parent state.</summary>
        /// <param name="selector">Selects a child reference from the current parent model on every read.</param>
        /// <exception cref="ArgumentNullException"><paramref name="selector"/> is null.</exception>
        public SaveStatePart<TPart> GetStatePart<TParent, TPart>(Func<TParent, TPart> selector)
            where TParent : class
            where TPart : class
        {
            if (selector == null)
                throw new ArgumentNullException(nameof(selector));

            return GetState<TParent>().GetPart(selector);
        }

        internal IEnumerable<object> GetStates()
        {
            EnsureInitialized();
            foreach (var entry in _entries.Values)
                yield return entry.UntypedState;
        }

        /// <summary>Requests a save without waiting for completion. Await <see cref="SaveAsync{T}"/> when order matters.</summary>
        public async void Save<T>() where T : class
        {
            try
            {
                await SaveAsync<T>();
            }
            catch (Exception error)
            {
                UnityEngine.Debug.LogException(error);
            }
        }

        /// <summary>Saves the model for <typeparamref name="T"/>. The task completes when the write finishes and reports a failed write.</summary>
        /// <remarks>Call on the game thread, which captures the model. In Play Mode, the file can be written on a worker thread.
        /// Requests made while a save is running share one queued write. The task fails while the save awaits load recovery.</remarks>
        public Task SaveAsync<T>() where T : class
        {
            if (!ShouldDefer)
                return GetEntry<T>().SaveAsync(SavenSaveTrigger.Manual);

            Entry<T> entry;
            try
            {
                entry = GetEntry<T>();
            }
            catch (InvalidOperationException error)
            {
                return Task.FromException(error);
            }

            return entry.PendingLoadError == null
                ? DeferUntilBatchPrepared(() => entry.SaveAsync(SavenSaveTrigger.Manual), typeof(T), trackSave: true)
                : entry.SaveAsync(SavenSaveTrigger.Manual);
        }

#if UNITY_EDITOR
        internal SaveStore GetEditorSaveStore(Type modelType)
            => _entries.TryGetValue(modelType, out var entry) ? entry.Store : null;

        internal Task SaveSnapshotAsync<T>(string title) where T : class
        {
            if (!ShouldDefer)
                return GetEntry<T>().SaveSnapshotAsync(title);

            Entry<T> entry;
            try
            {
                entry = GetEntry<T>();
                if (entry.PendingLoadError != null)
                    return entry.SaveSnapshotAsync(title);
                title = NamedSaveSnapshots.NormalizeTitle(title);
            }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException)
            {
                return Task.FromException(error);
            }

            return DeferUntilBatchPrepared(() => entry.SaveSnapshotAsync(title), trackSave: true);
        }
#endif

        /// <summary>Requests deletion of the local save files and replacement of the model with a default instance without waiting for completion.</summary>
        /// <remarks>Read the new model after <see cref="SaveState{T}.ResetCompleted"/>. Errors are logged to the Console.
        /// Await <see cref="ResetAsync{T}"/> to wait for completion or handle errors. Cloud data is unchanged.</remarks>
        public async void Reset<T>() where T : class
        {
            try
            {
                await ResetAsync<T>();
            }
            catch (Exception error)
            {
                UnityEngine.Debug.LogException(error);
            }
        }

        /// <summary>Deletes the save files for <typeparamref name="T"/> and replaces the model with a default instance.</summary>
        /// <remarks>Raises <see cref="SaveState{T}.ResetCompleted"/>. Later saves recreate the files.
        /// The sync status becomes <see cref="SavenCloudSyncStatus.Reset"/>. Cloud data is unchanged.
        /// The task fails while the save awaits load recovery.</remarks>
        public Task ResetAsync<T>() where T : class => ShouldDefer
            ? DeferUntilBatchPrepared(ResetModelAsync<T>)
            : ResetModelAsync<T>();

        Task ResetModelAsync<T>() where T : class
        {
            return _getResetBlockError?.Invoke() is { } error
                ? Task.FromException(error)
                : GetEntry<T>().ResetAsync(_getResetBlockError);
        }

        /// <summary>Requests all saves without waiting for completion. Await <see cref="SaveAllAsync()"/> when order matters.</summary>
        public async void SaveAll()
        {
            try
            {
                await SaveAllAsync();
            }
            catch (Exception error)
            {
                UnityEngine.Debug.LogException(error);
            }
        }

        /// <summary>Saves all registered models as one batch. The task reports any failed write.</summary>
        /// <remarks>Captures every model before writing any of them. If a model cannot be captured, no model in the batch is written.
        /// Once writing begins, a failed write does not roll back successful writes to other files.
        /// The task fails while any save awaits load recovery.</remarks>
        public Task SaveAllAsync() => SaveAllAsync(SavenSaveTrigger.Manual);

        internal Task SaveAllAsync(SavenSaveTrigger trigger)
        {
            EnsureInitialized();
            if (HasPendingLoadRecovery)
                return Task.FromException(new InvalidOperationException("Resolve pending load recovery before saving all models."));
            if (_capturingBatch)
                throw new InvalidOperationException("A batch save cannot start from a callback preparing another batch save.");

            if (trigger == SavenSaveTrigger.Manual && _queuedManualBatch != null && _afterBatchPreparation.Count == 0)
                return _queuedManualBatch;

            if (trigger is SavenSaveTrigger.Pause or SavenSaveTrigger.Quit)
                FlushBackgroundWrites();

            return ShouldDefer
                ? DeferUntilBatchPrepared(() => SaveBatchWhenIdleAsync(trigger),
                    trigger == SavenSaveTrigger.Manual ? typeof(void) : null, trackSave: true)
                : SaveBatchWhenIdleAsync(trigger);
        }

        internal bool SynchronousWrites { get; private set; }

        internal void SetSynchronousWrites(bool value)
        {
            SynchronousWrites = value;
            foreach (var entry in _entries.Values)
                entry.SetSynchronousWrites(value);
        }

        internal void FlushBackgroundWrites()
        {
            // Finishing one entry can release a queued batch and start writes on other entries.
            bool joined;
            do
            {
                joined = false;
                foreach (var entry in _entries.Values)
                    joined |= entry.FlushBackgroundWrites();
            } while (joined);
        }

        Task SaveBatchWhenIdleAsync(SavenSaveTrigger trigger)
        {
            _preparingBatch = true;
            var remaining = _entries.Count;
            var completion = new TaskCompletionSource<Task>();
            var result = completion.Task.Unwrap();
            if (trigger == SavenSaveTrigger.Manual)
                _queuedManualBatch = result;
            UpdateSavingState(true);
            if (remaining == 0 || trigger is SavenSaveTrigger.Pause or SavenSaveTrigger.Quit)
                StartBatch();
            else
                foreach (var entry in _entries.Values)
                    entry.RunWhenIdle(OnEntryIdle);
            return result;

            void OnEntryIdle()
            {
                if (--remaining == 0)
                    StartBatch();
            }

            void StartBatch()
            {
                _queuedManualBatch = null;
                Task batch;
                try
                {
                    batch = StartBatchWrites(trigger);
                }
                catch (Exception error)
                {
                    batch = Task.FromException(error);
                }
                finally
                {
                    _capturingBatch = false;
                    _preparingBatch = false;
                    try
                    {
                        DrainDeferredOperations();
                    }
                    finally
                    {
                        UpdateSavingState(false);
                    }
                }

                completion.SetResult(batch);
            }
        }

        Task StartBatchWrites(SavenSaveTrigger trigger)
        {
            _capturingBatch = true;
            try
            {
                BeforeSaveAll?.Invoke();
            }
            catch (Exception error)
            {
                _capturingBatch = false;
                return FailBatch(trigger, error);
            }

            var callbackErrors = new Exception[_entries.Count];
            var index = 0;
            foreach (var entry in _entries.Values)
                callbackErrors[index++] = entry.InvokeBeforeBatchSave();

            var snapshots = new PreparedBatchSave[_entries.Count];
            Exception preparationFailure = null;
            index = 0;
            foreach (var entry in _entries.Values)
            {
                var snapshot = entry.CaptureBatchSave(callbackErrors[index]);
                preparationFailure ??= snapshot.Failure?.SourceException;
                snapshots[index++] = snapshot;
            }

            _capturingBatch = false;
            var skipped = preparationFailure == null ? default : new PreparedBatchSave(
                new InvalidOperationException("The batch was not written because a save snapshot could not be prepared.", preparationFailure));
            var saves = new Task[_entries.Count];
            index = 0;
            foreach (var entry in _entries.Values)
            {
                var snapshot = snapshots[index];
                saves[index++] = entry.SaveBatchAsync(trigger,
                    preparationFailure != null && snapshot.Failure == null ? skipped : snapshot);
            }

            return Task.WhenAll(saves);
        }

        Task FailBatch(SavenSaveTrigger trigger, Exception error)
        {
            if (_entries.Count == 0)
                return Task.FromException(error);

            var failure = new PreparedBatchSave(error);
            var saves = new Task[_entries.Count];
            var index = 0;
            foreach (var entry in _entries.Values)
                saves[index++] = entry.SaveBatchAsync(trigger, failure);
            return Task.WhenAll(saves);
        }

        internal long EstimateSaveWriteBytes()
        {
            // SaveAllAsync can stage a replacement for every registered save at the same time.
            long totalBytes = 0;
            foreach (var entry in _entries.Values)
                totalBytes += Math.Min(entry.Store.GetCurrentFileSize(), long.MaxValue - totalBytes);

            return totalBytes;
        }

        internal bool HasPendingStorageSave()
        {
            foreach (var entry in _entries.Values)
                if (entry.HasPendingStorageSave)
                    return true;
            return false;
        }

        internal Exception GetPendingStorageSaveError()
        {
            Exception firstError = null;
            foreach (var entry in _entries.Values)
            {
                var error = entry.PendingStorageSaveError;
                if (error is SavenStorageFullException)
                    return error;
                firstError ??= error;
            }
            return firstError;
        }

        internal Task RetryPendingStorageSavesAsync() => ShouldDefer
            ? DeferUntilBatchPrepared(RetryPendingEntriesAsync, trackSave: HasPendingStorageSave())
            : RetryPendingEntriesAsync();

        Task RetryPendingEntriesAsync()
        {
            if (!HasPendingStorageSave())
                return Task.CompletedTask;

            UpdateSavingState(true);
            try
            {
                var pending = new List<Task>();
                foreach (var entry in _entries.Values)
                    if (entry.HasPendingStorageSave)
                        pending.Add(entry.RetryPendingStorageSaveAsync());
                return Task.WhenAll(pending);
            }
            finally
            {
                UpdateSavingState(false);
            }
        }

        void UpdateSavingState(bool accepted)
        {
            var wasSaving = IsSaving;
            _saveRequestCount += accepted ? 1 : -1;
            if (wasSaving == IsSaving)
                return;

            _savingStateNotifications.Enqueue(IsSaving);
            if (_notifyingSavingState)
                return;

            _notifyingSavingState = true;
            try
            {
                while (_savingStateNotifications.Count > 0)
                {
                    var saving = _savingStateNotifications.Dequeue();
                    var handlers = SavingStateChanged;
                    if (handlers == null)
                        continue;
                    foreach (Action<bool> handler in handlers.GetInvocationList())
                    {
                        try
                        {
                            handler(saving);
                        }
                        catch (Exception error)
                        {
                            UnityEngine.Debug.LogWarning($"Saven: {nameof(SavingStateChanged)} handler threw {error.GetType().Name}.");
                        }
                    }
                }
            }
            finally
            {
                _notifyingSavingState = false;
            }
        }

        void NotifySaveCompleted(Type type, bool succeeded, bool pendingStorageSave)
        {
            if (pendingStorageSave)
                StorageSavePending?.Invoke();
            SaveCompleted?.Invoke(type, succeeded);
        }

        Entry<T> GetEntry<T>() where T : class
        {
            EnsureInitialized();
            if (!_entries.TryGetValue(typeof(T), out var entry))
                throw new InvalidOperationException($"No save is registered for {typeof(T)}.");

            return (Entry<T>)entry;
        }

        void EnsureInitialized()
        {
            if (!IsInitialized)
                throw new InvalidOperationException("Initialize Saven before accessing or saving models.");
        }

        Task DeferUntilBatchPrepared(Func<Task> operation, Type saveType = null, bool trackSave = false)
        {
            // A batch is keyed by typeof(void). Other operations split consecutive saves.
            if (saveType != null && _lastDeferredSave.ModelType == saveType)
                return _lastDeferredSave.Task;

            _queuedManualBatch = null;
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _lastDeferredSave = (saveType, completion.Task);
            _afterBatchPreparation.Enqueue(() => _ = RunAsync());
            if (trackSave)
                UpdateSavingState(true);
            return completion.Task;

            async Task RunAsync()
            {
                try
                {
                    Task issued;
                    try
                    {
                        issued = operation();
                    }
                    finally
                    {
                        if (trackSave)
                            UpdateSavingState(false);
                    }

                    await issued.ConfigureAwait(false);
                    completion.SetResult(true);
                }
                catch (OperationCanceledException error)
                {
                    completion.TrySetCanceled(error.CancellationToken);
                }
                catch (Exception error)
                {
                    completion.SetException(error);
                }
            }
        }

        void DrainDeferredOperations()
        {
            if (_drainingDeferred)
                return;
            _drainingDeferred = true;
            try
            {
                // Completion callbacks append behind requests that are already waiting.
                while (!_preparingBatch && _afterBatchPreparation.Count > 0)
                {
                    var operation = _afterBatchPreparation.Dequeue();
                    if (_afterBatchPreparation.Count == 0)
                        _lastDeferredSave = default;
                    operation();
                }
            }
            finally
            {
                _drainingDeferred = false;
            }
        }

        abstract class Entry
        {
            public abstract bool HasAsyncImporter { get; }
            public abstract object UntypedState { get; }
            public abstract SaveStore Store { get; }
            public abstract Task InitializeAsync(bool allowWorker, bool autoStartOver);
            public abstract Exception PendingLoadError { get; }
            public abstract Task RecoverAsync(bool startOver);
            public abstract Task SaveAsync(SavenSaveTrigger trigger);
            public abstract void SetSynchronousWrites(bool value);
            public abstract bool FlushBackgroundWrites();
            public abstract void RunWhenIdle(Action continuation);
            public abstract Exception InvokeBeforeBatchSave();
            public abstract PreparedBatchSave CaptureBatchSave(Exception callbackError);
            public abstract Task SaveBatchAsync(SavenSaveTrigger trigger, PreparedBatchSave snapshot);
            public abstract bool HasPendingStorageSave { get; }
            public abstract Exception PendingStorageSaveError { get; }
            public abstract Task RetryPendingStorageSaveAsync();
        }

        sealed class Entry<T> : Entry where T : class
        {
            readonly SaveSession<T> _session;
            readonly Func<T> _createDefault;
            readonly ISavenAsyncImporter<T> _asyncImporter;
            readonly ISavenImporter<T> _importer;
            bool _recovering;

            public override bool HasAsyncImporter => _asyncImporter != null;
            public override Exception PendingLoadError => _session.PendingLoadError;

            public SaveState<T> State { get; }
            public override object UntypedState => State;
            public override bool HasPendingStorageSave => _session.HasPendingStorageSave;
            public override Exception PendingStorageSaveError => _session.PendingStorageSaveError;
            public override SaveStore Store { get; }

            public Entry(SaveStore store, Func<T> createDefault, ISavenAsyncImporter<T> asyncImporter,
                ISavenImporter<T> importer, Action<Type, bool, bool> onCompleted, Action<bool> onSaveRequest)
            {
                _createDefault = createDefault;
                _asyncImporter = asyncImporter;
                _importer = importer;
                Store = store;
                _session = new SaveSession<T>(store, CaptureModel) { SaveRequestStateChanged = onSaveRequest };
                _session.SaveCompleted += succeeded => onCompleted(typeof(T), succeeded, _session.HasPendingStorageSave);
                State = new SaveState<T>(_session);
            }

            public override Task InitializeAsync(bool allowWorker, bool autoStartOver)
                => State.Model == null || (autoStartOver && PendingLoadError != null)
                    ? ReadAsync(allowWorker, autoStartOver)
                    : Task.CompletedTask;

            async Task ReadAsync(bool allowWorker, bool autoStartOver = false)
            {
                var (status, model) = await _session.InitializeAsync(PrepareModel,
                    useWorker: allowWorker && _session.PreferWorkerDeserialization, asyncImporter: _asyncImporter,
                    importer: _importer, failurePolicy: autoStartOver
                        ? SaveSession<T>.LoadFailurePolicy.StartOver
                        : SaveSession<T>.LoadFailurePolicy.Defer);
                if (_recovering && status != SavenLoadStatus.RecoveryPending)
                    State.ApplyReload(status, model);
                else
                {
                    var becamePending = status == SavenLoadStatus.RecoveryPending && State.LoadStatus != status;
                    State.Model = status == SavenLoadStatus.RecoveryPending ? State.Model ?? PrepareModel(null) : model;
                    State.LoadStatus = status;
                    if (becamePending)
                        Store.LogPendingLoadRecovery();
                }
            }

            public override async Task RecoverAsync(bool startOver)
            {
                if (_recovering)
                    throw new InvalidOperationException("Load recovery is already in progress.");
                _recovering = true;
                try
                {
                    if (startOver && _session.StartOver(() => PrepareModel(null), out var model))
                        State.ApplyReload(SavenLoadStatus.DefaultedAfterInvalidData, model);
                    else
                        await ReadAsync(allowWorker: false);
                }
                finally
                {
                    _recovering = false;
                }
            }

            public Task RestoreFromCloudAsync(T model)
            {
                if (_recovering)
                    return Task.FromException(new InvalidOperationException("Load recovery is already in progress."));
                return _session.RestoreFromCloudAsync(model, PrepareModel,
                    restored => State.ApplyReload(SavenLoadStatus.RestoredFromCloud, restored));
            }

            public Task RestoreFromCloudBinaryAsync(byte[] binary)
            {
                if (_recovering)
                    return Task.FromException(new InvalidOperationException("Load recovery is already in progress."));
                return _session.RestoreFromCloudBinaryAsync(binary, PrepareModel, restored =>
                {
                    try
                    {
                        State.ApplyReload(SavenLoadStatus.RestoredFromCloud, restored);
                    }
                    catch (Exception error)
                    {
                        // Subscriber errors happen after the file and the replacement model are committed.
                        UnityEngine.Debug.LogException(error);
                    }
                });
            }

            public override Task SaveAsync(SavenSaveTrigger trigger) => _session.RequestSaveAsync(trigger);
            public override void SetSynchronousWrites(bool value) => _session.SynchronousWrites = value;
            public override bool FlushBackgroundWrites() => _session.FlushBackgroundWrites();
            public override void RunWhenIdle(Action continuation) => _session.RunWhenIdle(continuation);
            public override Exception InvokeBeforeBatchSave() => _session.InvokeBeforeBatchSave();
            public override PreparedBatchSave CaptureBatchSave(Exception callbackError) => _session.CaptureBatchSave(callbackError);
            public override Task SaveBatchAsync(SavenSaveTrigger trigger, PreparedBatchSave snapshot)
                => _session.RequestBatchSaveAsync(trigger, snapshot);
            public override Task RetryPendingStorageSaveAsync() => _session.RetryPendingStorageSaveAsync();

#if UNITY_EDITOR
            public Task SaveSnapshotAsync(string title) => _session.RequestNamedSnapshotAsync(title);
#endif

            public Task ResetAsync(Func<Exception> getResetBlockError)
                => PendingLoadError != null
                    ? Task.FromException(new InvalidOperationException("Resolve load recovery before deleting save files."))
                    : _session.RequestResetAsync(() => PrepareModel(null), State.ApplyReset, getResetBlockError);

            T PrepareModel(T model)
            {
                model ??= _createDefault()
                    ?? throw new InvalidOperationException($"The default model factory for {typeof(T)} returned null.");

                if (model is ISavenInitialize initialize)
                    initialize.OnSavenInitialize();

                return model;
            }

            T CaptureModel() => State.Model;
        }
    }
}
