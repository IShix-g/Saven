---
title: "Dialogs When Saving Fails"
---

When a save can't be read or written, Saven shows guidance to the player and recovers with the action they choose. The flow is summarized in the [load and save flow (diagrams)](../save-recovery/).

See [Save Protection Levels and Recovery](../save-protection/) to choose a startup setup and compare save failures.

## Enabling dialogs

If you created settings with **Create Settings**, **UI Toolkit Prefab** is already set. If dialogs don't appear in an existing project, check the following.

1. Open **Window → Saven → Settings → Dialogs**.
2. To have Saven show its screen automatically when a save fails, set **Recovery Dialog Mode** to **Saven Default** (the default).
3. Choose **Canvas Prefab** or **UI Toolkit Prefab** in **Dialog Presenter**.
4. Check that assets are assigned to **Prefab** and **Dialog Texts**. The standard text is **DefaultDialogTexts**.

If backup recovery fails, synchronous `Initialize()` preserves the unreadable save and tries to save fresh defaults without prompting the player.

For the standard recovery dialog, call `await SavenManager.InitializeAsync()` followed by `await SavenManager.RecoverPendingLoadsAsync()`. **Saven Default** tries the built-in recovery dialog if the configured one cannot be shown. **Game Managed** requires a Dialog Presenter for this call.

