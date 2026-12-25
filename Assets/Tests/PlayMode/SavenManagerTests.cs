using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
#if UNITY_EDITOR
using System.Linq;
#endif
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Saven.Tests
{
    public sealed class SavenManagerTests
    {
        Scene _originalScene;
        Scene _testScene;
        string _fileName;
        SaveStore _store;
        SaveStore _secondStore;

        static readonly SavenRecoveryDialogMode[] s_recoveryModes =
            { SavenRecoveryDialogMode.SavenDefault, SavenRecoveryDialogMode.GameManaged };

        [Test]
        public void SavenInitializerRejectsPlayModeAndPlayerInitialization()
        {
            var configuration = new SavenConfiguration();
            configuration.Register<Model>("editor-only.dat");
            var syncError = Assert.Throws<InvalidOperationException>(() => SavenInitializer.Initialize(configuration));
            Assert.That(syncError.Message, Does.Contain(nameof(SavenManager)));

            var asyncError = Assert.ThrowsAsync<InvalidOperationException>(() => SavenInitializer.InitializeAsync(configuration));
            Assert.That(asyncError.Message, Does.Contain(nameof(SavenManager)));

            var factoryCalls = 0;
            var initializer = new SavenInitializer(configuration, (_, _) =>
            {
                factoryCalls++;
                throw new InvalidOperationException("The editor store factory was invoked.");
            });
            Assert.That(Assert.Throws<InvalidOperationException>(() => initializer.Initialize()).Message,
                Is.EqualTo(syncError.Message));
            Assert.That(Assert.ThrowsAsync<InvalidOperationException>(() => initializer.InitializeAsync()).Message,
                Is.EqualTo(asyncError.Message));
            Assert.That(factoryCalls, Is.Zero);
        }

        [TestCase(50, 49_999_999L, true, true, SavenRecoveryDialogMode.SavenDefault)]
        [TestCase(50, 50_000_000L, true, false, SavenRecoveryDialogMode.SavenDefault)]
        [TestCase(50, null, true, false, SavenRecoveryDialogMode.SavenDefault)]
        [TestCase(0, 0L, true, false, SavenRecoveryDialogMode.SavenDefault)]
        [TestCase(50, 0L, false, false, SavenRecoveryDialogMode.SavenDefault)]
        [TestCase(50, 49_999_999L, true, true, SavenRecoveryDialogMode.GameManaged)]
        public void StartupStorageNoticeChecksOnceWithoutBlockingSaves(int threshold, long? available,
            bool showWarning, bool shouldWarn, SavenRecoveryDialogMode mode)
        {
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var presenter = new StartupNoticePresenter();
            var settings = ScriptableObject.CreateInstance<SavenSettings>();
            try
            {
                typeof(SavenSettings).GetField("_startupStorageWarningMegabytes", fields).SetValue(settings, threshold);
                typeof(SavenSettings).GetField("_recoveryDialogMode", fields).SetValue(settings, mode);
                typeof(SavenSettings).GetField("_showStartupStorageWarning", fields).SetValue(settings, showWarning);
                typeof(SavenSettings).GetField("_dialogPresenter", fields).SetValue(settings, presenter);
                typeof(SavenSettings).GetField("_dialogTexts", fields)
                    .SetValue(settings, SavenSettings.LoadFromResources().DialogTexts);
                typeof(SavenManager).GetField("s_settings", BindingFlags.Static | BindingFlags.NonPublic)
                    .SetValue(null, settings);

                var timeScale = Time.timeScale;
                SavenManager.Initialize();
                Assert.That(SavenManager.WhenInitializedAsync().IsCompletedSuccessfully, Is.True);
                var lifecycle = Object.FindFirstObjectByType<SavenLifecycle>();
                Assert.That(lifecycle, Is.Not.Null);
                var checks = 0;
                long? ReadCapacity()
                {
                    checks++;
                    return available;
                }

                lifecycle.CheckStartupStorageOnce(ReadCapacity);
                Assert.That(SavenManager.IsStorageSaveBlocked, Is.False);
                Assert.That(Time.timeScale, Is.EqualTo(timeScale));
                presenter.Acknowledge.TrySetResult(true);
                lifecycle.CheckStartupStorageOnce(ReadCapacity);

                Assert.That(checks, Is.EqualTo(threshold == 0 || !showWarning ? 0 : 1));
                Assert.That(presenter.Calls, Is.EqualTo(shouldWarn ? 1 : 0));
                Assert.That(SavenManager.IsStorageSaveBlocked, Is.False);
                Assert.That(Time.timeScale, Is.EqualTo(timeScale));
            }
            finally
            {
                Object.DestroyImmediate(settings);
            }
        }

        sealed class StartupNoticePresenter : ISavenDialogPresenter
        {
            public int Calls { get; private set; }
            public TaskCompletionSource<bool> Acknowledge { get; } = new();

            public Task<bool> ConfirmAsync(string title, string message, string confirmButtonText, string cancelButtonText,
                CancellationToken cancellationToken = default)
            {
                Calls++;
                Assert.That(title, Is.Not.Empty);
                Assert.That(message, Is.Not.Empty);
                Assert.That(confirmButtonText, Is.Not.Empty);
                Assert.That(cancelButtonText, Is.Null);
                return Acknowledge.Task;
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void StorageRecoveryOnlyChangesTimeScaleWhenEnabled(bool pauseTime)
        {
            var settings = ScriptableObject.CreateInstance<SavenSettings>();
            var originalTimeScale = Time.timeScale;
            SavenLifecycle lifecycle = null;
            try
            {
                Assert.That(settings.PauseTimeOnSaveFailure, Is.True);
                if (!pauseTime)
                    typeof(SavenSettings).GetField("_pauseTimeOnSaveFailure", BindingFlags.Instance | BindingFlags.NonPublic)
                        .SetValue(settings, false);
                typeof(SavenManager).GetField("s_settings", BindingFlags.Static | BindingFlags.NonPublic)
                    .SetValue(null, settings);

                Time.timeScale = 0.5f;
                SavenManager.Initialize();
                lifecycle = Object.FindFirstObjectByType<SavenLifecycle>();
                lifecycle.PauseForStorage();
                Assert.That(SavenManager.IsStorageSaveBlocked, Is.True);
                Assert.That(Time.timeScale, Is.EqualTo(pauseTime ? 0f : 0.5f));

                if (!pauseTime)
                    Time.timeScale = 0.75f;
                lifecycle.SendMessage("Update");
                Assert.That(SavenManager.IsStorageSaveBlocked, Is.False);
                Assert.That(Time.timeScale, Is.EqualTo(pauseTime ? 0.5f : 0.75f));
            }
            finally
            {
                if (lifecycle != null)
                    Object.DestroyImmediate(lifecycle.gameObject);
                Time.timeScale = originalTimeScale;
                Object.DestroyImmediate(settings);
            }
        }

        [UnityTest]
        public IEnumerator WaitersAreNotifiedBySynchronousInitialization() => CheckInitializationWaiters(useAsync: false);

        [UnityTest]
        public IEnumerator WaitersAreNotifiedByAsynchronousInitialization() => CheckInitializationWaiters(useAsync: true);

        static IEnumerator CheckInitializationWaiters(bool useAsync)
        {
            var mainThread = Thread.CurrentThread.ManagedThreadId;
            var ready = SavenManager.WhenInitializedAsync();
            Assert.That(ready.IsCompleted, Is.False);
            Assert.That(SavenManager.IsInitialized, Is.False);
            Assert.Throws<InvalidOperationException>(() => SavenManager.GetInitializedService());

            var configuration = new SavenConfiguration();
            configuration.Register($"saven-ready-{Guid.NewGuid():N}.dat", () => new Model { Level = 7 });
            var callbacks = 0;
            var callbackThread = 0;
            var loadedLevel = 0;
            using var subscription = SavenManager.OnInitialized(() =>
            {
                callbacks++;
                callbackThread = Thread.CurrentThread.ManagedThreadId;
                loadedLevel = SavenManager.Get<Model>().Level;
            });
            SavenManager.OnInitialized(() => callbacks += 100).Dispose();
            Assert.That(callbacks, Is.Zero);

            if (useAsync)
            {
                var initialize = SavenManager.InitializeAsync(configuration);
                yield return new WaitUntil(() => initialize.IsCompleted);
                initialize.GetAwaiter().GetResult();
            }
            else
                SavenManager.Initialize(configuration);

            Assert.That(ready.IsCompletedSuccessfully, Is.True);
            Assert.That(SavenManager.WhenInitializedAsync().IsCompletedSuccessfully, Is.True);
            Assert.That(SavenManager.IsInitialized, Is.True);
            var service = SavenManager.GetInitializedService();
            Assert.That(service.GetState<Model>(), Is.SameAs(SavenManager.GetState<Model>()));
            Assert.That(Object.FindFirstObjectByType<SavenLifecycle>() != null, Is.True);
            Assert.That(callbacks, Is.EqualTo(1));
            Assert.That(callbackThread, Is.EqualTo(mainThread));
            Assert.That(loadedLevel, Is.EqualTo(7));

            using var lateSubscription = SavenManager.OnInitialized(() => callbacks++);
            Assert.That(callbacks, Is.EqualTo(2));
            SavenManager.Initialize();
            Assert.That(callbacks, Is.EqualTo(2));
        }

        [Test]
        public void FailedInitializationFaultsWaitersAndRetryNotifiesSubscribers()
        {
            var failure = new InvalidOperationException("Test initialization failed.");
            var fail = true;
            SavenManager.Register($"saven-retry-{Guid.NewGuid():N}.dat", () => fail ? throw failure : new Model());

            var ready = SavenManager.WhenInitializedAsync();
            var callbacks = 0;
            using var subscription = SavenManager.OnInitialized(() => callbacks++);
            Assert.That(Assert.Throws<InvalidOperationException>(SavenManager.Initialize), Is.SameAs(failure));
            Assert.That(ready.IsFaulted, Is.True);
            Assert.That(ready.Exception.InnerException, Is.SameAs(failure));
            Assert.That(SavenManager.IsInitialized, Is.False);
            Assert.That(callbacks, Is.Zero);

            fail = false;
            SavenManager.Initialize();
            Assert.That(SavenManager.WhenInitializedAsync().IsCompletedSuccessfully, Is.True);
            Assert.That(SavenManager.IsInitialized, Is.True);
            Assert.That(callbacks, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator AsyncLoadUsesWorkerOnlyWhenAllowedAndInitializesOnMainThread()
        {
            var mainThread = Thread.CurrentThread.ManagedThreadId;
            var directory = Path.Combine(Application.temporaryCachePath, $"saven-load-{Guid.NewGuid():N}");

            try
            {
                foreach (var allowWorker in new[] { true, false })
                {
                    var serializer = new ThreadRecordingSerializer();
                    var store = new SaveStore(directory, serializer, 1, "save.dat", null,
                        editorJson: false, allowWorkerDeserialization: allowWorker);
                    store.Save(new ThreadRecordingModel { value = 7 });

                    var service = new SavenService();
                    service.Register<ThreadRecordingModel>(store);
                    var initialization = service.InitializeAsync();
                    yield return new WaitUntil(() => initialization.IsCompleted);
                    initialization.GetAwaiter().GetResult();

                    var model = service.Get<ThreadRecordingModel>();
                    Assert.That(model.value, Is.EqualTo(7));
                    Assert.That(model.initializationThread, Is.EqualTo(mainThread));
#if UNITY_WEBGL && !UNITY_EDITOR
                    Assert.That(serializer.DeserializationThread, Is.EqualTo(mainThread));
#else
                    Assert.That(serializer.DeserializationThread == mainThread, Is.EqualTo(!allowWorker));
#endif
                }
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
            }
        }

        sealed class ThreadRecordingSerializer : ISavenSerializer, ISavenWorkerDeserialization
        {
            readonly JsonSavenSerializer _serializer = new();

            public string FormatId => _serializer.FormatId;
            public bool PreferWorkerThreadForDeserialization => true;
            public int DeserializationThread { get; private set; }

            public byte[] Serialize<T>(T value) => _serializer.Serialize(value);

            public T Deserialize<T>(byte[] data)
            {
                DeserializationThread = Thread.CurrentThread.ManagedThreadId;
                return _serializer.Deserialize<T>(data);
            }
        }

        [Serializable]
        sealed class ThreadRecordingModel : ISavenInitialize
        {
            public int value;
            [NonSerialized] public int initializationThread;

            public void OnSavenInitialize() => initializationThread = Thread.CurrentThread.ManagedThreadId;
        }

        [UnityTest]
        public IEnumerator InitializeKeepsOneLifecycleAcrossScenesAndSavesOncePerPause()
        {
            _originalScene = SceneManager.GetActiveScene();
            _fileName = $"saven-manager-test-{Guid.NewGuid():N}.dat";
            var settings = SavenSettings.LoadFromResources();
            Assert.That(settings != null, Is.True);
            _store = settings.CreateSaveStore(_fileName);

            _testScene = SceneManager.CreateScene(_fileName);
            Assert.That(SceneManager.SetActiveScene(_testScene), Is.True);
            Assert.That(Object.FindObjectsByType<SavenLifecycle>(FindObjectsSortMode.None), Is.Empty);

            SavenManager.Register<Model>(_fileName);
            SavenManager.Initialize();
            Assert.That(SavenManager.TryGetSaveMetadata<Model>(out _, out _), Is.False);
            var lifecycles = Object.FindObjectsByType<SavenLifecycle>(FindObjectsSortMode.None);
            Assert.That(lifecycles, Has.Length.EqualTo(1));

            var lifecycle = lifecycles[0];
            var state = SavenManager.GetState<Model>();
            SavenManager.Initialize();
            Assert.That(Object.FindObjectsByType<SavenLifecycle>(FindObjectsSortMode.None),
                Is.EqualTo(new[] { lifecycle }));
            Assert.That(SavenManager.GetState<Model>(), Is.SameAs(state));

            var duplicateHost = new GameObject("Duplicate SavenLifecycle");
            var duplicate = duplicateHost.AddComponent<SavenLifecycle>();
            yield return null;
            Assert.That(duplicate == null, Is.True);
            Assert.That(duplicateHost != null, Is.True);

            Assert.That(SceneManager.SetActiveScene(_originalScene), Is.True);
            yield return SceneManager.UnloadSceneAsync(_testScene);
            Assert.That(lifecycle != null, Is.True);
            Assert.That(SavenManager.Get<Model>(), Is.SameAs(state.Model));

            var completions = 0;
            state.BeforeSave += () => state.Model.Level++;
            SavenManager.SaveCompleted += (type, succeeded) =>
            {
                if (type == typeof(Model) && succeeded)
                    completions++;
            };

            var beforeSave = DateTime.UtcNow;
            // Simulate Unity's pause callback without changing the Editor's focus.
            lifecycle.SendMessage("OnApplicationPause", false);
            lifecycle.SendMessage("OnApplicationPause", true);
            lifecycle.SendMessage("OnApplicationPause", true);
            Assert.That(completions, Is.EqualTo(1));
            Assert.That(_store.TryLoad<Model>(out var saved, out _), Is.True);
            Assert.That(saved.Level, Is.EqualTo(1));
            Assert.That(SavenManager.TryGetSaveMetadata<Model>(out var count, out var savedUtc), Is.True);
            Assert.That(count, Is.EqualTo(1));
            Assert.That(savedUtc.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(savedUtc, Is.InRange(beforeSave, DateTime.UtcNow));

            lifecycle.SendMessage("OnApplicationPause", false);
            lifecycle.SendMessage("OnApplicationPause", true);
            Assert.That(completions, Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator PauseSaveNotifiesOnceAroundAllModels()
        {
            RegisterTwoModels();
            var lifecycle = Object.FindFirstObjectByType<SavenLifecycle>();
            var events = new List<string>();
            SavenManager.BeforePauseSave += () =>
            {
                events.Add("before pause");
                SavenManager.Get<Model>().Level = 5;
            };
            SavenManager.BeforeSaveAll += () =>
            {
                events.Add("before all");
                SavenManager.Get<SecondModel>().Level = SavenManager.Get<Model>().Level;
            };
            SavenManager.GetState<Model>().BeforeSave += () => events.Add("before model");
            SavenManager.GetState<SecondModel>().BeforeSave += () =>
            {
                events.Add("before second model");
                SavenManager.Get<Model>().Level = SavenManager.Get<SecondModel>().Level + 1;
            };
            SavenManager.SaveCompleted += (type, succeeded) =>
            {
                events.Add(succeeded ? "saved" : "failed");
                if (type == typeof(Model))
                    SavenManager.Get<SecondModel>().Level = 999;
            };
            SavenManager.PauseSaveCompleted += succeeded => events.Add(succeeded ? "completed" : "batch failed");

            yield return WaitForSave(SavenManager.SaveAllAsync());
            Assert.That(events, Is.EqualTo(new[] { "before all", "before model", "before second model", "saved", "saved" }));
            Assert.That(_store.TryLoad<Model>(out var manualSaved, out _), Is.True);
            Assert.That(manualSaved.Level, Is.EqualTo(1));
            events.Clear();

            SavenManager.SaveOnPause = false;
            lifecycle.SendMessage("OnApplicationPause", false);
            lifecycle.SendMessage("OnApplicationPause", true);
            Assert.That(events, Is.Empty);
            lifecycle.SendMessage("OnApplicationPause", false);
            SavenManager.SaveOnPause = true;

            lifecycle.SendMessage("OnApplicationPause", true);
            lifecycle.SendMessage("OnApplicationPause", true);
            yield return null;

            Assert.That(events, Is.EqualTo(new[]
                { "before pause", "before all", "before model", "before second model", "saved", "saved", "completed" }));
            Assert.That(_store.TryLoad<Model>(out var saved, out _), Is.True);
            Assert.That(saved.Level, Is.EqualTo(6));
            Assert.That(_secondStore.TryLoad<SecondModel>(out var secondSaved, out _), Is.True);
            Assert.That(secondSaved.Level, Is.EqualTo(5));
        }

        [UnityTest]
        public IEnumerator BeforeSaveAllRunsOnceForIntervalAndQuitSaves()
        {
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var settings = Object.Instantiate(SavenSettings.LoadFromResources());
            try
            {
                typeof(SavenSettings).GetField("_autoSaveInterval", fields)
                    .SetValue(settings, SavenAutoSaveInterval.ThirtySeconds);
                typeof(SavenManager).GetField("s_settings", BindingFlags.Static | BindingFlags.NonPublic)
                    .SetValue(null, settings);
                RegisterTwoModels();
                var lifecycle = Object.FindFirstObjectByType<SavenLifecycle>();
                var batches = 0;
                var saved = 0;
                SavenManager.BeforeSaveAll += () => batches++;
                SavenManager.SaveCompleted += (_, succeeded) =>
                {
                    Assert.That(succeeded, Is.True);
                    saved++;
                };

                lifecycle.SendMessage("OnApplicationPause", false);
                yield return WaitForSave(SavenManager.SaveAsync<Model>());
                Assert.That(batches, Is.Zero);
                saved = 0;

                typeof(SavenLifecycle).GetField("_elapsed", fields).SetValue(lifecycle, 30f);
                lifecycle.SendMessage("Update");
                yield return new WaitUntil(() => saved >= 2);
                Assert.That(batches, Is.EqualTo(1));
                Assert.That(saved, Is.EqualTo(2));

                lifecycle.SendMessage("OnApplicationQuit");
                yield return new WaitUntil(() => saved >= 4);
                Assert.That(batches, Is.EqualTo(2));
                Assert.That(saved, Is.EqualTo(4));
            }
            finally
            {
                ResetManager();
                Object.Destroy(settings);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void QuitSaveUsesSettingsAndLiveOverrides(bool enabledInSettings)
        {
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var settings = Object.Instantiate(SavenSettings.LoadFromResources());
            try
            {
                typeof(SavenSettings).GetField("_saveOnQuit", fields).SetValue(settings, enabledInSettings);
                typeof(SavenManager).GetField("s_settings", BindingFlags.Static | BindingFlags.NonPublic)
                    .SetValue(null, settings);
                RegisterTwoModels();
                var lifecycle = Object.FindFirstObjectByType<SavenLifecycle>();
                lifecycle.SendMessage("OnApplicationPause", false);

                var batches = 0;
                SavenManager.BeforeSaveAll += () => batches++;
                SavenManager.Get<Model>().Level = 1;
                Assert.That(SavenManager.SaveOnQuit, Is.EqualTo(enabledInSettings));
                lifecycle.SendMessage("OnApplicationQuit");
                Assert.That(batches, Is.EqualTo(enabledInSettings ? 1 : 0));
                Assert.That(_store.TryLoad<Model>(out var saved, out _), Is.EqualTo(enabledInSettings));
                if (enabledInSettings)
                    Assert.That(saved.Level, Is.EqualTo(1));

                SavenManager.SaveOnQuit = !enabledInSettings;
                SavenManager.Get<Model>().Level = 2;
                lifecycle.SendMessage("OnApplicationQuit");
                Assert.That(batches, Is.EqualTo(1));
                Assert.That(_store.TryLoad<Model>(out saved, out _), Is.True);
                Assert.That(saved.Level, Is.EqualTo(enabledInSettings ? 1 : 2));

                SavenManager.SaveOnQuit = enabledInSettings;
                SavenManager.Get<Model>().Level = 3;
                lifecycle.SendMessage("OnApplicationQuit");
                Assert.That(batches, Is.EqualTo(enabledInSettings ? 2 : 1));
                Assert.That(settings.SaveOnQuit, Is.EqualTo(enabledInSettings));

                // Exercise the same reset used when entering Play Mode without a domain reload.
                SavenManager.SaveOnQuit = false;
                ResetManager();
                Assert.That(SavenManager.SaveOnQuit, Is.True);
            }
            finally
            {
                ResetManager();
                Object.Destroy(settings);
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void QuitSaveWhilePausedRunsOnlyWhenPauseSaveIsDisabled(bool saveOnPause)
        {
            RegisterTwoModels();
            var lifecycle = Object.FindFirstObjectByType<SavenLifecycle>();
            lifecycle.SendMessage("OnApplicationPause", false);
            SavenManager.SaveOnPause = saveOnPause;
            var batches = 0;
            SavenManager.BeforeSaveAll += () => batches++;

            lifecycle.SendMessage("OnApplicationPause", true);
            Assert.That(batches, Is.EqualTo(saveOnPause ? 1 : 0));
            lifecycle.SendMessage("OnApplicationQuit");
            Assert.That(batches, Is.EqualTo(1));
        }

        [Test]
        public void QuitSaveCompletesAfterABatchRequestedFromSaveCompleted()
        {
            RegisterTwoModels();
            var lifecycle = Object.FindFirstObjectByType<SavenLifecycle>();
            Task batch = null;
            SavenManager.SaveCompleted += RequestBatch;

            lifecycle.SendMessage("OnApplicationPause", false);
            var batchFinishedBeforeQuit = false;
            SavenManager.BeforeSaveAll += () =>
            {
                batchFinishedBeforeQuit = batch?.IsCompletedSuccessfully == true;
                SavenManager.Get<Model>().Level++;
            };
            SavenManager.Get<Model>().Level = 10;
            var first = SavenManager.SaveAsync<Model>();
#if !UNITY_WEBGL || UNITY_EDITOR
            Assert.That(first.IsCompleted, Is.False);
            Assert.That(batch, Is.Null);
#endif
            lifecycle.SendMessage("OnApplicationQuit");

            Assert.That(first.IsCompletedSuccessfully, Is.True);
            Assert.That(batch, Is.Not.Null);
            Assert.That(batch.IsCompletedSuccessfully, Is.True);
            Assert.That(batchFinishedBeforeQuit, Is.True);
            Assert.That(_store.TryLoad<Model>(out var saved, out _), Is.True);
            Assert.That(saved.Level, Is.EqualTo(12));

            void RequestBatch(Type type, bool succeeded)
            {
                SavenManager.SaveCompleted -= RequestBatch;
                batch = SavenManager.SaveAllAsync();
            }
        }

        [UnityTest]
        public IEnumerator PauseSaveAbortsBeforeWritingWhenAModelCannotPrepare()
        {
            RegisterTwoModels();
            var lifecycle = Object.FindFirstObjectByType<SavenLifecycle>();
            var results = new List<bool>();
            var beforeCount = 0;
            var secondBeforeCount = 0;
            var completions = new List<bool>();
            SavenManager.BeforePauseSave += () => beforeCount++;
            SavenManager.GetState<Model>().BeforeSave += () => throw new InvalidOperationException("Test pause save failed.");
            SavenManager.GetState<SecondModel>().BeforeSave += () => secondBeforeCount++;
            SavenManager.SaveCompleted += (_, succeeded) =>
            {
                Assert.That(secondBeforeCount, Is.EqualTo(1));
                results.Add(succeeded);
            };
            SavenManager.PauseSaveCompleted += succeeded =>
            {
                Assert.That(results, Is.EqualTo(new[] { false, false }));
                completions.Add(succeeded);
            };

            LogAssert.Expect(LogType.Exception, new Regex("Test pause save failed"));
            lifecycle.SendMessage("OnApplicationPause", false);
            lifecycle.SendMessage("OnApplicationPause", true);
            yield return null;

            Assert.That(beforeCount, Is.EqualTo(1));
            Assert.That(completions, Is.EqualTo(new[] { false }));
            Assert.That(_secondStore.TryLoad<SecondModel>(out _, out _), Is.False);
        }

        [UnityTest]
        public IEnumerator ResetDeletesLocalSaveAndNotifiesWithDefaultModel()
        {
            RegisterTwoModels();
            var state = SavenManager.GetState<Model>();
            var previous = state.Model;
            previous.Level = 12;
            yield return WaitForSave(SavenManager.SaveAsync<Model>());
            Assert.That(state.HasSaveFile(), Is.True);

            Model replacement = null;
            state.ResetCompleted += () => replacement = state.Model;
            SavenManager.Reset<Model>();
            yield return new WaitUntil(() => replacement != null,
                TimeSpan.FromSeconds(5), () => Assert.Fail("ResetCompleted was not raised."));

            Assert.That(replacement, Is.Not.SameAs(previous));
            Assert.That(replacement.Level, Is.Zero);
            Assert.That(state.HasSaveFile(), Is.False);
        }

#if UNITY_EDITOR
#if VCONTAINER_ENABLED
        [UnityTest]
        public IEnumerator VContainerSceneInjectsSynchronouslyInitializedState()
            => LoadContainerSample("VContainerTest", "vcontainer-test");
#endif

#if REFLEX_ENABLED
        [UnityTest]
        public IEnumerator ReflexSceneInjectsSynchronouslyInitializedState()
            => LoadContainerSample("ReflexTest", "reflex-test");
#endif

        IEnumerator LoadContainerSample(string sample, string fileStem)
        {
            var settings = UseRecoverySettings(null, SavenRecoveryDialogMode.GameManaged);
            var fileName = fileStem + (SavenSettings.LoadFromResources().EncryptLocalSaves ? "-encrypted.dat" : ".dat");
            var store = settings.CreateSaveStore(fileName);
            var directory = Path.GetDirectoryName(store.FilePath);
            var corrupt = new byte[] { 0 };
            _originalScene = SceneManager.GetActiveScene();
            try
            {
                Directory.CreateDirectory(directory);
                File.WriteAllBytes(store.FilePath, corrupt);
                LogAssert.Expect(LogType.Error, new Regex("Starting over automatically"));
                var path = $"Assets/Samples/{sample}/{sample}.unity";
                yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(path,
                    new LoadSceneParameters(LoadSceneMode.Additive));
                _testScene = SceneManager.GetSceneByPath(path);
                var controller = _testScene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<MonoBehaviour>())
                    .Single(component => component != null && component.GetType().Name == sample + "Controller");
                var injected = controller.GetType().GetField("_state", BindingFlags.NonPublic | BindingFlags.Instance)
                    .GetValue(controller);
                Assert.That(SavenManager.WhenInitializedAsync().IsCompletedSuccessfully, Is.True);
                Assert.That(injected, Is.SameAs(SavenManager.GetStates().Single()));
                Assert.That(SavenManager.HasPendingLoadRecovery, Is.False);
                Assert.That(File.ReadAllBytes(Directory.GetFiles(Path.Combine(directory, "CorruptSaves"),
                    fileName, SearchOption.AllDirectories).Single()), Is.EqualTo(corrupt));
            }
            finally
            {
                ResetManager();
                Object.DestroyImmediate(settings);
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
            }
        }

        [Test]
        public async Task CloudReadAndRestoreUseTheManagerRegistration()
        {
            var settings = UseRecoverySettings(null, SavenRecoveryDialogMode.GameManaged);
            var directory = Path.Combine(Application.persistentDataPath, settings.SaveFolderName);
            try
            {
                var source = new SavenService();
                source.Register<Model>(settings.CreateSaveStore("download.dat"), () => new Model { Level = 12 });
                source.Initialize();
                await source.SaveAsync<Model>();
                Assert.That(source.TryGetCloudSaveBinary<Model>(out var binary), Is.True);

                SavenManager.Register<Model>("local.dat", () => new Model { Level = 4 });
                SavenManager.Initialize();
                await SavenManager.SaveAsync<Model>();
                await SavenManager.SaveAsync<Model>();
                Assert.That(SavenManager.GetCloudSyncStatus<Model>(binary), Is.EqualTo(SavenCloudSyncStatus.Conflict));

                var downloaded = SavenManager.ReadCloudSave<Model>(binary);
                Assert.That(downloaded.Model.Level, Is.EqualTo(12));
                Assert.That(SavenManager.Get<Model>().Level, Is.EqualTo(4));
                downloaded.Model.Level = 99;
                await SavenManager.RestoreFromCloudAsync(downloaded);

                Assert.That(SavenManager.Get<Model>().Level, Is.EqualTo(12));
                Assert.That(SavenManager.TryGetSaveMetadata<Model>(out var count, out var utc), Is.True);
                Assert.That(count, Is.EqualTo(downloaded.SaveCount));
                Assert.That(utc, Is.EqualTo(downloaded.SavedUtc));
                Assert.That(SavenManager.GetCloudSyncStatus<Model>(binary), Is.EqualTo(SavenCloudSyncStatus.InSync));

                await SavenManager.RestoreFromCloudAsync(new Model { Level = 21 });
                Assert.That(SavenManager.Get<Model>().Level, Is.EqualTo(21));
                Assert.That(SavenManager.TryGetSaveMetadata<Model>(out count, out _), Is.True);
                Assert.That(count, Is.EqualTo(downloaded.SaveCount + 1));
                Assert.That(SavenManager.GetCloudSyncStatus<Model>(binary), Is.EqualTo(SavenCloudSyncStatus.LocalAhead));
            }
            finally
            {
                ResetManager();
                Object.DestroyImmediate(settings);
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
            }
        }

        [UnityTest]
        public IEnumerator InitializeAsyncCompletesBeforeExplicitLoadRecovery(
            [ValueSource(nameof(s_recoveryModes))] SavenRecoveryDialogMode mode)
            => CheckStandardLoadRecovery(mode, useConfiguration: false);

        [UnityTest]
        public IEnumerator InitializeAsyncWithConfigurationCompletesBeforeExplicitLoadRecovery(
            [ValueSource(nameof(s_recoveryModes))] SavenRecoveryDialogMode mode)
            => CheckStandardLoadRecovery(mode, useConfiguration: true);

        [TestCase(false, SavenRecoveryDialogMode.GameManaged)]
        [TestCase(true, SavenRecoveryDialogMode.SavenDefault)]
        public async Task InitializeStartsOverAndAllowsSavingWithoutADialog(bool useConfiguration, SavenRecoveryDialogMode mode)
        {
            var settings = UseRecoverySettings(null, mode, verifyAfterSave: false);
            var store = settings.CreateSaveStore("first.dat");
            var directory = Path.GetDirectoryName(store.FilePath);
            Directory.CreateDirectory(directory);
            try
            {
                var original = new byte[] { 0 };
                File.WriteAllBytes(store.FilePath, original);
                LogAssert.Expect(LogType.Error, new Regex("Starting over automatically for 'first.dat'"));
                await InitializeTwoSaves("first.dat", "second.dat", useAsync: false, useConfiguration);
                Assert.That(SavenManager.HasPendingLoadRecovery, Is.False);
                Assert.That(SavenManager.GetState<Model>().LoadStatus, Is.EqualTo(SavenLoadStatus.DefaultedAfterInvalidData));
                Assert.That(SavenManager.GetState<SecondModel>().LoadStatus, Is.EqualTo(SavenLoadStatus.NoSave));
                var archives = Directory.GetFiles(Path.Combine(directory, "CorruptSaves"), "first.dat", SearchOption.AllDirectories);
                Assert.That(archives, Has.Length.EqualTo(1));
                Assert.That(File.ReadAllBytes(archives[0]), Is.EqualTo(original));
                Assert.That(store.TryLoad<Model>(out var initial, out _), Is.True);
                Assert.That(initial.Level, Is.EqualTo(3));
                SavenManager.Get<Model>().Level = 9;
                await SavenManager.SaveAsync<Model>();
                Assert.That(store.TryLoad<Model>(out var saved, out _), Is.True);
                Assert.That(saved.Level, Is.EqualTo(9));
            }
            finally
            {
                ResetManager();
                Object.DestroyImmediate(settings);
                Directory.Delete(directory, recursive: true);
            }
        }

        [Test]
        public async Task UnwritableStartOverCanBeRetriedThroughStorageRecovery()
        {
            var settings = UseRecoverySettings(null, SavenRecoveryDialogMode.GameManaged, verifyAfterSave: false);
            var store = settings.CreateSaveStore("progress.dat");
            var primary = store.FilePath;
            var directory = Path.GetDirectoryName(primary);
            var recovery = Path.Combine(directory, "Recovery");
            Directory.CreateDirectory(directory);
            try
            {
                var original = new byte[] { 0 };
                File.WriteAllBytes(primary, original);
                File.WriteAllText(Path.Combine(directory, "CorruptSaves"), "archive blocked");
                File.WriteAllText(recovery, "recovery blocked");
                SavenManager.Register("progress.dat", () => new Model { Level = 5 });
                LogAssert.Expect(LogType.Error, new Regex("Starting over automatically"));
                SavenManager.Initialize();

                Assert.That(SavenManager.Get<Model>().Level, Is.EqualTo(5));
                Assert.That(SavenManager.HasPendingLoadRecovery, Is.False);
                Assert.That(SavenManager.IsStorageSaveBlocked, Is.True);
                var pendingError = SavenManager.PendingStorageSaveError;
                var reset = SavenManager.ResetAsync<Model>();
                var restore = SavenManager.RestoreFromCloudAsync(new Model { Level = 100 });
                foreach (var operation in new[] { reset, restore })
                {
                    Assert.That(operation.IsFaulted, Is.True);
                    Assert.That(operation.Exception.InnerException, Is.TypeOf<InvalidOperationException>());
                }
                Assert.That(SavenManager.PendingStorageSaveError, Is.SameAs(pendingError));
                Assert.That(SavenManager.Get<Model>().Level, Is.EqualTo(5));
                Assert.That(File.ReadAllBytes(primary), Is.EqualTo(original));
                File.Delete(recovery);
                await SavenManager.RetryPendingStorageSavesAsync();
                Assert.That(SavenManager.IsStorageSaveBlocked, Is.False);
                Assert.That(store.TryLoad<Model>(out var data, out _), Is.True);
                Assert.That(data.Level, Is.EqualTo(5));
                Assert.That(File.ReadAllBytes(primary), Is.EqualTo(original));
            }
            finally
            {
                ResetManager();
                Object.DestroyImmediate(settings);
                Directory.Delete(directory, recursive: true);
            }
        }

        static IEnumerator CheckStandardLoadRecovery(SavenRecoveryDialogMode mode, bool useConfiguration)
        {
            var presenter = new ControlledLoadRecoveryPresenter();
            var settings = UseRecoverySettings(presenter, mode, verifyAfterSave: false);
            const string first = "first.dat";
            const string second = "second.dat";
            var firstPath = settings.CreateSaveStore(first).FilePath;
            var secondPath = settings.CreateSaveStore(second).FilePath;
            var directory = Path.GetDirectoryName(firstPath);
            Directory.CreateDirectory(directory);
            byte[] original = { 0 };
            try
            {
                File.WriteAllBytes(firstPath, original);
                File.WriteAllBytes(secondPath, original);
                var loaded = SavenManager.WhenInitializedAsync();
                LogAssert.Expect(LogType.Warning, new Regex(@"'first\.dat' is awaiting load recovery.*Saving this model is blocked.*SavenManager\.RecoverPendingLoadsAsync\(\)"));
                var initialize = InitializeTwoSaves(first, second, useAsync: true, useConfiguration);
                yield return WaitForLoadRecoveryStep(() => initialize.IsCompleted, "Initialization waited for load recovery.");
                initialize.GetAwaiter().GetResult();
                Assert.That(loaded.IsCompletedSuccessfully, Is.True);
                Assert.That(SavenManager.GetState<Model>().LoadStatus, Is.EqualTo(SavenLoadStatus.RecoveryPending));
                Assert.That(SavenManager.GetState<SecondModel>().LoadStatus, Is.EqualTo(SavenLoadStatus.RecoveryPending));
                Assert.That(SavenManager.Get<Model>().Level, Is.EqualTo(3));
                Assert.That(SavenManager.Get<SecondModel>().Level, Is.EqualTo(4));
                yield return null;
                yield return null;
                Assert.That(presenter.Calls, Is.Zero);
                Assert.That(File.ReadAllBytes(firstPath), Is.EqualTo(original));
                Assert.That(File.ReadAllBytes(secondPath), Is.EqualTo(original));

                var recovery = SavenManager.RecoverPendingLoadsAsync();
#pragma warning disable CS0618 // The obsolete name must keep sharing the same recovery task.
                var secondCaller = SavenManager.RecoverAsync();
#pragma warning restore CS0618
                Assert.That(secondCaller, Is.SameAs(recovery));
                Assert.That(presenter.Calls, Is.EqualTo(1));
                Assert.That(recovery.IsCompleted, Is.False);
                presenter.Choose(startOver: false);
                yield return WaitForLoadRecoveryStep(() => presenter.Calls >= 2 || recovery.IsCompleted,
                    "Load retry failure did not reopen the recovery dialog.");
                Assert.That(presenter.Calls, Is.EqualTo(2));
                Assert.That(recovery.IsCompleted || secondCaller.IsCompleted, Is.False);
                Assert.That(File.ReadAllBytes(firstPath), Is.EqualTo(original));
                Assert.That(File.ReadAllBytes(secondPath), Is.EqualTo(original));

                presenter.Choose(startOver: true);
                yield return WaitForLoadRecoveryStep(() => presenter.Calls >= 3 || recovery.IsCompleted,
                    "The next save did not receive a recovery dialog.");
                Assert.That(presenter.Calls, Is.EqualTo(3));
                Assert.That(recovery.IsCompleted || secondCaller.IsCompleted, Is.False);
                Assert.That(new[] { SavenManager.GetState<Model>().LoadStatus, SavenManager.GetState<SecondModel>().LoadStatus },
                    Is.EquivalentTo(new[] { SavenLoadStatus.DefaultedAfterInvalidData, SavenLoadStatus.RecoveryPending }));

                presenter.Choose(startOver: true);
                var callers = Task.WhenAll(recovery, secondCaller);
                yield return WaitForLoadRecoveryStep(() => callers.IsCompleted, "RecoverPendingLoadsAsync did not finish after recovery.");
                callers.GetAwaiter().GetResult();
                Assert.That(SavenManager.HasPendingLoadRecovery, Is.False);
                Assert.That(SavenManager.GetState<Model>().LoadStatus, Is.EqualTo(SavenLoadStatus.DefaultedAfterInvalidData));
                Assert.That(SavenManager.GetState<SecondModel>().LoadStatus, Is.EqualTo(SavenLoadStatus.DefaultedAfterInvalidData));
                Assert.That(SavenManager.RecoverPendingLoadsAsync().IsCompletedSuccessfully, Is.True);
                Assert.That(presenter.Calls, Is.EqualTo(3));
            }
            finally
            {
                ResetManager();
                Object.DestroyImmediate(settings);
                Directory.Delete(directory, recursive: true);
            }
        }

        [TestCase(false, false, SavenRecoveryDialogMode.SavenDefault)]
        [TestCase(false, true, SavenRecoveryDialogMode.GameManaged)]
        [TestCase(true, false, SavenRecoveryDialogMode.GameManaged)]
        [TestCase(true, true, SavenRecoveryDialogMode.SavenDefault)]
        public async Task LoadedAndAutomaticallyRecoveredSavesNeedNoDialog(bool useAsync, bool useConfiguration,
            SavenRecoveryDialogMode mode)
        {
            var presenter = new ControlledLoadRecoveryPresenter();
            var settings = UseRecoverySettings(presenter, mode, verifyAfterSave: false);
            const string first = "first.dat";
            const string second = "second.dat";
            var firstStore = settings.CreateSaveStore(first);
            var secondStore = settings.CreateSaveStore(second);
            var directory = Path.GetDirectoryName(firstStore.FilePath);
            try
            {
                firstStore.Save(new Model { Level = 13 });
                secondStore.Save(new SecondModel { Level = 14 });
                File.Copy(secondStore.FilePath, secondStore.BackupFilePath, overwrite: true);
                File.WriteAllBytes(secondStore.FilePath, new byte[] { 0 });

                await InitializeTwoSaves(first, second, useAsync, useConfiguration);
                Assert.That(SavenManager.WhenInitializedAsync().IsCompletedSuccessfully, Is.True);
                Assert.That(SavenManager.GetState<Model>().LoadStatus, Is.EqualTo(SavenLoadStatus.Loaded));
                Assert.That(SavenManager.Get<Model>().Level, Is.EqualTo(13));
                Assert.That(SavenManager.GetState<SecondModel>().LoadStatus, Is.EqualTo(SavenLoadStatus.RecoveredFromBackup));
                Assert.That(SavenManager.Get<SecondModel>().Level, Is.EqualTo(14));
                Assert.That(SavenManager.RecoverPendingLoadsAsync().IsCompletedSuccessfully, Is.True);
                await Task.Yield();
                Assert.That(presenter.Calls, Is.Zero);
            }
            finally
            {
                ResetManager();
                Object.DestroyImmediate(settings);
                Directory.Delete(directory, recursive: true);
            }
        }

        static Task InitializeTwoSaves(string first, string second, bool useAsync, bool useConfiguration)
        {
            if (useConfiguration)
            {
                var configuration = new SavenConfiguration();
                configuration.Register(first, () => new Model { Level = 3 });
                configuration.Register(second, () => new SecondModel { Level = 4 });
                if (useAsync)
                    return SavenManager.InitializeAsync(configuration);
                SavenManager.Initialize(configuration);
                return Task.CompletedTask;
            }

            SavenManager.Register(first, () => new Model { Level = 3 });
            SavenManager.Register(second, () => new SecondModel { Level = 4 });
            if (useAsync)
                return SavenManager.InitializeAsync();
            SavenManager.Initialize();
            return Task.CompletedTask;
        }

        [TestCase(false, SavenRecoveryDialogMode.GameManaged)]
        [TestCase(true, SavenRecoveryDialogMode.GameManaged)]
        public async Task RecoverPendingLoadsAsyncRequiresPresenterWithoutChangingTheLoadedState(bool damaged, SavenRecoveryDialogMode mode)
        {
            var settings = UseRecoverySettings(null, mode);
            const string fileName = "progress.dat";
            var store = settings.CreateSaveStore(fileName);
            var directory = Path.GetDirectoryName(store.FilePath);
            Directory.CreateDirectory(directory);
            try
            {
                if (damaged)
                    File.WriteAllBytes(store.FilePath, new byte[] { 0 });
                else
                    store.Save(new Model { Level = 7 });
                var original = File.ReadAllBytes(store.FilePath);
                SavenManager.Register(fileName, () => new Model { Level = 3 });
                await SavenManager.InitializeAsync();
                var state = SavenManager.GetState<Model>();
                var model = state.Model;
                var status = state.LoadStatus;
                var pendingError = state.PendingLoadError;

                var error = Assert.Throws<InvalidOperationException>(() => SavenManager.RecoverPendingLoadsAsync());
                Assert.That(error.Message, Does.Contain("Dialog Presenter"));
                Assert.That(SavenManager.WhenInitializedAsync().IsCompletedSuccessfully, Is.True);
                Assert.That(SavenManager.Get<Model>(), Is.SameAs(model));
                Assert.That(model.Level, Is.EqualTo(damaged ? 3 : 7));
                Assert.That(state.LoadStatus, Is.EqualTo(status));
                Assert.That(state.PendingLoadError, Is.SameAs(pendingError));
                Assert.That(SavenManager.HasPendingLoadRecovery, Is.EqualTo(damaged));
                if (damaged)
                    Assert.That(SavenManager.SaveAsync<Model>().IsFaulted, Is.True);
                Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(original));
            }
            finally
            {
                ResetManager();
                Object.DestroyImmediate(settings);
                Directory.Delete(directory, recursive: true);
            }
        }

        [UnityTest]
        public IEnumerator CloudRestoreBeforeRecoveryLeavesOnlyUnresolvedModelsInTheDialog()
        {
            var presenter = new ControlledLoadRecoveryPresenter();
            var settings = UseRecoverySettings(presenter, SavenRecoveryDialogMode.SavenDefault, verifyAfterSave: false);
            const string first = "first.dat";
            const string second = "second.dat";
            var firstStore = settings.CreateSaveStore(first);
            var secondStore = settings.CreateSaveStore(second);
            var directory = Path.GetDirectoryName(firstStore.FilePath);
            Directory.CreateDirectory(directory);
            try
            {
                var sourceStore = settings.CreateSaveStore("download.dat");
                var source = new SavenService();
                sourceStore.Save(new Model { Level = 12 });
                source.Register<Model>(sourceStore);
                source.Initialize();
                Assert.That(source.TryGetCloudSaveBinary<Model>(out var binary), Is.True);
                var original = new byte[] { 0 };
                File.WriteAllBytes(firstStore.FilePath, original);
                File.WriteAllBytes(secondStore.FilePath, original);
                var initialization = InitializeTwoSaves(first, second, useAsync: true, useConfiguration: true);
                yield return WaitForLoadRecoveryStep(() => initialization.IsCompleted, "Initialization did not finish.");
                initialization.GetAwaiter().GetResult();
                Assert.That(SavenManager.GetCloudSyncStatus<Model>(binary), Is.EqualTo(SavenCloudSyncStatus.RecoveryPending));
                Assert.That(SavenManager.TryGetCloudSaveBinary<Model>(out var unavailable), Is.False);
                Assert.That(unavailable, Is.Null);
                Assert.That(SavenManager.MarkCloudSynced<Model>(binary), Is.False);
                Assert.That(SavenManager.ReadCloudSave<Model>(binary).Model.Level, Is.EqualTo(12));

                var badRestore = SavenManager.RestoreFromCloudBinaryAsync<SecondModel>(binary);
                yield return WaitForLoadRecoveryStep(() => badRestore.IsCompleted, "Invalid cloud restoration did not finish.");
                Assert.That(badRestore.Exception?.GetBaseException(), Is.InstanceOf<NotSupportedException>());
                Assert.That(SavenManager.Get<SecondModel>().Level, Is.EqualTo(4));
                Assert.That(SavenManager.GetCloudSyncStatus<SecondModel>(null), Is.EqualTo(SavenCloudSyncStatus.RecoveryPending));

                var restore = SavenManager.RestoreFromCloudBinaryAsync<Model>(binary);
                yield return WaitForLoadRecoveryStep(() => restore.IsCompleted, "Cloud restoration did not finish.");
                restore.GetAwaiter().GetResult();
                Assert.That(SavenManager.Get<Model>().Level, Is.EqualTo(12));
                Assert.That(SavenManager.GetState<Model>().PendingLoadError, Is.Null);
                Assert.That(SavenManager.GetCloudSyncStatus<Model>(binary), Is.EqualTo(SavenCloudSyncStatus.InSync));
                Assert.That(SavenManager.TryGetCloudSaveBinary<Model>(out var restored), Is.True);
                Assert.That(restored, Is.EqualTo(binary));
                Assert.That(SavenManager.MarkCloudSynced<Model>(restored), Is.True);
                Assert.That(SavenManager.TryGetCloudSaveMetadata(binary, out var cloudCount, out var cloudUtc), Is.True);
                Assert.That(SavenManager.TryGetSaveMetadata<Model>(out var count, out var utc), Is.True);
                Assert.That((count, utc), Is.EqualTo((cloudCount, cloudUtc)));

                // Pause, quit and an expired auto-save timer must leave both save files untouched.
                const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
                typeof(SavenSettings).GetField("_autoSaveInterval", fields).SetValue(settings, SavenAutoSaveInterval.ThirtySeconds);
                var lifecycle = Object.FindFirstObjectByType<SavenLifecycle>();
                typeof(SavenLifecycle).GetField("_elapsed", fields).SetValue(lifecycle, 60f);
                var local = File.ReadAllBytes(firstStore.FilePath);
                var lifecycleSaves = 0;
                SavenManager.BeforeSaveAll += () => lifecycleSaves++;
                SavenManager.BeforePauseSave += () => lifecycleSaves++;
                lifecycle.SendMessage("OnApplicationPause", false);
                lifecycle.SendMessage("Update");
                lifecycle.SendMessage("OnApplicationPause", true);
                lifecycle.SendMessage("OnApplicationPause", false);
                lifecycle.SendMessage("OnApplicationQuit");
                yield return null;
                Assert.That(lifecycleSaves, Is.Zero);
                Assert.That(File.ReadAllBytes(firstStore.FilePath), Is.EqualTo(local));
                Assert.That(File.ReadAllBytes(secondStore.FilePath), Is.EqualTo(original));
                Assert.That(presenter.Calls, Is.Zero);

                var recovery = SavenManager.RecoverPendingLoadsAsync();
                Assert.That(presenter.Calls, Is.EqualTo(1));
                Assert.That(recovery.IsCompleted, Is.False);
                presenter.Choose(startOver: true);
                yield return WaitForLoadRecoveryStep(() => recovery.IsCompleted, "The unresolved model did not recover.");
                recovery.GetAwaiter().GetResult();
                Assert.That(SavenManager.GetState<Model>().LoadStatus, Is.EqualTo(SavenLoadStatus.RestoredFromCloud));
                Assert.That(SavenManager.GetState<SecondModel>().LoadStatus, Is.EqualTo(SavenLoadStatus.DefaultedAfterInvalidData));
                Assert.That(presenter.Calls, Is.EqualTo(1));
            }
            finally
            {
                ResetManager();
                Object.DestroyImmediate(settings);
                Directory.Delete(directory, recursive: true);
            }
        }

        [UnityTest]
        public IEnumerator ExternalRecoveryCompletesAllCallersAndIgnoresLateChoice(
            [ValueSource(nameof(s_recoveryModes))] SavenRecoveryDialogMode mode)
            => CheckRecoveryCompletedOutsideDialog(mode, presenter => presenter.Choose(startOver: true));

        [UnityTest]
        public IEnumerator LatePresenterFailureDoesNotReplaceSuccessfulExternalRecovery()
            => CheckRecoveryCompletedOutsideDialog(SavenRecoveryDialogMode.GameManaged,
                presenter => presenter.Fail(new InvalidOperationException("The old presenter failed after cancellation.")));

        [UnityTest]
        public IEnumerator PresenterFailureBeforeUpdateDoesNotReplaceSuccessfulExternalRecovery()
            => CheckRecoveryCompletedOutsideDialog(SavenRecoveryDialogMode.GameManaged,
                presenter => presenter.Fail(new InvalidOperationException("The presenter failed before Update.")),
                finishBeforeUpdate: true);

        static IEnumerator CheckRecoveryCompletedOutsideDialog(SavenRecoveryDialogMode mode,
            Action<ControlledLoadRecoveryPresenter> finishOldDialog, bool finishBeforeUpdate = false)
        {
            var presenter = new ControlledLoadRecoveryPresenter { HonorCancellation = false };
            var settings = UseRecoverySettings(presenter, mode, verifyAfterSave: false);
            const string first = "first.dat";
            const string second = "second.dat";
            var firstStore = settings.CreateSaveStore(first);
            var secondStore = settings.CreateSaveStore(second);
            var directory = Path.GetDirectoryName(firstStore.FilePath);
            Directory.CreateDirectory(directory);
            try
            {
                var original = new byte[] { 0 };
                File.WriteAllBytes(firstStore.FilePath, original);
                File.WriteAllBytes(secondStore.FilePath, original);
                var initialization = InitializeTwoSaves(first, second, useAsync: true, useConfiguration: false);
                yield return WaitForLoadRecoveryStep(() => initialization.IsCompleted, "Initialization did not finish.");
                initialization.GetAwaiter().GetResult();

                var recovery = SavenManager.RecoverPendingLoadsAsync();
                var secondCaller = SavenManager.RecoverPendingLoadsAsync();
                Assert.That(secondCaller, Is.SameAs(recovery));
                Assert.That(presenter.Calls, Is.EqualTo(1));
                var dialogToken = presenter.LastCancellationToken;

                var restore = SavenManager.RestoreFromCloudAsync(new Model { Level = 12 });
                yield return WaitForLoadRecoveryStep(() => restore.IsCompleted, "Cloud restoration did not finish.");
                restore.GetAwaiter().GetResult();
                Assert.That(SavenManager.HasPendingLoadRecovery, Is.True);
                Assert.That(recovery.IsCompleted, Is.False);

                if (finishBeforeUpdate)
                    Object.FindFirstObjectByType<SavenLifecycle>().enabled = false;
                var startOver = SavenManager.RecoverLoadAsync<SecondModel>(SavenLoadRecoveryAction.StartOver);
                yield return WaitForLoadRecoveryStep(() => startOver.IsCompleted, "Game-managed load recovery did not finish.");
                Assert.That(startOver.GetAwaiter().GetResult(), Is.True);
                if (finishBeforeUpdate)
                {
                    Assert.That(recovery.IsCompleted, Is.False);
                    finishOldDialog(presenter);
                }
                yield return WaitForLoadRecoveryStep(() => recovery.IsCompleted && secondCaller.IsCompleted,
                    "External recovery did not release both callers before the old dialog answered.");
                Assert.That(recovery.IsCompletedSuccessfully && secondCaller.IsCompletedSuccessfully, Is.True);
                Assert.That(dialogToken.IsCancellationRequested, Is.True);
                Assert.That(SavenManager.RecoverPendingLoadsAsync().IsCompletedSuccessfully, Is.True);

                var restoredFile = File.ReadAllBytes(firstStore.FilePath);
                var newFile = File.ReadAllBytes(secondStore.FilePath);
                if (!finishBeforeUpdate)
                    finishOldDialog(presenter);
                yield return null;
                yield return null;
                Assert.That(recovery.IsCompletedSuccessfully, Is.True);
                Assert.That(SavenManager.HasPendingLoadRecovery, Is.False);
                Assert.That(SavenManager.Get<Model>().Level, Is.EqualTo(12));
                Assert.That(SavenManager.GetState<Model>().LoadStatus, Is.EqualTo(SavenLoadStatus.RestoredFromCloud));
                Assert.That(File.ReadAllBytes(firstStore.FilePath), Is.EqualTo(restoredFile));
                Assert.That(File.ReadAllBytes(secondStore.FilePath), Is.EqualTo(newFile));
                Assert.That(presenter.Calls, Is.EqualTo(1));
            }
            finally
            {
                ResetManager();
                Object.DestroyImmediate(settings);
                Directory.Delete(directory, recursive: true);
            }
        }

        [UnityTest]
        public IEnumerator DestroyingLifecycleCancelsEveryStandardRecoveryCaller()
        {
            var presenter = new ControlledLoadRecoveryPresenter { HonorCancellation = false };
            var settings = UseRecoverySettings(presenter, SavenRecoveryDialogMode.GameManaged);
            const string fileName = "progress.dat";
            var path = settings.CreateSaveStore(fileName).FilePath;
            var directory = Path.GetDirectoryName(path);
            Directory.CreateDirectory(directory);
            try
            {
                var original = new byte[] { 0 };
                File.WriteAllBytes(path, original);
                SavenManager.Register<Model>(fileName);
                var initialization = SavenManager.InitializeAsync();
                yield return WaitForLoadRecoveryStep(() => initialization.IsCompleted, "Initialization did not finish.");
                initialization.GetAwaiter().GetResult();
                var first = SavenManager.RecoverPendingLoadsAsync();
                var second = SavenManager.RecoverPendingLoadsAsync();
                Assert.That(presenter.Calls, Is.EqualTo(1));
                Assert.That(first.IsCompleted || second.IsCompleted, Is.False);

                Object.Destroy(Object.FindFirstObjectByType<SavenLifecycle>().gameObject);
                yield return WaitForLoadRecoveryStep(() => first.IsCompleted && second.IsCompleted,
                    "Lifecycle destruction did not cancel recovery callers.");
                Assert.That(first.IsCanceled && second.IsCanceled, Is.True);
                Assert.That(presenter.LastCancellationToken.IsCancellationRequested, Is.True);
                presenter.Choose(startOver: true);
                yield return null;
                yield return null;
                Assert.That(SavenManager.HasPendingLoadRecovery, Is.True);
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(original));
            }
            finally
            {
                ResetManager();
                Object.DestroyImmediate(settings);
                Directory.Delete(directory, recursive: true);
            }
        }

        [UnityTest]
        public IEnumerator GameManagedInitializeAsyncReturnsWithUnresolvedSave()
        {
            var presenter = new ControlledLoadRecoveryPresenter();
            var settings = UseRecoverySettings(presenter, SavenRecoveryDialogMode.GameManaged);
            const string fileName = "progress.dat";
            var path = settings.CreateSaveStore(fileName).FilePath;
            var directory = Path.GetDirectoryName(path);
            Directory.CreateDirectory(directory);
            try
            {
                byte[] original = { 0 };
                File.WriteAllBytes(path, original);
                SavenManager.Register<Model>(fileName);
                var initialize = SavenManager.InitializeAsync();
                yield return WaitForLoadRecoveryStep(() => initialize.IsCompleted, "Game Managed initialization waited for recovery.");
                initialize.GetAwaiter().GetResult();
                Assert.That(SavenManager.WhenInitializedAsync().IsCompletedSuccessfully, Is.True);
                Assert.That(SavenManager.GetState<Model>().LoadStatus, Is.EqualTo(SavenLoadStatus.RecoveryPending));
                Assert.That(presenter.Calls, Is.Zero);
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(original));
            }
            finally
            {
                ResetManager();
                Object.DestroyImmediate(settings);
                Directory.Delete(directory, recursive: true);
            }
        }

        static WaitUntil WaitForLoadRecoveryStep(Func<bool> completed, string timeoutMessage)
            => new(completed, TimeSpan.FromSeconds(5), () => Assert.Fail(timeoutMessage));

        sealed class ControlledLoadRecoveryPresenter : ISavenDialogPresenter
        {
            TaskCompletionSource<bool> _choice;
            public bool HonorCancellation { get; set; } = true;
            public int Calls { get; private set; }
            public CancellationToken LastCancellationToken { get; private set; }

            public void Choose(bool startOver) => _choice.SetResult(startOver);
            public void Fail(Exception error) => _choice.SetException(error);

            public async Task<bool> ConfirmAsync(string title, string message, string confirmButtonText, string cancelButtonText,
                CancellationToken cancellationToken = default)
            {
                var choice = _choice = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                Calls++;
                LastCancellationToken = cancellationToken;
                using var registration = HonorCancellation
                    ? cancellationToken.Register(() => choice.TrySetCanceled(cancellationToken)) : default;
                return await choice.Task;
            }
        }

        [UnityTest]
        public IEnumerator GameManagedLoadRecoveryCanRetryAndStartOver()
        {
            var presenter = new StartupNoticePresenter();
            var settings = UseRecoverySettings(presenter, SavenRecoveryDialogMode.GameManaged);
            var directory = Path.Combine(Application.persistentDataPath, settings.SaveFolderName);
            try
            {
                const string fileName = "save.dat";
                _store = settings.CreateSaveStore(fileName);
                Directory.CreateDirectory(directory);
                var corruptData = new byte[] { 1, 2, 3 };
                File.WriteAllBytes(_store.FilePath, corruptData);
                SavenManager.Register<Model>(fileName, () => new Model { Level = 5 });
                var failures = 0;
                var initialization = SavenManager.InitializeAsyncWithRecovery(error =>
                {
                    Assert.That(SavenManager.WhenInitializedAsync().IsCompletedSuccessfully, Is.True);
                    Assert.That(SavenManager.Get<Model>().Level, Is.EqualTo(5));
                    Assert.That(error, Is.Not.Null);
                    Assert.That(File.ReadAllBytes(_store.FilePath), Is.EqualTo(corruptData));
                    return Task.FromResult(++failures == 1 ? SavenLoadRecoveryAction.Retry : SavenLoadRecoveryAction.StartOver);
                });

                yield return new WaitUntil(() => initialization.IsCompleted);
                initialization.GetAwaiter().GetResult();
                Assert.That(failures, Is.EqualTo(2));
                Assert.That(presenter.Calls, Is.Zero);
                Assert.That(SavenManager.GetState<Model>().LoadStatus, Is.EqualTo(SavenLoadStatus.DefaultedAfterInvalidData));
                Assert.That(_store.TryLoad<Model>(out var saved, out _), Is.True);
                Assert.That(saved.Level, Is.EqualTo(5));
                var archived = Directory.GetFiles(Path.Combine(directory, "CorruptSaves"), "*", SearchOption.AllDirectories);
                Assert.That(archived.Any(path => File.ReadAllBytes(path).SequenceEqual(corruptData)), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(settings);
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
            }
        }

        [Test]
        public async Task GameManagedChoiceKeepsOriginalWhenArchivingFails()
        {
            var presenter = new StartupNoticePresenter();
            var settings = UseRecoverySettings(presenter, SavenRecoveryDialogMode.GameManaged);
            var directory = Path.Combine(Application.persistentDataPath, settings.SaveFolderName);
            var store = settings.CreateSaveStore("progress.dat");
            var original = new byte[] { 0 };
            try
            {
                Directory.CreateDirectory(directory);
                File.WriteAllBytes(store.FilePath, original);
                SavenManager.Register<Model>("progress.dat", () => new Model { Level = 5 });
                await SavenManager.InitializeAsync();
                Object.FindFirstObjectByType<SavenLifecycle>().SendMessage("Update");
                var state = SavenManager.GetState<Model>();
                Assert.That(state.Model.Level, Is.EqualTo(5));
                Assert.That(await SavenManager.RecoverLoadAsync<Model>(SavenLoadRecoveryAction.Retry), Is.False);
                var archiveRoot = Path.Combine(directory, "CorruptSaves");
                File.WriteAllText(archiveRoot, "archive unavailable");
                var failed = SavenManager.RecoverLoadAsync<Model>(SavenLoadRecoveryAction.StartOver);
                Assert.CatchAsync<IOException>(async () => await failed);
                Assert.That(File.ReadAllBytes(store.FilePath), Is.EqualTo(original));
                Assert.That(state.PendingLoadError, Is.Not.Null);
                Assert.That(SavenManager.SaveAsync<Model>().IsFaulted, Is.True);
                File.Delete(archiveRoot);
                state.Model.Level = 99;
                Assert.That(await SavenManager.RecoverLoadAsync<Model>(SavenLoadRecoveryAction.StartOver), Is.True);
                Assert.That(state.Model.Level, Is.EqualTo(5));
                Assert.That(store.TryLoad<Model>(out var saved, out _), Is.True);
                Assert.That(saved.Level, Is.EqualTo(5));
                Assert.That(presenter.Calls, Is.Zero);
                if (state.LatestVerification != null)
                    Assert.That(await state.LatestVerification, Is.True);
            }
            finally
            {
                ResetManager();
                Object.DestroyImmediate(settings);
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
            }
        }

        [UnityTest]
        public IEnumerator FilePathFollowsCurrentStoreAfterPrimaryWriteFails()
        {
            var settings = UseRecoverySettings(null, SavenRecoveryDialogMode.GameManaged, verifyAfterSave: false);
            var directory = Path.Combine(Application.persistentDataPath, settings.SaveFolderName);
            const string fileName = "save.dat";
            var primaryPath = Path.Combine(directory, fileName);
            var recoveryPath = Path.Combine(directory, SaveStore.RecoveryDirectoryName, fileName);
            try
            {
                var store = settings.CreateSaveStore(fileName);
                SavenManager.Register<Model>(fileName);
                SavenManager.Initialize();
                var state = SavenManager.GetState<Model>();
                var model = state.Model;
                model.Level = 3;
                yield return WaitForSave(SavenManager.SaveAsync<Model>());

                Assert.That(File.Exists(primaryPath), Is.True);
                Assert.That(File.Exists(recoveryPath), Is.False);
                Assert.That(state.FilePath, Is.EqualTo(primaryPath));
                Assert.That(SavenManager.GetFilePath<Model>(), Is.EqualTo(primaryPath));

                // Block only the primary staging file so the real write falls back to Recovery.
                Directory.CreateDirectory(store.TemporaryFilePath);
                model.Level = 7;
                yield return WaitForSave(SavenManager.SaveAsync<Model>());

                Assert.That(SavenManager.GetState<Model>(), Is.SameAs(state));
                Assert.That(state.Model, Is.SameAs(model));
                Assert.That(File.Exists(recoveryPath), Is.True);
                Assert.That(state.FilePath, Is.EqualTo(recoveryPath));
                Assert.That(SavenManager.GetFilePath<Model>(), Is.EqualTo(recoveryPath));
            }
            finally
            {
                ResetManager();
                Object.DestroyImmediate(settings);
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
            }
        }

        [UnityTest]
        public IEnumerator GameManagedWriteRecoveryCanRetryAndContinueWithoutSaving()
        {
            var presenter = new StartupNoticePresenter();
            var settings = UseRecoverySettings(presenter, SavenRecoveryDialogMode.GameManaged);
            var directory = Path.Combine(Application.persistentDataPath, settings.SaveFolderName);
            var previousTimeScale = Time.timeScale;
            try
            {
                const string fileName = "save.dat";
                _store = settings.CreateSaveStore(fileName);
                SavenManager.Register<Model>(fileName);
                SavenManager.Initialize();
                var model = SavenManager.Get<Model>();
                model.Level = 3;
                yield return WaitForSave(SavenManager.SaveAsync<Model>());

                var temporary = _store.TemporaryFilePath;
                var recoveryTemporary = Path.Combine(directory, "Recovery", Path.GetFileName(temporary));
                Directory.CreateDirectory(temporary);
                Directory.CreateDirectory(recoveryTemporary);
                model.Level = 7;
                var failure = SavenManager.SaveAsync<Model>();
                yield return new WaitUntil(() => failure.IsCompleted);
                Assert.That(failure.IsFaulted, Is.True);
                Assert.That(SavenManager.PendingStorageSaveError, Is.SameAs(failure.Exception.InnerException));
                Assert.That(SavenManager.IsStorageSaveBlocked, Is.True);
                Assert.That(Time.timeScale, Is.Zero);
                Assert.That(SavenManager.TryContinueWithoutSaving(), Is.False);

                var retry = SavenManager.RetryPendingStorageSavesAsync();
                Assert.That(SavenManager.TryContinueWithoutSaving(), Is.False);
                yield return new WaitUntil(() => retry.IsCompleted);
                Assert.That(retry.IsFaulted, Is.True);
                Assert.That(SavenManager.PendingStorageSaveError, Is.SameAs(retry.Exception.InnerException));
                Assert.That(SavenManager.CanContinueWithoutSaving, Is.True);
                Assert.That(presenter.Calls, Is.Zero);

                Assert.That(SavenManager.TryContinueWithoutSaving(), Is.True);
                Assert.That(SavenManager.IsStorageSaveBlocked, Is.False);
                Assert.That(Time.timeScale, Is.EqualTo(previousTimeScale));
                Assert.That(model.Level, Is.EqualTo(7));
                Assert.That(_store.TryLoad<Model>(out var previous, out _), Is.True);
                Assert.That(previous.Level, Is.EqualTo(3));

                Directory.Delete(temporary);
                model.Level = 9;
                yield return WaitForSave(SavenManager.SaveAsync<Model>());
                Assert.That(SavenManager.PendingStorageSaveError, Is.Null);
                Assert.That(_store.TryLoad<Model>(out var saved, out _), Is.True);
                Assert.That(saved.Level, Is.EqualTo(9));
            }
            finally
            {
                Object.DestroyImmediate(settings);
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
            }
        }

        static SavenSettings UseRecoverySettings(ISavenDialogPresenter presenter, SavenRecoveryDialogMode mode,
            bool verifyAfterSave = true)
        {
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var settings = ScriptableObject.CreateInstance<SavenSettings>();
            typeof(SavenSettings).GetField("_saveFolderName", fields).SetValue(settings, $"saven-recovery-{Guid.NewGuid():N}");
            typeof(SavenSettings).GetField("_recoveryDialogMode", fields).SetValue(settings, mode);
            typeof(SavenSettings).GetField("_verifyAfterSave", fields).SetValue(settings, verifyAfterSave);
            typeof(SavenSettings).GetField("_dialogPresenter", fields).SetValue(settings, presenter);
            typeof(SavenSettings).GetField("_dialogTexts", fields).SetValue(settings, SavenSettings.LoadFromResources().DialogTexts);
            typeof(SavenManager).GetField("s_settings", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, settings);
            return settings;
        }

        [UnityTest]
        public IEnumerator ManualRetryRestoresGameTimeBeforeCompleting(
            [ValueSource(nameof(s_recoveryModes))] SavenRecoveryDialogMode mode)
        {
            var presenter = new PendingRecoveryPresenter();
            var settings = UseRecoverySettings(presenter, mode);
            var directory = Path.Combine(Application.persistentDataPath, settings.SaveFolderName);
            var previousTimeScale = Time.timeScale;
            try
            {
                const string fileName = "save.dat";
                const float playTimeScale = 0.5f;
                Time.timeScale = playTimeScale;
                _store = settings.CreateSaveStore(fileName);
                SavenManager.Register(fileName, () => new Model { Level = 7 });
                SavenManager.Initialize();
                var lifecycle = Object.FindFirstObjectByType<SavenLifecycle>();
                var temporary = _store.TemporaryFilePath;
                var alternate = Path.Combine(directory, SaveStore.RecoveryDirectoryName, Path.GetFileName(temporary));
                Directory.CreateDirectory(temporary);
                Directory.CreateDirectory(alternate);

                var failure = SavenManager.SaveAsync<Model>();
                yield return new WaitUntil(() => failure.IsCompleted);
                Assert.That(failure.Exception?.InnerException, Is.Not.Null);
                Assert.That(SavenManager.IsStorageSaveBlocked, Is.True);
                Assert.That(Time.timeScale, Is.Zero);
                lifecycle.SendMessage("Update");
                Assert.That(presenter.Calls, Is.EqualTo(mode == SavenRecoveryDialogMode.SavenDefault ? 1 : 0));
                lifecycle.enabled = false;

                Directory.Delete(temporary);
                Directory.Delete(alternate);
                SavenManager.Get<Model>().Level = 9;
                var storePath = _store.FilePath;
                var writer = 0;
                void ObserveRetry(SaveStoreEditor.EditorSaveActivity activity)
                {
                    if (activity.Path == storePath && activity.Trigger == SavenSaveTrigger.Manual)
                        writer = Thread.CurrentThread.ManagedThreadId;
                }

                SaveStoreEditor.EditorActivityObserved += ObserveRetry;
                try
                {
                    var retry = SavenManager.RetryPendingStorageSavesAsync();
                    var joinedRetry = SavenManager.RetryPendingStorageSavesAsync();
                    yield return new WaitUntil(() => retry.IsCompleted && joinedRetry.IsCompleted);
                    retry.GetAwaiter().GetResult();
                    joinedRetry.GetAwaiter().GetResult();
                    Assert.That(writer, Is.GreaterThan(0).And.Not.EqualTo(Thread.CurrentThread.ManagedThreadId));
                }
                finally
                {
                    SaveStoreEditor.EditorActivityObserved -= ObserveRetry;
                }

                Assert.That(SavenManager.IsStorageSaveBlocked, Is.False);
                Assert.That(Time.timeScale, Is.EqualTo(playTimeScale));
                Assert.That(SavenManager.PendingStorageSaveError, Is.Null);
                Assert.That(_store.TryLoad<Model>(out var saved, out _), Is.True);
                Assert.That(saved.Level, Is.EqualTo(7));
                if (mode == SavenRecoveryDialogMode.SavenDefault)
                    Assert.That(presenter.Cancellation.IsCancellationRequested, Is.True);
            }
            finally
            {
                ResetManager();
                Time.timeScale = previousTimeScale;
                Object.DestroyImmediate(settings);
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
            }
        }

        [UnityTest]
        public IEnumerator ReplacedRuntimeIgnoresStorageFailuresFromPreviousService()
        {
            var settings = UseRecoverySettings(null, SavenRecoveryDialogMode.GameManaged);
            var directory = Path.Combine(Application.persistentDataPath, settings.SaveFolderName);
            var previousTimeScale = Time.timeScale;
            try
            {
                const string fileName = "previous.dat";
                const float playTimeScale = 0.5f;
                Time.timeScale = playTimeScale;
                var store = settings.CreateSaveStore(fileName);
                SavenManager.Register<Model>(fileName);
                SavenManager.Initialize();
                var previous = SavenManager.GetInitializedService();
                var temporary = store.TemporaryFilePath;
                Directory.CreateDirectory(temporary);
                Directory.CreateDirectory(Path.Combine(directory, SaveStore.RecoveryDirectoryName, Path.GetFileName(temporary)));

                ResetManager();
                SavenManager.Initialize();
                Assert.That(SavenManager.GetInitializedService(), Is.Not.SameAs(previous));

                var failure = previous.SaveAsync<Model>();
                yield return new WaitUntil(() => failure.IsCompleted);
                Assert.That(failure.Exception?.InnerException, Is.Not.Null);
                Assert.That(previous.HasPendingStorageSave(), Is.True);
                Assert.That(SavenManager.IsStorageSaveBlocked, Is.False);
                Assert.That(SavenManager.PendingStorageSaveError, Is.Null);
                Assert.That(Time.timeScale, Is.EqualTo(playTimeScale));
            }
            finally
            {
                ResetManager();
                Time.timeScale = previousTimeScale;
                Object.DestroyImmediate(settings);
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
            }
        }

        sealed class PendingRecoveryPresenter : ISavenDialogPresenter
        {
            public int Calls { get; private set; }
            public CancellationToken Cancellation { get; private set; }

            public async Task<bool> ConfirmAsync(string title, string message, string confirmButtonText, string cancelButtonText,
                CancellationToken cancellationToken = default)
            {
                Calls++;
                Cancellation = cancellationToken;
                var response = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                using var registration = cancellationToken.Register(() => response.TrySetCanceled(cancellationToken));
                return await response.Task;
            }
        }

        [UnityTest]
        public IEnumerator AccessDeniedAtBothPathsRejectsResetsAndRetriesHeldProgressOnResume()
        {
            var settings = SavenSettings.LoadFromResources();
            var fileName = $"saven-access-{Guid.NewGuid():N}.dat";
            _store = settings.CreateSaveStore(fileName);
            SavenManager.Register<Model>(fileName);
            SavenManager.Initialize();
            SavenManager.SaveOnPause = true;
            var state = SavenManager.GetState<Model>();
            state.Model.Level = 3;
            var initialSave = SavenManager.SaveAsync<Model>();
            yield return new WaitUntil(() => initialSave.IsCompleted);
            initialSave.GetAwaiter().GetResult();

            var lifecycle = Object.FindFirstObjectByType<SavenLifecycle>();
            lifecycle.SendMessage("OnApplicationPause", false);
            var temporary = _store.TemporaryFilePath;
            var recoveryTemporary = Path.Combine(Path.GetDirectoryName(temporary), "Recovery", Path.GetFileName(temporary));
            var timeScale = Time.timeScale;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(recoveryTemporary));
                File.WriteAllBytes(temporary, new byte[] { 0 });
                File.WriteAllBytes(recoveryTemporary, new byte[] { 0 });
                File.SetAttributes(temporary, File.GetAttributes(temporary) | FileAttributes.ReadOnly);
                File.SetAttributes(recoveryTemporary, File.GetAttributes(recoveryTemporary) | FileAttributes.ReadOnly);
                var captures = 0;
                Task queuedReset = null;
                state.BeforeSave += () =>
                {
                    captures++;
                    if (captures == 1)
                        queuedReset = SavenManager.ResetAsync<Model>();
                };
                state.Model.Level = 7;

                lifecycle.SendMessage("OnApplicationPause", true);
                yield return null;

                Assert.That(SavenManager.HasPendingStorageSave, Is.True);
                Assert.That(SavenManager.IsStorageSaveBlocked, Is.True);
                Assert.That(Time.timeScale, Is.Zero);
                Assert.That(_store.TryLoad<Model>(out var previous, out _), Is.True);
                Assert.That(previous.Level, Is.EqualTo(3));

                var previousBytes = File.ReadAllBytes(_store.FilePath);
                var pendingError = SavenManager.PendingStorageSaveError;
                File.SetAttributes(temporary, File.GetAttributes(temporary) & ~FileAttributes.ReadOnly);
                File.SetAttributes(recoveryTemporary, File.GetAttributes(recoveryTemporary) & ~FileAttributes.ReadOnly);

                var service = SavenManager.GetInitializedService();
                LogAssert.Expect(LogType.Exception, new Regex("Finish saving pending progress before resetting the save"));
                SavenManager.Reset<Model>();
                var managerReset = SavenManager.ResetAsync<Model>();
                var serviceReset = service.ResetAsync<Model>();
                foreach (var reset in new[] { queuedReset, managerReset, serviceReset })
                {
                    Assert.That(reset, Is.Not.Null);
                    Assert.That(reset.IsFaulted, Is.True);
                    Assert.That(reset.Exception.InnerException, Is.TypeOf<InvalidOperationException>());
                }
                Assert.That(File.ReadAllBytes(_store.FilePath), Is.EqualTo(previousBytes));
                Assert.That(SavenManager.PendingStorageSaveError, Is.SameAs(pendingError));
                Assert.That(service.Get<Model>().Level, Is.EqualTo(7));

                state.Model.Level = 9;
                lifecycle.SendMessage("OnApplicationPause", false);
                var deadline = Time.realtimeSinceStartup + 5;
                while (SavenManager.IsStorageSaveBlocked && Time.realtimeSinceStartup < deadline)
                    yield return null;

                Assert.That(SavenManager.HasPendingStorageSave, Is.False);
                Assert.That(SavenManager.IsStorageSaveBlocked, Is.False);
                Assert.That(Time.timeScale, Is.EqualTo(timeScale));
                Assert.That(captures, Is.EqualTo(1));
                Assert.That(_store.TryLoad<Model>(out var saved, out _), Is.True);
                Assert.That(saved.Level, Is.EqualTo(7));
                Assert.That(state.Model.Level, Is.EqualTo(9));
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    File.SetAttributes(temporary, File.GetAttributes(temporary) & ~FileAttributes.ReadOnly);
                    File.Delete(temporary);
                }
                if (File.Exists(recoveryTemporary))
                {
                    File.SetAttributes(recoveryTemporary, File.GetAttributes(recoveryTemporary) & ~FileAttributes.ReadOnly);
                    File.Delete(recoveryTemporary);
                }
            }
        }

        [Test]
        public void SaveSnapshotOnEditorLogsInvalidTitle()
        {
            RegisterTwoModels();
            LogAssert.Expect(LogType.Exception, new Regex("ArgumentException: Use a snapshot title"));
            SavenManager.SaveSnapshotOnEditor<Model>(" ");
        }

        static readonly bool[] s_awaitSnapshot = { true, false };

        [UnityTest]
        public IEnumerator SaveSnapshotArchivesTheSameBytesThatSavenManagerSaved(
            [ValueSource(nameof(s_awaitSnapshot))] bool awaitSnapshot)
        {
            var fileName = $"saven-checkpoint-{Guid.NewGuid():N}.dat";
            var settings = SavenSettings.LoadFromResources();
            Assert.That(settings != null, Is.True);
            _store = settings.CreateSaveStore(fileName);
            var archive = new NamedSaveSnapshots(_store.FilePath);

            try
            {
                SavenManager.Register<Model>(fileName);
                SavenManager.Initialize();
                var state = SavenManager.GetState<Model>();
                state.Model.Level = 12;
                state.BeforeSave += () => state.Model.Level++;

                if (awaitSnapshot)
                {
                    yield return WaitForSave(SavenManager.SaveSnapshotAsyncOnEditor<Model>("ボス戦直前"));
                }
                else
                {
                    SavenManager.SaveSnapshotOnEditor<Model>("ボス戦直前");
                    yield return new WaitUntil(() => archive.List().Length > 0,
                        TimeSpan.FromSeconds(5), () => Assert.Fail("Snapshot was not created."));
                }

                var snapshot = archive.List().Single();
                Assert.That(snapshot.Name, Is.EqualTo("ボス戦直前"));
                Assert.That(NamedSaveSnapshots.Read(snapshot), Is.EqualTo(File.ReadAllBytes(_store.FilePath)));
                Assert.That(_store.TryLoad<Model>(out var saved, out _), Is.True);
                Assert.That(saved.Level, Is.EqualTo(13));
            }
            finally
            {
                var snapshots = archive.List();
                foreach (var snapshot in snapshots)
                    archive.Delete(snapshot);
                if (snapshots.Length > 0)
                    Directory.Delete(Path.GetDirectoryName(snapshots[0].Path));
            }
        }
#endif

#if UNITY_EDITOR
        [TestCase(false)]
        [TestCase(true)]
        public async Task ManualSaveAwaitsWorkerAndPersistsCapturedValues(bool all)
        {
            RegisterTwoModels();
            var main = Thread.CurrentThread.ManagedThreadId;
            var path = _store.FilePath;
            var secondPath = _secondStore.FilePath;
            var writes = new List<int>();
            var captures = new List<int>();
            SavenManager.GetState<Model>().BeforeSave += () => captures.Add(Thread.CurrentThread.ManagedThreadId);
            SavenManager.GetState<SecondModel>().BeforeSave += () => captures.Add(Thread.CurrentThread.ManagedThreadId);
            SaveStoreEditor.EditorActivityObserved += Observe;
            try
            {
                Task save;
                lock (SaveFileStorage.SyncRoot)
                {
                    SavenManager.Get<Model>().Level = 4;
                    SavenManager.Get<SecondModel>().Level = 8;
                    save = all ? SavenManager.SaveAllAsync() : SavenManager.SaveAsync<Model>();
                    Assert.That(save.IsCompleted, Is.False);
                    Assert.That(captures, Is.EqualTo(all ? new[] { main, main } : new[] { main }));
                    SavenManager.Get<Model>().Level++;
                    SavenManager.Get<SecondModel>().Level++;
                    Assert.That(File.Exists(path), Is.False);
                }
                await save;
                Assert.That(writes.Count, Is.EqualTo(all ? 2 : 1));
                Assert.That(writes, Has.No.Member(main));
                Assert.That(_store.TryLoad<Model>(out var first, out _), Is.True);
                Assert.That(first.Level, Is.EqualTo(4));
                Assert.That(_secondStore.TryLoad<SecondModel>(out var second, out _), Is.EqualTo(all));
                if (all)
                    Assert.That(second.Level, Is.EqualTo(8));
            }
            finally
            {
                SaveStoreEditor.EditorActivityObserved -= Observe;
            }

            void Observe(SaveStoreEditor.EditorSaveActivity activity)
            {
                if (activity.Trigger == SavenSaveTrigger.Manual && (activity.Path == path || activity.Path == secondPath))
                    writes.Add(Thread.CurrentThread.ManagedThreadId);
            }
        }

        [Test]
        public void SavingStateResetsWhileAnOldServiceStillHasPendingWork()
        {
            RegisterTwoModels();
            var oldService = SavenManager.GetInitializedService();
            var oldNotifications = new List<bool>();
            SavenManager.SavingStateChanged += oldNotifications.Add;
            var first = SavenManager.SaveAsync<Model>();
            Assert.That(SavenManager.IsSaving, Is.True);
            ResetManager();
            Assert.That(SavenManager.IsSaving, Is.False);

            var currentNotifications = new List<bool>();
            SavenManager.SavingStateChanged += currentNotifications.Add;
            oldService.FlushBackgroundWrites();
            Assert.That(first.IsCompletedSuccessfully, Is.True);
            Assert.That(SavenManager.IsSaving, Is.False);
            Assert.That(currentNotifications, Is.Empty);
            var oldNotificationCount = oldNotifications.Count;
            var fileName = Path.GetFileName(_store.FilePath);
            SavenManager.Register<Model>(fileName);
            SavenManager.Initialize();
            var current = SavenManager.GetInitializedService();
            current.SetSynchronousWrites(true);
            Assert.That(SavenManager.SaveAsync<Model>().IsCompletedSuccessfully, Is.True);
            Assert.That(currentNotifications, Is.EqualTo(new[] { true, false }));
            Assert.That(oldNotifications, Has.Count.EqualTo(oldNotificationCount));
        }

        [Test]
        public void SavingStateTracksABatchWaitingForAWorkerAndTheSynchronousPauseThatFollows()
        {
            RegisterTwoModels();
            SavenManager.SaveOnPause = true;
            var service = SavenManager.GetInitializedService();
            var lifecycle = Object.FindFirstObjectByType<SavenLifecycle>();
            lifecycle.SendMessage("OnApplicationPause", false);
            var states = new List<(bool Saving, int Thread)>();
            var completionStates = new List<bool>();
            var main = Thread.CurrentThread.ManagedThreadId;
            SavenManager.SavingStateChanged += saving => states.Add((saving, Thread.CurrentThread.ManagedThreadId));
            SavenManager.SaveCompleted += (_, _) => completionStates.Add(SavenManager.IsSaving);
            Task batch;
            Task first;
            lock (SaveFileStorage.SyncRoot)
            {
                first = SavenManager.SaveAsync<Model>();
                batch = SavenManager.SaveAllAsync();
                Assert.That(SavenManager.SaveAllAsync(), Is.SameAs(batch));
                Assert.That(states, Is.EqualTo(new[] { (true, main) }));
                Assert.That(SavenManager.IsSaving, Is.True);
            }

            lifecycle.SendMessage("OnApplicationPause", true);
            Assert.That(SavenManager.IsSaving || service.IsSaving, Is.False);
            Assert.That(first.IsCompletedSuccessfully, Is.True);
            Assert.That(batch.IsCompletedSuccessfully, Is.True);
            Assert.That(states, Is.EqualTo(new[] { (true, main), (false, main), (true, main), (false, main) }));
            Assert.That(completionStates, Is.EqualTo(new[] { true, true, true, true, true }));
        }

        [Test]
        public async Task RequestsDuringWorkerWriteShareOneFollowUp()
        {
            RegisterTwoModels();
            var main = Thread.CurrentThread.ManagedThreadId;
            var savingStates = new List<(bool Saving, int Thread)>();
            SavenManager.SavingStateChanged += saving =>
                savingStates.Add((saving, Thread.CurrentThread.ManagedThreadId));
            var writes = 0;
            var path = _store.FilePath;
            SaveStoreEditor.EditorActivityObserved += Observe;
            try
            {
                Task first, followUp, duplicate;
                lock (SaveFileStorage.SyncRoot)
                {
                    first = SavenManager.SaveAsync<Model>();
                    followUp = SavenManager.GetInitializedService().SaveAsync<Model>();
                    SavenManager.Get<Model>().Level = 7;
                    duplicate = SavenManager.SaveAsync<Model>();
                    Assert.That(duplicate, Is.SameAs(followUp));
                    Assert.That(first.IsCompleted || followUp.IsCompleted, Is.False);
                }
                await Task.WhenAll(first, followUp, duplicate);
                Assert.That(savingStates, Is.EqualTo(new[] { (true, main), (false, main) }));
                Assert.That(SavenManager.IsSaving, Is.False);
                Assert.That(writes, Is.EqualTo(2));
                Assert.That(_store.TryLoad<Model>(out var saved, out _), Is.True);
                Assert.That(saved.Level, Is.EqualTo(7));
            }
            finally
            {
                SaveStoreEditor.EditorActivityObserved -= Observe;
            }

            void Observe(SaveStoreEditor.EditorSaveActivity activity)
            {
                if (activity.Path == path && activity.Trigger == SavenSaveTrigger.Manual)
                    Interlocked.Increment(ref writes);
            }
        }

        [Test]
        public void SessionPauseCompletesTheSaveRequestedByItsNotification()
        {
            _store = SavenSettings.LoadFromResources().CreateSaveStore($"saven-session-pause-{Guid.NewGuid():N}.dat");
            var captures = 0;
            var session = new SaveSession<Model>(_store, () => new Model { Level = ++captures });
            session.Initialize();
            Task followUp = null, duplicate = null;
            session.SaveCompleted += RequestFollowUp;
            try
            {
                Assert.That(new SaveOnPause<Model>(session).HandlePause(true), Is.True);
                Assert.That(followUp, Is.Not.Null);
                Assert.That(duplicate, Is.SameAs(followUp));
                Assert.That(followUp.IsCompletedSuccessfully, Is.True);
                Assert.That(captures, Is.EqualTo(2));
                Assert.That(_store.TryLoad<Model>(out var saved, out _), Is.True);
                Assert.That(saved.Level, Is.EqualTo(2));
            }
            finally
            {
                session.SaveCompleted -= RequestFollowUp;
                session.FlushBackgroundWrites();
            }

            void RequestFollowUp(bool succeeded)
            {
                session.SaveCompleted -= RequestFollowUp;
                followUp = session.RequestSaveAsync();
                duplicate = session.RequestSaveAsync();
            }
        }

        sealed class HeldWriteCompletion : SynchronizationContext
        {
            internal readonly TaskCompletionSource<Action> Posted = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public override void Post(SendOrPostCallback callback, object state)
                => Posted.SetResult(() => callback(state));
        }

        [Test]
        public void PauseJoinsWorkerAndFinishesQueuedBatchBeforeReturning()
        {
            RegisterTwoModels();
            var lifecycle = Object.FindFirstObjectByType<SavenLifecycle>();
            SavenManager.SaveOnPause = true;
            lifecycle.SendMessage("OnApplicationPause", false);
            var path = _store.FilePath;
            var main = Thread.CurrentThread;
            var writes = new ConcurrentQueue<(SavenSaveTrigger trigger, int thread)>();
            var heldCompletion = new HeldWriteCompletion();
            using var locked = new ManualResetEventSlim();
            var dispatch = 0;
            var observedWait = false;
            Task lateBatch = null, duplicate = null, afterPause = null;
            SavenManager.GetState<Model>().BeforeSave += () => SavenManager.Get<Model>().Level++;
            var batchStarts = new List<int>();
            SavenManager.BeforeSaveAll += () =>
            {
                var model = SavenManager.Get<Model>();
                batchStarts.Add(model.Level);
                model.Level += 10;
            };
            SavenManager.SaveCompleted += RequestWhileJoining;
            var levelBeforePause = -1;
            SavenManager.BeforePauseSave += () =>
            {
                levelBeforePause = SavenManager.Get<Model>().Level;
                SavenManager.Get<Model>().Level = 100;
            };
            SavenManager.PauseSaveCompleted += success =>
            {
                if (success)
                    afterPause = SavenManager.SaveAsync<Model>();
            };
            SaveStoreEditor.EditorActivityObserved += Observe;
            try
            {
                var context = SynchronizationContext.Current;
                Task first;
                SynchronizationContext.SetSynchronizationContext(heldCompletion);
                try
                {
                    first = SavenManager.SaveAsync<Model>();
                }
                finally
                {
                    SynchronizationContext.SetSynchronizationContext(context);
                }
                Assert.That(locked.Wait(TimeSpan.FromSeconds(5)), Is.True, "Writer did not hold SyncRoot.");
                var batch = SavenManager.SaveAllAsync();
                Assert.That(SavenManager.SaveAllAsync(), Is.SameAs(batch));
                var single = SavenManager.SaveAsync<Model>();
                Volatile.Write(ref dispatch, 1);
                lifecycle.SendMessage("OnApplicationPause", true);
                Volatile.Write(ref dispatch, 2);

                Assert.That(observedWait, Is.True, "Pause did not block while the writer held SyncRoot.");
                Assert.That(lateBatch, Is.Not.Null.And.Not.SameAs(batch));
                Assert.That(duplicate, Is.SameAs(lateBatch));
                Assert.That(afterPause, Is.Not.Null);
                foreach (var task in new[] { first, batch, single, lateBatch, afterPause })
                    Assert.That(task.IsCompletedSuccessfully, Is.True);
                Assert.That(batchStarts, Is.EqualTo(new[] { 1, 13, 100 }));
                Assert.That(levelBeforePause, Is.EqualTo(24));
                Assert.That(_store.TryLoad<Model>(out var saved, out _), Is.True);
                Assert.That(saved.Level, Is.EqualTo(112));
                Assert.That(writes.Select(write => write.trigger), Is.EqualTo(new[]
                {
                    SavenSaveTrigger.Manual, SavenSaveTrigger.Manual, SavenSaveTrigger.Manual,
                    SavenSaveTrigger.Manual, SavenSaveTrigger.Pause, SavenSaveTrigger.Manual
                }));
                Assert.That(writes.First().thread, Is.Not.EqualTo(main.ManagedThreadId));
                Assert.That(writes.Skip(1).Select(write => write.thread), Is.All.EqualTo(main.ManagedThreadId));
                Assert.That(heldCompletion.Posted.Task.Wait(TimeSpan.FromSeconds(5)), Is.True);
                heldCompletion.Posted.Task.Result();
                Assert.That(writes.Count, Is.EqualTo(6), "A posted completion replayed a joined write.");
            }
            finally
            {
                Volatile.Write(ref dispatch, 2);
                SaveStoreEditor.EditorActivityObserved -= Observe;
                SavenManager.SaveCompleted -= RequestWhileJoining;
                SavenManager.GetInitializedService().FlushBackgroundWrites();
            }

            void RequestWhileJoining(Type type, bool succeeded)
            {
                SavenManager.SaveCompleted -= RequestWhileJoining;
                lateBatch = SavenManager.SaveAllAsync();
                duplicate = SavenManager.SaveAllAsync();
            }

            void Observe(SaveStoreEditor.EditorSaveActivity activity)
            {
                if (activity.Path != path || !activity.Trigger.HasValue)
                    return;
                writes.Enqueue((activity.Trigger.Value, Thread.CurrentThread.ManagedThreadId));
                if (writes.Count != 1 || !Monitor.IsEntered(SaveFileStorage.SyncRoot))
                    return;
                locked.Set();
                // Release only once the game thread has entered a blocking wait inside SendMessage.
                observedWait = SpinWait.SpinUntil(() => Volatile.Read(ref dispatch) == 2 ||
                    (Volatile.Read(ref dispatch) == 1 && (main.ThreadState & ThreadState.WaitSleepJoin) != 0),
                    TimeSpan.FromSeconds(10)) && Volatile.Read(ref dispatch) == 1;
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task IntervalBatchPreservesWriteThreadsForReentrantManualSave(bool waitForPriorSave)
        {
            RegisterTwoModels();
            var service = SavenManager.GetInitializedService();
            var lifecycle = Object.FindFirstObjectByType<SavenLifecycle>();
            var main = Thread.CurrentThread.ManagedThreadId;
            var path = _store.FilePath;
            var writes = new ConcurrentQueue<(SavenSaveTrigger trigger, int thread)>();
            var savingStates = new List<bool>();
            SavenManager.SavingStateChanged += savingStates.Add;
            Task followUp = null;
            service.BeforeSaveAll += RequestFollowUp;
            SaveStoreEditor.EditorActivityObserved += Observe;
            try
            {
                var first = waitForPriorSave ? service.SaveAsync<Model>() : Task.CompletedTask;
                // The worker completion is posted to this thread and cannot run before the interval request.
                typeof(SavenLifecycle).GetMethod("SaveFromLifecycle", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(lifecycle, new object[] { SavenSaveTrigger.AutoSave });
                await first;
                Assert.That(followUp, Is.Not.Null);
                await followUp;

                Assert.That(savingStates, Is.EqualTo(new[] { true, false }));
                Assert.That(SavenManager.IsSaving, Is.False);
                Assert.That(writes.Select(write => write.trigger), Is.EqualTo(waitForPriorSave
                    ? new[] { SavenSaveTrigger.Manual, SavenSaveTrigger.AutoSave, SavenSaveTrigger.Manual }
                    : new[] { SavenSaveTrigger.AutoSave, SavenSaveTrigger.Manual }));
                foreach (var write in writes)
                    Assert.That(write.thread == main, Is.EqualTo(write.trigger == SavenSaveTrigger.AutoSave));
            }
            finally
            {
                service.BeforeSaveAll -= RequestFollowUp;
                SaveStoreEditor.EditorActivityObserved -= Observe;
                service.FlushBackgroundWrites();
            }

            void RequestFollowUp() => followUp = service.SaveAsync<Model>();

            void Observe(SaveStoreEditor.EditorSaveActivity activity)
            {
                if (activity.Path == path && activity.Trigger.HasValue)
                    writes.Enqueue((activity.Trigger.Value, Thread.CurrentThread.ManagedThreadId));
            }
        }

        [TestCase(true)]
        [TestCase(false)]
        public void LifecycleSaveDrainsReentrantSinglesAndBatchesInOrder(bool pause)
        {
            RegisterTwoModels();
            var lifecycle = Object.FindFirstObjectByType<SavenLifecycle>();
            lifecycle.SendMessage("OnApplicationPause", false);
            SavenManager.SaveOnPause = true;
            var service = SavenManager.GetInitializedService();
            var model = service.Get<Model>();
            var second = service.Get<SecondModel>();
            var main = Thread.CurrentThread.ManagedThreadId;
            var firstPath = _store.FilePath;
            var secondPath = _secondStore.FilePath;
            var writes = new ConcurrentQueue<(bool first, SavenSaveTrigger trigger, int thread)>();
            var singles = new List<Task>();
            var batches = new List<Task>();
            var savingStates = new List<bool>();
            SavenManager.SavingStateChanged += savingStates.Add;
            var notifications = 0;
            SavenManager.BeforeSaveAll += () => second.Level = model.Level += 10;
            service.GetState<Model>().BeforeSave += () => model.Level++;
            service.SaveCompleted += RequestFollowUps;
            SaveStoreEditor.EditorActivityObserved += Observe;
            try
            {
                if (pause)
                    lifecycle.SendMessage("OnApplicationPause", true);
                else
                    lifecycle.SendMessage("OnApplicationQuit");

                Assert.That(savingStates, Is.EqualTo(new[] { true, false }));
                Assert.That(SavenManager.IsSaving, Is.False);
                Assert.That(singles, Has.Count.EqualTo(3));
                Assert.That(batches, Has.Count.EqualTo(3));
                Assert.That(singles[1], Is.SameAs(singles[0]));
                Assert.That(singles[2], Is.Not.SameAs(singles[0]));
                Assert.That(batches[1], Is.SameAs(batches[0]));
                Assert.That(batches[2], Is.Not.SameAs(batches[0]));
                foreach (var task in singles.Concat(batches))
                    Assert.That(task.IsCompletedSuccessfully, Is.True);
                var trigger = pause ? SavenSaveTrigger.Pause : SavenSaveTrigger.Quit;
                var manual = SavenSaveTrigger.Manual;
                Assert.That(writes, Is.EqualTo(new[]
                {
                    (true, trigger, main), (false, trigger, main), (true, manual, main),
                    (true, manual, main), (false, manual, main), (true, manual, main),
                    (true, manual, main), (false, manual, main)
                }));
                Assert.That(_store.TryLoad<Model>(out var saved, out _), Is.True);
                Assert.That(saved.Level, Is.EqualTo(35));
                Assert.That(_secondStore.TryLoad<SecondModel>(out var secondSaved, out _), Is.True);
                Assert.That(secondSaved.Level, Is.EqualTo(34));
            }
            finally
            {
                service.SaveCompleted -= RequestFollowUps;
                SaveStoreEditor.EditorActivityObserved -= Observe;
                service.FlushBackgroundWrites();
            }

            void RequestFollowUps(Type type, bool succeeded)
            {
                if (type != typeof(Model) || !succeeded)
                    return;
                switch (++notifications)
                {
                    case 1:
                        singles.Add(service.SaveAsync<Model>());
                        singles.Add(SavenManager.SaveAsync<Model>());
                        batches.Add(service.SaveAllAsync());
                        batches.Add(SavenManager.SaveAllAsync());
                        singles.Add(service.SaveAsync<Model>());
                        break;
                    case 2:
                        // The first follow-up completes with a batch and a single still queued.
                        batches.Add(service.SaveAllAsync());
                        break;
                }
            }

            void Observe(SaveStoreEditor.EditorSaveActivity activity)
            {
                if (activity.Trigger.HasValue && (activity.Path == firstPath || activity.Path == secondPath))
                    writes.Enqueue((activity.Path == firstPath, activity.Trigger.Value, Thread.CurrentThread.ManagedThreadId));
            }
        }
#endif

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public async Task FireAndForgetReportsSavedFilesAndLogsFailure(bool serviceApi, bool all)
        {
            RegisterTwoModels();
            var service = SavenManager.GetInitializedService();
            var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var results = new List<bool>();
            SavenManager.SaveCompleted += (_, success) =>
            {
                results.Add(success);
                if (results.Count == (all ? 2 : 1))
                    completed.TrySetResult(true);
            };
            SavenManager.Get<Model>().Level = 5;
            Invoke();
            await completed.Task;
            Assert.That(results, Is.All.True);
            Assert.That(_store.TryLoad<Model>(out var data, out _), Is.True);
            Assert.That(data.Level, Is.EqualTo(5));
            Assert.That(File.Exists(_secondStore.FilePath), Is.EqualTo(all));

            results.Clear();
            completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            // Force a real worker I/O failure on both destinations. Keep the recovery UI out of this API test.
            Object.FindFirstObjectByType<SavenLifecycle>().enabled = false;
            var temporary = _store.TemporaryFilePath;
            var alternate = Path.Combine(Path.GetDirectoryName(temporary), SaveStore.RecoveryDirectoryName,
                Path.GetFileName(temporary));
            var logged = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Application.logMessageReceived += ObserveLog;
            try
            {
                Directory.CreateDirectory(temporary);
                Directory.CreateDirectory(alternate);
                LogAssert.Expect(LogType.Exception, new Regex("IOException|UnauthorizedAccessException"));
                Invoke();
                var reported = Task.WhenAll(completed.Task, logged.Task);
                Assert.That(await Task.WhenAny(reported, Task.Delay(5000)), Is.SameAs(reported));
                Assert.That(results, Is.EquivalentTo(all ? new[] { false, true } : new[] { false }));
                Assert.That(SavenManager.IsStorageSaveBlocked, Is.True);
            }
            finally
            {
                Application.logMessageReceived -= ObserveLog;
                if (Directory.Exists(temporary))
                    Directory.Delete(temporary);
                if (Directory.Exists(alternate))
                    Directory.Delete(alternate);
            }

            void ObserveLog(string message, string stack, LogType type)
            {
                if (type == LogType.Exception && SavenManager.PendingStorageSaveError is { } error &&
                    message.Contains(error.Message))
                    logged.TrySetResult(true);
            }

            void Invoke()
            {
                if (serviceApi)
                {
                    if (all) service.SaveAll();
                    else service.Save<Model>();
                }
                else
                {
                    if (all) SavenManager.SaveAll();
                    else SavenManager.Save<Model>();
                }
            }
        }

        static IEnumerator WaitForSave(Task save)
        {
            yield return new WaitUntil(() => save.IsCompleted);
            save.GetAwaiter().GetResult();
        }

        void RegisterTwoModels()
        {
            var settings = SavenSettings.LoadFromResources();
            Assert.That(settings != null, Is.True);
            var firstFile = $"saven-pause-first-{Guid.NewGuid():N}.dat";
            var secondFile = $"saven-pause-second-{Guid.NewGuid():N}.dat";
            _store = settings.CreateSaveStore(firstFile);
            _secondStore = settings.CreateSaveStore(secondFile);
            SavenManager.Register<Model>(firstFile);
            SavenManager.Register<SecondModel>(secondFile);
            SavenManager.Initialize();
        }

        [UnityTearDown]
        public IEnumerator CleanUp()
        {
            ResetManager();

            if (_testScene.IsValid() && _testScene.isLoaded)
            {
                SceneManager.SetActiveScene(_originalScene);
                yield return SceneManager.UnloadSceneAsync(_testScene);
            }

            if (_store != null)
            {
                File.Delete(_store.FilePath);
                File.Delete(_store.BackupFilePath);
            }

            if (_secondStore != null)
            {
                File.Delete(_secondStore.FilePath);
                File.Delete(_secondStore.BackupFilePath);
            }

            yield return null;
        }

        static void ResetManager()
            => typeof(SavenManager).GetMethod("ResetState", BindingFlags.NonPublic | BindingFlags.Static)
                .Invoke(null, null);

        [Serializable]
        public sealed class Model
        {
            public int Level;
        }

        [Serializable]
        public sealed class SecondModel
        {
            public int Level = 1;
        }
    }
}
