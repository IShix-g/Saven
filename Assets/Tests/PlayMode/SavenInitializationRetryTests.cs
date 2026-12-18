using System;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Saven.Tests
{
    public sealed class SavenInitializationRetryTests
    {
        const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
        const string FirstFile = "first.dat";
        const string SecondFile = "second.dat";
        static readonly byte[] CorruptData = { 1, 2, 3 };

        SavenSettings _settings;
        SaveStore _first;
        SaveStore _second;
        RecoveryPresenter _presenter;
        bool _failSecond;
        int _firstDefaults;

        [SetUp]
        public void SetUp()
        {
            ResetManager();
            _presenter = new RecoveryPresenter();
            _settings = ScriptableObject.CreateInstance<SavenSettings>();
            typeof(SavenSettings).GetField("_saveFolderName", Fields).SetValue(_settings, $"saven-initialization-{Guid.NewGuid():N}");
            typeof(SavenSettings).GetField("_recoveryDialogMode", Fields).SetValue(_settings, SavenRecoveryDialogMode.GameManaged);
            typeof(SavenSettings).GetField("_verifyAfterSave", Fields).SetValue(_settings, false);
            typeof(SavenSettings).GetField("_dialogPresenter", Fields).SetValue(_settings, _presenter);
            typeof(SavenSettings).GetField("_dialogTexts", Fields).SetValue(_settings, SavenSettings.LoadFromResources().DialogTexts);
            typeof(SavenManager).GetField("s_settings", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, _settings);
            _first = _settings.CreateSaveStore(FirstFile);
            _second = _settings.CreateSaveStore(SecondFile);
            Directory.CreateDirectory(Path.GetDirectoryName(_first.FilePath));
            File.WriteAllBytes(_first.FilePath, CorruptData);
            _firstDefaults = 0;
            _failSecond = true;
            SavenManager.Register(FirstFile, () => new FirstModel { Value = ++_firstDefaults });
            SavenManager.Register(SecondFile, () => _failSecond
                ? throw new InvalidOperationException("Final registration failed.")
                : new SecondModel());
        }

        [TearDown]
        public void TearDown()
        {
            ResetManager();
            Object.DestroyImmediate(_settings);
            Directory.Delete(Path.GetDirectoryName(_second.FilePath), recursive: true);
        }

        [UnityTest]
        public IEnumerator SynchronousRetryRestoresManualBatchAndAutomaticSaving()
        {
            yield return FailInitialInitialization();
            LogAssert.Expect(LogType.Error, new Regex("Starting over automatically.*first"));
            SavenManager.Initialize();

            Assert.That(SavenManager.HasPendingLoadRecovery, Is.False);
            Assert.That(SavenManager.GetState<FirstModel>().LoadStatus, Is.EqualTo(SavenLoadStatus.DefaultedAfterInvalidData));
            var first = SavenManager.Get<FirstModel>();
            var second = SavenManager.Get<SecondModel>();
            Assert.That(first.Value, Is.EqualTo(2));

            first.Value = 4;
            var manual = SavenManager.SaveAsync<FirstModel>();
            yield return WaitFor(manual);
            AssertSaved(4);

            first.Value = 5;
            second.Value = 6;
            var batch = SavenManager.SaveAllAsync();
            yield return WaitFor(batch);
            AssertSaved(5, 6);

            first.Value = 7;
            second.Value = 8;
            var saved = new TaskCompletionSource<bool>();
            void OnSecondSaved(bool succeeded) => saved.TrySetResult(succeeded);
            SavenManager.GetState<SecondModel>().SaveCompleted += OnSecondSaved;
            try
            {
                typeof(SavenSettings).GetField("_autoSaveInterval", Fields)
                    .SetValue(_settings, SavenAutoSaveInterval.ThirtySeconds);
                var lifecycle = Object.FindFirstObjectByType<SavenLifecycle>();
                lifecycle.SendMessage("OnApplicationPause", false);
                typeof(SavenLifecycle).GetField("_elapsed", Fields).SetValue(lifecycle, 60f);
                lifecycle.SendMessage("Update");
                yield return WaitFor(saved.Task);
                Assert.That(saved.Task.Result, Is.True);
                SavenManager.GetInitializedService().FlushBackgroundWrites();
                AssertSaved(7, 8);
            }
            finally
            {
                SavenManager.GetState<SecondModel>().SaveCompleted -= OnSecondSaved;
            }
        }

        [UnityTest]
        public IEnumerator AsynchronousRetryKeepsRecoveryPendingAndRejectsSwitchingToSynchronous()
        {
            yield return FailInitialInitialization();
            yield return WaitFor(SavenManager.InitializeAsync());

            Assert.That(SavenManager.HasPendingLoadRecovery, Is.True);
            var first = SavenManager.Get<FirstModel>();
            var second = SavenManager.Get<SecondModel>();
            var error = SavenManager.GetState<FirstModel>().PendingLoadError;
            Assert.That(first.Value, Is.EqualTo(1));
            Assert.That(_firstDefaults, Is.EqualTo(1));
            Assert.Throws<InvalidOperationException>(SavenManager.Initialize);
            Assert.Throws<InvalidOperationException>(SavenManager.GetInitializedService().Initialize);
            Assert.That(_presenter.Calls, Is.Zero);

            var recovery = SavenManager.RecoverPendingLoadsAsync();
            Assert.That(_presenter.Calls, Is.EqualTo(1));
            Assert.That(recovery.IsCompleted, Is.False);
            Assert.Throws<InvalidOperationException>(SavenManager.Initialize);
            Assert.That(SavenManager.GetState<FirstModel>().PendingLoadError, Is.SameAs(error));
            Assert.That(SavenManager.Get<FirstModel>(), Is.SameAs(first));
            Assert.That(File.ReadAllBytes(_first.FilePath), Is.EqualTo(CorruptData));

            _presenter.ChooseStartOver();
            yield return WaitFor(recovery);
            Assert.That(SavenManager.HasPendingLoadRecovery, Is.False);
            Assert.That(SavenManager.GetState<FirstModel>().LoadStatus, Is.EqualTo(SavenLoadStatus.DefaultedAfterInvalidData));
            AssertSaved(2);

            var recovered = SavenManager.Get<FirstModel>();
            SavenManager.Initialize();
            yield return WaitFor(SavenManager.InitializeAsync());
            Assert.That(SavenManager.Get<FirstModel>(), Is.SameAs(recovered));
            Assert.That(SavenManager.Get<SecondModel>(), Is.SameAs(second));
            Assert.That(_firstDefaults, Is.EqualTo(2));
        }

        IEnumerator FailInitialInitialization()
        {
            var initial = SavenManager.InitializeAsync();
            yield return UntilComplete(initial);
            Assert.That(initial.Exception?.GetBaseException().Message, Is.EqualTo("Final registration failed."));
            Assert.That(SavenManager.IsInitialized, Is.False);
            Assert.That(_firstDefaults, Is.EqualTo(1));
            Assert.That(File.ReadAllBytes(_first.FilePath), Is.EqualTo(CorruptData));
            _failSecond = false;
        }

        void AssertSaved(int firstValue, int? secondValue = null)
        {
            var first = _settings.CreateSaveStore(FirstFile);
            Assert.That(first.TryLoad<FirstModel>(out var firstModel, out _), Is.True);
            Assert.That(firstModel.Value, Is.EqualTo(firstValue));
            if (secondValue.HasValue)
            {
                var second = _settings.CreateSaveStore(SecondFile);
                Assert.That(second.TryLoad<SecondModel>(out var secondModel, out _), Is.True);
                Assert.That(secondModel.Value, Is.EqualTo(secondValue.Value));
            }
        }

        static IEnumerator WaitFor(Task task)
        {
            yield return UntilComplete(task);
            task.GetAwaiter().GetResult();
        }

        static WaitUntil UntilComplete(Task task)
            => new(() => task.IsCompleted, TimeSpan.FromSeconds(5), () => Assert.Fail("The operation did not complete."));

        static void ResetManager()
            => typeof(SavenManager).GetMethod("ResetState", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);

        sealed class RecoveryPresenter : ISavenDialogPresenter
        {
            readonly TaskCompletionSource<bool> _choice = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public int Calls { get; private set; }

            public void ChooseStartOver() => _choice.SetResult(true);

            public async Task<bool> ConfirmAsync(string title, string message, string confirmButtonText,
                string cancelButtonText, CancellationToken cancellationToken = default)
            {
                Calls++;
                using var registration = cancellationToken.Register(() => _choice.TrySetCanceled(cancellationToken));
                return await _choice.Task;
            }
        }

        [Serializable]
        public sealed class FirstModel
        {
            public int Value;
        }

        [Serializable]
        public sealed class SecondModel
        {
            public int Value;
        }
    }
}