In the [example settings window](../settings/#settings-window), **UI Toolkit Prefab** is selected under **Dialogs** at the bottom. To just try the display, use [Dialog Test](#checking-the-display).

[Recovery at startup](#when-a-save-couldnt-be-loaded-at-startup) · [Retrying saves](#when-a-save-fails-during-play) · [Implementing your own screen](#showing-your-own-game-screens) · [Translations](#text-and-supported-languages) · [RTL display](#displaying-rtl-right-to-left-languages)

## When dialogs are shown

| Situation | Shown | Player actions |
| --- | --- | --- |
| Free storage is low at startup | Device storage is low | OK |
| Not enough storage while saving | Not enough storage to save | Save again |
| Can't write anywhere | Couldn't save | Save again |
| The retry also failed | A choice is added to the same dialog | Save again / Continue without saving |
| A save couldn't be recovered automatically and `RecoverPendingLoadsAsync()` was called | Couldn't load your save | Load again / Start over |

![Dialog shown when a save couldn't be recovered](../../assets/images/dialog-recovery.webp)

*An example in English. "Load again" reloads, and "Start over" starts from the beginning.*

## When a save couldn't be loaded at startup

With `InitializeAsync()`, unresolved models expose defaults with `RecoveryPending` status. Saving, resetting, and batch saves remain blocked until recovery completes.

Call `await SavenManager.RecoverPendingLoadsAsync()` on the main thread after initialization. It completes immediately if nothing is waiting for recovery; otherwise it waits until everything is resolved. Calling it more than once waits for the same operation in progress. In **Saven Default**, if both dialogs fail, the task faults and the save stays protected. Resolve the display problem and call the method again. In **Game Managed**, calling this method without a presenter throws `InvalidOperationException`. `RecoverAsync()` from 1.0.0 is the obsolete name for the same method. [Restoring from the cloud first](../cloud-save/#restoring-saves-that-failed-to-load)

- **Load again** — Retries loading on the spot. While it fails and recovery is still pending, it waits for the next choice.
- **Start over** — Moves the original files to `CorruptSaves/<ID>/` and then creates a new save with initial data. As a result, `GetState<T>().LoadStatus` becomes `DefaultedAfterInvalidData`.
- If moving or writing the files fails, an error is returned and the protection continues. Fix the problem and call `RecoverPendingLoadsAsync()` again.
- When recovery replaces `Model`, `SaveState<T>.Reloaded` is called.

## When a save fails during play

Progress that couldn't be saved is kept in memory, and by default in-game time stops (`Time.timeScale = 0`).

![Dialog shown when storage is full](../../assets/images/dialog-storage-full.webp)

*The image shows the screen after the retry also failed. At first, only "Save again" is shown; after a failed retry, "Continue without saving" is added.*

- **Save again**: Saves the kept progress again. On success, time returns to normal.
- **When storage is full**: Freeing up storage without closing the app and returning to it retries automatically.
- **Continue without saving**: Available after one failed retry. Play resumes, and the next save writes the latest progress.

While displaying a storage recovery screen, stop gameplay input and processing that aren't affected by time. If neither recovery dialog can be shown in **Saven Default**, Saven restores the game time it paused and raises `SavenManager.SaveRecoveryDialogFailed`. The pending write and `PendingStorageSaveError` are retained. Use `RetryPendingStorageSavesAsync()` to retry from your game. If the app quits before a save succeeds, the unsaved progress is lost.

When the normal save location can't be written for reasons other than low storage, such as file permission errors, Saven first tries to fall back to `Recovery/`. If the fallback succeeds, no dialog is shown. [How Saven protects saves](../data-safety/)

## Settings

| Setting | Default | Description |
| --- | --- | --- |
| Dialogs → Recovery Dialog Mode | Saven Default | Whether Saven shows the screen automatically when a save fails, or your game handles it |
| Dialogs → Dialog Presenter | UI Toolkit Prefab | Canvas Prefab / UI Toolkit Prefab |
| Dialogs → Show Startup Storage Warning | On | Guidance about free storage at startup |
| Save Settings → Startup Space | 50 MB | Free storage threshold for the guidance. `0` disables it |
| Save Settings → Pause Time On Save Failure | On | Stops in-game time when saving is not possible |

## Showing your own game screens

To show the recovery screen for save failures in your game, set **Recovery Dialog Mode** to **Game Managed**. You can also use `RecoverLoadAsync<T>()`, which takes the loading choice. The [low-storage guidance at startup](../save-recovery/#low-storage-guidance-at-startup) is a separate setting. If your game also handles the guidance, turn off **Show Startup Storage Warning**.

**At startup**, check the state of each model after initialization and pass the player's choice.

Change `void Awake()` in the [Quick start](../#quick-start) to `async void Awake()`, and replace the two registration and initialization lines with the following code. `myDialog.AskStartOverAsync(Exception)` is a screen your game provides. Make it a `Task<bool>` that returns `true` only when the player explicitly chooses "Start over", and `false` to reload.

```csharp
SavenManager.Register<PlayerProgress>("progress.dat");
await SavenManager.InitializeAsync();

var state = SavenManager.GetState<PlayerProgress>();
while (state.PendingLoadError is { } error)
{
    var startOver = await myDialog.AskStartOverAsync(error);
    var action = startOver ? SavenLoadRecoveryAction.StartOver : SavenLoadRecoveryAction.Retry;
    await SavenManager.RecoverLoadAsync<PlayerProgress>(action);
}
```

| API | Purpose |
| --- | --- |
| `HasPendingLoadRecovery` | `true` if at least one model is waiting for recovery |
| `GetState<T>().PendingLoadError` | Why it couldn't be loaded. `null` means it has been recovered |
| `RecoverLoadAsync<T>(action)` | `Retry` retries loading (or migration); `StartOver` moves the original file aside and saves initial data. Returns `true` if recovered |

If moving or writing files fails with `StartOver`, an exception is returned. The protection continues, so you can pass a choice again.

The older `InitializeAsyncWithRecovery(callback)` is also available. After initialization finishes, it calls the callback for each model waiting for recovery.

**During play**, use the following state and APIs on the main thread.

| API | Purpose |
| --- | --- |
| `IsStorageSaveBlocked` | Show the recovery screen while this is `true` |
| `PendingStorageSaveError` | Why it failed. Low storage is `SavenStorageFullException` |
| `RetryPendingStorageSavesAsync()` | Retry |
| `CanContinueWithoutSaving` | If `true`, you can show "Continue without saving" |
| `TryContinueWithoutSaving()` | Continue without saving |

For example, connect the following method to your game's "Save again" button. Disable the button in your game, and check the result with `IsStorageSaveBlocked`.

```csharp
public async void RetrySave()
{
    if (!SavenManager.IsStorageSaveBlocked)
        return;

    try
    {
        await SavenManager.RetryPendingStorageSavesAsync();
    }
    catch (System.Exception error)
    {
        Debug.LogException(error);
    }
}
```

The automatic retry when returning to the app also runs, so close the screen when `IsStorageSaveBlocked` becomes `false`.

## Text and supported languages

The standard text (`DefaultDialogTexts` in **Dialogs → Dialog Texts**) is translated into the following 32 languages. It is shown in the device language (`Application.systemLanguage`), and in English for unsupported languages.

English, Japanese, Korean, Chinese (Simplified), Chinese (Traditional), French, German, Italian, Spanish, Portuguese, Russian, Ukrainian, Polish, Dutch, Swedish, Norwegian, Danish, Finnish, Czech, Slovak, Slovenian, Hungarian, Romanian, Greek, Turkish, Catalan, Indonesian, Vietnamese, Thai, Hindi, Arabic, Hebrew

To change the text, duplicate the Dialog Texts asset, edit it, and assign it to **Dialog Texts**.

## Displaying RTL (right-to-left) languages

The standard **Dialog Texts** include Arabic and Hebrew. Displaying them requires the following settings for each presenter. Without them, the text is shown in English.

### Canvas Prefab (uGUI)

1. In the Package Manager, add RTLTMPro (4.0.0 or later) with **+ → Install package from git URL…**.

   ```text
   https://github.com/hk1ll3r/RTLTMPro.git?path=/UPMPackage
   ```

2. Choose **RTLTMPro** in **Saven Settings → Dialogs → RTL Text Shaper**.

To use your own shaper, implement `ISavenRtlTextShaper`. If it has `[Serializable]` and a public parameterless constructor, it appears in the **RTL Text Shaper** list. To set it from code, call `SavenManager.Register(shaper)` before initialization.

### UI Toolkit Prefab

1. Press **Open UI Toolkit Project Settings** in the warning in Saven Settings (the same screen as **Edit → Project Settings → UI Toolkit**).
2. Turn on **Enable Advanced Text Generator**. [Unity Manual](https://docs.unity.com/en-us/engine/6000.0/manual/uitoolkits/uielements/uie-work-with-text/uie-advanced-text-generator)

RTLTMPro is not needed. If you change the font, use a dynamic font asset that includes the characters of the target languages.

## Checking the display

With **Dialog Test**, you can try the recovery screen and the low-storage guidance without changing save files.

1. Import **Saven → Samples → Dialog Test** in the Package Manager, open `DialogTest.unity`, and press Play.
2. Choose **Load recovery** in **Dialog** and **Device language** in **Language**. **Translation** below shows the language actually used.
3. Press **Use Saven Settings** to open the recovery screen with the presenter selected in your project. The action you choose on the screen is shown at the bottom of the sample.

![Dialog Test with Load recovery and Device language selected, and Japanese shown in Translation](../../assets/images/dialog-test.webp)

Press **Canvas Prefab** and **UI Toolkit Prefab** to compare the same text on each screen. Checking the Canvas requires the Input System. **Native Prompt** is available if you install `com.ishix.nativeprompt`.

To try the low-storage guidance, change **Dialog** to **Startup storage warning**. You don't need to reduce the device's free storage. [Detailed guide to Dialog Test](https://github.com/IShix-g/Saven/blob/main/Packages/com.ishix.saven/Samples~/DialogTest/README.md)
