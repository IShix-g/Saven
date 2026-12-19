# Corrupted saves, recovery, and dialogs

Docs: https://saven.ishix-jp.com/save-recovery/ · https://saven.ishix-jp.com/dialogs/ · https://saven.ishix-jp.com/save-protection/ · https://saven.ishix-jp.com/data-safety/

## What Saven does on its own

- Writes a temporary file, then swaps it in; the previous main file becomes a backup.
- Verifies the written file with SHA-256 (Settings → Verify After Save, on by default).
- On load, tries the main file, then backups newest first, then a valid temporary file.
- When the normal location can't be written for reasons other than low storage, it falls back to the same file name in `Recovery/` and keeps using it once verified.
- Unreadable originals are archived in `CorruptSaves/<ID>/`, never deleted.

## Dialog settings (Window → Saven → Settings → Dialogs)

| Setting | Default | Notes |
| --- | --- | --- |
| Recovery Dialog Mode | Saven Default | **Saven Default**: Saven shows save-failure dialogs itself. **Game Managed**: your game handles them |
| Dialog Presenter | UI Toolkit Prefab | Or Canvas Prefab. Needed to show dialogs |
| Show Startup Storage Warning | On | Low free storage notice at startup (iOS / Android) |
| Save Settings → Startup Space | 50 MB | Threshold; `0` disables the notice |
| Save Settings → Pause Time On Save Failure | On | Sets `Time.timeScale = 0` while a save is failing |

Texts come from **Dialog Texts** (`DefaultDialogTexts`, 32 languages, device language). Arabic / Hebrew need RTLTMPro for Canvas, or **Enable Advanced Text Generator** for UI Toolkit.

## Load failed at startup (async only)

After `InitializeAsync()`, a model that couldn't be recovered has `LoadStatus == RecoveryPending`, exposes defaults, and blocks its own save and reset. `SaveAllAsync()` fails and all auto-saves stop until every pending load is resolved. Other healthy models can still be saved individually.

### Standard dialog

```csharp
await SavenManager.InitializeAsync();
await SavenManager.RecoverPendingLoadsAsync(); // main thread; completes immediately if nothing is pending
```

- "Load again" retries loading. "Start over" moves the original files to `CorruptSaves/<ID>/`, writes defaults, and sets `DefaultedAfterInvalidData`.
- In **Saven Default**, if the configured presenter fails, Saven tries its built-in dialog; if both fail, the task faults and the save stays protected. In **Game Managed**, calling it without a presenter throws `InvalidOperationException`.
- If "Start over" can't archive or write, the task faults and protection continues. Fix the cause and call again.
- `RecoverAsync()` is the obsolete name of the same method.
- After recovery replaces `Model`, `SaveState<T>.Reloaded` fires. Read the model again.

### Your own screen

Set **Recovery Dialog Mode** to **Game Managed**:

```csharp
await SavenManager.InitializeAsync();

var state = SavenManager.GetState<PlayerProgress>();
while (state.PendingLoadError is { } error)
{
    var startOver = await myDialog.AskStartOverAsync(error); // true only on an explicit "Start over"
    var action = startOver ? SavenLoadRecoveryAction.StartOver : SavenLoadRecoveryAction.Retry;
    await SavenManager.RecoverLoadAsync<PlayerProgress>(action);
}
```

`SavenManager.HasPendingLoadRecovery` is `true` while any model is pending. Prefer retry, an app restart, a cloud restore, or an app update (for migration bugs) before suggesting "Start over".

## Save failed during play

Progress that couldn't be written stays in memory. By default in-game time pauses and a dialog shows "Save again"; after one failed retry, "Continue without saving" is added. Freeing storage and returning to the app retries automatically. If the app quits first, the unsaved progress is lost.

For a game-managed screen (main thread):

| API | Purpose |
| --- | --- |
| `SavenManager.IsStorageSaveBlocked` | Show your screen while `true`; close it when it becomes `false` |
| `SavenManager.PendingStorageSaveError` | Cause. Low storage is `SavenStorageFullException` |
| `await SavenManager.RetryPendingStorageSavesAsync()` | Retry (reuses captured data; `BeforeSave` is not run again) |
| `SavenManager.CanContinueWithoutSaving` / `TryContinueWithoutSaving()` | "Continue without saving" |
| `SavenManager.SaveRecoveryDialogFailed` | Saven Default could not show either dialog; time is restored and the pending write is kept |

While a storage recovery screen is shown, stop gameplay input and logic that ignores `Time.timeScale`.

## Initialization exceptions are different

An exception from `Initialize()` / `InitializeAsync()` itself (for example `SavenEncryptionMismatchException`, or a throw in `OnSavenInitialize()`) is not `RecoveryPending`. Fix the cause and restart the startup flow before touching models.

## Trying the screens

Import **Saven → Samples → Dialog Test** to preview the recovery and low-storage dialogs in any language without corrupting files.
