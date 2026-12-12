using System;
using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Debug = UnityEngine.Debug;

namespace Saven.Tests
{
    public sealed partial class AutoSavePerformanceTests
    {
        const int _samples = 30;
        const int _warmup = 3;

        [UnityTest]
        [Explicit("Performance measurement for a target device.")]
        public IEnumerator AutosaveWithAndWithoutVerification()
        {
            foreach (var itemCount in new[] { 250, 2500, 10000 })
            {
                yield return Measure(itemCount, verifyAfterSave: false);
                yield return Measure(itemCount, verifyAfterSave: true);
            }
        }

#if MEMORY_PACK_ENABLED
        [UnityTest]
        [Explicit("Performance measurement for a target device.")]
        public IEnumerator CompareJsonAndMemoryPack()
        {
            foreach (var itemCount in new[] { 250, 2500, 10000 })
            {
                yield return Measure(itemCount, verifyAfterSave: true);
                yield return Measure(itemCount, verifyAfterSave: true, new MemoryPackSavenSerializer());
            }
        }
#endif

#if NEWTONSOFT_JSON_ENABLED
        [UnityTest]
        [Explicit("Performance measurement for a target device.")]
        public IEnumerator CompareJsonUtilityAndNewtonsoft()
        {
            var jsonUtility = JsonUtility.FromJson<JsonSavenSerializer>("{\"_minify\":true}");
            var newtonsoft = new NewtonsoftJsonSavenSerializer();
            Assert.That(jsonUtility.Minify && newtonsoft.Minify, Is.True);

            foreach (var itemCount in new[] { 250, 2500, 10000 })
            {
                yield return Measure(itemCount, verifyAfterSave: true, jsonUtility);
                yield return Measure(itemCount, verifyAfterSave: true, newtonsoft);
            }
        }
#endif

#if MESSAGE_PACK_ENABLED
        [UnityTest]
        [Explicit("Performance measurement for a target device.")]
        public IEnumerator MeasureMessagePack()
        {
            foreach (var itemCount in new[] { 250, 2500, 10000 })
                yield return Measure(itemCount, verifyAfterSave: true, new MessagePackSavenSerializer());
        }
#endif

        [UnityTest]
        [Explicit("Performance measurement for a target device.")]
        public IEnumerator CompareMainThreadAndWorkerDeserialization()
        {
            var serializers = new System.Collections.Generic.List<ISavenSerializer>
            {
                JsonUtility.FromJson<JsonSavenSerializer>("{\"_minify\":true}")
            };
#if NEWTONSOFT_JSON_ENABLED
            serializers.Add(new NewtonsoftJsonSavenSerializer());
#endif
#if MEMORY_PACK_ENABLED
            serializers.Add(new MemoryPackSavenSerializer());
#endif
#if MESSAGE_PACK_ENABLED
            serializers.Add(new MessagePackSavenSerializer());
#endif
            Assert.That(((JsonSavenSerializer)serializers[0]).Minify, Is.True);
            var previousFrameRate = Application.targetFrameRate;
            var previousVSync = QualitySettings.vSyncCount;
            Application.targetFrameRate = 30;
            QualitySettings.vSyncCount = 0;
            try
            {
                foreach (var itemCount in new[] { 250, 2500, 10000 })
                {
                    var expected = CreateProgress(itemCount);
                    foreach (var serializer in serializers)
                        yield return MeasureDeserialization(serializer, expected);
                }
            }
            finally
            {
                Application.targetFrameRate = previousFrameRate;
                QualitySettings.vSyncCount = previousVSync;
            }
        }

