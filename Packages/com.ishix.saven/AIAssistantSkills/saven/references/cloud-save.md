# Cloud save integration

Docs: https://saven.ishix-jp.com/cloud-save/

**Saven does not talk to any cloud.** The game downloads and uploads bytes with its own SDK. Saven compares them with the device save, produces bytes to upload, and restores received bytes.

## Rules

- Use `InitializeAsync()` so a failed local load can be restored from the cloud before the recovery dialog.
- **Sync before saving defaults on a new device.** Saving first creates a `Conflict`.
- Pass `null` to `GetCloudSyncStatus<T>` **only** when the cloud confirmed there is no data. On a network error, abort; don't treat it as "no data".
- Call `MarkCloudSynced<T>(binary)` **only after** the SDK confirms the upload, with the exact array you uploaded. Serialize uploads per type.
- The transfer binary is **plain text**, even with Encrypt Local Saves. Encrypt it yourself with a cloud key if needed.
- Both sides must use the same normal serializer and model type. Registered migrations are applied on restore.

## Typical sync

```csharp
var cloudBinary = await cloud.DownloadAsync(); // your SDK; throws on network failure
var status = SavenManager.GetCloudSyncStatus<PlayerProgress>(cloudBinary);

if (status is SavenCloudSyncStatus.CloudOnly or SavenCloudSyncStatus.CloudAhead)
{
    await SavenManager.RestoreFromCloudBinaryAsync<PlayerProgress>(cloudBinary);
}
else if ((status is SavenCloudSyncStatus.LocalOnly or SavenCloudSyncStatus.LocalAhead)
         && SavenManager.TryGetCloudSaveBinary<PlayerProgress>(out var binary))
{
    await cloud.UploadAsync(binary);
    if (!SavenManager.MarkCloudSynced<PlayerProgress>(binary))
        Debug.LogWarning("Could not record the sync");
}
```

## States

| `SavenCloudSyncStatus` | Action |
| --- | --- |
| `NoData` | Nothing on either side |
| `InSync` | Nothing to do |
| `LocalOnly` / `LocalAhead` | Upload |
| `CloudOnly` / `CloudAhead` | Restore |
| `Conflict` | Both changed, no sync point, or an interrupted restore. The game decides |
| `Reset` | Local was erased with `ResetAsync<T>`. Decide: upload new progress or restore explicitly |
| `RecoveryPending` | Local load failed. Comparison and upload stop; restoring is allowed |

The sync point is the pair (save count, UTC save time), stored in `.saven-cloud-sync/` in the save folder.

## Restore before the recovery dialog

```csharp
await SavenManager.InitializeAsync();

var cloudBinary = await cloud.DownloadAsync();
if (cloudBinary != null && SavenManager.GetCloudSyncStatus<PlayerProgress>(cloudBinary)
    == SavenCloudSyncStatus.RecoveryPending)
{
    await SavenManager.RestoreFromCloudBinaryAsync<PlayerProgress>(cloudBinary);
}

await SavenManager.RecoverPendingLoadsAsync(); // only unresolved types are shown
```

For a pending type, `TryGetCloudSaveBinary<T>` returns `false` and `MarkCloudSynced<T>` returns `false`.

## Conflicts

`SavenManager.ReadCloudSave<T>(binary)` returns `Model` (migrated), `SaveCount`, `SavedUtc` without changing anything on the device. Compare **game progress** (level, cleared stages); save counts and timestamps can favor the save with less progress and depend on device clocks. If unclear, let the player choose.

```csharp
if (status == SavenCloudSyncStatus.Conflict && cloudBinary != null
    && SavenManager.TryGetCloudSaveBinary<PlayerProgress>(out var localBinary))
{
    var local = SavenManager.ReadCloudSave<PlayerProgress>(localBinary);
    var downloaded = SavenManager.ReadCloudSave<PlayerProgress>(cloudBinary);

    if (local.Model.Level > downloaded.Model.Level)
    {
        await cloud.UploadAsync(localBinary);
        SavenManager.MarkCloudSynced<PlayerProgress>(localBinary);
    }
    else if (downloaded.Model.Level > local.Model.Level)
    {
        await SavenManager.RestoreFromCloudAsync(downloaded); // restores the binary as read
    }
}
```

## Uploading

`TryGetCloudSaveBinary<T>` returns the last **successful** save. To upload the save you just made, get it after `SaveAsync<T>` completes or inside a successful `SaveCompleted`.

## After restore

`Model` is replaced, `LoadStatus` becomes `RestoredFromCloud`, `Reloaded` fires, and the save count / UTC time are carried over as the sync point.

## Old-format cloud data

`SavenManager.TryGetCloudSaveMetadata(binary, out _, out _)` returns `false` for data without Saven's identifier. Check it before `GetCloudSyncStatus<T>` (which throws `InvalidDataException` on old data). To adopt old data, convert it to a model yourself and call `RestoreFromCloudAsync<T>(T model)`, then upload the new binary and mark it synced.
