using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace Saven
{
    /// <summary>A recovery choice for a save that failed to load.</summary>
    public enum SavenLoadRecoveryAction
    {
        /// <summary>Reads the save again.</summary>
        Retry,
        /// <summary>Starts over with a new default model and saves it. Unreadable save files are archived first.</summary>
        StartOver
    }

    /// <summary>Register and initialize runtime saves from the Unity main thread in Play Mode or a Player.</summary>
    public static class SavenManager
    {
        static SavenService s_saves = CreateRuntimeService();
        static SavenSettings s_settings;
        static SavenLifecycle s_lifecycle;

        static bool? s_saveOnPauseOverride;
        static bool? s_saveOnQuitOverride;
        static bool s_initializing;
        static TaskCompletionSource<bool> s_initialization = new(TaskCreationOptions.RunContinuationsAsynchronously);
        static Action s_initializedCallbacks;

        /// <summary>Whether all registered models are saved when the application is paused.</summary>
        /// <remarks>Defaults to Save On Pause in Saven Settings. A value set here overrides it for the current run.</remarks>
        public static bool SaveOnPause
        {
            get => s_saveOnPauseOverride ?? (s_settings == null || s_settings.SaveOnPause);
            set => s_saveOnPauseOverride = value;
        }

        /// <summary>Whether all registered models are saved when the application quits or Play Mode stops in the Unity Editor.</summary>
        /// <remarks>Defaults to Save On Quit in Saven Settings, or true before settings are loaded.
        /// A value set here overrides the setting for the current run.</remarks>
        public static bool SaveOnQuit
        {
            get => s_saveOnQuitOverride ?? (s_settings == null || s_settings.SaveOnQuit);
            set => s_saveOnQuitOverride = value;
        }

        /// <inheritdoc cref="SavenService.IsSaving"/>
        public static bool IsSaving => s_saves.IsSaving;

        /// <inheritdoc cref="SavenService.SavingStateChanged"/>
        public static event Action<bool> SavingStateChanged
        {
            add => s_saves.SavingStateChanged += value;
            remove => s_saves.SavingStateChanged -= value;
        }

        /// <inheritdoc cref="SavenService.SaveCompleted"/>
        public static event Action<Type, bool> SaveCompleted
        {
            add => s_saves.SaveCompleted += value;
            remove => s_saves.SaveCompleted -= value;
        }

        /// <summary>Raised once before a manual or automatic save of all registered models.</summary>
        /// <remarks>Runs before model snapshots are captured. A retry of pending writes reuses the captured data.</remarks>
        public static event Action BeforeSaveAll
        {
            add => s_saves.BeforeSaveAll += value;
            remove => s_saves.BeforeSaveAll -= value;
        }

        /// <summary>Raised once before saving all models when the application is paused.</summary>
        public static event Action BeforePauseSave;

        /// <summary>Raised once after a pause save attempt, with true if all models were saved.</summary>
        public static event Action<bool> PauseSaveCompleted;

        /// <summary>Raised on the Unity main thread when neither save recovery dialog can be displayed in standard mode.</summary>
        /// <remarks>Saven has restored any game time it paused. Pending progress and its write error remain available.
        /// Call <see cref="RetryPendingStorageSavesAsync"/> to try writing the same data again.</remarks>
        public static event Action<Exception> SaveRecoveryDialogFailed;

        /// <summary>True after initialization completes successfully. False before and during initialization,
        /// and after a failed initialization until a retry succeeds.</summary>
        /// <remarks>Does not wait for load recovery choices. Use <see cref="WhenInitializedAsync"/> to wait.</remarks>
        public static bool IsInitialized => s_initialization.Task.IsCompletedSuccessfully;
        internal static bool HasPendingStorageSave => s_saves.HasPendingStorageSave();

        /// <summary>True while save recovery is active after a storage write failure.</summary>
        public static bool IsStorageSaveBlocked => s_lifecycle != null && s_lifecycle.IsStorageSaveBlocked;

        /// <summary>The write error for a save awaiting retry, or null if none is pending. Insufficient space takes priority when several saves are pending.</summary>
        public static Exception PendingStorageSaveError => s_saves.GetPendingStorageSaveError();

        /// <summary>True in Game Managed mode after a retry failed and no recovery operation is running.</summary>
        public static bool CanContinueWithoutSaving => s_lifecycle != null && s_lifecycle.CanContinueWithoutSaving;

        /// <summary>Retries writing the data captured when saving failed. Later changes are excluded.</summary>
        /// <remarks>Call on the Unity main thread. Await the task to detect write failures.</remarks>
        public static Task RetryPendingStorageSavesAsync() => s_lifecycle != null
            ? s_lifecycle.RetryPendingStorageSavesAsync()
            : s_saves.RetryPendingStorageSavesAsync();

        /// <summary>Resumes play in Game Managed mode after a failed retry, leaving the unsaved progress in memory.</summary>
        /// <returns>True when the choice was applied. Use <see cref="CanContinueWithoutSaving"/> to check availability.</returns>
        public static bool TryContinueWithoutSaving() => s_lifecycle != null && s_lifecycle.TryContinueWithoutSaving();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetState()
        {
            var lifecycle = s_lifecycle;
            s_lifecycle = null;
            if (lifecycle != null)
                lifecycle.Stop();

            if (s_settings != null && s_settings.DialogPresenter is SavenCanvasDialogPresenter canvas)
                canvas.RtlTextShaperOverride = null;
            s_settings = null;
            s_saves = CreateRuntimeService();
            s_initializing = false;
            s_initialization.TrySetCanceled();
            s_initialization = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            s_initializedCallbacks = null;
            s_saveOnPauseOverride = null;
            s_saveOnQuitOverride = null;
            BeforePauseSave = null;
            PauseSaveCompleted = null;
            SaveRecoveryDialogFailed = null;
        }

        static SavenService CreateRuntimeService() => new(() => IsStorageSaveBlocked
            ? new InvalidOperationException("Finish saving pending progress before resetting the save.")
            : null);

        /// <summary>Registers a save for <typeparamref name="T"/> in the save folder from Saven Settings, starting from <c>new T()</c>.</summary>
        /// <param name="fileName">A plain file name without directory separators.</param>
        /// <param name="schemaVersion">The current schema version, 1 or greater.</param>
        /// <remarks>Register before initialization. Throws <see cref="InvalidOperationException"/> after initialization starts,
        /// when <typeparamref name="T"/> is already registered, or when Saven Settings do not exist.</remarks>
        public static void Register<T>(string fileName, int schemaVersion = 1) where T : class, new()
            => s_saves.Register<T>(GetSettings().CreateSaveStore(fileName, schemaVersion));

        /// <summary>Registers a save for <typeparamref name="T"/> in the save folder from Saven Settings, with a factory for the default model.</summary>
        /// <param name="fileName">A plain file name without directory separators.</param>
        /// <param name="createDefault">Creates the model when there is no save, after a reset, and while the save awaits load recovery. Must not return null.</param>
        /// <param name="schemaVersion">The current schema version, 1 or greater.</param>
        /// <remarks>Register before initialization. Throws <see cref="InvalidOperationException"/> after initialization starts,
        /// when <typeparamref name="T"/> is already registered, or when Saven Settings do not exist.</remarks>
        public static void Register<T>(string fileName, Func<T> createDefault, int schemaVersion = 1) where T : class
            => s_saves.Register(GetSettings().CreateSaveStore(fileName, schemaVersion), createDefault);

        /// <summary>Registers a text shaper for RTL translations in the configured Canvas dialog presenter.</summary>
        /// <remarks>Register before initialization to enable RTL shaping in startup and recovery dialogs.</remarks>
        public static void Register(ISavenRtlTextShaper shaper)
        {
            if (shaper == null)
                throw new ArgumentNullException(nameof(shaper));
            if (DialogPresenter is not SavenCanvasDialogPresenter canvas)
                throw new InvalidOperationException("Select the Canvas dialog presenter in Saven Settings before registering an RTL text shaper.");

            canvas.RtlTextShaperOverride = shaper;
        }

        /// <summary>Applies the configuration and loads the registered saves.</summary>
        /// <remarks>After automatic recovery fails, starts over with fresh defaults and preserves the original files.
        /// Use asynchronous initialization to wait for a recovery choice instead.</remarks>
        public static void Initialize(SavenConfiguration configuration)
            => InitializeCoreAsync(useAsync: false, () => ApplyConfiguration(configuration, synchronous: true)).GetAwaiter().GetResult();

        /// <summary>Applies the configuration and asynchronously loads registered saves on startup.</summary>
        /// <remarks>Completes after loading and automatic recovery. Call <see cref="RecoverPendingLoadsAsync"/>
        /// to show standard recovery for any remaining saves.</remarks>
        public static Task InitializeAsync(SavenConfiguration configuration)
            => InitializeCoreAsync(useAsync: true, () => ApplyConfiguration(configuration));

        static void ApplyConfiguration(SavenConfiguration configuration, bool synchronous = false)
        {
            if (configuration == null)
                throw new ArgumentNullException(nameof(configuration));

            s_saves.ApplyConfiguration(configuration, configuration.CreateSettingsStoreFactory(GetSettings), synchronous);
        }

        /// <summary>Synchronously loads registered saves and makes their states available for DI.</summary>
        /// <remarks>After automatic recovery fails, starts over with fresh defaults and preserves the original files.
        /// Use asynchronous initialization to wait for a recovery choice instead.</remarks>
        public static void Initialize() => InitializeCoreAsync(useAsync: false).GetAwaiter().GetResult();

        /// <summary>Loads registered saves. Call and await from the Unity main thread before accessing models.</summary>
        /// <remarks>Completes after loading and automatic recovery. Call <see cref="RecoverPendingLoadsAsync"/>
        /// to show standard recovery for any remaining saves.</remarks>
        public static Task InitializeAsync() => InitializeCoreAsync(useAsync: true);

        /// <summary>Shows standard load recovery for the remaining saves and waits until they are all resolved.</summary>
        /// <remarks>Call on the Unity main thread after initialization. Standard mode tries a built-in dialog if
        /// the configured dialog is unavailable. If both fail, the task faults and the pending data can still
        /// be recovered by calling again. Game Managed mode requires a configured Dialog Presenter for this API.
        /// Concurrent calls share the recovery task. Destroying the Saven lifecycle cancels the task.</remarks>
        /// <exception cref="InvalidOperationException">Initialization is unavailable, or Game Managed mode has no Dialog Presenter.</exception>
        public static Task RecoverPendingLoadsAsync()
        {
            if (!s_initialization.Task.IsCompletedSuccessfully || s_lifecycle == null)
                throw new InvalidOperationException("Initialize SavenManager before starting standard load recovery.");

            return s_lifecycle.RecoverPendingLoadsAsync(GetSettings());
        }

        /// <summary>Obsolete. Use <see cref="RecoverPendingLoadsAsync"/>, which behaves the same.</summary>
        /// <exception cref="InvalidOperationException">Initialization is unavailable, or Game Managed mode has no Dialog Presenter.</exception>
        [Obsolete("Use SavenManager.RecoverPendingLoadsAsync() instead.")]
        public static Task RecoverAsync() => RecoverPendingLoadsAsync();

        /// <summary>Initializes, then handles recovery choices in Game Managed mode.
        /// WhenInitializedAsync and model access are available before the first choice.</summary>
        public static async Task InitializeAsyncWithRecovery(Func<Exception, Task<SavenLoadRecoveryAction>> onLoadFailure,
            SavenConfiguration configuration = null)
        {
            if (onLoadFailure == null)
                throw new ArgumentNullException(nameof(onLoadFailure));

            var saves = s_saves;
            await InitializeCoreAsync(useAsync: true, () =>
            {
                if (configuration != null)
                    ApplyConfiguration(configuration);
                if (!GetSettings().UsesGameManagedRecovery)
                    throw new InvalidOperationException("Select Game Managed recovery in Saven Settings before supplying a recovery callback.");
            });
            if (ReferenceEquals(saves, s_saves))
                await saves.ResolvePendingLoadsAsync(async error => (await onLoadFailure(error)) switch
                {
                    SavenLoadRecoveryAction.Retry => false,
                    SavenLoadRecoveryAction.StartOver => true,
                    _ => throw new InvalidOperationException("Choose Retry or StartOver to recover the save.")
                }, s_lifecycle.LoadRecoveryCancellation);
        }

        /// <inheritdoc cref="SavenService.HasPendingLoadRecovery"/>
        public static bool HasPendingLoadRecovery => s_saves.HasPendingLoadRecovery;

        /// <inheritdoc cref="SavenService.RecoverLoadAsync{T}"/>
        public static Task<bool> RecoverLoadAsync<T>(SavenLoadRecoveryAction action) where T : class
            => s_saves.RecoverLoadAsync<T>(action);

        /// <inheritdoc cref="SavenService.RestoreFromCloudAsync{T}(T)"/>
        public static Task RestoreFromCloudAsync<T>(T model) where T : class => s_saves.RestoreFromCloudAsync(model);

        /// <inheritdoc cref="SavenService.RestoreFromCloudAsync{T}(SavenCloudSave{T})"/>
        public static Task RestoreFromCloudAsync<T>(SavenCloudSave<T> cloudSave) where T : class
            => s_saves.RestoreFromCloudAsync<T>(cloudSave);

        /// <inheritdoc cref="SavenService.RestoreFromCloudBinaryAsync{T}"/>
        public static Task RestoreFromCloudBinaryAsync<T>(byte[] binary) where T : class
            => s_saves.RestoreFromCloudBinaryAsync<T>(binary);

        /// <inheritdoc cref="SavenService.ReadCloudSave{T}"/>
        public static SavenCloudSave<T> ReadCloudSave<T>(byte[] binary) where T : class
            => s_saves.ReadCloudSave<T>(binary);

        /// <inheritdoc cref="SavenService.TryGetCloudSaveBinary{T}"/>
        public static bool TryGetCloudSaveBinary<T>(out byte[] binary) where T : class
            => s_saves.TryGetCloudSaveBinary<T>(out binary);

        /// <inheritdoc cref="SavenService.GetCloudSyncStatus{T}"/>
        public static SavenCloudSyncStatus GetCloudSyncStatus<T>(byte[] cloudBinary) where T : class
            => s_saves.GetCloudSyncStatus<T>(cloudBinary);

        /// <inheritdoc cref="SavenService.MarkCloudSynced{T}"/>
        public static bool MarkCloudSynced<T>(byte[] uploadedBinary) where T : class
            => s_saves.MarkCloudSynced<T>(uploadedBinary);

        /// <summary>Reads a cloud binary's save count and UTC timestamp without restoring the model.</summary>
        /// <returns>False when the data has no Saven cloud binary signature.</returns>
        /// <remarks>A recognized but corrupt or unsupported Saven cloud binary reports an exception.</remarks>
        public static bool TryGetCloudSaveMetadata(byte[] binary, out long saveCount, out DateTime savedUtc)
            => SaveFileFormat.TryReadCloudMetadata(binary, out saveCount, out savedUtc);

        /// <inheritdoc cref="SavenService.TryGetSaveMetadata{T}"/>
        public static bool TryGetSaveMetadata<T>(out long saveCount, out DateTime savedUtc) where T : class
            => s_saves.TryGetSaveMetadata<T>(out saveCount, out savedUtc);

        /// <summary>Waits for registered saves to load, without starting initialization or waiting for load recovery.
        /// Call from the Unity main thread.</summary>
        /// <remarks>If initialization fails, the task reports the failure. A retry starts a new completion task.</remarks>
        public static Task WhenInitializedAsync() => s_initialization.Task;

        /// <summary>Runs a callback once after successful initialization. Call from the Unity main thread.</summary>
        /// <remarks>After initialization the callback runs immediately. Dispose the subscription on the main thread to cancel it.</remarks>
        public static IDisposable OnInitialized(Action callback)
        {
            if (callback == null)
                throw new ArgumentNullException(nameof(callback));

            var subscription = new InitializationSubscription(callback);
            if (s_initialization.Task.IsCompletedSuccessfully)
                subscription.Invoke();
            else
                s_initializedCallbacks += subscription.Invoke;
            return subscription;
        }

        static async Task InitializeCoreAsync(bool useAsync, Action applyConfiguration = null)
        {
#if UNITY_EDITOR
            if (!Application.isPlaying)
                throw new InvalidOperationException("SavenManager initializes runtime saves. Use SavenInitializer in Edit Mode.");
#endif

            if (s_initializing)
                throw new InvalidOperationException("Saven initialization is already in progress.");

            if (s_initialization.Task.IsCompletedSuccessfully)
            {
                applyConfiguration?.Invoke();
                if (!useAsync)
                    s_saves.ValidateSynchronousInitialization();
                return;
            }

            if (s_initialization.Task.IsCompleted)
                s_initialization = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            var completion = s_initialization;
            var saves = s_saves;
            s_initializing = true;
            try
            {
                applyConfiguration?.Invoke();
                if (useAsync)
                    await saves.InitializeAsync();
                else
                    saves.Initialize();

                if (!ReferenceEquals(saves, s_saves))
                    return;

                if (Application.isPlaying && s_lifecycle == null)
                {
                    s_lifecycle = SavenLifecycle.Create(saves, s_settings, () => SaveOnPause, () => SaveOnQuit,
                        () => BeforePauseSave?.Invoke(), succeeded => PauseSaveCompleted?.Invoke(succeeded),
                        error =>
                        {
                            if (SaveRecoveryDialogFailed is { } notify)
                                notify(error);
                            else
                                Debug.LogException(error);
                        });
                }
            }
            catch (Exception error)
            {
                completion.TrySetException(error);
                // The initiating call also propagates this failure, even when nobody is waiting.
                _ = completion.Task.Exception;
                throw;
            }
            finally
            {
                if (ReferenceEquals(saves, s_saves))
                    s_initializing = false;
            }

            completion.SetResult(true);
            var callbacks = s_initializedCallbacks;
            s_initializedCallbacks = null;
            callbacks?.Invoke();
        }

        sealed class InitializationSubscription : IDisposable
        {
            Action _callback;

            public InitializationSubscription(Action callback) => _callback = callback;

            public void Invoke()
            {
                var callback = _callback;
                Dispose();
                try
                {
                    callback?.Invoke();
                }
                catch (Exception error)
                {
                    Debug.LogException(error);
                }
            }

            public void Dispose()
            {
                s_initializedCallbacks -= Invoke;
                _callback = null;
            }
        }

        /// <inheritdoc cref="SavenService.Get{T}"/>
        public static T Get<T>() where T : class => s_saves.Get<T>();

        /// <inheritdoc cref="SavenService.GetState{T}"/>
        public static SaveState<T> GetState<T>() where T : class => s_saves.GetState<T>();

        /// <summary>Creates a handle to a child model of the registered parent state.</summary>
        /// <param name="selector">Selects a child reference from the current parent model on every read.</param>
        /// <exception cref="ArgumentNullException"><paramref name="selector"/> is null.</exception>
        public static SaveStatePart<TPart> GetStatePart<TParent, TPart>(Func<TParent, TPart> selector)
            where TParent : class
            where TPart : class
            => s_saves.GetStatePart(selector);

        /// <summary>Gets the current save file path used to read and write the registered model.</summary>
        /// <remarks>
        /// After a save fails at the primary location, this can point to a file in the Recovery directory.
        /// The path can change, so retrieve it just before each use.
        /// </remarks>
        public static string GetFilePath<T>() where T : class => GetState<T>().FilePath;

        /// <summary>Returns the initialized runtime service for DI registration.</summary>
        public static SavenService GetInitializedService()
        {
            if (!Application.isPlaying || !s_initialization.Task.IsCompletedSuccessfully)
                throw new InvalidOperationException("Initialize SavenManager in Play Mode or a Player before getting the runtime save service.");

            return s_saves;
        }

        /// <summary>Gets the presenter configured in Saven Settings, or null if none is selected.</summary>
        public static ISavenDialogPresenter DialogPresenter => GetSettings().DialogPresenter;

        internal static IEnumerable<object> GetStates() => s_saves.GetStates();

#if UNITY_EDITOR
        internal static SaveStore GetEditorSaveStore(Type modelType) => s_saves.GetEditorSaveStore(modelType);
#endif

        /// <summary>Requests a save without waiting for completion. Await <see cref="SaveAsync{T}"/> when order matters.</summary>
        public static void Save<T>() where T : class => s_saves.Save<T>();

        /// <inheritdoc cref="SavenService.SaveAsync{T}"/>
        public static Task SaveAsync<T>() where T : class => s_saves.SaveAsync<T>();

        /// <summary>Requests a named snapshot in the Unity Editor without waiting for completion.</summary>
        /// <remarks>
        /// Call on the Unity main thread after initialization. Errors are logged to the Console.
        /// Await <see cref="SaveSnapshotAsyncOnEditor{T}"/> to wait for both files or handle errors.
        /// In a Player build, this method does nothing.
        /// </remarks>
        /// <typeparam name="T">The registered model type.</typeparam>
        /// <param name="title">The snapshot title shown in the Save File Viewer.</param>
        public static async void SaveSnapshotOnEditor<T>(string title) where T : class
        {
            try
            {
                await SaveSnapshotAsyncOnEditor<T>(title);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
            }
        }

        /// <summary>Saves the registered model and keeps that save as a named snapshot in the Unity Editor.</summary>
        /// <remarks>
        /// In the Editor, call on the Unity main thread after initialization. The task completes once both files are written.
        /// If writing the named snapshot fails after the save file is written, the save file is kept.
        /// In a Player build, the method returns an already completed task without writing either file.
        /// </remarks>
        public static Task SaveSnapshotAsyncOnEditor<T>(string title) where T : class
        {
#if UNITY_EDITOR
            return s_saves.SaveSnapshotAsync<T>(title);
#else
            return Task.CompletedTask;
#endif
        }

        /// <inheritdoc cref="SavenService.Reset{T}"/>
        public static void Reset<T>() where T : class => s_saves.Reset<T>();

        /// <summary>
        /// Deletes the local save files and replaces the model with a default instance.
        /// </summary>
        /// <remarks>The existing state raises <see cref="SaveState{T}.ResetCompleted"/>. Later saves recreate the files.
        /// The sync status becomes <see cref="SavenCloudSyncStatus.Reset"/>. Cloud data is unchanged.</remarks>
        /// <exception cref="InvalidOperationException">The model awaits load recovery or <see cref="IsStorageSaveBlocked"/> is true.</exception>
        public static Task ResetAsync<T>() where T : class => s_saves.ResetAsync<T>();

        /// <summary>Requests all saves without waiting for completion. Await <see cref="SaveAllAsync()"/> when order matters.</summary>
        public static void SaveAll() => s_saves.SaveAll();

        /// <inheritdoc cref="SavenService.SaveAllAsync()"/>
        public static Task SaveAllAsync() => s_saves.SaveAllAsync();

        static SavenSettings GetSettings()
        {
            if (s_settings != null)
            {
                return s_settings;
            }

            s_settings = SavenSettings.LoadFromResources();

            if (s_settings == null)
                throw new InvalidOperationException(
                    "Create Saven Settings before registering saves. In the Unity Editor, open Window > Saven > Settings and click Create Settings.");

            return s_settings;
        }
    }
}