        static IEnumerator MeasureDeserialization(ISavenSerializer serializer, Progress expected)
        {
            var payload = serializer.Serialize(expected);
            var mainThreadId = Thread.CurrentThread.ManagedThreadId;
            var main = new LoadMeasurements(_samples);
            var worker = new LoadMeasurements(_samples);
            var dispatchTimes = new double[_samples];
            var pollAfterDecodeTimes = new double[_samples];
            var awaitAfterDecodeTimes = new double[_samples];
            var awaitTotalTimes = new double[_samples];
            for (var index = -_warmup; index < _samples; index++)
            {
                // Alternate which mode runs first within each pair.
                for (var phase = 0; phase < 2; phase++)
                {
                    var useWorker = (index + _warmup + phase) % 2 != 0;
                    yield return null;
                    yield return null;
                    var idleMs = Time.unscaledDeltaTime * 1000.0;
                    var started = Stopwatch.GetTimestamp();
                    (Progress Model, long Started, long Finished, int ThreadId) result = default;
                    Task<(Progress Model, long Started, long Finished, int ThreadId)> task = null;
                    if (useWorker)
                        task = Task.Run(() => Decode(serializer, payload));
                    else
                        result = Decode(serializer, payload);
                    var callMs = ElapsedMilliseconds(started);

                    var longestFrameMs = 0.0;
                    double observedMs;
                    if (useWorker)
                    {
                        var continuation = ObserveCompletionAsync(task);
                        while (!task.IsCompleted && ElapsedMilliseconds(started) < 10000)
                        {
                            yield return null;
                            longestFrameMs = Math.Max(longestFrameMs, Time.unscaledDeltaTime * 1000.0);
                        }

                        var polled = Stopwatch.GetTimestamp();
                        observedMs = ElapsedMilliseconds(started, polled);
                        Assert.That(task.IsCompletedSuccessfully, Is.True,
                            task.Exception?.ToString() ?? "Worker deserialization timed out.");
                        result = task.Result;
                        Assert.That(result.ThreadId, Is.Not.EqualTo(mainThreadId));

                        while (!continuation.IsCompleted && ElapsedMilliseconds(started) < 10000)
                            yield return null;

                        Assert.That(continuation.IsCompletedSuccessfully, Is.True,
                            continuation.Exception?.ToString() ?? "Main-thread continuation timed out.");
                        var (resumed, resumeThreadId) = continuation.Result;
                        Assert.That(resumeThreadId, Is.EqualTo(mainThreadId));
                        if (index >= 0)
                        {
                            dispatchTimes[index] = ElapsedMilliseconds(started, result.Started);
                            pollAfterDecodeTimes[index] = ElapsedMilliseconds(result.Finished, polled);
                            awaitAfterDecodeTimes[index] = ElapsedMilliseconds(result.Finished, resumed);
                            awaitTotalTimes[index] = ElapsedMilliseconds(started, resumed);
                        }
                    }
                    else
                    {
                        observedMs = callMs;
                        Assert.That(result.ThreadId, Is.EqualTo(mainThreadId));
                    }

                    // Capture the dispatch frame even if the worker was already done.
                    if (longestFrameMs == 0)
                    {
                        yield return null;
                        longestFrameMs = Time.unscaledDeltaTime * 1000.0;
                    }

                    AssertProgressEqual(result.Model, expected);
                    if (index >= 0)
                    {
                        var measurements = useWorker ? worker : main;
                        measurements.Decode[index] = ElapsedMilliseconds(result.Started, result.Finished);
                        measurements.Call[index] = callMs;
                        measurements.Observed[index] = observedMs;
                        measurements.IdleFrame[index] = idleMs;
                        measurements.LongestFrame[index] = longestFrameMs;
                    }
                }
            }

            var condition = $"device={SystemInfo.deviceModel} serializer={serializer.FormatId} " +
                $"items={expected.items.Length} payloadBytes={payload.Length} samples={_samples} warmup={_warmup}";
            LogLoadMeasurements(condition, "main", main);
            LogLoadMeasurements(condition, "worker", worker);
            Debug.Log($"SavenLoadWait {condition} dispatchMs={Summarize(dispatchTimes)} " +
                $"pollAfterDecodeMs={Summarize(pollAfterDecodeTimes)} " +
                $"awaitAfterDecodeMs={Summarize(awaitAfterDecodeTimes)} awaitTotalMs={Summarize(awaitTotalTimes)}");
        }

        static (Progress Model, long Started, long Finished, int ThreadId) Decode(ISavenSerializer serializer, byte[] payload)
        {
            var started = Stopwatch.GetTimestamp();
            var model = serializer.Deserialize<Progress>(payload);
            return (model, started, Stopwatch.GetTimestamp(), Thread.CurrentThread.ManagedThreadId);
        }

        static async Task<(long Timestamp, int ThreadId)> ObserveCompletionAsync(Task task)
        {
            await task;
            return (Stopwatch.GetTimestamp(), Thread.CurrentThread.ManagedThreadId);
        }

        static double ElapsedMilliseconds(long started) =>
            ElapsedMilliseconds(started, Stopwatch.GetTimestamp());

        static double ElapsedMilliseconds(long started, long finished) =>
            (finished - started) * 1000.0 / Stopwatch.Frequency;

