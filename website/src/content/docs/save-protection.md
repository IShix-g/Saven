---
title: "Save Protection Levels and Recovery"
description: "Compare synchronous startup, interactive recovery, and cloud restores in Saven."
---

Saven tries local automatic recovery with all three setups. Choose what should happen when the device still has no readable save.

| Setup | Startup implementation | Choose it when |
| --- | --- | --- |
| Synchronous | Call `Initialize()`. If Saven has to start over, it protects the original files and tries to write defaults without asking the player. | You want a simple setup that prioritizes getting back to play and saving. |
| Asynchronous with standard recovery | Await `InitializeAsync()`, then await `RecoverPendingLoadsAsync()` before gameplay. | You want players to be able to retry loading or explicitly start over. |
| Asynchronous with recovery and cloud | After `InitializeAsync()`, check for a cloud save and try restoring it before calling `RecoverPendingLoadsAsync()` for any remaining unresolved models. | You want a way to recover even when every local copy is gone or unusable. |

## Which progress can be recovered?

**Automatic** means Saven finds a readable local candidate at startup. **Conditional** means recovery needs another action or source. **Unavailable** means that setup has no usable source for the previous progress.

| Incident | Synchronous | Asynchronous with standard recovery | Asynchronous with recovery and cloud |
| --- | --- | --- | --- |
| Main file missing or damaged, readable backup available | Automatic. Saven uses a readable backup, trying the newest first. | Automatic, same local recovery. | Automatic locally. Cloud sync can also offer a different saved point. |
| No readable main or backup, valid temporary file left from an interrupted write | Automatic if Saven can validate and promote the file. This includes an interrupted first save. | Automatic under the same conditions. | Automatic under the same conditions. A usable cloud copy is another option. |
| An access error persists after the startup read attempt and any retry, such as a file lock | Unavailable through normal startup after defaults are saved and take precedence. The original is protected. | Conditional. After access returns, **Load again** can load the original if it is still readable. | Conditional. Retry locally or restore a usable cloud copy. Restore requires access to copy the remaining original files to an archive before writing the downloaded save. |
| All local candidates are corrupt | Unavailable. Saven attempts to start over with defaults. | Unavailable. The player can choose **Start over**. | Conditional. Restore a usable cloud copy. |
| All local files are gone, including after reinstalling when app data was removed | Unavailable. Saven starts with defaults as on a first launch. | Unavailable. With no local data or read failure, Saven starts with defaults and has no pending load to show. | Conditional. Check for a cloud save before saving defaults, even when there is no pending load. |
| Device breaks, is lost, or is replaced and no local files are available on the replacement | Unavailable. | Unavailable. | Conditional. Sign in on the replacement and restore an accessible, usable cloud save. |

