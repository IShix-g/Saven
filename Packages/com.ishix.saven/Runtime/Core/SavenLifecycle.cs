using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace Saven
{
    [AddComponentMenu("")]
    internal sealed class SavenLifecycle : MonoBehaviour
    {
        SavenService _saves;
        SavenSettings _settings;
        Func<bool> _getSaveOnPause;
        Func<bool> _getSaveOnQuit;
        Action _beforePauseSave;
        Action<bool> _pauseSaveCompleted;
        Action<Exception> _saveRecoveryDialogFailed;

        internal Func<SavenRecoveryDialogFallback> LoadRecoveryDialogFallback { get; set; } = SavenRecoveryDialogFallback.Load;

        readonly CancellationTokenSource _loadRecoveryCancellation = new();
        LoadRecovery _loadRecovery;
        bool _loadRecoveryPending;

        sealed class LoadRecovery
        {
            internal readonly TaskCompletionSource<bool> Completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            internal readonly CancellationTokenSource DialogCancellation = new();
        }

        internal CancellationToken LoadRecoveryCancellation => _loadRecoveryCancellation.Token;

        internal Task RecoverPendingLoadsAsync(SavenSettings settings)
        {
            if (settings != null && settings.UsesGameManagedRecovery && settings.DialogPresenter == null)
                throw new InvalidOperationException("Select a Dialog Presenter in Saven Settings before calling SavenManager.RecoverPendingLoadsAsync().");
            if (_saves == null)
                throw new InvalidOperationException("Initialize SavenManager before starting standard load recovery.");

            if (_loadRecovery is { } active)
                return active.Completion.Task;
            if (!_saves.HasPendingLoadRecovery)
                return Task.CompletedTask;

            // Publish the shared task before calling the presenter, which may call back into Saven.
            var recovery = _loadRecovery = new LoadRecovery();
            _ = ShowLoadRecoveryAsync(settings, recovery);
            return recovery.Completion.Task;
        }

        float _elapsed;
        bool _paused;
        bool _storageBlocked;
        bool _retryStorageOnResume;
        bool _showStoragePrompt;
        bool _retryFailed;
        bool _continueWithoutSaving;
        float? _previousTimeScale;
        Task _storageRetry;
        Task _storagePrompt;
        CancellationTokenSource _storageDialogCancellation;
        bool _checkedStartupStorage;
        Task _startupStorageNotice;
        CancellationTokenSource _startupStorageCancellation;

        internal bool IsStorageSaveBlocked => _saves != null && _storageBlocked;

        internal bool CanContinueWithoutSaving => _settings != null && _settings.UsesGameManagedRecovery &&
            IsStorageSaveBlocked && _retryFailed && _storageRetry is not { IsCompleted: false } &&
            _saves.HasPendingStorageSave();

        internal Task RetryPendingStorageSavesAsync()
        {
            if (_saves == null)
                return Task.CompletedTask;

            if (!_storageBlocked)
                return _saves.RetryPendingStorageSavesAsync();

            if (_storageRetry is { IsCompleted: false } activeRetry)
                return AwaitRetryAsync(activeRetry);

            return AwaitRetryAsync(StartStorageRetry(propagateFailure: true));
        }

        async Task AwaitRetryAsync(Task retry)
        {
            await retry;
            if (_saves?.GetPendingStorageSaveError() is { } error)
                ExceptionDispatchInfo.Capture(error).Throw();
        }

        internal bool TryContinueWithoutSaving()
        {
            if (!CanContinueWithoutSaving)
                return false;

            ContinueWithoutSaving();
            return true;
        }

        internal void PauseForStorage()
        {
            if (_saves != null && !_storageBlocked && !_continueWithoutSaving)
                BlockForStorage();
        }

        internal static SavenLifecycle Create(SavenService saves, SavenSettings settings, Func<bool> getSaveOnPause,
            Func<bool> getSaveOnQuit, Action beforePauseSave, Action<bool> pauseSaveCompleted,
            Action<Exception> saveRecoveryDialogFailed)
        {
            var host = new GameObject(nameof(SavenLifecycle));
            // Supply the runtime dependencies before Unity calls Awake.
            host.SetActive(false);
            var lifecycle = host.AddComponent<SavenLifecycle>();
            lifecycle._saves = saves;
            lifecycle._loadRecoveryPending = saves.HasPendingLoadRecovery;
            lifecycle._settings = settings;
            lifecycle._getSaveOnPause = getSaveOnPause;
            lifecycle._getSaveOnQuit = getSaveOnQuit;
            lifecycle._beforePauseSave = beforePauseSave;
            lifecycle._pauseSaveCompleted = pauseSaveCompleted;
            lifecycle._saveRecoveryDialogFailed = saveRecoveryDialogFailed;
            host.SetActive(true);
            return lifecycle;
        }

        internal void Stop()
        {
            if (_saves == null)
                return;

            Detach();
            gameObject.SetActive(false);
            Destroy(gameObject);
        }

        void Awake()
        {
            if (_saves == null)
            {
                enabled = false;
                Destroy(this);
                return;
            }

            _saves.StorageSavePending += PauseForStorage;
            if (_saves.HasPendingStorageSave())
                PauseForStorage();
            DontDestroyOnLoad(gameObject);
        }

        void OnDestroy() => Detach();

        void Detach()
        {
            if (_saves == null)
                return;

            _saves.StorageSavePending -= PauseForStorage;
            _saves = null;
            if (_loadRecovery is { } recovery)
            {
                recovery.Completion.TrySetCanceled();
                CancelLoadRecoveryDialog(recovery);
            }
            _loadRecoveryCancellation.Cancel();
            _loadRecoveryCancellation.Dispose();
            _storageDialogCancellation?.Cancel();
            _startupStorageCancellation?.Cancel();
            ResumeAfterStorageSave();
        }

        void Update()
        {
            if (_saves == null)
                return;

            if (_loadRecovery is { } recovery)
                CompleteResolvedLoadRecovery(recovery);

            if (_paused || _saves == null)
                return;

            if (_storageBlocked)
            {
                if (_startupStorageNotice is not { IsCompleted: false })
                    UpdateStorageRecovery();
                return;
            }

            // While a load is pending, defer the startup warning and the automatic save timer.
            if (_loadRecoveryPending)
            {
                _loadRecoveryPending = _saves.HasPendingLoadRecovery;
                if (_loadRecoveryPending)
                    return;
            }

            if (!_checkedStartupStorage && Application.isFocused)
                CheckStartupStorageOnce(SavenStorageCapacity.GetAvailableBytes);

            if (_continueWithoutSaving && !_saves.HasPendingStorageSave())
                _continueWithoutSaving = false;

            if (_retryStorageOnResume)
            {
                if (_storageRetry is { IsCompleted: false })
                    return;

                _retryStorageOnResume = false;
                if (!_continueWithoutSaving && _saves.HasPendingStorageSave())
                {
                    StartStorageRetry();
                    return;
                }
            }

            var interval = _settings != null ? (int)_settings.AutoSaveInterval : 0;
            if (interval == 0)
                return;

            _elapsed += Time.unscaledDeltaTime;
            if (_elapsed >= interval)
                SaveFromLifecycle(SavenSaveTrigger.AutoSave);
        }

        async Task ShowLoadRecoveryAsync(SavenSettings settings, LoadRecovery recovery)
        {
            var token = recovery.DialogCancellation.Token;
            try
            {
                await _saves.ResolvePendingLoadsAsync(ConfirmAsync, token);
                recovery.Completion.TrySetResult(true);
            }
            catch (Exception error)
            {
                recovery.Completion.TrySetException(error);
            }
            finally
            {
                if (ReferenceEquals(_loadRecovery, recovery))
                {
                    _loadRecovery = null;
                    recovery.DialogCancellation.Dispose();
                }
            }

            async Task<bool> ConfirmAsync(Exception _)
            {
                try
                {
                    if (settings != null && settings.UsesGameManagedRecovery)
                        return await settings.ResolveDialogTexts(Application.systemLanguage)
                            .ConfirmRecoveryAsync(settings.DialogPresenter, token);

                    return await ConfirmWithFallbackAsync(settings, ShowAsync, token);
                }
                catch
                {
                    // The presenter can fail after an external recovery, before the next Update observes it.
                    CompleteResolvedLoadRecovery(recovery);
                    throw;
                }
            }

            Task<bool> ShowAsync(SavenDialogTexts.Translation texts, ISavenDialogPresenter presenter)
            {
                CompleteResolvedLoadRecovery(recovery);
                token.ThrowIfCancellationRequested();
                return texts.ConfirmRecoveryAsync(presenter, token);
            }
        }

        async Task<bool> ConfirmWithFallbackAsync(SavenSettings settings,
            Func<SavenDialogTexts.Translation, ISavenDialogPresenter, Task<bool>> confirm, CancellationToken token)
        {
            var language = Application.systemLanguage;
            try
            {
                token.ThrowIfCancellationRequested();
                if (settings == null || settings.DialogPresenter is not { } presenter)
                    throw new InvalidOperationException("Select a Dialog Presenter in Saven Settings before showing recovery.");

                return await confirm(settings.ResolveDialogTexts(language), presenter);
            }
            catch (Exception primaryError)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var fallback = LoadRecoveryDialogFallback();
                    if (fallback == null)
                        throw new InvalidOperationException("Saven's built-in recovery dialog asset is missing.");

                    var presenter = fallback.CreatePresenter();
                    return await confirm(fallback.ResolveTexts(language, presenter), presenter);
                }
                catch (Exception fallbackError)
                {
                    token.ThrowIfCancellationRequested();
                    throw new AggregateException("Saven could not show either recovery dialog.", primaryError, fallbackError);
                }
            }
        }

        void CompleteResolvedLoadRecovery(LoadRecovery recovery)
        {
            if (!ReferenceEquals(_loadRecovery, recovery) || _saves == null || _saves.HasPendingLoadRecovery)
                return;

            recovery.Completion.TrySetResult(true);
            CancelLoadRecoveryDialog(recovery);
        }

        void CancelLoadRecoveryDialog(LoadRecovery recovery)
        {
            // Detach before calling presenter cancellation code, which can run synchronously.
            _loadRecovery = null;
            using (recovery.DialogCancellation)
            {
                try
                {
                    recovery.DialogCancellation.Cancel();
                }
                catch (AggregateException error)
                {
                    Debug.LogException(error, this);
                }
            }
        }

        internal void OnApplicationPause(bool paused)
        {
            if (_paused == paused || _saves == null)
                return;

            _paused = paused;
            if (paused)
                _startupStorageCancellation?.Cancel();
            else
                _retryStorageOnResume = true;

            if (_storageBlocked)
            {
                if (paused)
                    _storageDialogCancellation?.Cancel();
            }
            else if (paused && _getSaveOnPause())
                SaveFromLifecycle(SavenSaveTrigger.Pause);
        }

        void OnApplicationFocus(bool focused)
        {
            if (_saves == null)
                return;

            if (!focused && _storageBlocked)
                _storageDialogCancellation?.Cancel();
            if (focused && !_continueWithoutSaving && _saves.HasPendingStorageSave())
                _retryStorageOnResume = true;
        }

        void OnApplicationQuit()
        {
            if (_saves != null && _getSaveOnQuit() && (!_paused || !_getSaveOnPause()))
                SaveFromLifecycle(SavenSaveTrigger.Quit);
        }

        async void SaveFromLifecycle(SavenSaveTrigger trigger)
        {
            if (_saves.HasPendingLoadRecovery)
                return;

            _elapsed = 0;
            var saves = _saves;
            try
            {
                if (trigger == SavenSaveTrigger.AutoSave)
                {
                    await saves.SaveAllAsync(trigger);
                    return;
                }

                var previous = saves.SynchronousWrites;
                Task save;
                saves.SetSynchronousWrites(true);
                try
                {
                    save = trigger == SavenSaveTrigger.Pause ? SaveOnPauseAsync(saves) : saves.SaveAllAsync(trigger);
                }
                finally
                {
                    saves.SetSynchronousWrites(previous);
                }
                await save;
            }
            catch (Exception error)
            {
                if (!SaveStore.IsWriteFailure(error) || !saves.HasPendingStorageSave())
                    Debug.LogException(error, this);
            }
        }

        async Task SaveOnPauseAsync(SavenService saves)
        {
            var succeeded = false;
            try
            {
                // A queued reset or restore can replace the model observed by the pause callback.
                saves.FlushBackgroundWrites();
                if (_saves != saves)
                    return;
                _beforePauseSave();
                if (_saves != saves)
                    return;

                await saves.SaveAllAsync(SavenSaveTrigger.Pause);
                succeeded = true;
            }
            finally
            {
                if (_saves == saves)
                    _pauseSaveCompleted(succeeded);
            }
        }

        internal void CheckStartupStorageOnce(Func<long?> getAvailableBytes)
        {
            if (_checkedStartupStorage || _saves == null)
                return;

            _checkedStartupStorage = true;
            _startupStorageNotice = CheckStartupStorageAsync(getAvailableBytes);
        }

        async Task CheckStartupStorageAsync(Func<long?> getAvailableBytes)
        {
            var settings = _settings;
            var saves = _saves;
            if (settings == null || !settings.ShowStartupStorageWarning || settings.StartupStorageWarningMegabytes == 0 ||
                settings.DialogPresenter is not { } presenter || settings.DialogTexts == null)
                return;

            try
            {
                var availableBytes = getAvailableBytes();
                if (!availableBytes.HasValue)
                    return;

                var minimumBytes = Math.Max(settings.StartupStorageWarningMegabytes * 1_000_000L,
                    saves.EstimateSaveWriteBytes());
                if (availableBytes.Value >= minimumBytes)
                    return;

                var texts = settings.DialogTexts.ResolveStartupStorageWarning(Application.systemLanguage, presenter);
                if (texts == null)
                    return;

                using var cancellation = new CancellationTokenSource();
                _startupStorageCancellation = cancellation;
                await texts.ShowStartupStorageWarningAsync(presenter, cancellation.Token);
            }
            catch (OperationCanceledException) when (_startupStorageCancellation is { IsCancellationRequested: true })
            {
            }
            catch (Exception error)
            {
                Debug.LogException(error, this);
            }
            finally
            {
                _startupStorageCancellation = null;
            }
        }

        void BlockForStorage()
        {
            _checkedStartupStorage = true;
            _storageBlocked = true;
            _startupStorageCancellation?.Cancel();
            _showStoragePrompt = true;
            _retryFailed = false;
            if (_settings == null || _settings.PauseTimeOnSaveFailure)
            {
                _previousTimeScale = Time.timeScale;
                Time.timeScale = 0;
            }
        }

        void ResumeAfterStorageSave()
        {
            if (!_storageBlocked)
                return;

            _storageBlocked = false;
            _retryStorageOnResume = false;
            _showStoragePrompt = false;
            _retryFailed = false;
            _elapsed = 0;
            RestoreTimeScale();
        }

        void RestoreTimeScale()
        {
            if (_previousTimeScale is { } previousTimeScale)
            {
                Time.timeScale = previousTimeScale;
                _previousTimeScale = null;
            }
        }

        void UpdateStorageRecovery()
        {
            if (!_saves.HasPendingStorageSave())
            {
                _storageDialogCancellation?.Cancel();
                ResumeAfterStorageSave();
                return;
            }
            if (_storageRetry is { IsCompleted: false })
                return;

            if (_retryStorageOnResume)
            {
                StartStorageRetry();
            }
            else if (_storagePrompt is not { IsCompleted: false } && _showStoragePrompt &&
                (_settings == null || !_settings.UsesGameManagedRecovery))
            {
                _showStoragePrompt = false;
                _storagePrompt = ShowStoragePromptAsync();
            }
        }

        async Task ShowStoragePromptAsync()
        {
            using var cancellation = new CancellationTokenSource();
            _storageDialogCancellation = cancellation;
            var confirmed = false;
            var offerContinuation = _retryFailed;
            var needsFreeSpace = _saves.GetPendingStorageSaveError() is SavenStorageFullException;
            Exception displayError = null;
            try
            {
                confirmed = await ConfirmWithFallbackAsync(_settings, (texts, presenter) =>
                    texts.ConfirmSaveFailureAsync(presenter, needsFreeSpace, offerContinuation, cancellation.Token),
                    cancellation.Token);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
            }
            catch (Exception error)
            {
                displayError = error;
            }
            finally
            {
                _storageDialogCancellation = null;
            }

            if (cancellation.IsCancellationRequested || _paused || !_storageBlocked || !_saves.HasPendingStorageSave())
                return;

            if (displayError != null)
            {
                RestoreTimeScale();
                try
                {
                    _saveRecoveryDialogFailed(displayError);
                }
                catch (Exception subscriberError)
                {
                    Debug.LogException(subscriberError, this);
                }
                return;
            }

            _showStoragePrompt = true;
            if (offerContinuation && confirmed)
                ContinueWithoutSaving();
            else if (offerContinuation || confirmed)
                await StartStorageRetry();
        }

        void ContinueWithoutSaving()
        {
            Debug.LogWarning("Saven: Continuing without saving. Unsaved progress may be lost.", this);
            _continueWithoutSaving = true;
            ResumeAfterStorageSave();
        }

        Task StartStorageRetry(bool propagateFailure = false)
        {
            _retryStorageOnResume = false;
            _storageRetry = RetryStorageSaveAsync(propagateFailure);
            _storageDialogCancellation?.Cancel();
            return _storageRetry;
        }

        async Task RetryStorageSaveAsync(bool propagateFailure)
        {
            // Publish the in-flight task before save completion callbacks can request another retry.
            await Task.Yield();
            var saves = _saves;
            if (saves == null)
                return;

            try
            {
                await saves.RetryPendingStorageSavesAsync();
            }
            catch (Exception error) when (!propagateFailure &&
                SaveStore.IsWriteFailure(error) && saves.HasPendingStorageSave())
            {
                // The session already recorded the failure and retained the snapshot.
            }
            catch (Exception error) when (!propagateFailure)
            {
                Debug.LogException(error, this);
            }
            finally
            {
                if (_saves == saves)
                    FinishStorageRetry(saves);
            }
        }

        void FinishStorageRetry(SavenService saves)
        {
            if (_storageBlocked && !saves.HasPendingStorageSave())
                ResumeAfterStorageSave();
            else
            {
                _showStoragePrompt = _storageBlocked;
                _retryFailed = _storageBlocked;
            }
        }
    }
}