        static void AssertProgressEqual(Progress actual, Progress expected)
        {
            Assert.That(actual, Is.Not.Null);
            Assert.That(actual.level, Is.EqualTo(expected.level));
            Assert.That(actual.coins, Is.EqualTo(expected.coins));
            Assert.That(actual.checkpoint, Is.EqualTo(expected.checkpoint));
            Assert.That(actual.items.Length, Is.EqualTo(expected.items.Length));
            for (var index = 0; index < expected.items.Length; index++)
            {
                var item = actual.items[index];
                var expectedItem = expected.items[index];
                if (item == null || item.id != expectedItem.id || item.quantity != expectedItem.quantity ||
                    item.upgrades != expectedItem.upgrades || item.equipped != expectedItem.equipped)
                    Assert.Fail($"Deserialized item differs at index {index}.");
            }
        }

        static void LogLoadMeasurements(string condition, string mode, LoadMeasurements measurements)
        {
            Debug.Log($"SavenLoadPerf {condition} mode={mode} decodeMs={Summarize(measurements.Decode)} " +
                $"callMs={Summarize(measurements.Call)} observedMs={Summarize(measurements.Observed)} " +
                $"idleFrameMs={Summarize(measurements.IdleFrame)} " +
                $"longestFrameMs={Summarize(measurements.LongestFrame)}");
        }

        sealed class LoadMeasurements
        {
            public readonly double[] Decode;
            public readonly double[] Call;
            public readonly double[] Observed;
            public readonly double[] IdleFrame;
            public readonly double[] LongestFrame;

            public LoadMeasurements(int count)
            {
                Decode = new double[count];
                Call = new double[count];
                Observed = new double[count];
                IdleFrame = new double[count];
                LongestFrame = new double[count];
            }
        }

        static IEnumerator Measure(int itemCount, bool verifyAfterSave, ISavenSerializer serializer = null)
        {
            var directory = Path.Combine(Application.temporaryCachePath, "SavenPerf-" + Guid.NewGuid().ToString("N"));
            var measuredSerializer = new MeasuredSerializer(serializer ?? new JsonSavenSerializer());
            var store = new SaveStore(directory, measuredSerializer, 1, "save.dat", null,
                editorJson: false, verifyAfterSave: verifyAfterSave);
            var model = CreateProgress(itemCount);

            var session = new SaveSession<Progress>(store, () => model, SavenAutoSaveInterval.ThirtySeconds);
            session.Initialize();
            bool? saveSucceeded = null;
            Exception saveError = null;
            session.SaveCompleted += succeeded => saveSucceeded = succeeded;
            session.SaveFailed += error => saveError = error;
            var serializationTimes = new double[_samples];
            var serializationAllocations = new double[_samples];
            var saveTimes = new double[_samples];
            var saveObservedTimes = new double[_samples];
            var idleFrames = new double[_samples];
            var saveFrames = new double[_samples];
            var verificationObservedTimes = new double[_samples];

            try
            {
                for (var index = -_warmup; index < _samples; index++)
                {
                    yield return null;
                    var idleFrameMilliseconds = Time.unscaledDeltaTime * 1000;
                    session.MarkDirty();
                    model.coins++;
                    saveSucceeded = null;
                    saveError = null;
                    var stopwatch = Stopwatch.StartNew();
                    session.TickAutoSave(30);
                    var saveMilliseconds = stopwatch.Elapsed.TotalMilliseconds;

                    yield return null;
                    var saveFrameMilliseconds = Time.unscaledDeltaTime * 1000;
                    while (!saveSucceeded.HasValue && stopwatch.Elapsed.TotalSeconds < 10)
                    {
                        yield return null;
                        saveFrameMilliseconds = Math.Max(saveFrameMilliseconds, Time.unscaledDeltaTime * 1000);
                    }

                    Assert.That(saveSucceeded, Is.True, saveError?.ToString());
                    var saveObservedMilliseconds = stopwatch.Elapsed.TotalMilliseconds;
                    var verification = session.LatestVerification;
                    if (verifyAfterSave)
                    {
                        Assert.That(verification, Is.Not.Null);
                        while (!verification.IsCompleted && stopwatch.Elapsed.TotalSeconds < 10)
                            yield return null;

                        Assert.That(verification.IsCompletedSuccessfully, Is.True, verification.Exception?.ToString());
                        Assert.That(verification.Result, Is.True);
                    }

                    if (index >= 0)
                    {
                        serializationTimes[index] = measuredSerializer.ElapsedMilliseconds;
                        serializationAllocations[index] = measuredSerializer.AllocatedBytes;
                        idleFrames[index] = idleFrameMilliseconds;
                        saveTimes[index] = saveMilliseconds;
                        saveObservedTimes[index] = saveObservedMilliseconds;
                        saveFrames[index] = saveFrameMilliseconds;
                        verificationObservedTimes[index] = stopwatch.Elapsed.TotalMilliseconds;
                    }
                }

                Assert.That(store.TryLoad<Progress>(out var loaded, out var recovered), Is.True);
                Assert.That(recovered, Is.False);
                Assert.That(loaded.coins, Is.EqualTo(model.coins));
                Assert.That(loaded.items.Length, Is.EqualTo(itemCount));
                Assert.That(loaded.items[itemCount - 1].id, Is.EqualTo(model.items[itemCount - 1].id));

                Debug.Log($"SavenPerf device={SystemInfo.deviceModel} serializer={measuredSerializer.FormatId} items={itemCount} " +
                    $"bytes={new FileInfo(store.FilePath).Length} verify={verifyAfterSave} samples={_samples} " +
                    $"serializeMs={Summarize(serializationTimes)} serializeAllocatedBytes={Summarize(serializationAllocations)} " +
                    $"callMs={Summarize(saveTimes)} saveObservedMs={Summarize(saveObservedTimes)} idleFrameMs={Summarize(idleFrames)} " +
                    $"saveFrameMs={Summarize(saveFrames)} " +
                    $"verificationObservedMs={(verifyAfterSave ? Summarize(verificationObservedTimes) : "n/a")}");
            }
            finally
            {
                store.Delete();
                if (Directory.Exists(directory))
                    Directory.Delete(directory);
            }
        }

