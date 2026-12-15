---
title: "Deserialization Device Benchmarks"
---

We compared loading save data (deserialization) on the main thread and on a worker thread. The device is a Pixel 3a at 30 fps (one frame is about 33 ms). [Measurement code](https://github.com/IShix-g/Saven/blob/main/Assets/Tests/PlayMode/AutoSavePerformanceTests.cs)

What we compared here is converting the loaded bytes into a model. Startup time including reading the file and decryption was not measured. When implementing, also see [choosing between sync and async](../getting-started/#which-one-to-use).

[Comparison with 10,000 items](#comparison-with-10000-items) · [Full data](#full-data) · [Measurement conditions](#measurement-conditions) · [What wasn't measured](#not-measured)

## Results

- **MemoryPack is the fastest.** Even with 10,000 items, conversion took 18 ms, and frames didn't drop even when loading on the main thread.
- **JSON drops frames with large data.** Loading 10,000 items on the main thread made the longest frame 67 ms with JsonUtility and 150 ms with Newtonsoft.Json. Moved to a worker, both stayed at about 33 ms.
- **The worker method takes about one frame before it knows it has finished.** With small data such as 250 items, loading on the main thread finishes sooner.
- **Most of the wait is from the end of conversion until returning to the main thread.** Replacing coroutine polling with `await` didn't shorten it.

### Comparison with 10,000 items

| Format | Size | Conversion time | Longest frame (main) | Longest frame (worker) | Until complete (main) | Until complete (worker) |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| JsonUtility | 680 KB | 58 ms | 67 ms | 33 ms | 58 ms | 66 ms |
| Newtonsoft.Json | 680 KB | 147 ms | 150 ms | 33 ms | 147 ms | 167 ms |
| MemoryPack | 330 KB | 18 ms | 33 ms | 33 ms | 18 ms | 33 ms |
| MessagePack | 200 KB | 31 ms | 33 ms | 33 ms | 31 ms | 33 ms |

The longest frame is p95; everything else is the median. "Until complete" is the time from the start of loading until the main thread confirms completion.

## Reading the tables

- Times are in milliseconds. Each cell is **median / p95 / max**, where p95 is the 29th of 30 runs sorted in ascending order.
- **Conversion**: time taken by `Deserialize<T>()`. For JSON, this includes converting UTF-8 to a string.
- **Call**: until the main thread returns from the sync process or from `Task.Run`.
- **Completion observed**: from the start until the main thread confirms completion. For the worker method, this includes queuing and per-frame checks.
- **Normal frame**: frame time right before each run.
- **Longest frame during processing**: the longest frame from right after the call until completion is confirmed. It always includes at least the frame right after.

## Full data

### Main thread vs. worker

Run on 2026-12-03 from 23:13 to 23:14 JST. 24 conditions: 4 formats × 3 sizes × 2 methods.

| Format | Items | Payload (B) | Thread | Conversion | Call | Completion observed | Normal frame | Longest frame during processing |
| --- | ---: | ---: | --- | --- | --- | --- | --- | --- |
| JsonUtility | 250 | 17,059 | Main | 1.98 / 2.09 / 4.57 | 1.99 / 2.33 / 4.65 | 1.99 / 2.33 / 4.65 | 33.33 / 33.38 / 33.40 | 33.33 / 33.38 / 33.38 |
| JsonUtility | 250 | 17,059 | Worker | 2.13 / 8.93 / 15.22 | 0.16 / 0.24 / 0.29 | 33.41 / 34.36 / 34.79 | 33.34 / 33.42 / 33.44 | 33.33 / 33.40 / 33.40 |
| Newtonsoft.Json | 250 | 17,059 | Main | 7.25 / 18.58 / 19.04 | 7.26 / 18.60 / 19.06 | 7.26 / 18.60 / 19.06 | 33.33 / 33.34 / 33.34 | 33.33 / 33.34 / 33.34 |
| Newtonsoft.Json | 250 | 17,059 | Worker | 7.17 / 12.39 / 15.76 | 0.16 / 0.24 / 0.33 | 33.19 / 34.33 / 34.78 | 33.33 / 33.34 / 33.35 | 33.33 / 33.34 / 33.35 |
| MemoryPack | 250 | 8,283 | Main | 0.44 / 4.28 / 4.53 | 0.45 / 4.29 / 4.54 | 0.45 / 4.29 / 4.54 | 33.33 / 33.34 / 33.34 | 33.33 / 33.34 / 33.34 |
| MemoryPack | 250 | 8,283 | Worker | 0.42 / 0.52 / 0.52 | 0.17 / 0.26 / 0.29 | 33.29 / 34.49 / 34.51 | 33.33 / 33.34 / 33.34 | 33.33 / 33.34 / 33.34 |
| MessagePack | 250 | 5,023 | Main | 0.84 / 2.17 / 4.67 | 0.85 / 2.19 / 4.68 | 0.85 / 2.19 / 4.68 | 33.33 / 33.34 / 33.34 | 33.33 / 33.34 / 33.34 |
| MessagePack | 250 | 5,023 | Worker | 0.84 / 0.99 / 1.02 | 0.15 / 0.27 / 0.31 | 33.13 / 34.39 / 34.68 | 33.33 / 33.34 / 33.34 | 33.33 / 33.34 / 33.34 |
| JsonUtility | 2,500 | 170,016 | Main | 16.72 / 24.66 / 25.89 | 16.74 / 24.68 / 25.91 | 16.74 / 24.68 / 25.91 | 33.33 / 33.35 / 33.37 | 33.33 / 33.36 / 33.36 |
| JsonUtility | 2,500 | 170,016 | Worker | 17.95 / 45.35 / 67.13 | 0.17 / 0.20 / 0.28 | 33.20 / 66.73 / 99.61 | 33.34 / 33.36 / 33.38 | 33.33 / 33.34 / 33.35 |
| Newtonsoft.Json | 2,500 | 170,016 | Main | 52.42 / 67.85 / 73.34 | 52.43 / 67.86 / 73.35 | 52.43 / 67.86 / 73.35 | 33.33 / 33.33 / 33.34 | 50.00 / 66.65 / 66.68 |
| Newtonsoft.Json | 2,500 | 170,016 | Worker | 53.72 / 101.95 / 119.36 | 0.15 / 0.23 / 0.28 | 66.63 / 132.52 / 132.82 | 33.33 / 33.33 / 33.33 | 33.33 / 33.34 / 33.35 |
| MemoryPack | 2,500 | 82,533 | Main | 3.22 / 9.40 / 9.57 | 3.23 / 9.42 / 9.58 | 3.23 / 9.42 / 9.58 | 33.33 / 33.34 / 33.34 | 33.33 / 33.33 / 33.34 |
| MemoryPack | 2,500 | 82,533 | Worker | 3.35 / 13.41 / 20.28 | 0.16 / 0.27 / 0.28 | 33.14 / 33.79 / 33.96 | 33.33 / 33.33 / 33.34 | 33.33 / 33.34 / 33.34 |
| MessagePack | 2,500 | 50,023 | Main | 7.04 / 19.58 / 20.51 | 7.05 / 19.60 / 20.53 | 7.05 / 19.60 / 20.53 | 33.33 / 33.34 / 33.34 | 33.33 / 33.37 / 33.38 |
| MessagePack | 2,500 | 50,023 | Worker | 7.05 / 19.15 / 23.83 | 0.16 / 0.28 / 0.30 | 33.14 / 34.04 / 34.50 | 33.33 / 33.34 / 33.36 | 33.33 / 33.34 / 33.37 |
| JsonUtility | 10,000 | 679,875 | Main | 58.34 / 75.67 / 76.33 | 58.35 / 75.68 / 76.34 | 58.35 / 75.68 / 76.34 | 33.33 / 33.37 / 33.40 | 50.01 / 66.74 / 66.79 |
| JsonUtility | 10,000 | 679,875 | Worker | 60.35 / 79.88 / 82.17 | 0.17 / 0.28 / 0.40 | 65.82 / 100.48 / 100.52 | 33.33 / 33.39 / 33.40 | 33.35 / 33.47 / 33.57 |
| Newtonsoft.Json | 10,000 | 679,875 | Main | 146.66 / 159.34 / 163.16 | 146.67 / 159.36 / 163.18 | 146.67 / 159.36 / 163.18 | 33.33 / 33.36 / 33.38 | 141.67 / 150.18 / 166.66 |
| Newtonsoft.Json | 10,000 | 679,875 | Worker | 143.12 / 188.94 / 199.04 | 0.15 / 0.20 / 0.21 | 166.91 / 200.41 / 200.83 | 33.33 / 33.35 / 33.38 | 33.38 / 33.49 / 33.51 |
| MemoryPack | 10,000 | 330,033 | Main | 17.61 / 28.82 / 28.86 | 17.62 / 28.83 / 28.88 | 17.62 / 28.83 / 28.88 | 33.31 / 33.51 / 33.60 | 33.32 / 33.45 / 33.47 |
| MemoryPack | 10,000 | 330,033 | Worker | 17.23 / 27.45 / 32.93 | 0.17 / 0.25 / 0.32 | 33.11 / 34.30 / 66.37 | 33.32 / 33.40 / 33.43 | 33.34 / 33.37 / 33.41 |
| MessagePack | 10,000 | 200,023 | Main | 30.59 / 38.95 / 46.00 | 30.60 / 38.96 / 46.02 | 30.60 / 38.96 / 46.02 | 33.33 / 33.43 / 33.43 | 33.34 / 33.48 / 49.94 |
| MessagePack | 10,000 | 200,023 | Worker | 30.53 / 44.35 / 45.73 | 0.16 / 0.28 / 0.30 | 33.46 / 67.08 / 67.50 | 33.32 / 33.45 / 33.57 | 33.33 / 33.39 / 33.42 |

### Breakdown of the worker's wait

To find out where the worker method's time goes, we measured again under the same conditions on 2026-12-03. The time of each segment was recorded with `Stopwatch.GetTimestamp()`.

- **Queue to start**: from right before calling `Task.Run` until conversion starts on the worker.
- **End to polling**: from the end of conversion until the coroutine confirms completion.
- **End to await resume**: from the end of conversion until the continuation of `await` resumes on the main thread.
- **Whole await**: from right before calling `Task.Run` until the continuation of `await` resumes on the main thread.

Each column is aggregated separately, so adding the medians of the columns doesn't give the overall median.

| Format | Items | Call on main | Queue to start | Conversion on worker | End to polling | End to await resume | Whole await |
| --- | ---: | --- | --- | --- | --- | --- | --- |
| JsonUtility | 250 | 1.96 / 5.04 / 6.42 | 0.64 / 1.09 / 1.34 | 2.16 / 10.10 / 22.94 | 30.47 / 31.58 / 32.20 | 30.87 / 31.93 / 32.56 | 33.60 / 34.91 / 35.04 |
| Newtonsoft.Json | 250 | 7.95 / 21.15 / 21.22 | 0.59 / 1.31 / 1.48 | 7.81 / 16.57 / 20.00 | 24.90 / 25.83 / 26.39 | 25.18 / 26.41 / 26.76 | 33.64 / 34.80 / 34.94 |
| MemoryPack | 250 | 0.48 / 1.22 / 1.25 | 0.54 / 1.28 / 1.42 | 0.41 / 2.83 / 3.42 | 32.38 / 33.14 / 33.53 | 32.71 / 33.63 / 33.90 | 33.65 / 34.53 / 34.85 |
| MessagePack | 250 | 1.08 / 2.56 / 3.04 | 0.57 / 0.81 / 1.29 | 1.11 / 15.67 / 20.69 | 31.53 / 32.57 / 32.84 | 31.84 / 33.07 / 33.25 | 33.50 / 34.91 / 34.92 |
| JsonUtility | 2,500 | 17.18 / 34.27 / 36.76 | 0.53 / 1.30 / 1.33 | 17.62 / 39.03 / 42.09 | 14.83 / 27.63 / 30.96 | 15.23 / 28.01 / 31.36 | 33.31 / 67.21 / 67.55 |
| Newtonsoft.Json | 2,500 | 52.46 / 62.29 / 63.57 | 0.53 / 0.84 / 1.30 | 54.61 / 71.19 / 78.62 | 13.07 / 29.07 / 33.59 | 13.34 / 29.51 / 33.95 | 66.90 / 100.84 / 101.21 |
| MemoryPack | 2,500 | 3.22 / 10.73 / 12.11 | 0.56 / 0.87 / 1.02 | 3.13 / 8.65 / 9.08 | 29.29 / 30.51 / 30.62 | 29.58 / 31.00 / 34.44 | 33.84 / 34.68 / 37.82 |
| MessagePack | 2,500 | 8.54 / 20.64 / 24.40 | 0.53 / 1.25 / 1.41 | 8.47 / 13.77 / 16.85 | 24.18 / 25.12 / 25.98 | 24.51 / 25.49 / 26.34 | 33.48 / 34.55 / 35.38 |
| JsonUtility | 10,000 | 59.64 / 75.44 / 77.03 | 0.52 / 1.39 / 1.56 | 63.29 / 95.34 / 95.66 | 6.87 / 28.42 / 31.33 | 7.19 / 28.82 / 31.86 | 67.11 / 101.08 / 101.37 |
| Newtonsoft.Json | 10,000 | 148.46 / 160.25 / 161.30 | 0.52 / 0.79 / 0.98 | 151.93 / 190.04 / 204.66 | 20.06 / 31.31 / 32.03 | 20.34 / 31.65 / 32.35 | 166.85 / 201.08 / 233.21 |
| MemoryPack | 10,000 | 24.65 / 33.93 / 35.11 | 0.60 / 1.29 / 1.44 | 16.90 / 23.73 / 24.15 | 15.80 / 21.43 / 21.57 | 16.12 / 21.76 / 21.95 | 33.27 / 34.50 / 34.58 |
| MessagePack | 10,000 | 33.55 / 48.93 / 50.75 | 0.48 / 0.79 / 0.87 | 39.21 / 59.53 / 70.86 | 7.67 / 26.41 / 27.82 | 8.01 / 26.74 / 28.13 | 65.87 / 67.21 / 99.74 |

Example: for MemoryPack with 10,000 items, it took 0.60 ms until conversion started, but about 16 ms from the end of conversion until returning (15.80 ms for polling, 16.12 ms for `await`).

The call on the main thread differs between the first measurement (17.62 ms) and the remeasurement (24.65 ms). When comparing methods, use values from the same measurement.

## Measurement conditions

- **Device**: Google Pixel 3a, Android 12, ARM64. Unity 6000.3.29f1, IL2CPP Development Build. Target of 30 fps.
- **Data**: the same synthetic data as in [Auto-save device benchmarks](../autosave-performance/) (level, money, checkpoints, and 250, 2,500, and 10,000 items).
- **Formats**: JsonUtility and Newtonsoft.Json (`com.unity.nuget.newtonsoft-json` 3.2.2) minified. MemoryPack 1.22.0. MessagePack-CSharp 3.1.12 with a model with integer keys.
- **Runs**: 3 warm-up runs and 30 measured runs for each condition. Both methods used the same bytes, and the run order alternated.
- **Checks**: each run checked the executing thread and compared every field with the original data after restoring. The PlayMode test passed, and the Android thermal status was 0 before and after.
- **Out of scope**: file I/O, decryption, Saven's initialization callbacks, and applying to game state.

## Not measured

- A single measurement on one device. Frame times used `Time.unscaledDeltaTime`.
- 60 fps, loading in parallel with a real game, Saven's whole load, and memory allocations.
- Measurements using Saven's async load implementation itself. What the wait breakdown measured is a `Task` continuation returning to Unity's synchronization context.
