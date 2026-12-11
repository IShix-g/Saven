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
        public event Action<Type, bool> SaveCompleted;
        internal event Action BeforeSaveAll;
        internal event Action StorageSavePending;

        readonly Func<Exception> _getResetBlockError;
        Dictionary<Type, Entry> _entries = new();
        bool _registrationClosed;
        bool _initializing;
        List<Action> _afterBatchPreparation;
        bool _capturingBatch;
        SavenConfiguration _configuration;

        public bool IsInitialized { get; private set; }

        public SavenService() { }

        internal SavenService(Func<Exception> getResetBlockError) => _getResetBlockError = getResetBlockError;

        public void Register<T>(SaveStore store) where T : class, new()
            => Register(store, () => new T());

        public void Register<T>(SaveStore store, Func<T> createDefault) where T : class
            => Register(store, createDefault, importer: null);

        internal void Register<T>(SaveStore store, Func<T> createDefault, ISavenImporter<T> importer,
            ISavenSyncImporter<T> syncImporter = null) where T : class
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

            _entries.Add(typeof(T), new Entry<T>(store, createDefault, importer, syncImporter, NotifySaveCompleted));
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
                throw new InvalidOperationException("An asynchronous importer is registered. Use ISavenSyncImporter<T> with Initialize() or call InitializeAsync().");
        }

        /// <summary>Loads registered saves. Unreadable saves expose defaults while awaiting recovery.</summary>
        public void Initialize() => InitializeCoreAsync(useAsync: false).GetAwaiter().GetResult();

        public Task InitializeAsync() => InitializeCoreAsync(useAsync: true);

        /// <summary>Initializes, then handles pending reads. Models are accessible during the callback.</summary>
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
                    await entry.InitializeAsync(allowWorker);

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

        /// <summary>Persists a downloaded model and publishes it to the existing state after the write succeeds.</summary>
        public Task RestoreFromCloudAsync<T>(T model) where T : class
        {
            if (model == null)
                throw new ArgumentNullException(nameof(model));
            if (_afterBatchPreparation != null)
                return DeferUntilBatchPrepared(() => RestoreFromCloudAsync(model));
            return GetEntry<T>().RestoreFromCloudAsync(model);
        }

        public T Get<T>() where T : class => GetState<T>().Model;

        public SaveState<T> GetState<T>() where T : class => GetEntry<T>().State;

        internal IEnumerable<object> GetStates()
        {
            EnsureInitialized();
            foreach (var entry in _entries.Values)
                yield return entry.UntypedState;
        }

        public Task SaveAsync<T>() where T : class => _afterBatchPreparation != null
            ? DeferUntilBatchPrepared(SaveAsync<T>)
            : GetEntry<T>().SaveAsync(SavenSaveTrigger.Manual);

#if UNITY_EDITOR
        internal SaveStore GetEditorSaveStore(Type modelType)
            => _entries.TryGetValue(modelType, out var entry) ? entry.Store : null;

        internal Task SaveSnapshotAsync<T>(string title) where T : class => _afterBatchPreparation != null
            ? DeferUntilBatchPrepared(() => SaveSnapshotAsync<T>(title))
            : GetEntry<T>().SaveSnapshotAsync(title);