A read error can prevent Saven from checking other candidates. Automatic recovery also depends on compatibility and, when promoting a temporary file, access to write it. See [local recovery and backups](../data-safety/#automatic-recovery-on-load).

## Synchronous startup

Suppose the valid file with your Lv. 50 progress is temporarily locked. If the read and automatic retry still fail, `Initialize()` logs the failure, starts with defaults, and preserves the original. Saven normally archives the files in `CorruptSaves/<ID>/`. If it cannot archive or write at the normal location, an eligible error can make it try the same filename in `Recovery/` while protecting the original.

If Saven writes the new save in `Recovery/`, gameplay and saving can continue there. After the lock clears, the save in `Recovery/` still takes precedence, including on the next launch. Saven does not automatically switch back to Lv. 50. If the new save cannot be written, Saven can expose defaults with a pending storage write. Use the [save failure actions below](#save-failures-in-all-three-setups) to get progress onto disk.

## Asynchronous startup and standard recovery

`InitializeAsync()` loads saves and tries automatic recovery. An unresolved read can leave the affected model at its default values with `GetState<T>().LoadStatus` set to `RecoveryPending`. Initialization has finished at that point. Keep the player on the startup screen until recovery completes so they cannot make progress on a provisional model.

Call `RecoverPendingLoadsAsync()` on the Unity main thread. In **Game Managed**, configure a **Dialog Presenter** before calling it. Without a presenter, the call throws `InvalidOperationException` even when no loads are pending. With the required configuration, it completes immediately when nothing needs recovery. In **Saven Default**, Saven tries the bundled dialog if the configured one is unavailable.

With the standard dialog, **Load again** retries the read and can recover the Lv. 50 file once the lock clears. **Start over** archives the original files and writes defaults. If Saven cannot show a dialog, or if archiving or writing fails during **Start over**, the recovery task faults and the model stays protected. Fix the cause and call it again, or let your game handle the choice with `RecoverLoadAsync<T>()`.

While recovery is pending, the affected model cannot be saved or reset. `SaveAllAsync()` rejects the whole batch, and lifecycle saves on the configured interval, on pause, and at exit are skipped. A healthy model can still be saved individually with `SaveAsync<T>()`. Once recovery replaces a model, get it again with `Get<T>()` before starting gameplay. For references kept by screens or other objects, refresh them when `SaveState<T>.Reloaded` fires.

With either startup method, handle initialization exceptions separately from `RecoveryPending`. For example, a custom encryption ID mismatch can throw during initialization. Resolve the cause before retrying startup. Wait for successful initialization before accessing models or starting recovery.

## When can the player keep playing and saving?

| Startup outcome | Continue playing? | Can future progress be saved? |
| --- | --- | --- |
| Main file, backup, or temporary file loads automatically | Yes, from the recovered point. | Yes, if writes succeed. |
| Local files are absent | Yes, from defaults or from an adopted cloud save. | Yes, if writes succeed. With cloud integration, check for cloud data before the first local save. |
| Sync startup automatically starts over | Yes, from defaults. | Yes once a write succeeds. If the write is pending, progress is still at risk until Saven can write it. |
| Async startup leaves a pending load | Keep gameplay that depends on the affected model on hold. | After loading again, starting over, or restoring from the cloud succeeds for that model. Batch and automatic saving resume after every pending load is resolved. |
| Cloud restore succeeds | Yes, from the uploaded point that was restored. | Yes, if subsequent writes succeed and no other pending load blocks batch saving. |
| Initialization throws | Wait for successful initialization. | Start saving after initialization succeeds and any required recovery is complete. |

## Save failures in all three setups

| What happens | What gets saved and how to proceed |
| --- | --- |
| Device storage is full | A failed write leaves the captured progress in memory. Saven does not try `Recovery/` for low storage. Free space without quitting, then return to the app or choose **Save again**. |
| Another write error at the normal location | For eligible errors, such as permission failures, Saven tries `Recovery/`. If the fallback write and verification succeed, later loads and saves use that file. If the write still fails, retry after fixing storage access. |
| Preparing the save fails | If a callback such as `BeforeSave` or serialization fails before a snapshot is captured, fix the cause and request a new save. If any model in a batch fails to prepare, the batch writes no models. |
| Some writes in a prepared batch fail | Successful writes stay on disk. The batch reports failure, and failed storage writes can be retried. |
| Retry a pending storage write | **Save again** and `RetryPendingStorageSavesAsync()` use the captured data from the failed write. `BeforeSave` does not run again for that retry. |
| Continue without saving | The standard dialog offers this after a retry fails. Play resumes in memory, and the next regular save captures the latest progress. |
| Post-save verification fails | With **Verify After Save** enabled, `LatestVerification` can return `false` after the write. Backups are retained. The game can check this result and request a new save. |
| The app is force-quit before a successful write | Progress still only in memory is lost. The next launch can use whichever saved candidate remains readable. |

Save-failure dialogs are configured independently of the initialization method. In **Window → Saven → Settings → Dialogs**, **Recovery Dialog Mode** controls automatic save-failure dialogs (**Saven Default**) or handling by your game (**Game Managed**). **Save Settings → Pause Time On Save Failure** controls the in-game pause. See [save failure dialogs](../dialogs/#when-a-save-fails-during-play) and the [retry flow](../save-recovery/#retrying-the-save).

## What the cloud adds

Your game handles account authentication, uploads and downloads, network errors, and which save to adopt. To restore the Lv. 50 example, the correct account must have an accessible and compatible upload from Lv. 50. If the last usable upload was at Lv. 45, that is the point you can recover from that upload. A network failure leaves the cloud save's availability unknown. Keep it distinct from a confirmed absence of cloud data.

After `InitializeAsync()`, inspect the cloud save and decide whether to apply it with `RestoreFromCloudBinaryAsync<T>()`. This restore needs a successful local write. If recovery remains pending, use the standard or game-managed recovery flow. On a fresh installation, check the cloud before the first ordinary save to avoid a conflict with newly saved defaults.

When both copies have diverged or there is no common sync point, use Saven's `Conflict` result to choose which copy to keep. Compare game progress and show the player both copies if a choice is needed. Counts and timestamps alone can rank a less advanced save higher. After starting over, an existing cloud copy also requires a choice once local defaults have been written. See [cloud integration](../cloud-save/), [restoring before showing recovery](../cloud-save/#restoring-saves-that-failed-to-load), and [resolving conflicts](../cloud-save/#resolving-conflicts).
