---
title: "Load and Save Flow"
---

These diagrams show how saves are loaded at startup and saved during play. You can also see the screens shown when something fails and the actions the player can choose.

For help choosing a startup and recovery setup, see [Save Protection Levels and Recovery](../save-protection/).

[Loading at startup](#loading-at-startup) · [Save failures](#saving-during-play) · [Retrying](#retrying-the-save) · [Low-storage guidance](#low-storage-guidance-at-startup)

To show the same screens as in the diagrams, choose a **Dialog Presenter** in the [standard dialog settings](../dialogs/#enabling-dialogs). Even without one, saves waiting for recovery are protected.

In the diagrams, parallelograms are player actions, rectangles are Saven's processing, and diamonds are branches based on results.

The diagrams show the flow when using Saven's standard dialogs and pausing in-game time. [Settings in Unity](#settings-in-unity)

## Loading at startup

Synchronous `Initialize()` preserves unreadable files and automatically tries to save fresh defaults. If storage is unavailable, the write remains pending for retry.

The diagram below shows **asynchronous initialization with `InitializeAsync()`**. If the save can be loaded, the game starts with that progress. If there is no save, initial data is prepared. When a save that can't be loaded could not be recovered automatically, initial data is prepared, initialization completes, and saving that model is stopped until recovery is done. Your game can first try [restoring from the cloud](../cloud-save/#restoring-saves-that-failed-to-load), or call `RecoverPendingLoadsAsync()` to show the standard dialog for the remaining saves.

```mermaid
flowchart LR
    start["Load the save<br/>Recover automatically if needed"] --> load{"Load result"}
    load -->|Loaded| ready["Start with the loaded progress"]
    load -->|No save| prepare["Prepare initial data"]
    prepare -->|Success| first_run["Start with initial data"]
    prepare -->|Failure| failed["Report the failure to create initial data to the game"]
    load -->|Can't recover| protected["Prepare initial data and protect the save"]
    protected -->|Restored from the cloud| ready
    protected -->|The game calls RecoverPendingLoadsAsync| dialog["Show a dialog<br/>Couldn't load your save"]
    dialog --> reset_button[/"Player action<br/>Presses Start over"/]
    dialog --> retry_button[/"Player action<br/>Presses Load again"/]
    retry_button --> start
    reset_button --> reset_save["Reset the save data"]
    reset_save -->|Success| new_game["Start with initial data"]
    reset_save -->|Failure| protected
```

- Pressing **Load again** retries loading on the spot.
- Pressing **Start over** keeps the original save in a separate location and then saves the initial data as a new save.

## Saving during play

When a save fails, Saven keeps the progress it was going to write. For errors other than low storage, it also tries [another save location](../data-safety/#falling-back-to-another-save-location) depending on the conditions. If it still can't save, it shows a dialog that matches the cause.

```mermaid
flowchart LR
    write["Save the progress"] --> result{"Write result"}
    result -->|Success| done["Save complete"]
    result -->|Not enough storage| pending["Keep the unsaved progress"]
    result -->|Other write error| fallback{"Did it fail at the normal location?"}
    fallback -->|Yes| alternate["Write to another location"]
    fallback -->|No| pending
    alternate -->|Write and verification succeed| switched["Use the other location from now on"]
    alternate -->|Failure| pending
    switched --> done
    pending --> paused["Pause in-game time<br/>Time.timeScale = 0"]
    paused -->|Not enough storage| storage_notice["Show a dialog<br/>Not enough storage to save<br/>Save again button"]
    paused -->|Other write error| save_notice["Show a dialog<br/>Couldn't save<br/>Save again button"]
```

### Retrying the save

Both dialogs first show only the **Save again** button. When storage runs out, freeing up storage without quitting the app and returning to it is enough to retry automatically.

```mermaid
flowchart LR
    paused["Save failed; in-game time paused"] --> retry_button[/"Player action<br/>Presses Save again"/]
    paused --> foreground[/"Player action<br/>Returns to the app"/]
    paused -->|Not enough storage| free_space[/"Player action<br/>Frees up device storage"/]
    free_space --> foreground
    retry_button --> retry["Save the unsaved progress again"]
    foreground -->|Retry automatically| retry
    retry --> result{"Saved?"}
    result -->|Yes| resume["Save complete<br/>Restore Time.timeScale to its value before pausing"]
    result -->|No| dialog["Retry failed<br/>Show a dialog with choices"]
    dialog --> retry_button
    dialog --> skip_button[/"Player action<br/>Presses Continue without saving"/]
    skip_button --> continue_play["Keep playing with the unsaved progress<br/>Restore Time.timeScale to its value before pausing"]
    continue_play --> next_save["The next normal save uses the latest progress"]
```

Once a retry has failed, **Continue without saving** becomes available. If the app quits before a save succeeds, the unsaved progress is lost.

## Low-storage guidance at startup

On Android and iOS, if **Show Startup Storage Warning** is on and a **Dialog Presenter** is set, free storage is checked once at startup. When free storage is low, **"Device storage is low"** is shown. The player closes it with **OK** and can keep playing.

## Notes on settings and implementation

### Settings in Unity

- **Recovery Dialog Mode** in **Window → Saven → Settings → Dialogs** decides whether Saven shows the screen automatically when a save fails, or your game handles it.
- After async initialization, call `RecoverPendingLoadsAsync()` in either mode to show the standard recovery dialog for unresolved saves. **Saven Default** tries the bundled dialog if the configured one is unavailable. **Game Managed** requires a **Dialog Presenter** to show the standard dialog. Saves stay protected until recovery succeeds. [Standard recovery screen](../dialogs/#when-a-save-couldnt-be-loaded-at-startup) · [Your own recovery screen](../dialogs/#showing-your-own-game-screens)
- **Save Settings → Pause Time On Save Failure** turns pausing in-game time on or off. The diagrams show the default (on). Even when it is off, the dialogs and retries still work.
- **Dialogs → Show Startup Storage Warning** turns the guidance at startup on or off. It is on by default and requires a **Dialog Presenter** to be shown. The default for **Save Settings → Startup Space** is 50 MB. Setting it to `0` also disables the guidance. If rewriting existing saves is expected to need more space than the setting, that amount is used as the threshold. In-game time and saving keep running while the guidance is shown.

### Data and APIs during recovery

- When the game starts with no save, the initial data is written at the next normal save. When **Start over** is chosen, the main file, backups, and temporary files are moved to `CorruptSaves/<ID>/`, and a new save is written on the spot. You can check the result as `DefaultedAfterInvalidData` in `GetState<T>().LoadStatus`.
- When the normal save location can't be written for reasons other than low storage, such as file permission errors, Saven tries to save with the same file name in `Recovery/`. Once writing and verification succeed, that file is also used on the next launch.
- Retries use the write data kept in memory. [`BeforeSave`](../auto-save/#preparing-before-saving) is not run again. To retry from your own screen, call `SavenManager.RetryPendingStorageSavesAsync()`. To stop your game's processing or input during recovery, check `SavenManager.IsStorageSaveBlocked`.

### Checking the display and behavior

With **Load recovery** and **Startup storage warning** in Dialog Test, you can preview the text and buttons in the selected language. You don't need to corrupt a save or adjust the device's free storage. [How to use Dialog Test](https://github.com/IShix-g/Saven/blob/main/Packages/com.ishix.saven/Samples~/DialogTest/README.md)

On December 6, 2026, we confirmed on Android and iOS devices with Unity 6.3: retrying a corrupted save, moving the original file aside, and loading the new save after a restart.

With **Game Managed**, we confirmed on both devices that the standard recovery dialog is not shown, and that the kept progress is saved simply by resolving the write error and returning to the app.
