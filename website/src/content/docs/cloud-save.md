---
title: "Cloud Save Integration"
---

Saven can compare saves on the device and in the cloud, create data to send, and restore received data.

See [Save Protection Levels and Recovery](../save-protection/) for what cloud storage adds to local recovery.

:::caution
Saven itself does not send or receive data to or from the cloud. Implement downloads, uploads, and retries after network failures with your cloud SDK or similar.
:::

[List of sync states](#reading-the-sync-state) · [When to upload](#uploading) · [Handling resets](#sync-points-and-resets) · [Migrating from the old format](#migrating-from-old-format-cloud-data)

**Do the first sync before saving initial values.** If a new device saves initial values first, both the device and the cloud have data and there is no sync point, so the result may be `Conflict`.

## Checking the sync state and restoring

After [registration and initialization at startup](../getting-started/), do the following on Unity's main thread. To try it with the [Quick start](../#quick-start), replace the level change and save after initialization with the following.

To try cloud recovery first, also change the Quick start initialization to `await SavenManager.InitializeAsync();`.

When synchronous `Initialize()` automatically starts over, Saven invalidates the previous sync point. For example, if the cloud still has level 100 and the device starts again at level 1, the result is **`Conflict`**. The example below skips the upload so you can [choose which save to keep](#resolving-conflicts). The conflict persists across restarts until you restore the cloud binary or confirm a new upload.

If an earlier upload finishes after an automatic start-over, `MarkCloudSynced<T>()` returns `false`. To keep the local save, export it again after the start-over, upload it, and confirm the original array with the same service instance.

`cloud` is an object you prepare to call your cloud SDK. `DownloadAsync()` returns `Task<byte[]>`, `UploadAsync(byte[] data)` returns `Task`, and both are expected to throw an exception if the communication fails.

1. Pass the data fetched from the cloud to `GetCloudSyncStatus<T>`. Pass `null` **only when you have confirmed there is no data**. On a network error, abort the sync.
2. If only the cloud has progressed, restore; if only the device has progressed, send the last saved content.
3. **Only after your cloud SDK confirms the upload succeeded**, pass the array used for sending to `MarkCloudSynced<T>` to record a sync point on the device.

**The transfer data is plain text.** This is true even if **Encrypt Local Saves** is enabled on the device. [Encryption during transfer](#encryption)

```csharp
var cloudBinary = await cloud.DownloadAsync(); // Fetch the save data with your cloud SDK
var status = SavenManager.GetCloudSyncStatus<PlayerProgress>(cloudBinary);

if (status is SavenCloudSyncStatus.CloudOnly or SavenCloudSyncStatus.CloudAhead)
{
    await SavenManager.RestoreFromCloudBinaryAsync<PlayerProgress>(cloudBinary);
}
else if ((status is SavenCloudSyncStatus.LocalOnly or SavenCloudSyncStatus.LocalAhead)
         && SavenManager.TryGetCloudSaveBinary<PlayerProgress>(out var binary))
{
    await cloud.UploadAsync(binary); // Send the save data with your cloud SDK
    // Once your cloud SDK confirms the upload succeeded, mark it as synced
    if (!SavenManager.MarkCloudSynced<PlayerProgress>(binary))
        Debug.LogWarning("Could not record the sync");
}
```

If this example returns `RecoveryPending`, see [restoring saves that failed to load](#restoring-saves-that-failed-to-load). If it returns `Conflict`, see [resolving conflicts](#resolving-conflicts). If it returns `Reset`, see [handling resets](#sync-points-and-resets). If you also handle the old format, [check the format](#migrating-from-old-format-cloud-data) before determining the state.

## Restoring saves that failed to load

**Use `InitializeAsync()` to try cloud recovery first.** Synchronous `Initialize()` starts over automatically.

After initialization, you can try a cloud restore before calling the standard recovery dialog. For a type that failed to load, `GetCloudSyncStatus<T>()` returns `RecoveryPending` even if the local header can be read. `TryGetCloudSaveBinary<T>()` returns `false` and `null`, and `MarkCloudSynced<T>()` returns `false` and keeps the sync point. Other types can sync as usual.

If there is a save in the cloud, you can check its contents with `ReadCloudSave<T>()` even for a type waiting for recovery, and adopt it with the existing restore APIs. When restoring from the binary succeeds, the save count and UTC save time are carried over, and the pending recovery for that type is cleared. If the restore fails, the protection continues.

```csharp
await SavenManager.InitializeAsync();

var cloudBinary = await cloud.DownloadAsync(); // null if confirmed to have no data; throws on network failure
if (cloudBinary != null && SavenManager.GetCloudSyncStatus<PlayerProgress>(cloudBinary)
    == SavenCloudSyncStatus.RecoveryPending)
{
    await SavenManager.RestoreFromCloudBinaryAsync<PlayerProgress>(cloudBinary);
}

await SavenManager.RecoverPendingLoadsAsync(); // Set up a Dialog Presenter beforehand
```

When handling multiple types, try restoring each one before calling the dialog. `RecoverPendingLoadsAsync()` shows only the unresolved types. On a network or restore error, your game chooses whether to retry or proceed to the standard recovery. Distinguish a network failure from the cloud having no data, and start a new game only on the player's explicit choice. [Standard dialog settings](../dialogs/#enabling-dialogs)

## Checking sync with test data

1. With a test account that has no data in the cloud, save progress only on device A. Check that the sync returns `LocalOnly`, and that sending and recording the sync point succeed.
2. Initialize on a new device B, and sync with the same account before saving locally. After restoring with `CloudOnly`, get `SavenManager.Get<PlayerProgress>().Level` and check that it matches device A.
3. Without saving anything more on either device, check again with the same binary. `InSync` means the sync points match.

## Reading the sync state

The save at the moment the device and the cloud last matched is called the "sync point". `GetCloudSyncStatus<T>()` checks whether the **pair of save count and save time** on the device and in the cloud each matches the sync point.

```mermaid
flowchart LR
    start["GetCloudSyncStatus()"] --> pending{"Is the local save<br/>waiting for recovery?"}
    pending -->|Yes| recovery["RecoveryPending<br/>Try restoring<br/>from the cloud"]
    pending -->|No| reset{"Erased with<br/>ResetAsync?"}
    reset -->|Yes| resetState["Reset<br/>Decide whether to send<br/>new progress or restore<br/>from the cloud"]
    reset -->|No| exists{"Where are saves?"}
    exists -->|Neither| noData["NoData"]
    exists -->|Cloud only| cloudOnly["CloudOnly<br/>Restore"]
    exists -->|Local only| localOnly["LocalOnly<br/>Upload"]
    exists -->|Both| changed{"What changed since<br/>the sync point?"}
    changed -->|Neither| inSync["InSync"]
    changed -->|Local only| localAhead["LocalAhead<br/>Upload"]
    changed -->|Cloud only| cloudAhead["CloudAhead<br/>Restore"]
    changed -->|Both, or no sync point| conflict["Conflict<br/>Decide which save to use"]
```

It is also `Conflict` when an interrupted restore makes it impossible to confirm a match (omitted from the diagram).

| State | Meaning and action |
| --- | --- |
| `NoData` | Neither side has a save. |
| `InSync` | Both match the sync point. |
| `LocalAhead` / `LocalOnly` | Only the local save changed since the sync point, or the cloud has no data. Upload. |
| `CloudAhead` / `CloudOnly` | Only the cloud save changed since the sync point, or there is no local data. Restore. |
| `Conflict` | Both changed since the sync point, both have saves but there is no sync point, or an interrupted restore makes it impossible to confirm a match. Your app decides which save to use. [Resolving conflicts](#resolving-conflicts) |
| `Reset` | The local save was intentionally erased. Decide whether to send new progress or explicitly restore from the cloud. |
| `RecoveryPending` | Loading the local save failed and it is waiting for recovery. Sync comparison and sending stop; you can check available cloud saves and restore. |

## Resolving conflicts

Even starting from the same save, a device that kept auto-saving at level 5 may have more saves and a newer save time than a device that saved once at level 6. If progress matters most, compare values such as the level directly.

### Choosing the value to compare

`ReadCloudSave<T>` verifies the binary and returns `Model` with schema migrations applied, the save count `SaveCount`, and the UTC save time `SavedUtc`. While reading, it doesn't change the device's model, save file, or sync point.

| Save to keep | How to compare and notes |
| --- | --- |
| The one further along in the game | Compare values in `Model` that increase with progress, such as the level or the number of cleared stages. |
| The one with more saves | `local.SaveCount > downloaded.SaveCount` tells you the device has more. For example, in a game that saves once only when a stage is first cleared, the count can serve as a measure of progress. |
| The one saved last | `local.SavedUtc > downloaded.SavedUtc` tells you the device's recorded time is newer. Save times use each device's clock, so if a clock is off, the order can differ from the actual save order. |

### Example: adopting the higher level

Add the following branch to the example in [Checking the sync state and restoring](#checking-the-sync-state-and-restoring). `local` is the data last saved on the device, and `downloaded` is the data fetched from the cloud. It compares `Model.Level` on both, and overwrites neither if the levels are equal.

```csharp
if (status == SavenCloudSyncStatus.Conflict && cloudBinary != null
    && SavenManager.TryGetCloudSaveBinary<PlayerProgress>(out var localBinary))
{
    var local = SavenManager.ReadCloudSave<PlayerProgress>(localBinary);
    var downloaded = SavenManager.ReadCloudSave<PlayerProgress>(cloudBinary);

    if (local.Model.Level > downloaded.Model.Level)
    {
        // The device is further along, so update the cloud
        await cloud.UploadAsync(localBinary);
        // Once the upload succeeds, mark it as synced
        if (!SavenManager.MarkCloudSynced<PlayerProgress>(localBinary))
            Debug.LogWarning("Could not record the sync");
    }
    else if (downloaded.Model.Level > local.Model.Level)
    {
        // The cloud is further along, so restore it to the device
        await SavenManager.RestoreFromCloudAsync(downloaded);
    }
}
```

When you pass the read result to `RestoreFromCloudAsync`, it restores from the binary as it was when read, even if you edited the `Model` used for comparison.

To choose by save count or save time, replace `Model.Level` on both sides of the comparisons in the `if` and `else if` above with `SaveCount` or `SavedUtc`. When the values are equal or hard to decide automatically, show both saves' progress and save times to the player. If they choose the device, upload; if they choose the cloud, restore to the device.

## Choosing saves by your own criteria

When both the device and the cloud have saves, you can also always choose by level. In the example in [Checking the sync state and restoring](#checking-the-sync-state-and-restoring), limit automatic restores and sends to `CloudOnly` and `LocalOnly`. Then replace `status == SavenCloudSyncStatus.Conflict` in the example above with the following condition.

```csharp
(status is SavenCloudSyncStatus.InSync or SavenCloudSyncStatus.LocalAhead
    or SavenCloudSyncStatus.CloudAhead or SavenCloudSyncStatus.Conflict)
```

## Models and files after restoring

- The transfer format is the same regardless of local encryption or JSON saves in the Editor. The payload uses the normal **Serializer** in Saven Settings. If you specify a different serializer in the Editor, the model must support both formats. Use the same normal serializer and model type on the sending and receiving sides.
- Determining the state and restoring report a different type or format, an unsupported schema, or corrupted data as exceptions. Restoring applies registered schema migrations. [Schema migration](../schema-migration/)
- When writing succeeds, the binary's save count and UTC save time are carried over and recorded as the sync point. `SaveState<T>.Model` is replaced, `LoadStatus` becomes `RestoredFromCloud`, and `Reloaded` is called.
- If writing failed and a save is pending, retry the save before restoring. If the save is waiting for load recovery, the original file is moved to `CorruptSaves/` before the restore is applied. While recovery is running, wait for it to complete before restoring.

## Uploading

`TryGetCloudSaveBinary<T>` returns the binary of the last successful save for each type. If there is no save yet, or the type is waiting for recovery, it returns `false` and `null`. To send the save you just made, get the binary inside a successful `SaveCompleted` notification or after `SaveAsync<T>` completes.

Once your cloud SDK confirms the upload succeeded, pass the original array you got to `MarkCloudSynced<T>` without modifying it. Even if the local save is saved during sending, the sync point records the identifier from the moment it was sent. Serialize uploads of the same type so that sending and confirmation complete in order.

## Sync points and resets

For example, if device A and device B start from the same save, the state seen from device A changes as follows.

- Progressing and saving only on A gives `LocalAhead`.
- Progressing and uploading only on B gives `CloudAhead`.
- Saving on A while B also progresses separately and uploads gives `Conflict`.

A sync point is identified by the pair of save count and UTC save time. The record is kept in `.saven-cloud-sync/` in the local save location. Saven's backups, [Save File Viewer](../save-file-viewer/), and snapshots deal with the save itself. Sending and receiving with your SDK, timing, resending, and decisions on conflicts and resets are implemented in your app.

The mark left by `ResetAsync<T>` remains even after the app is reopened. For uploads of a type that has been reset, send and confirm using the original array obtained within the same service run. If an app restart happened in between, get the binary again and send it. If the upload completed before the reset, or the original array can't be confirmed, `MarkCloudSynced<T>` returns `false`. The type returns from `Reset` to normal sync determination when a new upload is confirmed, or when an explicit binary restore succeeds.

If the sync record is in a supported format but its contents are corrupted, you can erase the local save with an explicit `ResetAsync<T>` and recreate the sync record. If a record's format or version can't be confirmed, its version is unsupported, or it can't be read or written, an error occurs before the local save is erased.

## Migrating from old-format cloud data

When `TryGetCloudSaveMetadata` receives data without Saven's cloud binary identifier, it returns `false` without throwing. Corrupted data with Saven's identifier, or an unsupported version, throws an exception.

The old format has no save count or save time, so decide whether to adopt the old data. If you adopt it, convert it to a model with the original serializer or similar, and pass it to `RestoreFromCloudAsync<T>(T model)`. For example, if your previous system sent the model as JSON, you can read it as follows.

Insert the following branch right after `DownloadAsync()` and before `GetCloudSyncStatus<T>()`. If you pass old data to `GetCloudSyncStatus<T>()` or `ReadCloudSave<T>()` without this check, it throws `InvalidDataException`. Set `useLegacySave` to `true` when your app has checked the old data's format and contents and decided to adopt it. A missing identifier alone doesn't tell you whether it is old-format JSON.

```csharp
if (cloudBinary != null && !SavenManager.TryGetCloudSaveMetadata(cloudBinary, out _, out _))
{
    if (!useLegacySave) // When not adopting the old data
        return;
    // Convert the old-format JSON into the model
    var model = JsonUtility.FromJson<PlayerProgress>(System.Text.Encoding.UTF8.GetString(cloudBinary));
    await SavenManager.RestoreFromCloudAsync(model);
    if (SavenManager.TryGetCloudSaveBinary<PlayerProgress>(out var converted))
    {
        await cloud.UploadAsync(converted); // Send the save data with your cloud SDK
        // Once your cloud SDK confirms the upload succeeded, mark it as synced
        if (!SavenManager.MarkCloudSynced<PlayerProgress>(converted))
            Debug.LogWarning("Could not record the sync");
    }
    return;
}
```

The import is treated as a new save, and the local save count advances. Once you send the converted binary to the cloud and record the sync point on success, you can use normal sync state determination and restoring from then on.

## Encryption

The binary Saven returns for the cloud is not encrypted. Local files encrypted with a device key may not be readable on another device.

To encrypt data in the cloud as well, encrypt it in your app before sending, and authenticate and decrypt it after receiving before passing it to Saven. How you call Saven doesn't change. Make the key available on each device of the same account, and manage it separately from the key for local saves. [Protector implementation example](../encryption/#example-implementation-with-aes-cbc-and-hmac-sha256)
