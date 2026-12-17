---
title: "Auto-Save Device Benchmarks"
---

We measured how long the game stops during auto-save, for each save method and format. The device is a Pixel 3a at 30 fps (one frame is about 33 ms), with encryption off. [Measurement code](https://github.com/IShix-g/Saven/blob/main/Assets/Tests/PlayMode/AutoSavePerformanceTests.cs)

The game pause is the time from calling auto-save until control returns to the game. The time including [verification after writing](../data-safety/#verification-after-saving) can be compared in the "Until verified" column of the tables.

[Comparison with 10,000 items](#comparison-with-10000-items) · [Full data](#full-data) · [Measurement conditions](#measurement-conditions) · [What wasn't measured](#not-measured)

## Results

- **Moving writes to a worker cut the game pause to about 40%.** Saving 1.42 MB (formatted JSON) with post-save verification went from 170 ms with sync saving to 68 ms. This is the current implementation.
- **What remains is conversion time on the game thread.** With MemoryPack (10 ms) or MessagePack (15 ms), frames during saving stayed at about 33 ms even with 10,000 items.
- **Moving serialization to the worker as well brought it down to 0.38 ms.** However, we didn't adopt it and went back to moving only writes to the worker. If the game references the model directly and changes values, values could change in the middle of serialization and the saved content could become inconsistent.
- **With minified JSON, Newtonsoft.Json took about 1.6–2.7 times as long as JsonUtility to convert.**
- Saving, post-save verification, and reloading succeeded under all conditions.

### Comparison with 10,000 items

Results with post-save verification. Each value is a median taken from separate runs (only the frame while saving shows median / p95).

| Method | Format | Size | Game pause | Frame while saving | Until verified |
| --- | --- | ---: | ---: | ---: | ---: |
| Sync save | JsonUtility (formatted) | 1.42 MB | 170 ms | 167 / 183 ms | 233 ms |
| Write on worker | JsonUtility (formatted) | 1.42 MB | 68 ms | 67 / 83 ms | 234 ms |
| Write on worker | JsonUtility (minified) | 680 KB | 56 ms | 50 / 83 ms | 151 ms |
| Write on worker | Newtonsoft.Json (minified) | 680 KB | 90 ms | 83 / 100 ms | 200 ms |
| Write on worker | MemoryPack | 330 KB | 10 ms | 33 / 33 ms | 101 ms |
| Write on worker | MessagePack | 200 KB | 15 ms | 33 / 33 ms | 100 ms |
| Serialization on worker too (experimental) | JsonUtility (formatted) | 1.42 MB | 0.38 ms | 33 / 33 ms | 234 ms |

The game pause is the time until the game thread returns from the auto-save call ("Sync save" and "Call time" in the tables below).

## Reading the tables

- Times are in milliseconds and sizes in bytes. Each cell is **median / p95 / max**, where p95 is the 29th of 30 runs sorted in ascending order.
- **Conversion**: serialization time on the game thread.
- **Sync save / Call time**: until the game thread returns from the auto-save call. For sync saving, this includes the whole save process.
- **Save completed observed / Verified observed**: from the start of auto-save until the test confirms completion. Completion is checked per frame, so this isn't the worker's processing time itself.
- **Normal frame**: frame time when not saving.
- **Frame while saving**: for sync saving, the frame right after. For the worker methods, the longest frame until the save is confirmed complete.

## Full data

### Sync save

Serialization and file writes run on the game thread. JsonUtility is formatted. Run on 2026-12-02 at 23:20 JST.

| Format | Items | Size (B) | Post-save verification | Sync save | Normal frame | Frame while saving | Verified observed |
| --- | --- | --- | --- | --- | --- | --- | --- |
| JsonUtility | 250 | 35,642 | Off | 9.26 / 14.25 / 16.45 | 33.33 / 33.34 / 33.34 | 33.33 / 33.34 / 33.34 | — |
| JsonUtility | 250 | 35,642 | On | 12.50 / 20.45 / 20.81 | 33.33 / 33.34 / 33.34 | 33.33 / 33.34 / 33.34 | 33.52 / 34.50 / 36.14 |
| JsonUtility | 2,500 | 355,099 | Off | 43.96 / 53.15 / 62.11 | 33.33 / 33.34 / 33.34 | 33.33 / 50.00 / 50.00 | — |
| JsonUtility | 2,500 | 355,099 | On | 59.52 / 68.49 / 73.98 | 33.33 / 33.33 / 33.33 | 50.00 / 66.67 / 66.67 | 83.07 / 100.84 / 117.54 |
| JsonUtility | 10,000 | 1,419,958 | Off | 117.50 / 129.84 / 133.43 | 33.33 / 33.33 / 33.33 | 116.66 / 133.33 / 133.33 | — |
| JsonUtility | 10,000 | 1,419,958 | On | 169.73 / 182.27 / 191.57 | 33.33 / 33.35 / 33.36 | 166.66 / 183.32 / 183.33 | 233.29 / 266.32 / 266.49 |

### Writes moved to a worker

Serialization runs on the game thread; file writing, flushing, and replacement run on a worker. JsonUtility is formatted. Run on 2026-12-02 at 23:26 JST.

| Format | Items | Size (B) | Post-save verification | Call time | Save completed observed | Normal frame | Frame while saving | Verified observed |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| JsonUtility | 250 | 35,642 | Off | 2.33 / 7.43 / 9.26 | 66.78 / 68.11 / 100.13 | 33.33 / 33.39 / 33.41 | 33.36 / 33.39 / 33.39 | — |
| JsonUtility | 250 | 35,642 | On | 2.31 / 7.58 / 8.01 | 66.59 / 67.05 / 100.69 | 33.33 / 33.38 / 33.38 | 33.35 / 33.39 / 33.48 | 66.75 / 67.17 / 100.80 |
| JsonUtility | 2,500 | 355,099 | Off | 25.94 / 37.59 / 39.81 | 100.20 / 133.63 / 133.91 | 33.34 / 33.38 / 33.39 | 33.35 / 33.45 / 33.46 | — |
| JsonUtility | 2,500 | 355,099 | On | 26.55 / 39.85 / 40.59 | 132.75 / 133.79 / 134.47 | 33.34 / 33.35 / 33.36 | 33.34 / 33.40 / 33.52 | 132.87 / 133.92 / 134.71 |
| JsonUtility | 10,000 | 1,419,958 | Off | 70.74 / 78.46 / 83.06 | 167.62 / 200.50 / 200.58 | 33.34 / 33.35 / 33.35 | 66.68 / 66.68 / 83.35 | — |
| JsonUtility | 10,000 | 1,419,958 | On | 67.91 / 86.28 / 89.54 | 232.87 / 269.04 / 315.64 | 33.34 / 33.35 / 33.35 | 66.68 / 83.35 / 83.35 | 233.72 / 269.32 / 315.74 |

### Serialization moved to a worker too (experimental)

The save data is copied on the game thread, and serialization and writes run on a worker. JsonUtility is formatted. Run on 2026-12-02 at 23:35 JST.

The call time includes the time to copy. The copy creates a new save object and also duplicates the item array. The other methods don't copy and serialize the original data on the game thread.

| Format | Items | Size (B) | Post-save verification | Call time | Save completed observed | Normal frame | Frame while saving | Verified observed |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| JsonUtility | 250 | 35,642 | Off | 0.26 / 0.44 / 4.61 | 66.59 / 67.19 / 67.20 | 33.34 / 33.35 / 33.36 | 33.34 / 33.36 / 33.36 | — |
| JsonUtility | 250 | 35,642 | On | 0.24 / 0.38 / 0.47 | 66.59 / 67.35 / 67.46 | 33.34 / 33.35 / 33.35 | 33.34 / 33.35 / 33.36 | 66.74 / 67.43 / 67.60 |
| JsonUtility | 2,500 | 355,099 | Off | 0.28 / 0.42 / 0.43 | 100.10 / 133.43 / 133.45 | 33.34 / 33.35 / 33.35 | 33.35 / 33.35 / 33.36 | — |
| JsonUtility | 2,500 | 355,099 | On | 0.26 / 0.48 / 0.73 | 100.29 / 133.44 / 133.61 | 33.34 / 33.35 / 33.37 | 33.35 / 33.37 / 33.37 | 100.43 / 133.76 / 133.80 |
| JsonUtility | 10,000 | 1,419,958 | Off | 0.38 / 3.98 / 5.01 | 167.06 / 200.93 / 233.29 | 33.34 / 33.35 / 33.36 | 33.35 / 33.38 / 33.38 | — |
| JsonUtility | 10,000 | 1,419,958 | On | 0.38 / 0.60 / 4.98 | 200.94 / 266.96 / 299.62 | 33.34 / 33.39 / 33.40 | 33.37 / 33.45 / 33.46 | 233.79 / 299.69 / 299.75 |

### JsonUtility and MemoryPack

Both convert on the game thread and write on a worker. JsonUtility is formatted. Run on 2026-12-03 at 00:01 JST.

| Format | Items | Size (B) | Post-save verification | Conversion | Call time | Save completed observed | Normal frame | Frame while saving | Verified observed |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| JsonUtility | 250 | 35,642 | On | 2.04 / 6.49 / 6.83 | 2.28 / 6.87 / 7.12 | 66.92 / 67.90 / 100.12 | 33.36 / 33.38 / 33.39 | 33.37 / 33.41 / 33.42 | 67.08 / 68.11 / 100.33 |
| MemoryPack | 250 | 8,342 | On | 0.34 / 0.52 / 0.72 | 0.56 / 0.85 / 1.01 | 66.81 / 67.58 / 67.68 | 33.35 / 33.40 / 33.42 | 33.37 / 33.41 / 33.42 | 66.93 / 67.77 / 67.79 |
| JsonUtility | 2,500 | 355,099 | On | 24.39 / 31.98 / 35.46 | 26.27 / 35.74 / 44.21 | 116.84 / 135.33 / 150.64 | 33.35 / 33.41 / 33.41 | 33.40 / 33.46 / 50.06 | 133.08 / 135.54 / 150.78 |
| MemoryPack | 2,500 | 82,592 | On | 2.39 / 6.60 / 8.74 | 2.66 / 7.07 / 9.11 | 66.75 / 67.61 / 99.33 | 33.35 / 33.40 / 33.42 | 33.37 / 33.42 / 33.44 | 66.87 / 67.80 / 99.45 |
| JsonUtility | 10,000 | 1,419,958 | On | 67.85 / 92.33 / 96.76 | 68.05 / 92.59 / 97.01 | 224.92 / 249.26 / 249.59 | 33.35 / 33.40 / 33.44 | 66.72 / 83.38 / 100.07 | 233.54 / 266.98 / 267.15 |
| MemoryPack | 10,000 | 330,092 | On | 9.22 / 24.98 / 25.40 | 9.57 / 25.35 / 25.79 | 100.53 / 133.98 / 134.20 | 33.35 / 33.39 / 33.40 | 33.37 / 33.42 / 33.43 | 100.65 / 134.19 / 134.32 |

### JsonUtility and Newtonsoft.Json

Both convert on the game thread and write on a worker. Both are minified. Run on 2026-12-03 at 00:07 JST.

| Format | Items | Size (B) | Post-save verification | Conversion | Call time | Save completed observed | Normal frame | Frame while saving | Verified observed |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| JsonUtility | 250 | 17,112 | On | 1.39 / 3.76 / 5.77 | 1.65 / 5.52 / 6.03 | 66.74 / 67.33 / 67.49 | 33.36 / 33.38 / 33.39 | 33.36 / 33.39 / 33.40 | 66.87 / 67.44 / 67.68 |
| Newtonsoft.Json | 250 | 17,123 | On | 3.80 / 11.62 / 13.77 | 4.04 / 11.91 / 13.95 | 66.66 / 67.55 / 67.59 | 33.36 / 33.37 / 33.37 | 33.36 / 33.37 / 33.37 | 66.77 / 67.68 / 67.70 |
| JsonUtility | 2,500 | 170,069 | On | 15.21 / 29.14 / 29.43 | 15.63 / 29.50 / 29.90 | 100.12 / 101.17 / 133.15 | 33.36 / 33.36 / 33.36 | 33.36 / 33.37 / 33.37 | 100.25 / 101.30 / 133.25 |
| Newtonsoft.Json | 2,500 | 170,080 | On | 33.12 / 55.00 / 60.61 | 34.25 / 57.76 / 60.88 | 124.45 / 134.23 / 166.61 | 33.36 / 33.37 / 33.38 | 33.36 / 50.04 / 66.72 | 124.58 / 134.37 / 166.73 |
| JsonUtility | 10,000 | 679,928 | On | 55.59 / 80.48 / 84.51 | 55.79 / 80.74 / 84.75 | 150.64 / 233.47 / 233.68 | 33.36 / 33.37 / 33.37 | 50.04 / 83.39 / 83.40 | 150.85 / 233.58 / 233.79 |
| Newtonsoft.Json | 10,000 | 679,939 | On | 89.56 / 106.09 / 121.44 | 89.79 / 106.35 / 121.68 | 191.93 / 250.28 / 250.53 | 33.36 / 33.36 / 33.36 | 83.39 / 100.07 / 116.75 | 200.34 / 250.40 / 250.65 |

### MessagePack-CSharp 3.1.12

Converts on the game thread and writes on a worker. Uses a model with integer keys and generated formatters. The size is the whole save file including Saven's header. Run on 2026-12-03 (`AutoSavePerformanceTests.MeasureMessagePack`).

| Items | Size (B) | Conversion | Call time | Save completed observed | Normal frame | Frame while saving | Verified observed |
| ---: | ---: | --- | --- | --- | --- | --- | --- |
| 250 | 5,083 | 1.36 / 1.71 / 1.74 | 1.71 / 2.04 / 2.70 | 66.70 / 67.59 / 67.81 | 33.32 / 33.36 / 33.36 | 33.32 / 33.36 / 33.37 | 66.81 / 67.70 / 67.92 |
| 2,500 | 50,083 | 3.87 / 6.52 / 13.28 | 4.13 / 7.47 / 13.72 | 66.53 / 67.15 / 67.21 | 33.31 / 33.35 / 33.36 | 33.32 / 33.35 / 33.35 | 66.64 / 67.27 / 67.34 |
| 10,000 | 200,083 | 15.15 / 36.13 / 36.84 | 15.43 / 36.53 / 37.17 | 100.30 / 133.28 / 133.52 | 33.32 / 33.36 / 33.37 | 33.33 / 33.42 / 33.47 | 100.41 / 133.40 / 133.63 |

For each condition, the last save was reloaded from the primary file, and we confirmed that the latest money, item count, and last item ID matched.

## Measurement conditions

- **Device**: Google Pixel 3a, Android 12, ARM64. Unity 6000.3.29f1, IL2CPP Development Build. About 30 fps.
- **Data**: synthetic data with level, money, checkpoints, and items (250, 2,500, and 10,000). Encryption off.
- **Runs**: 3 warm-up runs and 30 measured runs for each condition.
- **Checks**: all 5 PlayMode test runs on the device passed, confirming saving and reloading of the latest data.

## Not measured

- 60 fps, or overlapping with a real game's rendering and asset loading.
- Memory allocations. On the IL2CPP device, every allocation measurement API returned 0 bytes, so they couldn't be compared.
