using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;

namespace Saven.Tests
{
    public sealed class SaveSessionTests
    {
        string _directory;
        TestSerializer _serializer;
        SaveStore _store;

        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(Path.GetTempPath(), "saven-session-tests-" + Guid.NewGuid().ToString("N"));
            _serializer = new TestSerializer();
            _store = new SaveStore(_directory, _serializer);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, recursive: true);
        }

        [Test]
        public void InitializeReturnsNoSaveAndKeepsInitialResult()
        {
            var session = new SaveSession<Snapshot>(_store, () => new Snapshot { Level = 5 });

            var initial = session.Initialize();
            Assert.That(initial.Status, Is.EqualTo(SavenLoadStatus.NoSave));
            Assert.That(initial.Data, Is.Null);

            session.Save();
            Assert.That(session.Initialize().Status, Is.EqualTo(SavenLoadStatus.NoSave));

            var reopened = new SaveSession<Snapshot>(_store, () => new Snapshot());
            var loaded = reopened.Initialize();
            Assert.That(loaded.Status, Is.EqualTo(SavenLoadStatus.Loaded));
            Assert.That(loaded.Data.Level, Is.EqualTo(5));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ManualRequestCompletesOnCallerInEditMode(bool all)
        {
            var service = new SavenService();
            service.Register(_store, () => new Snapshot { Level = 5 });
            service.Initialize();
            var path = _store.FilePath;
            var writtenOn = -1;
            SaveStoreEditor.EditorActivityObserved += Observe;
            try
            {
                var save = all ? service.SaveAllAsync() : service.SaveAsync<Snapshot>();
                Assert.That(save.IsCompletedSuccessfully, Is.True);
                Assert.That(writtenOn, Is.EqualTo(Environment.CurrentManagedThreadId));
                Assert.That(_store.TryLoad<Snapshot>(out var saved, out _), Is.True);
                Assert.That(saved.Level, Is.EqualTo(5));
            }
            finally
            {
                SaveStoreEditor.EditorActivityObserved -= Observe;
            }

            void Observe(SaveStoreEditor.EditorSaveActivity activity)
            {
                if (activity.Path == path && activity.Trigger == SavenSaveTrigger.Manual)
                    writtenOn = Environment.CurrentManagedThreadId;
            }
        }

        [Test]
        public void InitializeReportsRecoveryFromBackupAndFirstSavePreservesIt()
        {
            _store.Save(new Snapshot { Level = 2 });
            _store.Save(new Snapshot { Level = 3 });
            var backup = File.ReadAllBytes(_store.BackupFilePath);
            File.WriteAllBytes(_store.FilePath, new byte[] { 0 });

            var level = 4;
            var session = new SaveSession<Snapshot>(_store, () => new Snapshot { Level = level });
            var loaded = session.Initialize();

            Assert.That(loaded.Status, Is.EqualTo(SavenLoadStatus.RecoveredFromBackup));
            Assert.That(loaded.Data.Level, Is.EqualTo(2));
            var deserializations = _serializer.DeserializationCount;

            session.Save();

            Assert.That(_serializer.DeserializationCount, Is.EqualTo(deserializations));
            Assert.That(File.ReadAllBytes(_store.BackupFilePath), Is.EqualTo(backup));
            var firstSave = File.ReadAllBytes(_store.FilePath);

            level = 5;
            session.Save();

            Assert.That(_serializer.DeserializationCount, Is.EqualTo(deserializations));
            Assert.That(File.ReadAllBytes(_store.BackupFilePath), Is.EqualTo(firstSave));
            Assert.That(_store.TryLoad<Snapshot>(out var saved, out var recovered), Is.True);
            Assert.That(saved.Level, Is.EqualTo(5));
            Assert.That(recovered, Is.False);
        }

        [Test]
        public void RepeatedSavesDoNotDeserializePreviousGenerations()
        {
            _store.Save(new Snapshot { Level = 2 });
            var level = 3;
            var session = new SaveSession<Snapshot>(_store, () => new Snapshot { Level = level });
            Assert.That(session.Initialize().Status, Is.EqualTo(SavenLoadStatus.Loaded));
            Assert.That(_serializer.DeserializationCount, Is.EqualTo(1));

            session.Save();
            level = 4;
            session.Save();

            Assert.That(_serializer.DeserializationCount, Is.EqualTo(1));
            Assert.That(_store.TryLoad<Snapshot>(out var saved, out var recovered), Is.True);
            Assert.That(saved.Level, Is.EqualTo(4));
            Assert.That(recovered, Is.False);
            File.Delete(_store.FilePath);
            Assert.That(_store.TryLoad<Snapshot>(out var backup, out recovered), Is.True);
            Assert.That(backup.Level, Is.EqualTo(3));
            Assert.That(recovered, Is.True);
        }

        [Test]
        public async Task UnrecoverableSaveRequiresApprovalAndArchivesBeforeSaving()
        {
            Directory.CreateDirectory(_directory);
            File.WriteAllBytes(_store.FilePath, new byte[] { 0 });
            File.WriteAllBytes(_store.BackupFilePath, new byte[] { 1 });
            File.WriteAllBytes(_store.TemporaryFilePath, new byte[] { 2 });
            var session = new SaveSession<Snapshot>(_store, () => new Snapshot { Level = 5 });

            Assert.That(_store.Load<Snapshot>(out var unreadableData, out var readError), Is.Null);
            Assert.That(unreadableData, Is.Null);
            Assert.That(readError, Is.InstanceOf<InvalidDataException>());
            Assert.Throws<InvalidDataException>(() => session.Initialize());
            Assert.Throws<InvalidOperationException>(() => session.Save());
            Assert.That(File.ReadAllBytes(_store.FilePath), Is.EqualTo(new byte[] { 0 }));

            var decisions = 0;
            var events = new List<SaveStoreEditor.EditorSaveActivity>();
            (SavenLoadStatus Status, Snapshot Data) result;
            SaveStoreEditor.EditorActivityObserved += events.Add;
            try
            {
                result = await session.InitializeWithRecoveryAsync(() => new Snapshot { Level = 5 }, error =>
                {
                    Assert.That(error, Is.InstanceOf<InvalidDataException>());
                    Assert.That(File.ReadAllBytes(_store.FilePath), Is.EqualTo(new byte[] { 0 }));
                    Assert.That(events, Is.Empty);
                    return Task.FromResult(++decisions == 2);
                });
            }
            finally
            {
                SaveStoreEditor.EditorActivityObserved -= events.Add;
            }
            Assert.That(events.Single(activity => activity.LoadOutcome.HasValue).LoadOutcome,
                Is.EqualTo(SaveStoreEditor.EditorLoadOutcome.StartedWithDefaults));
            Assert.That(result.Status, Is.EqualTo(SavenLoadStatus.DefaultedAfterInvalidData));
            Assert.That(result.Data.Level, Is.EqualTo(5));
            Assert.That(decisions, Is.EqualTo(2));
            Assert.That(session.Initialize().Status, Is.EqualTo(SavenLoadStatus.DefaultedAfterInvalidData));

            Assert.That(_store.TryLoad<Snapshot>(out var saved, out _), Is.True);
            Assert.That(saved.Level, Is.EqualTo(5));
            var archives = Directory.GetDirectories(Path.Combine(_directory, "CorruptSaves"));
            Assert.That(archives, Has.Length.EqualTo(1));
            Assert.That(File.ReadAllBytes(Path.Combine(archives[0], Path.GetFileName(_store.FilePath))),
                Is.EqualTo(new byte[] { 0 }));
            Assert.That(File.ReadAllBytes(Path.Combine(archives[0], Path.GetFileName(_store.BackupFilePath))),
                Is.EqualTo(new byte[] { 1 }));
            Assert.That(File.ReadAllBytes(Path.Combine(archives[0], Path.GetFileName(_store.TemporaryFilePath))),
                Is.EqualTo(new byte[] { 2 }));
            Assert.That(File.Exists(_store.BackupFilePath), Is.False);
            session.Save();
            Assert.That(_store.TryLoad<Snapshot>(out _, out _), Is.True);
        }

        [Test]
        public async Task RetryCanLoadOriginalSaveWithoutStartingOver()
        {
            var working = new Snapshot { Level = 7 };
            _store.Save(working);
            var original = File.ReadAllBytes(_store.FilePath);
            File.WriteAllBytes(_store.FilePath, new byte[] { 0 });
            var session = new SaveSession<Snapshot>(_store, () => working);

            var retries = 0;
            var result = await session.InitializeWithRecoveryAsync(
                () => throw new InvalidOperationException("The original save should be loaded."),
                error =>
                {
                    Assert.That(error, Is.InstanceOf<InvalidDataException>());
                    retries++;
                    File.WriteAllBytes(_store.FilePath, original);
                    return Task.FromResult(false);
                });

            Assert.That(result.Status, Is.EqualTo(SavenLoadStatus.Loaded));
            Assert.That(result.Data.Level, Is.EqualTo(7));
            Assert.That(retries, Is.EqualTo(1));
            Assert.That(Directory.Exists(Path.Combine(_directory, "CorruptSaves")), Is.False);
        }

        [Test]
        public void FailedArchiveDoesNotAllowPlayOrReplaceTheOriginal()
        {
            Directory.CreateDirectory(_directory);
            var original = new byte[] { 0 };
            File.WriteAllBytes(_store.FilePath, original);
            File.WriteAllText(Path.Combine(_directory, "CorruptSaves"), "blocks archive creation");
            var session = new SaveSession<Snapshot>(_store, () => new Snapshot());

            Assert.CatchAsync<IOException>(async () => await session.InitializeWithRecoveryAsync(
                () => new Snapshot(), _ => Task.FromResult(true)));

            Assert.That(File.ReadAllBytes(_store.FilePath), Is.EqualTo(original));
            Assert.Throws<InvalidOperationException>(() => session.Save());
        }

        [Test]
        public void SaveCapturesOneSnapshotBetweenNotifications()
        {
            var steps = new List<string>();
            var level = 1;
            var session = new SaveSession<Snapshot>(_store, () =>
            {
                steps.Add("capture");
                return new Snapshot { Level = level };
            });
            session.Initialize();
            session.BeforeSave += () =>
            {
                steps.Add("before");
                level = 3;
            };
            session.SaveCompleted += saved =>
            {
                Assert.That(saved, Is.True);
                Assert.That(_store.TryLoad<Snapshot>(out var data, out _), Is.True);
                Assert.That(data.Level, Is.EqualTo(3));
                steps.Add("after");
            };

            session.Save();

            Assert.That(steps, Is.EqualTo(new[] { "before", "capture", "after" }));
        }

        [Test]
        public void SaveFailureNotifiesAndAllowsRetry()
        {
            var expected = new IOException("Snapshot capture failed.");
            var shouldFail = true;
            var results = new List<bool>();
            var session = new SaveSession<Snapshot>(_store, () =>
            {
                if (shouldFail)
                    throw expected;

                return new Snapshot { Level = 1 };
            });
            session.Initialize();
            session.SaveCompleted += results.Add;

            Assert.That(Assert.Throws<IOException>(session.Save), Is.SameAs(expected));
            Assert.That(File.Exists(_store.FilePath), Is.False);
            shouldFail = false;
            session.Save();
            Assert.That(results, Is.EqualTo(new[] { false, true }));
        }

        [Test]
        public async Task PendingSaveLogsOneFailureAndTheSuccessfulRetry()
        {
            File.WriteAllText(_directory, "blocks directory creation");
            var captures = 0;
            var session = new SaveSession<Snapshot>(_store, () => new Snapshot { Level = 4 + ++captures });
            session.Initialize();
            var failures = new List<Exception>();
            var completions = new List<bool>();
            session.SaveFailed += failures.Add;
            session.SaveCompleted += completions.Add;
            var messages = new List<LogType>();
            var fileName = Path.GetFileName(_store.FilePath);
            void Record(string message, string stackTrace, LogType type)
            {
                if (message.StartsWith("Saven:", StringComparison.Ordinal) && message.Contains(fileName))
                    messages.Add(type);
            }

            Application.logMessageReceived += Record;
            try
            {
                var first = Assert.CatchAsync<IOException>(async () => await session.RequestSaveAsync());
                var retry = Assert.CatchAsync<IOException>(async () => await session.RetryPendingStorageSaveAsync());
                Assert.That(session.HasPendingStorageSave, Is.True);
                Assert.That(failures, Has.Count.EqualTo(2));
                Assert.That(failures[0], Is.SameAs(first));
                Assert.That(failures[1], Is.SameAs(retry));

                File.Delete(_directory);
                await session.RetryPendingStorageSaveAsync();
                Assert.That(session.HasPendingStorageSave, Is.False);
                Assert.That(_store.TryLoad<Snapshot>(out var saved, out _), Is.True);
                Assert.That(saved.Level, Is.EqualTo(5));
            }
            finally
            {
                Application.logMessageReceived -= Record;
                if (File.Exists(_directory))
                    File.Delete(_directory);
            }

            Assert.That(messages, Is.EqualTo(new[] { LogType.Warning, LogType.Log }));
            Assert.That(completions, Is.EqualTo(new[] { false, false, true }));
            Assert.That(captures, Is.EqualTo(1));
        }

        [Test]
        public async Task QueuedRetryWritesHeldDataBeforeTheFollowingSave()
        {
            Directory.CreateDirectory(_directory);
            var blockedDirectory = Path.Combine(_directory, "blocked");
            File.WriteAllText(blockedDirectory, "blocks directory creation");
            var store = new SaveStore(blockedDirectory, _serializer);
            var level = 7;
            var session = new SaveSession<Snapshot>(store, () => new Snapshot { Level = level });
            session.Initialize();

            Task retry = null;
            Task duplicateRetry = null;
            Task save = null;
            Task duplicateSave = null;
            var savedLevels = new List<int>();
            session.SaveCompleted += succeeded =>
            {
                if (succeeded)
                {
                    Assert.That(store.TryLoad<Snapshot>(out var saved, out _), Is.True);
                    savedLevels.Add(saved.Level);
                }
                else if (retry == null)
                {
                    File.Delete(blockedDirectory);
                    level = 9;
                    retry = session.RetryPendingStorageSaveAsync();
                    duplicateRetry = session.RetryPendingStorageSaveAsync();
                    save = session.RequestSaveAsync();
                    duplicateSave = session.RequestSaveAsync();
                }
            };

            Assert.CatchAsync<IOException>(async () => await session.RequestSaveAsync());
            Assert.That(retry, Is.Not.Null);
            Assert.That(save, Is.Not.Null);
            await Task.WhenAll(retry, save);

            Assert.That(savedLevels, Is.EqualTo(new[] { 7, 9 }));
            Assert.That(duplicateRetry, Is.SameAs(retry));
            Assert.That(duplicateSave, Is.SameAs(save));
            Assert.That(save, Is.Not.SameAs(retry));
        }

        [Test]
        public void SaveRejectsReentryDuringNotifications()
        {
            var session = new SaveSession<Snapshot>(_store, () => new Snapshot());
            session.Initialize();
            session.BeforeSave += () => Assert.Throws<InvalidOperationException>(session.Save);
            session.SaveCompleted += _ => Assert.Throws<InvalidOperationException>(session.Save);

            Assert.DoesNotThrow(session.Save);
        }

        [Test]
        public void SaveOnPausePersistsOncePerTransitionAndNotifies()
        {
            var level = 1;
            var notifications = new List<string>();
            var session = new SaveSession<Snapshot>(_store, () => new Snapshot { Level = level });
            session.Initialize();
            session.BeforeSave += () => notifications.Add("before");
            session.SaveCompleted += saved => notifications.Add(saved ? "saved" : "failed");
            var autoSave = new SaveOnPause<Snapshot>(session);

            Assert.That(autoSave.HandlePause(false), Is.False);
            Assert.That(File.Exists(_store.FilePath), Is.False);
            Assert.That(autoSave.HandlePause(true), Is.True);
            level = 2;
            Assert.That(autoSave.HandlePause(true), Is.False);
            Assert.That(_store.TryLoad<Snapshot>(out var first, out _), Is.True);
            Assert.That(first.Level, Is.EqualTo(1));
            Assert.That(File.Exists(_store.BackupFilePath), Is.False);

            Assert.That(autoSave.HandlePause(false), Is.False);
            Assert.That(autoSave.HandlePause(true), Is.True);
            Assert.That(_store.TryLoad<Snapshot>(out var second, out _), Is.True);
            Assert.That(second.Level, Is.EqualTo(2));
            Assert.That(notifications, Is.EqualTo(new[] { "before", "saved", "before", "saved" }));
        }

        [Test]
        public void DisabledAutoSaveWaitsForNextBackgroundTransition()
        {
            var session = new SaveSession<Snapshot>(_store, () => new Snapshot { Level = 1 });
            session.Initialize();
            var autoSave = new SaveOnPause<Snapshot>(session) { Enabled = false };

            Assert.That(autoSave.HandlePause(true), Is.False);
            autoSave.Enabled = true;
            Assert.That(autoSave.HandlePause(true), Is.False);
            Assert.That(File.Exists(_store.FilePath), Is.False);
            Assert.That(autoSave.HandlePause(false), Is.False);
            Assert.That(autoSave.HandlePause(true), Is.True);
        }

        [Test]
        public void BackgroundSaveFailureIsReportedAndCanRetryOnNextTransition()
        {
            var fail = true;
            var results = new List<bool>();
            var session = new SaveSession<Snapshot>(_store, () =>
            {
                if (fail)
                    throw new IOException("Snapshot capture failed.");

                return new Snapshot { Level = 1 };
            });
            session.Initialize();
            session.SaveCompleted += results.Add;
            var autoSave = new SaveOnPause<Snapshot>(session);

            Assert.Throws<IOException>(() => autoSave.HandlePause(true));
            Assert.That(autoSave.HandlePause(true), Is.False);
            Assert.That(File.Exists(_store.FilePath), Is.False);
            fail = false;
            autoSave.HandlePause(false);
            Assert.That(autoSave.HandlePause(true), Is.True);
            Assert.That(results, Is.EqualTo(new[] { false, true }));
        }

        [TestCase(SavenAutoSaveInterval.Off)]
        [TestCase(SavenAutoSaveInterval.ThirtySeconds)]
        [TestCase(SavenAutoSaveInterval.OneMinute)]
        [TestCase(SavenAutoSaveInterval.TwoMinutes)]
        public void AutoSaveWaitsFromFirstChangeAndSkipsCleanState(SavenAutoSaveInterval interval)
        {
            var enabled = interval != SavenAutoSaveInterval.Off;
            var seconds = enabled ? (int)interval : (int)SavenAutoSaveInterval.TwoMinutes;
            var captures = 0;
            var session = new SaveSession<Snapshot>(_store, () => new Snapshot { Level = ++captures }, interval);
            session.Initialize();

            session.TickAutoSave(seconds);
            Assert.That(captures, Is.Zero);
            session.MarkDirty();
            session.TickAutoSave(seconds - 1);
            session.MarkDirty();
            Assert.That(captures, Is.Zero);

            session.TickAutoSave(1);
            session.TickAutoSave(seconds);
            Assert.That(captures, Is.EqualTo(enabled ? 1 : 0));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void InterleavedSaveRequestsShareOneFollowUp(bool autoSaveFirst)
        {
            var serializer = new TestSerializer();
            var store = new SaveStore(_directory, serializer);
            var level = 1;
            var writes = new List<int>();
            var session = new SaveSession<Snapshot>(store, () => new Snapshot { Level = level },
                SavenAutoSaveInterval.ThirtySeconds);
            session.Initialize();

            Task firstQueued = null;
            Task secondQueued = null;
            serializer.OnSerialize = snapshot =>
            {
                writes.Add(snapshot.Level);
                if (writes.Count != 1)
                    return;

                level = 2;
                session.MarkDirty();
                session.TickAutoSave(30);
                firstQueued = session.RequestSaveAsync();
                level = 3;
                session.MarkDirty();
                secondQueued = session.RequestSaveAsync();
                Assert.That(firstQueued.IsCompleted, Is.False);
                Assert.That(secondQueued, Is.SameAs(firstQueued));
            };

            session.MarkDirty();
            if (autoSaveFirst)
                session.TickAutoSave(30);
            else
                session.RequestSaveAsync().GetAwaiter().GetResult();
            firstQueued.GetAwaiter().GetResult();

            Assert.That(writes, Is.EqualTo(new[] { 1, 3 }));
            Assert.That(store.TryLoad<Snapshot>(out var data, out _), Is.True);
            Assert.That(data.Level, Is.EqualTo(3));
        }

        [Test]
        public async Task NamedSnapshotKeepsItsOwnSaveBetweenQueuedRequests()
        {
            var level = 0;
            var session = new SaveSession<Snapshot>(_store, () => new Snapshot { Level = level });
            session.Initialize();
            session.BeforeSave += () => level++;

            Task before = null;
            Task named = null;
            Task after = null;
            var saves = new List<int>();
            _serializer.OnSerialize = model =>
            {
                saves.Add(model.Level);
                if (saves.Count != 1)
                    return;

                before = session.RequestSaveAsync();
                named = session.RequestNamedSnapshotAsync("Checkpoint");
                after = session.RequestSaveAsync();
            };

            await session.RequestSaveAsync();
            await Task.WhenAll(before, named, after);

            Assert.That(saves, Is.EqualTo(new[] { 1, 2, 3, 4 }));
            var saved = new NamedSaveSnapshots(_store.FilePath).List().Single();
            Assert.That(saved.Name, Is.EqualTo("Checkpoint"));
            Assert.That(_store.ReadSnapshotForEditor<Snapshot>(NamedSaveSnapshots.Read(saved)).Level, Is.EqualTo(3));
            Assert.That(_store.TryLoad<Snapshot>(out var current, out _), Is.True);
            Assert.That(current.Level, Is.EqualTo(4));
        }

        [Test]
        public void InvalidSnapshotTitleDoesNotWriteTheSave()
        {
            var session = new SaveSession<Snapshot>(_store, () => new Snapshot { Level = 3 });
            session.Initialize();

            Assert.Throws<ArgumentException>(() => session.RequestNamedSnapshotAsync("  "));
            Assert.That(File.Exists(_store.FilePath), Is.False);
        }

        [Test]
        public void SnapshotWriteFailureLeavesThePrimarySaveAndFaultsTheRequest()
        {
            Directory.CreateDirectory(_directory);
            File.WriteAllText(Path.Combine(_directory, ".saven-snapshots"), string.Empty);
            var session = new SaveSession<Snapshot>(_store, () => new Snapshot { Level = 6 });
            session.Initialize();

            var results = new List<bool>();
            session.SaveCompleted += results.Add;
            Assert.Throws<IOException>(() => session.RequestNamedSnapshotAsync("Checkpoint").GetAwaiter().GetResult());

            Assert.That(results, Is.EqualTo(new[] { false }));
            Assert.That(_store.TryLoad<Snapshot>(out var saved, out _), Is.True);
            Assert.That(saved.Level, Is.EqualTo(6));
        }

        [Test]
        public void AutoSaveFailureRetriesAfterAnotherInterval()
        {
            var captures = 0;
            var expected = new IOException("Snapshot capture failed.");
            var failures = new List<Exception>();
            var completions = new List<bool>();
            var session = new SaveSession<Snapshot>(_store, () =>
            {
                if (++captures == 1)
                    throw expected;

                return new Snapshot { Level = 2 };
            }, SavenAutoSaveInterval.ThirtySeconds);
            session.Initialize();
            session.SaveFailed += failures.Add;
            session.SaveCompleted += completions.Add;
            session.MarkDirty();

            session.TickAutoSave(30);
            Assert.That(failures, Has.Count.EqualTo(1));
            Assert.That(failures[0], Is.SameAs(expected));
            Assert.That(completions, Is.EqualTo(new[] { false }));
            session.TickAutoSave(29);
            Assert.That(captures, Is.EqualTo(1));
            session.TickAutoSave(1);
            Assert.That(captures, Is.EqualTo(2));
            Assert.That(completions, Is.EqualTo(new[] { false, true }));
            Assert.That(_store.TryLoad<Snapshot>(out var saved, out _), Is.True);
            Assert.That(saved.Level, Is.EqualTo(2));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task ThrowingSaveHandlersDoNotReplaceTheOriginalFailure(bool failBeforeSave)
        {
            var expected = new IOException("Original save failure.");
            var session = new SaveSession<Snapshot>(_store, () => throw expected);
            session.Initialize();
            if (failBeforeSave)
                session.BeforeSave += FailBeforeSave;
            var completions = new List<bool>();
            Exception notified = null;
            session.SaveCompleted += _ => throw new InvalidOperationException("Completion handler failed.");
            session.SaveCompleted += completions.Add;
            session.SaveFailed += _ => throw new ArgumentException("Failure handler failed.");
            session.SaveFailed += error => notified = error;
            var warnings = new List<string>();

            Application.logMessageReceived += Record;
            Task save;
            try
            {
                save = session.RequestSaveAsync();
            }
            finally
            {
                Application.logMessageReceived -= Record;
            }

            IOException awaited = null;
            try
            {
                await save;
            }
            catch (IOException error)
            {
                awaited = error;
            }

            Assert.That(awaited, Is.SameAs(expected));
            Assert.That(notified, Is.SameAs(expected));
            Assert.That(completions, Is.EqualTo(new[] { false }));
            Assert.That(session.HasPendingStorageSave, Is.False);
            Assert.That(warnings, Is.EqualTo(new[]
            {
                $"Saven: Save failed for '{Path.GetFileName(_store.FilePath)}' (IOException).",
                "Saven: SaveCompleted handler threw InvalidOperationException.",
                "Saven: SaveFailed handler threw ArgumentException."
            }));

            void FailBeforeSave() => throw expected;

            void Record(string message, string stack, LogType type)
            {
                if (type == LogType.Warning && message.StartsWith("Saven:", StringComparison.Ordinal))
                    warnings.Add(message);
            }
        }

        [Test]
        public async Task ResetDeletesAllSaveFilesAndRetainsState()
        {
            _store.Save(new Snapshot { Level = 8 });
            _store.Save(new Snapshot { Level = 9 });
            var temporaryPath = _store.FilePath + ".saven.tmp";
            File.WriteAllBytes(temporaryPath, new byte[] { 0 });
            var service = new SavenService();
            service.Register(_store, () => new Snapshot { Level = 1 });
            service.Initialize();
            var state = service.GetState<Snapshot>();
            var previousModel = state.Model;
            var resetCount = 0;
            state.ResetCompleted += () =>
            {
                resetCount++;
                Assert.That(service.GetState<Snapshot>(), Is.SameAs(state));
                Assert.That(state.Model, Is.Not.SameAs(previousModel));
                Assert.That(state.Model.Level, Is.EqualTo(1));
                Assert.That(state.LoadStatus, Is.EqualTo(SavenLoadStatus.NoSave));
                Assert.That(File.Exists(_store.FilePath), Is.False);
                Assert.That(File.Exists(_store.BackupFilePath), Is.False);
                Assert.That(File.Exists(temporaryPath), Is.False);
            };

            await service.ResetAsync<Snapshot>();

            Assert.That(resetCount, Is.EqualTo(1));

            Assert.That(service.GetState<Snapshot>(), Is.SameAs(state));
            Assert.That(state.Model, Is.Not.SameAs(previousModel));
            Assert.That(state.Model.Level, Is.EqualTo(1));
            Assert.That(state.LoadStatus, Is.EqualTo(SavenLoadStatus.NoSave));
            Assert.That(File.Exists(_store.FilePath), Is.False);
            Assert.That(File.Exists(_store.BackupFilePath), Is.False);
            Assert.That(File.Exists(temporaryPath), Is.False);

            await service.ResetAsync<Snapshot>();
            Assert.That(state.HasSaveFile(), Is.False);
#pragma warning disable CS0618 // Verify compatibility with the deprecated API.
            Assert.That(state.HasSave(), Is.EqualTo(state.HasSaveFile()));
#pragma warning restore CS0618
            await service.SaveAsync<Snapshot>();
            Assert.That(state.HasSaveFile(), Is.True);
#pragma warning disable CS0618 // Verify compatibility with the deprecated API.
            Assert.That(state.HasSave(), Is.EqualTo(state.HasSaveFile()));
#pragma warning restore CS0618
            Assert.That(state.LoadStatus, Is.EqualTo(SavenLoadStatus.NoSave));
            Assert.That(_store.TryLoad<Snapshot>(out var saved, out _), Is.True);
            Assert.That(saved.Level, Is.EqualTo(1));
        }

        [Test]
        public async Task ResetRunsBetweenQueuedSaves()
        {
            var writes = new List<int>();
            var store = new SaveStore(_directory, new TestSerializer
            {
                OnSerialize = snapshot => writes.Add(snapshot.Level)
            });
            var service = new SavenService();
            service.Register(store, () => new Snapshot { Level = 1 });
            service.Initialize();
            var state = service.GetState<Snapshot>();
            state.Model.Level = 9;
            Task beforeReset = null;
            Task reset = null;
            Task afterReset = null;
            void EnqueueRequests()
            {
                state.BeforeSave -= EnqueueRequests;
                beforeReset = service.SaveAsync<Snapshot>();
                reset = service.ResetAsync<Snapshot>();
                afterReset = service.SaveAsync<Snapshot>();
                Assert.That(afterReset, Is.Not.SameAs(beforeReset));
            }
            state.BeforeSave += EnqueueRequests;

            await service.SaveAsync<Snapshot>();
            await Task.WhenAll(beforeReset, reset, afterReset);

            Assert.That(writes, Is.EqualTo(new[] { 9, 9, 1 }));
            Assert.That(File.Exists(store.BackupFilePath), Is.False);
        }

        [Test]
        public async Task BatchSaveKeepsItsOwnWriteBetweenQueuedSingleSaves()
        {
            var steps = new List<string>();
            _serializer.OnSerialize = model => steps.Add($"capture {model.Level}");
            var service = new SavenService();
            service.Register<Snapshot>(_store);
            service.Initialize();
            var state = service.GetState<Snapshot>();
            state.Model.Level = 7;
            Task reset = null;
            Task firstSingle = null;
            Task batch = null;
            Task secondSingle = null;

            void EnqueueRequests()
            {
                state.BeforeSave -= EnqueueRequests;
                firstSingle = service.SaveAsync<Snapshot>();
                reset = service.ResetAsync<Snapshot>();
                batch = service.SaveAllAsync();
                secondSingle = service.SaveAsync<Snapshot>();
            }

            state.BeforeSave += () => steps.Add("before");
            state.BeforeSave += EnqueueRequests;

            await service.SaveAsync<Snapshot>();
            Assert.That(batch.IsCompletedSuccessfully, Is.True);
            await Task.WhenAll(firstSingle, reset, batch, secondSingle);

            Assert.That(secondSingle, Is.Not.SameAs(firstSingle));
            Assert.That(steps, Is.EqualTo(new[]
                { "before", "capture 7", "before", "capture 7", "before", "capture 0", "before", "capture 0" }));
        }

        [Test]
        public void BatchCaptureFailureLeavesBothPreviousSavesInPlace()
        {
            var second = new SaveStore(_directory, new JsonSavenSerializer(), fileName: "second.dat");
            var service = new SavenService();
            service.Register<InitializableSnapshot>(second);
            service.Register<Snapshot>(_store);
            service.Initialize();
            service.SaveAllAsync().GetAwaiter().GetResult();
            var previousFirst = File.ReadAllBytes(_store.FilePath);
            var previousSecond = File.ReadAllBytes(second.FilePath);

            var error = new InvalidOperationException("Capture failed.");
            _serializer.OnSerialize = _ => throw error;
            service.Get<InitializableSnapshot>().Level = 7;
            var failure = service.SaveAllAsync();

            Assert.That(failure.IsFaulted, Is.True);
            Assert.That(failure.Exception.Flatten().InnerExceptions, Does.Contain(error));
            Assert.That(File.ReadAllBytes(_store.FilePath), Is.EqualTo(previousFirst));
            Assert.That(File.ReadAllBytes(second.FilePath), Is.EqualTo(previousSecond));
        }

        [Test]
        public void BeforeSaveAllFailureNotifiesEveryModelWithoutCapturing()
        {
            var second = new SaveStore(_directory, new JsonSavenSerializer(), fileName: "second.dat");
            var service = new SavenService();
            service.Register<Snapshot>(_store);
            service.Register<InitializableSnapshot>(second);
            service.Initialize();
            var completed = new List<(Type, bool)>();
            service.SaveCompleted += (type, succeeded) => completed.Add((type, succeeded));
            var captures = 0;
            service.GetState<Snapshot>().BeforeSave += () => captures++;
            service.GetState<InitializableSnapshot>().BeforeSave += () => captures++;
            var error = new InvalidOperationException("Batch hook failed.");
            service.BeforeSaveAll += () => throw error;

            var failure = service.SaveAllAsync();

            Assert.That(failure.IsFaulted, Is.True);
            Assert.That(failure.Exception.Flatten().InnerExceptions, Does.Contain(error));
            Assert.That(completed, Is.EquivalentTo(new[] { (typeof(Snapshot), false), (typeof(InitializableSnapshot), false) }));
            Assert.That(captures, Is.Zero);
            Assert.That(File.Exists(_store.FilePath) || File.Exists(second.FilePath), Is.False);
        }

        [Test]
        public void EstimateSaveWriteBytesUsesActiveSaveFilesAndSkipsMissingFiles()
        {
            const string fileName = "second.dat";
            var second = new SaveStore(_directory, _serializer, fileName: fileName);
            var recoveryDirectory = Path.Combine(_directory, SaveStore.RecoveryDirectoryName);
            var recovery = new SaveStore(recoveryDirectory, _serializer, fileName: fileName);
            var service = new SavenService();
            service.Register<Snapshot>(_store);
            service.Register<InitializableSnapshot>(second);

            Assert.That(service.EstimateSaveWriteBytes(), Is.Zero);

            Directory.CreateDirectory(_directory);
            File.WriteAllBytes(_store.FilePath, new byte[23]);
            Assert.That(service.EstimateSaveWriteBytes(), Is.EqualTo(23));

            File.WriteAllBytes(second.FilePath, new byte[31]);
            Assert.That(service.EstimateSaveWriteBytes(), Is.EqualTo(54));

            Directory.CreateDirectory(recoveryDirectory);
            File.WriteAllBytes(recovery.BackupFilePath, new byte[99]);
            Assert.That(service.EstimateSaveWriteBytes(), Is.EqualTo(23));

            File.WriteAllBytes(recovery.FilePath, new byte[47]);
            Assert.That(service.EstimateSaveWriteBytes(), Is.EqualTo(70));
        }

        [Test]
        public async Task RegistrationRejectsGenerationBackupPathsAndKeepsTheAcceptedSave(
            [Values] bool candidateFirst, [Values] bool verified, [Values] bool recoveryDirectory)
        {
            var serializer = new JsonSavenSerializer();
            var first = new SaveStore(_directory + Path.DirectorySeparatorChar, serializer, fileName: "slot.dat");
            var destination = recoveryDirectory ? Path.Combine(_directory, SaveStore.RecoveryDirectoryName) : _directory;
            var candidateName = "slot.dat.saven.backup.0000000000000000001" + (verified ? ".verified" : "");
            var candidate = new SaveStore(destination, serializer, fileName: candidateName);
            var safe = new SaveStore(_directory, serializer, fileName: "other.dat");
            var service = new SavenService();

            if (candidateFirst)
            {
                service.Register<InitializableSnapshot>(candidate);
                var conflict = Assert.Throws<InvalidOperationException>(() => service.Register<Snapshot>(first));
                Assert.That(conflict.Message, Does.Contain(candidate.FilePath));
                service.Register<Snapshot>(safe);
            }
            else
            {
                service.Register<Snapshot>(first);
                var conflict = Assert.Throws<InvalidOperationException>(() => service.Register<InitializableSnapshot>(candidate));
                Assert.That(conflict.Message, Does.Contain(candidate.FilePath));
                service.Register<InitializableSnapshot>(safe);
            }

            service.Initialize();
            service.Get<InitializableSnapshot>().Level = 77;
            await service.SaveAsync<InitializableSnapshot>();
            await service.ResetAsync<Snapshot>();

            var accepted = candidateFirst ? candidate : safe;
            Assert.That(accepted.TryLoad<InitializableSnapshot>(out var saved, out _), Is.True);
            Assert.That(saved.Level, Is.EqualTo(77));
        }

        [TestCase("slot.dat.saven.backup.report", false)]
        [TestCase("slot.dat.saven.backup.0000000000000000001", true)]
        public void RegistrationAllowsNamesOutsideTheBackupRange(string fileName, bool separateDirectory)
        {
            var serializer = new JsonSavenSerializer();
            var service = new SavenService();
            var directory = separateDirectory ? Path.Combine(_directory, "Other") : _directory;

            service.Register<Snapshot>(new SaveStore(_directory, serializer, fileName: "slot.dat"));
            Assert.DoesNotThrow(() => service.Register<InitializableSnapshot>(
                new SaveStore(directory, serializer, fileName: fileName)));
        }

        [Test]
        public void ResetFactoryFailureLeavesCurrentModelAndSaveIntact()
        {
            _store.Save(new Snapshot { Level = 9 });
            var service = new SavenService();
            service.Register<Snapshot>(_store, () => throw new InvalidOperationException("Factory failed."));
            service.Initialize();
            var state = service.GetState<Snapshot>();
            var model = state.Model;
            var resetCount = 0;
            state.ResetCompleted += () => resetCount++;

            Assert.ThrowsAsync<InvalidOperationException>(async () => await service.ResetAsync<Snapshot>());

            Assert.That(resetCount, Is.Zero);

            Assert.That(state.Model, Is.SameAs(model));
            Assert.That(state.LoadStatus, Is.EqualTo(SavenLoadStatus.Loaded));
            Assert.That(_store.TryLoad<Snapshot>(out var saved, out _), Is.True);
            Assert.That(saved.Level, Is.EqualTo(9));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ModelHookRunsOnceAfterCreationOrLoading(bool hasSave)
        {
            var store = new SaveStore(_directory, new JsonSavenSerializer());
            if (hasSave)
                store.Save(new InitializableSnapshot { Level = 9 });

            var service = new SavenService();
            var factoryCalls = 0;
            var defaultModel = new InitializableSnapshot { Level = 1 };
            service.Register(store, () =>
            {
                factoryCalls++;
                return defaultModel;
            });

            service.Initialize();
            service.Initialize();

            var state = service.GetState<InitializableSnapshot>();
            Assert.That(factoryCalls, Is.EqualTo(hasSave ? 0 : 1));
            Assert.That(state.LoadStatus, Is.EqualTo(hasSave ? SavenLoadStatus.Loaded : SavenLoadStatus.NoSave));
            Assert.That(state.Model.LevelAtInitialization, Is.EqualTo(hasSave ? 9 : 1));
            Assert.That(state.Model.InitializationCount, Is.EqualTo(1));
            if (!hasSave)
                Assert.That(state.Model, Is.SameAs(defaultModel));
        }

        [Test]
        public async Task ResetInitializesNewModelBeforeReplacingOldModelAndNotifying()
        {
            var store = new SaveStore(_directory, new JsonSavenSerializer());
            store.Save(new InitializableSnapshot { Level = 9 });
            var service = new SavenService();
            var replacement = new InitializableSnapshot { Level = 1 };
            service.Register(store, () => replacement);
            service.Initialize();
            var state = service.GetState<InitializableSnapshot>();
            var previous = state.Model;
            replacement.DuringInitialization = () =>
            {
                Assert.That(state.Model, Is.SameAs(previous));
                Assert.That(File.Exists(store.FilePath), Is.True);
            };
            var resetCount = 0;
            state.ResetCompleted += () =>
            {
                resetCount++;
                Assert.That(state.Model, Is.SameAs(replacement));
                Assert.That(state.Model.InitializationCount, Is.EqualTo(1));
                Assert.That(File.Exists(store.FilePath), Is.False);
            };

            await service.ResetAsync<InitializableSnapshot>();

            Assert.That(resetCount, Is.EqualTo(1));
        }

        [Test]
        public void ResetHookFailureLeavesCurrentModelAndSaveIntact()
        {
            var store = new SaveStore(_directory, new JsonSavenSerializer());
            store.Save(new InitializableSnapshot { Level = 9 });
            var service = new SavenService();
            service.Register(store, () => new InitializableSnapshot
            {
                DuringInitialization = () => throw new InvalidOperationException("Model hook failed.")
            });
            service.Initialize();
            var state = service.GetState<InitializableSnapshot>();
            var previous = state.Model;
            var resetCount = 0;
            state.ResetCompleted += () => resetCount++;

            Assert.ThrowsAsync<InvalidOperationException>(async () => await service.ResetAsync<InitializableSnapshot>());

            Assert.That(resetCount, Is.Zero);
            Assert.That(state.Model, Is.SameAs(previous));
            Assert.That(state.LoadStatus, Is.EqualTo(SavenLoadStatus.Loaded));
            Assert.That(store.TryLoad<InitializableSnapshot>(out var saved, out _), Is.True);
            Assert.That(saved.Level, Is.EqualTo(9));
        }

        [Serializable]
        sealed class InitializableSnapshot : ISavenInitialize
        {
            public int Level;

            [NonSerialized] public int LevelAtInitialization;
            [NonSerialized] public int InitializationCount;
            [NonSerialized] public Action DuringInitialization;

            public void OnSavenInitialize()
            {
                LevelAtInitialization = Level;
                InitializationCount++;
                DuringInitialization?.Invoke();
            }
        }

        [Serializable]
        sealed class Snapshot
        {
            public int Level;
        }

        sealed class TestSerializer : ISavenSerializer
        {
            public string FormatId => "session-test-int";

            public Action<Snapshot> OnSerialize { get; set; }
            public int DeserializationCount { get; private set; }

            public byte[] Serialize<T>(T value)
            {
                var snapshot = (Snapshot)(object)value;
                OnSerialize?.Invoke(snapshot);
                return BitConverter.GetBytes(snapshot.Level);
            }

            public T Deserialize<T>(byte[] data)
            {
                DeserializationCount++;
                return (T)(object)new Snapshot { Level = BitConverter.ToInt32(data, 0) };
            }
        }
    }
}