        static Progress CreateProgress(int itemCount)
        {
            var model = new Progress
            {
                level = 26,
                coins = 91520,
                checkpoint = "forest/ruins",
                items = new Item[itemCount]
            };
            for (var index = 0; index < itemCount; index++)
            {
                model.items[index] = new Item
                {
                    id = $"equipment-{index:D5}",
                    quantity = index % 9 + 1,
                    upgrades = index % 5,
                    equipped = index % 53 == 0
                };
            }

            return model;
        }

        static string Summarize(double[] samples)
        {
            Array.Sort(samples);
            return string.Format(CultureInfo.InvariantCulture, "median:{0:F2},p95:{1:F2},max:{2:F2}",
                (samples[14] + samples[15]) / 2, samples[28], samples[29]);
        }

        sealed class MeasuredSerializer : ISavenSerializer
        {
            readonly ISavenSerializer _serializer;

            public MeasuredSerializer(ISavenSerializer serializer) => _serializer = serializer;
            public string FormatId => _serializer.FormatId;
            public double ElapsedMilliseconds { get; private set; }
            public long AllocatedBytes { get; private set; }

            public byte[] Serialize<T>(T value)
            {
                var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
                var start = Stopwatch.GetTimestamp();
                var payload = _serializer.Serialize(value);
                ElapsedMilliseconds = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                AllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
                return payload;
            }

            public T Deserialize<T>(byte[] data) => _serializer.Deserialize<T>(data);
        }

#if MEMORY_PACK_ENABLED
        [MemoryPack.MemoryPackable]
#endif
#if MESSAGE_PACK_ENABLED
        [MessagePack.MessagePackObject]
#endif
        [Serializable]
        public sealed partial class Progress
        {
#if MESSAGE_PACK_ENABLED
            [MessagePack.Key(0)]
#endif
            public int level;
#if MESSAGE_PACK_ENABLED
            [MessagePack.Key(1)]
#endif
            public int coins;
#if MESSAGE_PACK_ENABLED
            [MessagePack.Key(2)]
#endif
            public string checkpoint;
#if MESSAGE_PACK_ENABLED
            [MessagePack.Key(3)]
#endif
            public Item[] items;
        }

#if MEMORY_PACK_ENABLED
        [MemoryPack.MemoryPackable]
#endif
#if MESSAGE_PACK_ENABLED
        [MessagePack.MessagePackObject]
#endif
        [Serializable]
        public sealed partial class Item
        {
#if MESSAGE_PACK_ENABLED
            [MessagePack.Key(0)]
#endif
            public string id;
#if MESSAGE_PACK_ENABLED
            [MessagePack.Key(1)]
#endif
            public int quantity;
#if MESSAGE_PACK_ENABLED
            [MessagePack.Key(2)]
#endif
            public int upgrades;
#if MESSAGE_PACK_ENABLED
            [MessagePack.Key(3)]
#endif
            public bool equipped;
        }
    }
}
