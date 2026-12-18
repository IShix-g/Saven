---
title: "Save Protection Levels and Recovery"
description: "Compare Saven's three startup setups (sync, async + recovery, and cloud) by what progress they can recover and whether players can keep saving afterward."
---

In every setup, Saven makes backups automatically and tries to recover saves at startup. The setups differ only in what happens when a save still cannot be loaded.

## Three startup examples

After [registering your models](../getting-started/), initialize Saven at startup with one of the following setups. ② and ③ are asynchronous, so wait until recovery finishes before starting gameplay. Call ② and ③ on the Unity main thread.

### ① Sync

```csharp
SavenManager.Initialize();
```

Best for games that want a simple setup and need play and saving to continue even when a load fails.

If automatic recovery fails, Saven starts over with defaults **without asking the player**. It keeps the original save files instead of deleting them and tries to save the defaults. To see what happens if that save fails, see [Synchronous startup](#synchronous-startup).

### ② Async + recovery

```csharp
await SavenManager.InitializeAsync();
await SavenManager.RecoverPendingLoadsAsync();
```

Best for games that want players to decide what to do when a save cannot be loaded.

If any save could not be recovered automatically (a "pending load"), the [standard dialog](../dialogs/) appears. The player can choose **Load again** or **Start over**.

### ③ Async + recovery + cloud

```csharp
await SavenManager.InitializeAsync();
await RestoreFromCloudIfNeededAsync(); // Implement this in your game.
await SavenManager.RecoverPendingLoadsAsync();
```

Best for games that also need to cover lost devices and device changes.

Saven tries a cloud restore first. If any pending loads remain, it shows the same dialog as ②.

`RestoreFromCloudIfNeededAsync()` is an example method that your game implements. For authentication, uploading and downloading saves, and deciding which save to restore, see [cloud integration](../cloud-save/).

## Compare protection levels

| Feature | ① Sync | ② Async + recovery | ③ Async + recovery + cloud |
| --- | --- | --- | --- |
| Ease of setup | ★★★ | ★★☆ | ★☆☆ |
| Recovery methods | Automatic local recovery only | Automatic recovery + load again | Automatic recovery + load again + cloud restore |
| Dialog when a load fails | None | Yes | Shown if the cloud restore does not resolve it |
| Cloud integration required | No | No | Yes |
| Example use | Casual games | Progression-based games | Long-running games or games with purchases |

## Which progress can be recovered?

The symbols in the table mean:

- 🟢 **Automatic**: Saven recovers the save automatically at startup.
- 🟡 **Conditional**: The progress can be recovered by loading again or restoring from the cloud.
- 🔴 **Unavailable**: The usual startup flow for that setup cannot bring back the old progress.

To see whether the player can keep playing and saving when progress cannot be recovered, see [When can the player keep playing and saving?](#when-can-the-player-keep-playing-and-saving)

| What happened | ① Sync | ② Async + recovery | ③ Async + recovery + cloud |
| --- | --- | --- | --- |
| The main save file is damaged, but a valid backup exists | 🟢 | 🟢 | 🟢 |
| The main save file is missing, but a valid backup exists | 🟢 | 🟢 | 🟢 |
| A save was interrupted and only a valid temporary file remains | 🟢 | 🟢 | 🟢 |
| The file is still locked after startup retries | 🔴¹ | 🟡 Load again | 🟡 Load again or cloud restore |
| All local saves are damaged | 🔴 | 🔴 | 🟡 Cloud restore |
| All local saves are deleted | 🔴 | 🔴 | 🟡 Cloud restore |
| Reinstalling the app removed its data | 🔴 | 🔴 | 🟡 Cloud restore |
| The device broke or was lost | 🔴 | 🔴 | 🟡 Cloud restore |
| The new device has no save | 🔴 | 🔴 | 🟡 Cloud restore |
| No usable save exists on the device or in the cloud | 🔴 | 🔴 | 🔴 |

¹ This applies when sync startup starts over with defaults and saves them in `Recovery/`. The original files are kept, but the new save takes priority even after the lock clears, so the old progress does not come back.

- **Automatic local recovery** needs data that is readable and compatible. Saven checks backups from newest to oldest. If a save was interrupted and only a temporary file remains, Saven can recover it by validating the temporary file and writing it back as the main save file. This also works when the first save was interrupted. For details, see [automatic recovery on load](../data-safety/#automatic-recovery-on-load).
- **Cloud restore** needs a valid upload that can be downloaded and a successful write to the device. If the original files of a pending load remain, Saven also needs to read them to archive them. Because of this, a locked file can prevent the restore.

## What happens if automatic recovery fails?

| Item | ① Sync | ② Async + recovery | ③ Async + recovery + cloud |
| --- | --- | --- | --- |
| First step | Tries to save defaults | Shows the recovery dialog | Can check the cloud first |
| Keeps the original files | Yes | Yes | Yes |
| Player can load again | No | Yes | Yes |
| Who decides to start over | Saven (automatic) | Player | Player |
| Can save a model with a pending load | No pending loads | No | No |
| Batch and automatic saves while any load is pending | No pending loads | Paused | Paused |
| Saving after starting over | Yes | Yes | Yes |

① Sync also keeps the original files, but only keeps them. Synchronous startup cannot recover from those files.

**Example: the Lv. 50 save on the device is locked, and the cloud has a Lv. 45 save**

| Stage | ① Sync | ② Async + recovery | ③ Async + recovery + cloud |
| --- | --- | --- | --- |
| At startup | Starts with defaults | Holds gameplay until recovery finishes | Also checks the Lv. 45 cloud save |
| After the lock clears | Continues with the new progress¹ | Load again to return to Lv. 50 | Load again for Lv. 50, or restore Lv. 45 from the cloud |

If the device has no save files and no read error occurs, Saven treats it as a first launch. In this case, no recovery dialog appears. With cloud integration, check the cloud **before saving defaults**.

## Synchronous startup

If both the startup read and the automatic retries fail, `Initialize()` logs the failure and starts with defaults without asking the player to choose. It does not delete the original files. Normally, it moves them to `CorruptSaves/<ID>/` and keeps them there.

If moving the original files or writing to the normal save location fails, certain errors make Saven try to save under the same filename in `Recovery/` while keeping the original files.

If the write to `Recovery/` succeeds, play and saving continue there. Even after the lock clears, the progress in `Recovery/` takes priority on later launches. Saven does not automatically return to the original Lv. 50 save.

If the new save cannot be written anywhere, the game can still be played with defaults while the write stays pending. Use the steps in [When a save fails](#when-a-save-fails) to retry writing to disk.

## Asynchronous startup and standard recovery

`InitializeAsync()` loads saves and runs automatic recovery. A model that cannot be recovered automatically gets default values, and `GetState<T>().LoadStatus` can become `RecoveryPending` (a pending load). Initialization itself has finished at this point. Keep the player on the startup screen until recovery finishes so that gameplay does not progress on provisional defaults.

Call `RecoverPendingLoadsAsync()` on the Unity main thread.

- In **Game Managed**, set a **Dialog Presenter** before calling it. Without one, the call throws `InvalidOperationException` even when no loads are pending.
- In **Saven Default**, if the configured dialog cannot be shown, Saven tries to show the bundled dialog.

With the required setup in place, the call completes immediately when no loads are pending.

In the standard dialog, **Load again** retries the read. If the lock has cleared, the player gets Lv. 50 back. **Start over** archives the original files and then writes defaults.

In the following cases, the recovery task ends with an exception. The model stays protected as a pending load.

- The dialog cannot be shown.
- The player chose **Start over**, but archiving or writing failed.

Fix the cause and call `RecoverPendingLoadsAsync()` again, or take the player's choice in your own screen and pass it to `RecoverLoadAsync<T>()`.

While a load is pending, these limits apply:

- The model with the pending load cannot be saved or reset.
- `SaveAllAsync()` fails for the whole batch.
- Automatic saves on the configured interval, on pause, and at exit are skipped.

Other healthy models can still be saved individually with `SaveAsync<T>()`.

When recovery replaces a model, get it again with `Get<T>()` before starting gameplay. If screens or other objects keep a reference to the model, get it again when `SaveState<T>.Reloaded` fires.

With either startup method, treat an exception from initialization itself as a separate problem from `RecoveryPending`. For example, a custom encryption ID mismatch can throw during initialization. Fix the cause, restart the startup flow, and access models or start recovery only after initialization succeeds.

## When can the player keep playing and saving?

| Startup outcome | Can the player keep playing? | Can future progress be saved? |
| --- | --- | --- |
| The main save file, a backup, or a temporary file loaded automatically | Yes, from the loaded point. | Yes, if writes succeed. |
| The device has no save files | Yes, from defaults or from an adopted cloud save. | Yes, if writes succeed. With cloud integration, check the cloud before the first save to the device. |
| Sync startup started over automatically | Yes, from defaults. | Yes, once a write succeeds. While the write is pending, progress can be lost until it reaches the disk. |
| Async startup left a pending load | Hold gameplay that uses the model with the pending load until recovery finishes. | Each model can be saved once loading again, starting over, or a cloud restore succeeds for it. Batch and automatic saves resume after all pending loads are resolved. |
| A cloud restore succeeded | Yes, from the restored upload. | Yes, if writes succeed. However, batch saves stay paused while another model has a pending load. |
| Initialization threw an exception | Wait until initialization succeeds. | Save after initialization succeeds and any required recovery finishes. |

## When a save fails

This behavior is the same in every setup.

| Situation | Where the progress remains | How to resume saving |
| --- | --- | --- |
| Not enough storage | The progress being saved stays in memory. No fallback location is used. | Free up space without closing the app, then return to the app or choose **Save again**. |
| A permission error or similar error occurs at the normal save location | If the write to the fallback location `Recovery/` succeeds and is verified, the save is stored there. | On success, Saven keeps using that file. On failure, restore access and retry. |
| Preparing the save fails, such as in `BeforeSave` or serialization | This change is not saved. In a batch save, no model is saved. | Fix the cause, then save again. |
| Only some writes in a batch save fail | The successful writes are on disk. | Check the batch save error and retry the writes that failed. |
| The player chose **Save again** | Saven writes the content captured when the save failed. Later changes are not included. | Later changes are written by the next regular save. |
| The player chose **Continue without saving** | Gameplay resumes with the progress in memory. | The next regular save writes the latest progress. |
| Post-save verification fails | The write finished, but the content check failed. Backups remain. | Check the `LatestVerification` result in your game and save again if needed. |
| The app was force-closed before the save finished | Progress that existed only in memory is lost. | On the next launch, the game resumes from data that can be loaded. |

In the standard dialog, **Continue without saving** becomes available after a retry fails once. Both **Save again** and `RetryPendingStorageSavesAsync()` write the content captured when the save failed, without running `BeforeSave` again.

Save-failure dialogs are configured separately from the initialization method. In **Window → Saven → Settings → Dialogs**, set **Recovery Dialog Mode** to one of the following:

- **Saven Default**: Saven shows a dialog automatically when a save fails.
- **Game Managed**: Your game handles the failure.

To choose whether in-game time stops while a save is failing, use **Save Settings → Pause Time On Save Failure**.

For details, see [save failure dialogs](../dialogs/#when-a-save-fails-during-play) and the [retry flow](../save-recovery/#retrying-the-save).

## What the cloud adds

With cloud integration, your game implements the following:

- Account authentication
- Uploading and downloading
- Handling network errors
- Deciding which save to adopt

To get the Lv. 50 save from the example back, the correct account must be able to download a valid, compatible upload made at Lv. 50. If the last usable upload was made at Lv. 45, the cloud can only bring the player back to Lv. 45.

If a network request fails, you cannot tell whether a cloud save exists. Treat this separately from the case where you confirmed that no cloud save exists.

After `InitializeAsync()`, check the cloud save. To adopt it, call `RestoreFromCloudBinaryAsync<T>()`. The restore also needs a successful write to the device. If a pending load still remains, continue with the standard dialog or your own recovery flow. On a fresh installation, check the cloud before saving defaults to the device. Saving first creates a conflict with the cloud save.

If progress continued both on the device and in the cloud, or there is no common sync point, use the `Conflict` result from Saven to decide in your game which save to adopt. Compare game progress, and if a choice is needed, show both saves to the player and let them choose. Comparing only save counts or timestamps can favor the save with less progress. Even after starting over and writing defaults, you need to choose which save to adopt if a cloud save exists.

For details, see [cloud integration](../cloud-save/), [restoring before the standard dialog](../cloud-save/#restoring-saves-that-failed-to-load), and [resolving conflicts](../cloud-save/#resolving-conflicts).
