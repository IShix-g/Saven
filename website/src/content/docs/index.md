---
title: "Save Data Management Plugin for Unity"
description: Saven is a Unity plugin that stores game progress and settings on the device and loads them on the next launch.
---

![Unity](https://img.shields.io/badge/Unity-6000.0%2B-black)
![iOS 13.0+](https://img.shields.io/badge/iOS-13.0%2B-black)
![Android API 23+](https://img.shields.io/badge/Android-API%2023%2B-black)

<div class="readme-logo">

![Saven logo](../../assets/saven-logo.webp)

</div>

**Saven is a Unity plugin that stores game progress and settings on the device and loads them on the next launch.**
Register your C# classes, and Saven handles everything from loading and auto-save to recovering corrupted files.

[Installation](#installation) · [Your first save](#quick-start) · [Device performance](#save-formats-and-device-performance) · [Guides by goal](#guides-by-goal) · [Samples](#samples)

![Searching save data and editing a value in the Save File Viewer](../../assets/images/viewer-edit.gif)

*The Save File Viewer lets you search save data and change values on the spot.*

## Features

- **[Set up in a few lines](#quick-start)** — Register the types and file names to save, then call `Initialize()` at startup and `Save<T>()` when saving
- **[See inside your saves](save-file-viewer/)** — Search and edit values in the Save File Viewer. Take snapshots to jump back to the moment before a boss fight
- **[Hard to corrupt](data-safety/)** — Files are verified after saving and automatically restored from backups when corrupted. When storage is full, players can retry from a [dialog in 32 languages](dialogs/)
- **[Auto-save](auto-save/)** — Configure interval saves and saves when the app moves to the background separately
- **[Encryption](encryption/)** — AES-256-GCM with keys from iOS Keychain / Android Keystore. Your own encryption is also supported
- **[Cloud integration](cloud-save/)** — Send and receive saves with your own SDK, then compare and restore them against the device data with Saven
- **[Choose your format](serializers/)** — JsonUtility / Newtonsoft.Json / MemoryPack / MessagePack v3
- **[DI support](di/)** — Inject loaded saves as `SaveState<T>` with VContainer / Reflex

## Installation

Requires Unity 6.0 (6000.0) or later. Mobile targets are iOS 13.0+ and Android API 23+.

1. Open **Window → Package Manager**, click **+**, and choose to install from a Git URL.
2. Enter the following URL and add it.

   ```text
   https://github.com/IShix-g/Saven.git?path=/Packages/com.ishix.saven#v1
   ```

3. Open **Window → Saven → Settings** and press **Create Settings**. You can start with the default settings.

To try it without writing code, import [Save Test](https://github.com/IShix-g/Saven/blob/main/Packages/com.ishix.saven/Samples~/SaveTest/README.md) from **Saven → Samples** in the Package Manager and open `SaveTest.unity`.

## Quick start

In this example, the level goes up by 1 every time you press Play. It confirms that the level saved last time is loaded on the next launch.

Create `SaveExample.cs`, replace its contents with the code below, and add it to a single empty GameObject. If you use your own asmdef, add `Saven` to its references.

```csharp
using Saven;
using UnityEngine;

[System.Serializable]
public sealed class PlayerProgress
{
    public int Level = 1;
}

public sealed class SaveExample : MonoBehaviour
{
    void Start()
    {
        // Register the type and file name once at startup, then load
        SavenManager.Register<PlayerProgress>("progress.dat");
        SavenManager.Initialize();

        var progress = SavenManager.Get<PlayerProgress>();
        Debug.Log($"Loaded Level {progress.Level}");

        progress.Level++;
        SavenManager.Save<PlayerProgress>();
        Debug.Log($"Saved Level {progress.Level}");
    }
}
```

1. The first time, the Console shows "Loaded Level 1" and "Saved Level 2". Once you see them, stop Play.
2. Press Play again. If it shows "Loaded Level 2", it worked. You can also check the contents of `progress.dat` in the [Save File Viewer](save-file-viewer/#viewing).

### Adding it to your game

Register and initialize once at startup. When a stage is cleared, these two lines update and save the level.

```csharp
// Raise the level (this only changes the value in memory, not the file)
SavenManager.Get<PlayerProgress>().Level++;

// Write it to the file
SavenManager.Save<PlayerProgress>();

// You don't need to save every time a value changes.
// Saving writes to a file, so call it at natural breaks such as clearing a stage.
```

- **Getting values** — `Get<T>()` returns a reference to the model in memory. It does not read the file each time.
- **When to save** — Avoid calling `Save<T>()` frequently, such as every frame in `Update()`. For example, when the player reaches a checkpoint, put its ID in the model and then save.
- **Saving multiple models** — To [save progress and settings in separate files](getting-started/#flow), register both types before initializing. Use `Save<PlayerProgress>()` to save only the progress, or `SaveAll()` to save every registered model at once.
- **Waiting for a save to finish** — `Save<T>()` and `SaveAll()` usually return without waiting for the write to finish. If you switch scenes after saving, [`await` `SaveAsync<T>()` or `SaveAllAsync()`](getting-started/#waiting-for-completion-with-saveasync).

## Save File Viewer

Open **Window → Saven → Save File Viewer**. With Play stopped, select a file to change values such as gold or level, then write them with **Save**. The file before the change is backed up automatically.

| [Snapshots](save-file-viewer/#snapshots) | [Play Mode Preview](save-file-viewer/#play-mode-preview) |
| --- | --- |
| ![List of named snapshots](../../assets/images/viewer-snapshots.webp) | ![Play Mode Preview showing the model during Play](../../assets/images/viewer-playmode.webp) |
| Save with a name such as "Before the boss fight" in **Snapshots**. Stop Play and press **Restore…** to return to the save at that point. | Values can't be changed during Play, but you can check the model in memory, including unsaved changes. Turn on **Auto Refresh** to update every second. |

[Values you can edit and how to search](save-file-viewer/#editing) · [Creating snapshots from code](save-file-viewer/#creating-from-code)

## How Saven keeps saves from breaking

So that players can resume from their previous data even if the app quits while saving, Saven protects files as follows.

1. **While writing** — Instead of overwriting the main file directly, Saven finishes writing a temporary file and then swaps it in. The previous main file is kept as a backup.
2. **After saving** — By default, Saven reads the file back and compares it with the SHA-256 computed when writing.
3. **On the next launch** — If the main file is corrupted, Saven tries the backups, newest first. If the app quit before the swap, Saven verifies the remaining temporary file and restores it as the main file if it is valid.

When the save location can't be written for reasons other than low storage, such as file permission errors, Saven saves again to `Recovery/` inside the save folder and uses it from then on.

[Load and save flow diagrams](save-recovery/) · [Details on verification, backups, and the fallback location](data-safety/)

## Recovering saves that failed to load

When automatic recovery from backups also fails, Saven can show a recovery dialog. Instead of immediately overwriting the corrupted save with initial data, it lets the player choose between "Load again" and "Start over". Even when "Start over" is chosen, the original file is moved to a separate folder. See [how the recovery dialog works](dialogs/#when-a-save-couldnt-be-loaded-at-startup) for details.

Check the [Dialog Presenter settings](dialogs/#enabling-dialogs), change `void Start()` in the [Quick start](#quick-start) to `async void Start()`, and replace `SavenManager.Initialize();` with these two lines.

```csharp
await SavenManager.InitializeAsync(); // Load saves and try automatic recovery
await SavenManager.RecoverAsync();    // Show the dialog only when needed and wait for recovery
```

If no save needs recovery, `RecoverAsync()` completes immediately.

### Using the recovery dialog in a single-scene game

While the recovery dialog is shown, other scripts' `Awake()` and `Start()` still run. For example, if the level is displayed before the player chooses "Load again", the model still holds the initial data, so it shows "Level 1".

To prevent this, **make every script that uses save data wait until both initialization and recovery are finished**. Each time you add a feature that uses save data, such as a level display or an inventory screen, add the wait as well. [Code example for waiting for recovery](getting-started/#using-the-recovery-dialog-in-a-single-scene-game)

If waiting everywhere is difficult, you can skip the recovery dialog and rely on automatic recovery only. In that case, the corrupted file is not overwritten, and the game starts from the initial data. [When a save is corrupted](getting-started/#when-a-save-is-corrupted)

### Finishing initialization and recovery in a startup scene

The easiest way to implement the recovery dialog is to [prepare a startup scene](getting-started/#waiting-for-recovery-in-a-startup-scene). A startup scene is the first scene the game opens, such as one that shows a loading screen. Because initialization and recovery are finished there before moving to the game scene, scripts in the game scene can use save data from `Awake()` without any waiting.

If you use cloud saves, you can also restore from the cloud before showing the dialog. [How to restore from the cloud first](cloud-save/#restoring-saves-that-failed-to-load)

### Playing directly from a game scene in the Editor

With a startup scene, you have to press Play from the startup scene every time you test in the Editor, because pressing Play with a game scene open skips the initialization done in the startup scene.

To avoid this, add code that loads save data only when Play starts directly from a game scene. This code runs only in the Editor and is not included in builds. [Setup steps and code example](getting-started/#playing-directly-from-a-game-scene-in-the-editor)

You can also place an `AppBootstrapper` in every scene to combine startup and direct Play handling. [AppBootstrapper code example](getting-started/#playing-directly-from-a-game-scene-in-the-editor)

## Dialogs when loading or saving fails

When a save can't be loaded, or can't be written because storage is full, Saven's standard dialogs can let the player know.

| When automatic recovery fails at startup | When storage runs out during play |
| --- | --- |
| ![Screen for choosing to load again or start over](../../assets/images/dialog-recovery.webp) | ![Screen for freeing up storage and retrying the save](../../assets/images/dialog-storage-full.webp) |
| The player can choose "Load again" or "Start over". Even when starting over, the original file is moved aside. | Progress is kept in memory, and by default in-game time is paused. If the player deletes photos or other files without quitting the app and comes back, the save is retried automatically. |

When you create settings with **Create Settings**, the standard dialog uses the **UI Toolkit Prefab**. You can switch to the **Canvas Prefab** in **Window → Saven → Settings → Dialogs → Dialog Presenter**.

[Standard messages in 32 languages](dialogs/#text-and-supported-languages) · [Settings for right-to-left languages](dialogs/#displaying-rtl-right-to-left-languages) · [Using your own game screens](dialogs/#showing-your-own-game-screens)

## Auto-save

In **Window → Saven → Settings → Auto Save**, choose when all registered models are saved together.

| Setting | Default | Behavior |
| --- | --- | --- |
| Save Interval | Off | Saves every 30 seconds, 1 minute, or 2 minutes during play |
| Save On Pause | On | Saves when the app moves to the background |

To apply values your game counts, such as play time, to the model right before saving, use [`BeforeSaveAll`](auto-save/#preparing-before-saving). If the app is force-quit, the **Save On Pause** save may not run. Save important progress right away by calling `Save<T>()`.

## Settings and Release mode

In **Window → Saven → Settings**, you can configure the save location, save format, encryption, and auto-save. The default save location is `Application.persistentDataPath/Saven/`.

Changing the save location or format after release can make existing saves unreadable. Switch **Settings Mode** to **Release** before release to lock settings such as the save location, save format, and encryption.

<details>
<summary>Compare the Development and Release settings screens</summary>

| Development | Release |
| --- | --- |
| ![Settings screen in Development](../../assets/images/settings-window.webp) | ![Settings screen in Release with the save location and format locked](../../assets/images/release-mode.webp) |

</details>

[All settings and defaults](settings/) · [Settings locked in Release mode](settings/#release-mode) · [Encryption with device keys](encryption/)

## Save formats and device performance

To start without extra packages, use **JsonUtility**. To save a `Dictionary` as JSON, use **Newtonsoft.Json**. For large data, you can also choose **MemoryPack** or **MessagePack v3**.

Median values when handling 10,000 inventory items on a Pixel 3a. JSON was measured without indentation, and auto-save with post-save verification enabled.

| Format | Size | Deserialization time on load | Time the game stops during auto-save |
| --- | ---: | ---: | ---: |
| JsonUtility | 680 KB | 58 ms | 56 ms |
| Newtonsoft.Json | 680 KB | 147 ms | 90 ms |
| MemoryPack | 330 KB | 18 ms | 10 ms |
| MessagePack v3 | 200 KB | 31 ms | 15 ms |

The auto-save column is the time from calling auto-save until control returns to the game. It does not include the time for the background write and verification to finish.

[Supported types and setup for each format](serializers/) · [Load benchmark conditions and full results](deserialization-performance/) · [Auto-save benchmark conditions and full results](autosave-performance/)

## Adding Saven to an existing project

### Migrating old saves and schema changes

| Goal | Feature to use |
| --- | --- |
| Move from PlayerPrefs or a custom format to Saven | Register an [Importer](importer/) to import old data only when no Saven save exists. |
| Change saved fields in an update | Use [schema migration](schema-migration/) to register conversions, such as carrying over the old model's `Gold` to the new model's `Coins`. |

### DI integration

You can register loaded saves in VContainer's `Configure()` or Reflex's `InstallBindings()`. Because initialization must finish before the container is built, [initialize in a startup scene](di/#initialization-flow) and then register in the next scene's container.

```csharp
var saves = SavenManager.GetInitializedService();
builder.RegisterSaveState<PlayerProgress>(saves);
```

Get the progress from `Model` of the injected `SaveState<PlayerProgress>`. When the save is reloaded from the recovery dialog or restored from the cloud, the model is replaced and `Reloaded` notifies you.

[VContainer example](di/#vcontainer) · [Reflex example](di/#reflex) · [Edit Mode tests](di/#edit-mode-tests)

### Cloud save integration

Use this when players play on multiple devices, such as a phone and a tablet. Pass the save you fetched with your SDK to `GetCloudSyncStatus<T>()` to determine whether the device or the cloud has progressed since the last sync. For example, if the player progressed on the tablet and sent it to the cloud, and also progressed on the phone without syncing, it returns `Conflict`. Your game decides which one to use.

Even if device encryption is enabled, **the data Saven creates for the cloud is not encrypted**. Implement the transfer, and encryption if needed, in your app.

[Code examples for comparing, sending, and restoring](cloud-save/) · [Encrypting cloud transfers](cloud-save/#encryption)

## Guides by goal

### Saving and debugging

| Goal | Read |
| --- | --- |
| Save progress and settings separately | [Register multiple models](getting-started/) · [Save all and completion callbacks](getting-started/#saving-everything-at-once) |
| Wait for initialization on a loading screen | [Sync or async](getting-started/#which-one-to-use) · [Wait from another script](getting-started/#waiting-for-initialization-to-finish) |
| Use the recovery dialog | [Single-scene games](#using-the-recovery-dialog-in-a-single-scene-game) · [With a startup scene](#finishing-initialization-and-recovery-in-a-startup-scene) · [Testing in the Editor](#playing-directly-from-a-game-scene-in-the-editor) |
| Save at intervals or when the app pauses | [Auto-save settings and the before-save event](auto-save/) |
| Show the save count or time, or start over | [Save count and UTC time](getting-started/#getting-the-save-count-and-save-time-in-utc) · [Reset](getting-started/#checking-the-load-result-and-resetting) |
| Inspect values in the Editor, or keep states for testing | [Play Mode Preview](save-file-viewer/#play-mode-preview) · [Snapshots](save-file-viewer/#snapshots) |

### When saving fails or values don't come back

| Symptom or question | Where to look |
| --- | --- |
| Only some values don't come back | The default JsonUtility doesn't save properties or `Dictionary`. [Values that can be saved](serializers/#values-that-can-be-saved) |
| The game starts with initial values and can't save | Models waiting for recovery are not overwritten. [Checking load errors](getting-started/#when-a-save-is-corrupted) |
| Tell players about low storage or load failures | [Standard dialog settings](dialogs/) · [Messages in 32 languages](dialogs/#text-and-supported-languages) · [Your own game screens](dialogs/#showing-your-own-game-screens) |
| What happens if the app crashes while saving? | [Load and save flow diagrams](save-recovery/) · [How verification and backups work](data-safety/) |

### Setup, migration, and release details

| Goal | Read |
| --- | --- |
| Choose a save format | [Comparing JsonUtility, Newtonsoft.Json, MemoryPack, and MessagePack v3](serializers/) · [Custom formats](serializers/#custom-serializers) |
| Compare the load on real devices | [Frame time during auto-save](autosave-performance/) · [Load time](deserialization-performance/) |
| Carry over data from PlayerPrefs or a custom format | [Import old saves only the first time](importer/) |
| Change Saven's saved fields in an update | [Schema migration](schema-migration/) |
| Carry progress over to another device | [Compare, send, and restore with your cloud SDK](cloud-save/) |
| Encrypt files on the device | [iOS / Android device keys and AES-256-GCM](encryption/) · [Custom encryption](encryption/#custom-encryption) |
| Receive saves through DI | [VContainer](di/#vcontainer) · [Reflex](di/#reflex) |
| Manage file reads, writes, and recovery yourself | [Low-level API](advanced-api/) |
| Lock the save location and format before release | [Settings list](settings/) · [Release mode](settings/#release-mode) |

## Samples

You can import them from **Saven → Samples** in the Package Manager.

- Try saving, restarting, and backup recovery with [Save Test](https://github.com/IShix-g/Saven/blob/main/Packages/com.ishix.saven/Samples~/SaveTest/README.md)
- Follow values during Play with [ViewerPreview](https://github.com/IShix-g/Saven/blob/main/Packages/com.ishix.saven/Samples~/ViewerPreview/README.md)
- Check the recovery and low-storage screens with [Dialog Test](https://github.com/IShix-g/Saven/blob/main/Packages/com.ishix.saven/Samples~/DialogTest/README.md) ([step-by-step with screenshots](dialogs/#checking-the-display))
- Try DI integration with [VContainer Test](https://github.com/IShix-g/Saven/blob/main/Packages/com.ishix.saven/Samples~/VContainerTest/README.md) / [Reflex Test](https://github.com/IShix-g/Saven/blob/main/Packages/com.ishix.saven/Samples~/ReflexTest/README.md)

## Roadmap

We are considering the following. No dates have been set.

- [Support for PC (Windows / macOS) (Issue #13)](https://github.com/IShix-g/Saven/issues/13)
- [Support for MessagePack v4 (Issue #4)](https://github.com/IShix-g/Saven/issues/4) — v3 will continue to be supported
- [Saven Cloud (Issue #12)](https://github.com/IShix-g/Saven/issues/12) — A separate package for sending and receiving save data with Play Games Services and iCloud

## License

Saven is released under the [MIT License](https://github.com/IShix-g/Saven/blob/main/LICENSE.md).
