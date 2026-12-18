using System;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Saven.Tests
{
    public sealed class SavenRecoveryDialogFallbackTests
    {
        const string _fileName = "progress.dat";
        const float _gameTimeScale = 0.625f;
        static readonly byte[] s_corruptSave = { 0 };

        SavenSettings _settings;
        SaveStore _store;
        string _directory;
        float _originalTimeScale;

        [SetUp]
        public void SetUp()
        {
            ResetManager();
            _originalTimeScale = Time.timeScale;
            Time.timeScale = _gameTimeScale;
            _settings = ScriptableObject.CreateInstance<SavenSettings>();
            Configure("_saveFolderName", $"saven-dialog-fallback-{Guid.NewGuid():N}");
            Configure("_verifyAfterSave", false);
            Configure("_showStartupStorageWarning", false);
            Configure("_pauseTimeOnSaveFailure", true);
            Configure("_dialogTexts", SavenSettings.LoadFromResources().DialogTexts);
            typeof(SavenManager).GetField("s_settings", BindingFlags.Static | BindingFlags.NonPublic)
                .SetValue(null, _settings);
            SavenManager.SaveOnPause = false;
            _store = _settings.CreateSaveStore(_fileName);
            _directory = Path.GetDirectoryName(_store.FilePath);
            Directory.CreateDirectory(_directory);
            SavenManager.Register(_fileName, () => new Model { Level = 5 });
        }

        [TearDown]
        public void TearDown()
        {
            ResetManager();
            Time.timeScale = _originalTimeScale;
            Object.DestroyImmediate(_settings);
            Directory.Delete(_directory, recursive: true);
        }

#if UNITY_EDITOR
        [TestCase(false)]
        [TestCase(true)]
        public async Task NonInteractableCanvasActionUsesFallback(bool loadRecovery)
        {
            var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<SavenCanvasDialogView>(
                "Packages/com.ishix.saven/Dialogs/Prefabs/SavenCanvasDialog.prefab");
            var template = Object.Instantiate(prefab);
            var input = new GameObject("Recovery test input", typeof(UnityEngine.EventSystems.EventSystem),
                Type.GetType("UnityEngine.InputSystem.UI.InputSystemUIInputModule, Unity.InputSystem", true));
            try
            {
                var eventSystem = input.GetComponent<UnityEngine.EventSystems.EventSystem>();
                Assert.That(UnityEngine.EventSystems.EventSystem.current, Is.SameAs(eventSystem));
                Assert.That(SavenRecoveryDialogFallback.HasActiveInputModule(eventSystem), Is.True);
                var field = loadRecovery ? "_cancelButton" : "_confirmButton";
                var button = (SavenCanvasDialogButton)typeof(SavenCanvasDialogView)
                    .GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(template);
                button.interactable = false;
                Configure("_dialogPresenter", new SavenCanvasDialogPresenter(template));

                if (loadRecovery)
                {
                    File.WriteAllBytes(_store.FilePath, s_corruptSave);
                    await SavenManager.InitializeAsync();
                    var recovery = SavenManager.RecoverPendingLoadsAsync();
                    await WaitFor(() => FindFallback() != null, "No fallback for disabled cancel.");
                    Assert.That(File.ReadAllBytes(_store.FilePath), Is.EqualTo(s_corruptSave));
                    await SavenManager.RestoreFromCloudAsync(new Model { Level = 17 });
                    await recovery;
                }
                else
                {
                    InitializeWithBlockedStorage();
                    await WaitFor(() => FindFallback() != null, "No fallback for disabled retry.");
                    Assert.That(Time.timeScale, Is.Zero);
                    File.Delete(Path.Combine(_directory, SaveStore.RecoveryDirectoryName));
                    Submit(FindFallback().GetComponent<UIDocument>().rootVisualElement.Q<Button>("dialog-confirm"));
                    await WaitFor(() => !SavenManager.IsStorageSaveBlocked, "Retry did not resolve the failure.");
                    Assert.That(Time.timeScale, Is.EqualTo(_gameTimeScale));
                }
            }
            finally
            {
                Object.DestroyImmediate(template.gameObject);
                Object.DestroyImmediate(input);
            }
        }
#endif

        [TestCase("missing-presenter", true)]
        [TestCase("unconfigured-prefab", true)]
        [TestCase("missing-texts", true)]
        [TestCase("throws", false)]
        public async Task SyncStorageFailureUsesBundledDialogAndItsRetryAction(string configuration, bool pauseTime)
        {
            Configure("_pauseTimeOnSaveFailure", pauseTime);
            switch (configuration)
            {
                case "unconfigured-prefab":
                    Configure("_dialogPresenter", new SavenCanvasDialogPresenter());
                    break;
                case "missing-texts":
                    Configure("_dialogPresenter", new ControlledPresenter());
                    Configure("_dialogTexts", null);
                    break;
                case "throws":
                    Configure("_dialogPresenter", new ThrowingPresenter());
                    break;
            }

            InitializeWithBlockedStorage();
            await WaitFor(() => FindFallback() != null, "The built-in recovery dialog did not appear.");
            var document = FindFallback().GetComponent<UIDocument>();
            Assert.That(document.rootVisualElement.panel, Is.Not.Null);
            Assert.That(SavenManager.IsStorageSaveBlocked, Is.True);
            Assert.That(Time.timeScale, Is.EqualTo(pauseTime ? 0f : _gameTimeScale));
            Assert.That(File.ReadAllBytes(_store.FilePath), Is.EqualTo(s_corruptSave));
            Assert.That(SavenManager.HasPendingLoadRecovery, Is.False);

            File.Delete(Path.Combine(_directory, SaveStore.RecoveryDirectoryName));
            Submit(document.rootVisualElement.Q<Button>("dialog-confirm"));
            await WaitFor(() => !SavenManager.IsStorageSaveBlocked && FindFallback() == null,
                "The built-in retry button did not resolve storage recovery.");
            Assert.That(Time.timeScale, Is.EqualTo(_gameTimeScale));
            Assert.That(File.ReadAllBytes(Path.Combine(_directory, _fileName)), Is.EqualTo(s_corruptSave));
            Assert.That(_store.FilePath, Is.EqualTo(Path.Combine(_directory, SaveStore.RecoveryDirectoryName, _fileName)));
            Assert.That(_store.TryLoad<Model>(out var data, out _), Is.True);
            Assert.That(data.Level, Is.EqualTo(5));
        }

        [Test]
        public async Task FallbackCanOfferAnExplicitContinueAfterPauseAndFailedResumeRetry()
        {
            InitializeWithBlockedStorage();
            await WaitFor(() => FindFallback() != null, "The built-in recovery dialog did not appear before pause.");
            var firstView = FindFallback();
            Lifecycle.OnApplicationPause(true);
            await WaitFor(() => firstView == null, "Pausing did not close the built-in recovery dialog.");
            Assert.That(SavenManager.IsStorageSaveBlocked, Is.True);
            Assert.That(Time.timeScale, Is.Zero);

            Lifecycle.OnApplicationPause(false);
            await WaitFor(() => FindFallback() != null, "Failed resume retry did not reopen the built-in dialog.");
            var root = FindFallback().GetComponent<UIDocument>().rootVisualElement;
            var retry = root.Q<Button>("dialog-cancel");
            Assert.That(retry.style.display.value, Is.EqualTo(DisplayStyle.Flex));

            LogAssert.Expect(LogType.Warning, new Regex("Continuing without saving"));
            Submit(root.Q<Button>("dialog-confirm"));
            await WaitFor(() => !SavenManager.IsStorageSaveBlocked && FindFallback() == null,
                "The explicit continue action did not release the game.");
            Assert.That(Time.timeScale, Is.EqualTo(_gameTimeScale));
            Assert.That(SavenManager.PendingStorageSaveError, Is.Not.Null);
            Assert.That(File.ReadAllBytes(_store.FilePath), Is.EqualTo(s_corruptSave));
        }

        [Test]
        public async Task BothStorageDialogsFailDuringPlayAndRetainThePendingSnapshotAndError()
        {
            Configure("_dialogPresenter", new ThrowingPresenter());
            SavenManager.Initialize();
            Lifecycle.LoadRecoveryDialogFallback = () => null;
            var temporary = _store.TemporaryFilePath;
            var alternate = Path.Combine(_directory, SaveStore.RecoveryDirectoryName, Path.GetFileName(temporary));
            Directory.CreateDirectory(temporary);
            Directory.CreateDirectory(alternate);
            var notificationCount = 0;
            Exception notification = null;
            float? timeAtNotification = null;
            SavenManager.SaveRecoveryDialogFailed += error =>
            {
                notificationCount++;
                notification = error;
                timeAtNotification = Time.timeScale;
            };

            var write = SavenManager.SaveAsync<Model>();
            await WaitFor(() => write.IsCompleted && notification != null, "The game was not notified of display failure.");
            Assert.That(write.IsFaulted, Is.True);
            var writeError = SavenManager.PendingStorageSaveError;
            Assert.That(writeError, Is.Not.Null);
            Assert.That(notification, Is.TypeOf<AggregateException>());
            Assert.That(((AggregateException)notification).InnerExceptions.Count, Is.EqualTo(2));
            Assert.That(timeAtNotification, Is.EqualTo(_gameTimeScale));
            Assert.That(SavenManager.IsStorageSaveBlocked, Is.True);
            Assert.That(SavenManager.CanContinueWithoutSaving, Is.False);
            Assert.That(SavenManager.TryContinueWithoutSaving(), Is.False);
            Assert.That(SavenManager.PendingStorageSaveError, Is.SameAs(writeError));
            Assert.That(SavenManager.ResetAsync<Model>().IsFaulted, Is.True);
            SavenManager.Get<Model>().Level = 99;
            await Awaitable.NextFrameAsync();
            Assert.That(notificationCount, Is.EqualTo(1));

            Directory.Delete(temporary);
            Directory.Delete(alternate);
            await SavenManager.RetryPendingStorageSavesAsync();
            Assert.That(SavenManager.IsStorageSaveBlocked, Is.False);
            Assert.That(SavenManager.PendingStorageSaveError, Is.Null);
            Assert.That(_store.TryLoad<Model>(out var data, out _), Is.True);
            Assert.That(data.Level, Is.EqualTo(5));
        }

        [Test]
        public async Task LoadDisplayFailureFaultsSharedTaskWithoutChangingSaveAndAllowsReentry()
        {
            var presenter = new ControlledPresenter();
            Configure("_dialogPresenter", presenter);
            File.WriteAllBytes(_store.FilePath, s_corruptSave);
            await SavenManager.InitializeAsync();
            var state = SavenManager.GetState<Model>();
            var originalError = state.PendingLoadError;
            Lifecycle.LoadRecoveryDialogFallback = () => null;
            var first = SavenManager.RecoverPendingLoadsAsync();
            Assert.That(SavenManager.RecoverPendingLoadsAsync(), Is.SameAs(first));
            presenter.Fail();
            await WaitFor(() => first.IsCompleted, "Load recovery did not return its display failure.");
            Assert.That(first.Exception?.InnerException, Is.TypeOf<AggregateException>());
            Assert.That(state.LoadStatus, Is.EqualTo(SavenLoadStatus.RecoveryPending));
            Assert.That(state.PendingLoadError, Is.SameAs(originalError));
            Assert.That(File.ReadAllBytes(_store.FilePath), Is.EqualTo(s_corruptSave));

            Lifecycle.LoadRecoveryDialogFallback = SavenRecoveryDialogFallback.Load;
            Configure("_dialogPresenter", new ThrowingPresenter());
            var retry = SavenManager.RecoverPendingLoadsAsync();
            Assert.That(retry, Is.Not.SameAs(first));
            await WaitFor(() => FindFallback() != null, "The built-in load dialog did not appear.");
            await SavenManager.RestoreFromCloudAsync(new Model { Level = 17 });
            await WaitFor(() => retry.IsCompleted && FindFallback() == null,
                "External restoration did not complete recovery and close the built-in dialog.");
            Assert.That(retry.IsCompletedSuccessfully, Is.True);
            Assert.That(state.LoadStatus, Is.EqualTo(SavenLoadStatus.RestoredFromCloud));
            Assert.That(state.Model.Level, Is.EqualTo(17));
            Assert.That(SavenManager.HasPendingLoadRecovery, Is.False);
        }

        [Test]
        public async Task NormalStorageDialogCancelsOnPauseAndReopensAfterUnsuccessfulResumeRetry()
        {
            var presenter = new ControlledPresenter();
            Configure("_dialogPresenter", presenter);
            InitializeWithBlockedStorage();
            await WaitFor(() => presenter.Calls == 1, "The configured dialog did not appear.");
            Assert.That(FindFallback(), Is.Null);
            var firstToken = presenter.LastToken;
            Lifecycle.OnApplicationPause(true);
            Assert.That(firstToken.IsCancellationRequested, Is.True);
            Assert.That(Time.timeScale, Is.Zero);
            Lifecycle.OnApplicationPause(false);
            await WaitFor(() => presenter.Calls == 2, "Resume did not retry and reopen the configured dialog.");
            Assert.That(FindFallback(), Is.Null);
            Assert.That(presenter.LastToken.IsCancellationRequested, Is.False);
            Assert.That(presenter.CancelLabel, Is.Not.Empty);
            File.Delete(Path.Combine(_directory, SaveStore.RecoveryDirectoryName));
            await SavenManager.RetryPendingStorageSavesAsync();
            Assert.That(presenter.LastToken.IsCancellationRequested, Is.True);
            Assert.That(Time.timeScale, Is.EqualTo(_gameTimeScale));
        }

        [Test]
        public async Task GameManagedStorageRecoveryRetainsGameControl()
        {
            var presenter = new ControlledPresenter();
            Configure("_dialogPresenter", presenter);
            Configure("_recoveryDialogMode", SavenRecoveryDialogMode.GameManaged);
            Configure("_pauseTimeOnSaveFailure", false);
            InitializeWithBlockedStorage();
            await Awaitable.NextFrameAsync();
            Assert.That(SavenManager.IsStorageSaveBlocked, Is.True);
            Assert.That(Time.timeScale, Is.EqualTo(_gameTimeScale));
            Assert.That(presenter.Calls, Is.Zero);
            Assert.That(FindFallback(), Is.Null);
            File.Delete(Path.Combine(_directory, SaveStore.RecoveryDirectoryName));
            await SavenManager.RetryPendingStorageSavesAsync();
            Assert.That(SavenManager.IsStorageSaveBlocked, Is.False);
        }

        [Test]
        public void StandardLoadRecoveryWithNoPendingSaveNeedsNoPresenter()
        {
            SavenManager.Initialize();
            Assert.That(SavenManager.RecoverPendingLoadsAsync().IsCompletedSuccessfully, Is.True);
            Assert.That(FindFallback(), Is.Null);
        }

        void InitializeWithBlockedStorage()
        {
            File.WriteAllBytes(_store.FilePath, s_corruptSave);
            File.WriteAllText(Path.Combine(_directory, "CorruptSaves"), "archive blocked");
            File.WriteAllText(Path.Combine(_directory, SaveStore.RecoveryDirectoryName), "recovery blocked");
            LogAssert.Expect(LogType.Error, new Regex("Starting over automatically"));
            SavenManager.Initialize();
            Assert.That(SavenManager.Get<Model>().Level, Is.EqualTo(5));
        }

        void Configure(string name, object value)
            => typeof(SavenSettings).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(_settings, value);

        static void ResetManager()
            => typeof(SavenManager).GetMethod("ResetState", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, null);

        static SavenLifecycle Lifecycle => Object.FindFirstObjectByType<SavenLifecycle>();

        static SavenUIToolkitDialogView FindFallback() => Object.FindFirstObjectByType<SavenUIToolkitDialogView>();

        static void Submit(Button button)
        {
            using var submit = NavigationSubmitEvent.GetPooled();
            submit.target = button;
            button.SendEvent(submit);
        }

        static async Task WaitFor(Func<bool> condition, string failure)
        {
            var deadline = Time.realtimeSinceStartup + 5f;
            while (!condition() && Time.realtimeSinceStartup < deadline)
                await Awaitable.NextFrameAsync();

            Assert.That(condition(), Is.True, failure);
        }

        sealed class ControlledPresenter : ISavenDialogPresenter
        {
            TaskCompletionSource<bool> _response;

            internal int Calls { get; private set; }
            internal CancellationToken LastToken { get; private set; }
            internal string CancelLabel { get; private set; }

            public async Task<bool> ConfirmAsync(string title, string message, string confirmButtonText,
                string cancelButtonText, CancellationToken cancellationToken = default)
            {
                Calls++;
                LastToken = cancellationToken;
                CancelLabel = cancelButtonText;
                var response = _response = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                using var registration = cancellationToken.Register(() => response.TrySetCanceled(cancellationToken));
                return await response.Task;
            }

            internal void Fail() => _response.SetException(new InvalidOperationException("Could not display recovery."));
        }

        sealed class ThrowingPresenter : ISavenDialogPresenter
        {
            public Task<bool> ConfirmAsync(string title, string message, string confirmButtonText,
                string cancelButtonText, CancellationToken cancellationToken = default)
                => throw new InvalidOperationException("Could not display recovery.");
        }

        [Serializable]
        public sealed class Model
        {
            public int Level;
        }
    }
}
