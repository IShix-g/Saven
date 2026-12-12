using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Saven.Tests
{
    public sealed class SaveSessionAutoSaveTests
    {
        string _directory;
        SaveStore _store;
        SaveSession<Snapshot> _session;
        int _level;
        int _captures;

        [SetUp]
        public void SetUp()
        {
            _directory = Path.Combine(Application.temporaryCachePath, "saven-autosave-" + Guid.NewGuid().ToString("N"));
            _store = new SaveStore(_directory, new JsonSavenSerializer());
            _level = 1;
            _captures = 0;
            _session = new SaveSession<Snapshot>(_store, () =>
            {
                _captures++;
                return new Snapshot { Level = _level };
            }, SavenAutoSaveInterval.ThirtySeconds);
            _session.Initialize();
        }

        [TearDown]
        public void TearDown()
        {
            _session.FlushBackgroundWrites();
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, recursive: true);
            else if (File.Exists(_directory))
                File.Delete(_directory);
        }

        [UnityTest]
        public IEnumerator AutoSaveKeepsChangesMadeDuringBackgroundWrite()
        {
            var completions = new List<bool>();
            _session.SaveCompleted += completions.Add;

            lock (SaveFileStorage.SyncRoot)
            {
                _session.MarkDirty();
                _session.TickAutoSave(30);
                _session.TickAutoSave(30);
                _level = 2;
                _session.MarkDirty();
                _session.TickAutoSave(29);
                Assert.That(completions, Is.Empty);
                Assert.That(_captures, Is.EqualTo(1));
                Assert.That(File.Exists(_store.FilePath), Is.False);
            }

            yield return WaitForCompletions(completions, 1);
            Assert.That(_store.TryLoad<Snapshot>(out var first, out _), Is.True);
            Assert.That(first.Level, Is.EqualTo(1));
            _session.TickAutoSave(0);
            Assert.That(_captures, Is.EqualTo(1));

            _session.TickAutoSave(1);
            yield return WaitForCompletions(completions, 2);
            Assert.That(_store.TryLoad<Snapshot>(out var second, out _), Is.True);
            Assert.That(second.Level, Is.EqualTo(2));
            _session.TickAutoSave(30);
            Assert.That(_captures, Is.EqualTo(2));
            Assert.That(completions, Is.EqualTo(new[] { true, true }));
        }

        [UnityTest]
        public IEnumerator AutoSaveReportsOneBackgroundFailureAndRetriesAfterTheNextInterval()
        {
            File.WriteAllText(_directory, "blocks save directory creation");
            var mainThread = Environment.CurrentManagedThreadId;
            var completions = new List<bool>();
            var failures = new List<Exception>();
            var notificationThreads = new List<int>();
            _session.SaveCompleted += completions.Add;
            _session.SaveFailed += error =>
            {
                failures.Add(error);
                notificationThreads.Add(Environment.CurrentManagedThreadId);
            };

            lock (SaveFileStorage.SyncRoot)
            {
                _session.MarkDirty();
                _session.TickAutoSave(30);
                _level = 2;
                _session.MarkDirty();
                for (var frame = 0; frame < 120; frame++)
                    _session.TickAutoSave(1);
                Assert.That(_captures, Is.EqualTo(1));
                Assert.That(completions, Is.Empty);
            }

            // Pause can finish the write before the worker's posted completion runs.
            Assert.That(_session.FlushBackgroundWrites(), Is.True);
            yield return null;
            yield return null;
            Assert.That(completions, Is.EqualTo(new[] { false }));
            Assert.That(failures, Has.Count.EqualTo(1));
            Assert.That(failures[0], Is.SameAs(_session.PendingStorageSaveError));
            Assert.That(notificationThreads, Is.EqualTo(new[] { mainThread }));
            Assert.That(_session.HasPendingStorageSave, Is.True);

            File.Delete(_directory);
            _session.TickAutoSave(29);
            Assert.That(_captures, Is.EqualTo(1));
            _session.TickAutoSave(1);
            yield return WaitForCompletions(completions, 2);
            Assert.That(completions, Is.EqualTo(new[] { false, true }));
            Assert.That(failures, Has.Count.EqualTo(1));
            Assert.That(_session.HasPendingStorageSave, Is.False);
            Assert.That(_store.TryLoad<Snapshot>(out var saved, out _), Is.True);
            Assert.That(saved.Level, Is.EqualTo(2));
        }

        static IEnumerator WaitForCompletions(List<bool> completions, int count)
        {
            var deadline = Time.realtimeSinceStartupAsDouble + 5;
            while (completions.Count < count && Time.realtimeSinceStartupAsDouble < deadline)
                yield return null;
            Assert.That(completions, Has.Count.EqualTo(count));
        }

        [Serializable]
        sealed class Snapshot
        {
            public int Level;
        }
    }
}