#endif

        public Task ResetAsync<T>() where T : class
        {
            if (_afterBatchPreparation != null)
                return DeferUntilBatchPrepared(ResetAsync<T>);

            return _getResetBlockError?.Invoke() is { } error
                ? Task.FromException(error)
                : GetEntry<T>().ResetAsync(_getResetBlockError);
        }

        public Task SaveAllAsync() => SaveAllAsync(SavenSaveTrigger.Manual);

        internal Task SaveAllAsync(SavenSaveTrigger trigger)
        {
            EnsureInitialized();
            if (HasPendingLoadRecovery)
                return Task.FromException(new InvalidOperationException("Resolve pending load recovery before saving all models."));
            if (_capturingBatch)
                throw new InvalidOperationException("A batch save cannot start from a callback preparing another batch save.");

            return _afterBatchPreparation != null
                ? DeferUntilBatchPrepared(() => SaveAllAsync(trigger))
                : SaveBatchWhenIdleAsync(trigger);
        }

        Task SaveBatchWhenIdleAsync(SavenSaveTrigger trigger)
        {
            var deferredOperations = new List<Action>();
            _afterBatchPreparation = deferredOperations;
            var remaining = _entries.Count;
            var completion = new TaskCompletionSource<Task>();
            if (remaining == 0)
                StartBatch();
            else
                foreach (var entry in _entries.Values)
                    entry.RunWhenIdle(OnEntryIdle);
            return completion.Task.Unwrap();

            void OnEntryIdle()
            {
                if (--remaining == 0)
                    StartBatch();
            }

            void StartBatch()
            {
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
                    _afterBatchPreparation = null;
                    foreach (var operation in deferredOperations)
                        operation();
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

        internal Task RetryPendingStorageSavesAsync()
        {
            if (_afterBatchPreparation != null)
                return DeferUntilBatchPrepared(RetryPendingStorageSavesAsync);

            var pending = new List<Task>();
            foreach (var entry in _entries.Values)
                if (entry.HasPendingStorageSave)
                    pending.Add(entry.RetryPendingStorageSaveAsync());
            return Task.WhenAll(pending);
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

        Task DeferUntilBatchPrepared(Func<Task> operation)
        {
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _afterBatchPreparation.Add(() => _ = RunAsync());
            return completion.Task;

            async Task RunAsync()
            {
                try
                {
                    await operation();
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

        abstract class Entry
        {
            public abstract bool HasAsyncImporter { get; }
            public abstract object UntypedState { get; }
            public abstract SaveStore Store { get; }
            public abstract Task InitializeAsync(bool allowWorker);
            public abstract Exception PendingLoadError { get; }
            public abstract Task RecoverAsync(bool startOver);
            public abstract Task SaveAsync(SavenSaveTrigger trigger);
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
            readonly ISavenImporter<T> _importer;
            readonly ISavenSyncImporter<T> _syncImporter;
            bool _recovering;

            public override bool HasAsyncImporter => _importer != null;
            public override Exception PendingLoadError => _session.PendingLoadError;

            public SaveState<T> State { get; }
            public override object UntypedState => State;
            public override bool HasPendingStorageSave => _session.HasPendingStorageSave;
            public override Exception PendingStorageSaveError => _session.PendingStorageSaveError;
            public override SaveStore Store { get; }

            public Entry(SaveStore store, Func<T> createDefault, ISavenImporter<T> importer,
                ISavenSyncImporter<T> syncImporter, Action<Type, bool, bool> onCompleted)
            {
                _createDefault = createDefault;
                _importer = importer;
                _syncImporter = syncImporter;
                Store = store;
                _session = new SaveSession<T>(store, CaptureModel);
                _session.SaveCompleted += succeeded => onCompleted(typeof(T), succeeded, _session.HasPendingStorageSave);
                State = new SaveState<T>(_session);
            }

            public override Task InitializeAsync(bool allowWorker) => State.Model == null
                ? ReadAsync(allowWorker)
                : Task.CompletedTask;

            async Task ReadAsync(bool allowWorker)
            {
                var (status, model) = await _session.InitializeAsync(PrepareModel,
                    useWorker: allowWorker && _session.PreferWorkerDeserialization, importer: _importer,
                    syncImporter: _syncImporter, deferRecovery: true);
                if (_recovering && status != SavenLoadStatus.RecoveryPending)
                    State.ApplyReload(status, model);
                else
                {
                    State.Model = status == SavenLoadStatus.RecoveryPending ? State.Model ?? PrepareModel(null) : model;
                    State.LoadStatus = status;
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

            public override Task SaveAsync(SavenSaveTrigger trigger) => _session.RequestSaveAsync(trigger);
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
