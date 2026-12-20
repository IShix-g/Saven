---
title: "Basics of Saving and Loading"
---

If you are new to Saven, start with [Installation](../#installation) and the [ready-to-run example](../#quick-start).

This page saves game progress and volume separately.

[Post-load initialization](#adding-post-load-initialization-to-models) · [How to save](#how-to-save) · [Checking for pending recovery](#when-a-save-is-corrupted) · [Sync and async initialization](#sync-and-async-initialization) · [Waiting for initialization](#waiting-for-initialization-to-finish)

- [Using the recovery dialog in a single-scene game](#using-the-recovery-dialog-in-a-single-scene-game)
- [Waiting for recovery in a startup scene](#waiting-for-recovery-in-a-startup-scene)
  - [Playing directly from a game scene in the Editor](#playing-directly-from-a-game-scene-in-the-editor)

## Flow

In addition to `PlayerProgress` from the [Quick start](../#quick-start), prepare a class for settings.

```csharp
[System.Serializable]
public sealed class GameSettings
{
    public float Volume;
}
```

At startup, on Unity's main thread, register all types and then initialize once. Replace the whole `Awake()` from the Quick start with the following method.

```csharp
void Awake()
{
    SavenManager.Register<PlayerProgress>("progress.dat");
    SavenManager.Register<GameSettings>("settings.dat", () => new GameSettings { Volume = 0.8f });
    SavenManager.Initialize();

    var progress = SavenManager.Get<PlayerProgress>();
    var settings = SavenManager.Get<GameSettings>();
    Debug.Log($"Level {progress.Level}, volume {settings.Volume}");

    progress.Level++;
    settings.Volume = 0.5f;
    SavenManager.SaveAll();
}
```

The first time, the volume is `0.8`; on the next launch after the save completes, it is `0.5`. `Get<T>()` returns the model in memory. `SaveAll()` saves progress and volume together and moves on without waiting for completion.

- If there is no save, a default model is created. To specify initial values, like the volume here, pass a factory function to `Register`.
- The default save location is `Application.persistentDataPath/Saven/<file name>`. Register each type only once, and use a different file name for each type. Keep registration in one place at startup so it is not repeated every time a scene is reopened.
- If backup recovery fails, synchronous `Initialize()` preserves the unreadable save and tries to save fresh defaults without prompting the player. Use `InitializeAsync()` to [offer recovery options](#when-a-save-is-corrupted).
- When a model is replaced by a reset, recovery, or cloud restore, get it again with `Get<T>()`.

:::note[When to use separate save models]
We recommend keeping related data such as the player’s level, coins, and inventory in a single model.

If you split this data across files, `SaveAll()` can succeed for some files and fail for others. For example, after buying an item, a player could reload the game to find that the coins are gone but the item is missing.

This example stores volume in `GameSettings`, separate from `PlayerProgress`, because you can save and restore volume independently of game progress.
:::

## Adding post-load initialization to models

To tidy up a loaded model before it is used, implement `ISavenInitialize` on the model. `OnSavenInitialize()` is called after Saven loads or creates the model, and before it becomes available through `Get<T>()` and similar APIs.

The main use is to fill in fields that have become `null`. Even if a field has an initializer (`= new()`), it can be `null` after loading. For example, when a field added later is read from an old save (depending on the serializer), or when the saved data contains `null`. You can also use it to rebuild fields that are not saved from the loaded values.

```csharp
using System.Collections.Generic;
using Saven;

[System.Serializable]
public sealed class Inventory : ISavenInitialize
{
    public List<string> ItemIds = new();

    [System.NonSerialized] HashSet<string> _owned;

    public void OnSavenInitialize()
    {
        // Even with an initializer, the loaded result can be null
        ItemIds ??= new List<string>();
        _owned = new HashSet<string>(ItemIds);
    }

    public bool Has(string id) => _owned.Contains(id);

    public void Add(string id)
    {
        if (_owned.Add(id))
            ItemIds.Add(id);
    }
}
```

It is called once each time a new model is prepared. It is not called when saving or each time `Get<T>()` is called.

| When it is called | Target model |
| --- | --- |
| Initialization | The loaded model. Initial data when there is no save, or when automatic recovery failed and the save is waiting for recovery |
| Import with an [Importer](../importer/) | The model imported from old data |
| "Load again" or "Start over" during recovery | The reloaded model, or new initial data |
| [Restoring from the cloud](../cloud-save/#checking-the-sync-state-and-restoring) | The model being restored |
| `Reset<T>()` / `ResetAsync<T>()` | New initial data |

- It is called on Unity's main thread. This is also true when loading on a worker thread with **Allow Worker Deserialization**.
- It applies to models registered with `SavenManager` and `SavenService`. It is not called when you use `SaveSession<T>` from the [low-level API](../advanced-api/) directly.

**Do not throw exceptions from `OnSavenInitialize()`; correct invalid values instead.** If an exception is thrown, Saven does not expose that model and does not save it.

- During initialization, `Initialize()` / `InitializeAsync()` fails. Initializing again starts over from loading, but the same save throws the same exception, so the game can no longer start.
- An error on an imported model counts as an import failure. Sync initialization starts over and async initialization waits for recovery.
- During recovery, a cloud restore, or a reset, that operation fails and the model is not replaced. A reset does not delete the save file, and a cloud restore does not save the received data.

## Saving everything at once

| API | Behavior |
| --- | --- |
| `Save<T>()` | Saves one model (does not wait for completion) |
| `SaveAll()` | Saves all registered models together (does not wait for completion) |
| `SaveAsync<T>()` / `SaveAllAsync()` | Performs the same saves as above in a form you can `await` until completion |
| `BeforeSaveAll` | An event called once right before saving everything. Use it to write game state back into models |
| `SaveCompleted` | An event raised when a save finishes. `true` on success |

Saving everything writes only after all models are ready. If an error occurs while preparing, nothing is written that time.

## How to save

### Save with Save in most cases

For everyday saves, use `Save<T>()`. To save all models together, use `SaveAll()`. You can call them the same way on a `SavenService` received through DI.

```csharp
SavenManager.Save<PlayerProgress>(); // Save only the progress
```

- It returns without waiting for completion. The write is not necessarily finished when the call returns.
- Failures are recorded with `Debug.LogException`. You can also receive the result through the `SaveCompleted` event. Add the following example as methods of a `MonoBehaviour`.

```csharp
void OnEnable() => SavenManager.SaveCompleted += OnSaved;
void OnDisable() => SavenManager.SaveCompleted -= OnSaved;

void OnSaved(System.Type type, bool succeeded)
{
    if (!succeeded)
        Debug.LogWarning($"Could not save {type.Name}");
}
```

### Waiting for completion with SaveAsync

In situations like these, `await` `SaveAsync<T>()` / `SaveAllAsync()`.

- When order matters, such as changing scenes or quitting the app after saving
- When your game needs to do something if the save fails

```csharp
await SavenManager.SaveAsync<PlayerProgress>();
UnityEngine.SceneManagement.SceneManager.LoadScene("Title"); // Change scenes after the save finishes
```

Failures are returned as exceptions from `await`.

```csharp
try
{
    await SavenManager.SaveAsync<PlayerProgress>();
}
catch (System.Exception error)
{
    Debug.LogException(error);
}
```

To show the [standard dialog](../dialogs/#enabling-dialogs) when a save fails, for example because storage is full, set these two items in the [settings window](../settings/#settings-window) (**Window → Saven → Settings → Dialogs**). They apply to both `Save` and `SaveAsync`.

- Set **Recovery Dialog Mode** to **Saven Default**.
- Set **Dialog Presenter** to **Canvas Prefab** or **UI Toolkit Prefab**.

### Getting the save count and save time in UTC

You can [compare local and cloud saves](../cloud-save/#choosing-the-value-to-compare) to see which is newer or check how much time has passed since the last save. After initialization, call `TryGetSaveMetadata<T>()` from the game thread. If you need the values of the save you just made, wait for `SaveAsync<T>()` to complete before getting them.

```csharp
if (SavenManager.TryGetSaveMetadata<PlayerProgress>(out var saveCount, out var savedUtc))
{
    Debug.Log($"Save #{saveCount}, UTC {savedUtc:O}");
}
```

If the file does not exist yet, it returns `false`. A corrupted header or a read error is reported as an exception. If the save was loaded from a backup, it returns the values of that backup. For [encrypted saves](../encryption/), only the header is authenticated and decrypted. The data itself is verified during a normal load. `SavenService`, used with DI, has the same API.

### Checking the time since the last save

Subtract `savedUtc` from the current UTC time to get the time since the last save. For example, if you launch the game at 10:00, last save at 11:00, and relaunch at 12:00, one hour has passed since the last save.

```csharp
if (SavenManager.TryGetSaveMetadata<PlayerProgress>(out _, out var savedUtc))
{
    var elapsed = System.DateTime.UtcNow - savedUtc;
    if (elapsed >= System.TimeSpan.Zero)
        Debug.Log($"{elapsed.TotalMinutes:F0} minutes since the last save");
}
```

This calculation uses the device clock, so changing the clock can affect the result.

## Checking the load result and resetting

After initialization, check `SavenManager.GetState<PlayerProgress>().LoadStatus`. Even if the level is at its initial value, you can tell a first launch apart from a save waiting for recovery.

| `SavenLoadStatus` | Load result |
| --- | --- |
| `NoSave` | No file; initial values are used. Also the state right after a reset |
| `Loaded` | The main file was loaded |
| `RecoveredFromBackup` / `RecoveredFromTemporary` | [Recovered from a backup or a temporary file](../data-safety/#automatic-recovery-on-load) |
| `Imported` / `RestoredFromCloud` | Imported from an old save, or restored from the cloud |
| `RecoveryPending` | Loading failed; [waiting for a choice of how to recover](../save-recovery/#loading-at-startup) |
| `DefaultedAfterInvalidData` | Started over automatically during sync initialization or after choosing “Start over” |

**A reset deletes the target save.** Call it after the player confirms the deletion. If the save is waiting for recovery, use the [recovery choice](../dialogs/#when-a-save-couldnt-be-loaded-at-startup) instead.

To request a reset without waiting, use the following call. Errors are logged to the Unity Console.

```csharp
SavenManager.Reset<PlayerProgress>();
```

Read the new model after `ResetCompleted` fires. To use the model immediately after the reset or handle errors yourself, await `ResetAsync<T>()`.

```csharp
await SavenManager.ResetAsync<PlayerProgress>();
var resetProgress = SavenManager.Get<PlayerProgress>();
Debug.Log($"Level after reset {resetProgress.Level}");
```

If you use cloud integration, also see [syncing after a reset](../cloud-save/#sync-points-and-resets).

## When a save is corrupted

If backup recovery fails, synchronous `Initialize()` preserves the unreadable save and tries to save fresh defaults without prompting the player.

Saven normally archives the originals under `CorruptSaves/<ID>/`. If archiving or writing fails, it tries `Recovery/` without replacing the original unless storage is full. If it still can’t write, the save remains pending for a [storage retry](../save-recovery/#retrying-the-save).

**To let the player choose or restore from the cloud, call `await SavenManager.InitializeAsync()` from the start.** Unresolved models expose defaults and block saving, resetting, and batch saves until recovery completes.

| API to check | Content |
| --- | --- |
| `GetState<T>().LoadStatus` | `RecoveryPending` means the save is waiting for recovery |
| `GetState<T>().PendingLoadError` | Why it could not be loaded |
| `HasPendingLoadRecovery` | `true` if at least one model is waiting for recovery |

If you set a **Dialog Presenter** and call `await SavenManager.RecoverPendingLoadsAsync()`, "Load again" and "Start over" are shown. You can call it with either **Recovery Dialog Mode**. In **Saven Default**, Saven tries its built-in dialog if the configured presenter is unavailable. If both fail, the task faults and the save stays protected. **Game Managed** requires a presenter for this call. [Standard dialog settings](../dialogs/#enabling-dialogs) · [Showing your own game screens](../dialogs/#showing-your-own-game-screens)

When recovery replaces `Model`, `GetState<T>().Reloaded` is called. Screens that hold the model should get it again here.

## Registering settings together

To group registrations, use `SavenConfiguration`. [DI](../di/), [schema migration](../schema-migration/), and [Importers](../importer/) are also registered this way.

```csharp
var configuration = new SavenConfiguration();
configuration.Register<PlayerProgress>("progress.dat");
SavenManager.Initialize(configuration);
```

## Sync and async initialization

The main question is **whether the game should start over automatically if a save can’t be recovered**. Both methods try to recover a corrupted file from backups first.

| Situation | Sync `Initialize()` | Async `InitializeAsync()` |
| --- | --- | --- |
| First launch with no save | Start with defaults | Start with defaults |
| The main file or a backup loads | Resume saved progress | Resume saved progress |
| Automatic recovery fails | Log an error and start over without prompting | Protect the original file and finish initialization with recovery pending |
| Saving afterward | Continue saving once the defaults are written | Writes to the affected model stay blocked until recovery succeeds |
| Screen updates while loading | Wait until loading finishes | Can continue with supported formats |

### Which one to use

Choose one of the following examples to replace `Awake()` in the [quick start](../#quick-start) script `SaveExample`.

**Choose sync initialization** if you want to start with defaults whenever recovery fails, for example when playing directly from a game scene in the Editor. Player builds behave the same way.

```csharp
void Awake()
{
    SavenManager.Register<PlayerProgress>("progress.dat");
    SavenManager.Initialize();
    var progress = SavenManager.Get<PlayerProgress>();
}
```

When starting over, Saven archives the originals in `CorruptSaves/<ID>/` and writes fresh defaults. If archiving or writing fails at the usual location, Saven keeps the original and tries **the same filename in `Recovery/`** unless storage is full. If it still can’t write, the save remains pending for a [storage retry](../save-recovery/#retrying-the-save).

**Choose async initialization** if the player might recover their progress by retrying, restoring a cloud save, or updating the game. [Configure a Dialog Presenter](../dialogs/#enabling-dialogs) before using this example. It waits for recovery before showing the player’s level.

```csharp
async void Awake()
{
    try
    {
        SavenManager.Register<PlayerProgress>("progress.dat");
        await SavenManager.InitializeAsync();
        await SavenManager.RecoverPendingLoadsAsync();
        var progress = SavenManager.Get<PlayerProgress>();
        Debug.Log($"Level {progress.Level}");
    }
    catch (System.Exception error)
    {
        Debug.LogException(error);
    }
}
```

:::caution[Initialization can finish while saving is still blocked]
`InitializeAsync()` alone won’t show a recovery dialog. While recovery is pending, `Get<T>()` returns defaults. A player could collect 30 coins and still be unable to save them.

**Always call `await SavenManager.RecoverPendingLoadsAsync()` before gameplay unless you handle recovery yourself.** If nothing needs recovery, the call completes without showing a dialog. Saving resumes when “Load again” succeeds or when “Start over” successfully writes fresh defaults.
:::

To keep other scripts from calling `Get<T>()` too early, [wait for recovery in a single scene](#using-the-recovery-dialog-in-a-single-scene-game) or [use a startup scene](#waiting-for-recovery-in-a-startup-scene).

### When to suggest a retry, restart, or update

The standard dialog offers “Load again” and “Start over”. If the player’s progress may still be recoverable, consider these options before suggesting a fresh start.

| Situation | What your game can do |
| --- | --- |
| A file is temporarily inaccessible | Try “Load again” first. If restarting the app is likely to restore access, keep the original data and ask the player to restart. |
| A bug in [schema migration](../schema-migration/#when-migration-happens-and-failures) | Restarting the same version runs the same conversion. Keep the save and ask the player to update to a fixed version before trying again. |
| A [cloud save is available](../cloud-save/#restoring-saves-that-failed-to-load) | Try a cloud restore before showing the standard dialog. A successful restore unblocks saving for that model. If the network request fails, check connectivity and retry. |

Use a [custom screen](../dialogs/#showing-your-own-game-screens) to suggest a restart or update. For example, “We couldn’t load your save. We haven’t overwritten your save. Please restart the app and try again.” **Use `InitializeAsync()` again on the next launch and wait for recovery before starting gameplay.** While `HasPendingLoadRecovery` is true, you can [inspect the error for each model](#when-a-save-is-corrupted).

### Loading time and importers

An async importer (`ISavenAsyncImporter<T>`) requires `InitializeAsync()`. Calling `Initialize()` throws even after initialization.

`InitializeAsync()` supports worker-thread loading with JsonUtility and Newtonsoft.Json when no schema migration is registered. You can toggle **Settings → Save Settings → Allow Worker Deserialization** (on by default). Other formats and migrations run on the main thread. [Compare load times on devices](../serializers/#speed-and-size) · [DI integration](../di/#initialization-flow)

## Waiting for initialization to finish

If another script started initialization, you can wait for loading and automatic recovery to finish as follows. If initialization has already finished, it moves on to the next line immediately.

```csharp
// Initialization is started by another script
await SavenManager.WhenInitializedAsync();
var progress = SavenManager.Get<PlayerProgress>();
```

To only check without waiting, use `SavenManager.IsInitialized`. It is `true` once initialization has completed, and `false` before it starts, while it is running, and after it fails.

To receive a callback, use `SavenManager.OnInitialized(callback)`. Dispose the returned `IDisposable`, for example in `OnDisable`, to unregister.

If initialization fails, the same exception is passed to those waiting on `WhenInitializedAsync()`.

**Neither method waits for the player's choice in the recovery dialog.** When using the standard dialog, also wait for `RecoverPendingLoadsAsync()` to complete after initialization.

## Using the recovery dialog in a single-scene game

Even if your startup code waits for recovery, other scripts' `Awake()` and `Start()` still run. For example, if the level is displayed before the player chooses "Load again", the model still holds the initial data, so it shows "Level 1".

```mermaid
sequenceDiagram
    participant Startup as SaveStartup
    participant Saven as SavenManager
    participant Player as Player
    participant Level as LevelDisplay
    Startup->>Saven: Awake(): initialize and RecoverPendingLoadsAsync()
    Saven->>Player: Show the recovery dialog
    Level->>Saven: Start(): Get() without waiting
    Saven-->>Level: Shows the initial data (Level 1) by mistake
    Player->>Saven: Chooses "Load again"
    Saven-->>Startup: Recovery completes (Ready completes)
    Startup-->>Level: If it awaits Ready, it resumes here
    Level->>Saven: Get()
    Saven-->>Level: Shows the recovered data
```

To prevent this, **make every script that uses save data wait until both initialization and recovery are finished**. In the following example, a `Task` that combines these two steps is named `Ready`, and each script `await`s it.

1. Prepare `PlayerProgress` from the [Quick start](../#quick-start) and [set up the Dialog Presenter](../dialogs/#enabling-dialogs). Remove `SaveExample` from the scene so registration and initialization are not duplicated.
2. Add the following `SaveStartup.cs` to a single empty GameObject. Keep it enabled from the start of the game.

```csharp
using System.Threading.Tasks;
using Saven;
using UnityEngine;

public sealed class SaveStartup : MonoBehaviour
{
    public Task Ready { get; private set; }

    void Awake()
    {
        Ready = LoadAsync();
    }

    async Task LoadAsync()
    {
        // Don't repeat registration and initialization when the same scene is reopened
        if (!SavenManager.IsInitialized)
        {
            SavenManager.Register<PlayerProgress>("progress.dat");
            await SavenManager.InitializeAsync();
        }

        await SavenManager.RecoverPendingLoadsAsync();
    }
}
```

3. Add the following `LevelDisplay.cs` to the GameObject that shows the level. Drag the GameObject from step 2 into the **Startup** field in the Inspector.

```csharp
using Saven;
using UnityEngine;

public sealed class LevelDisplay : MonoBehaviour
{
    [SerializeField] SaveStartup _startup = null;

    async void Start()
    {
        await _startup.Ready;
        if (this == null) return;

        var progress = SavenManager.Get<PlayerProgress>();
        Debug.Log($"Level {progress.Level}");
    }
}
```

`Ready` is prepared in `SaveStartup.Awake()`, so the scripts that use it wait in `Start()`. When recovery is needed, the level appears in the Console after the player chooses and recovery finishes.

The same wait is needed for inventory screens and code that restores the player's position. Even if you wait in `Start()`, `Update()` and button handlers still run, so make sure they don't use the data before recovery either.

If several scripts need to wait for recovery, consider [using a startup scene](#waiting-for-recovery-in-a-startup-scene). If starting over automatically is acceptable, you can use synchronous `Initialize()` alone.

## Waiting for recovery in a startup scene

Call the first scene to open `Loading` and the scene where the game is played `Game`. If you finish initialization and recovery in `Loading` before moving to `Game`, the game side can use save data from `Awake()` without writing any waiting code.

```mermaid
flowchart LR
    subgraph LoadingScene["Loading (startup scene)"]
        Init["InitializeAsync()"] --> Recover["RecoverPendingLoadsAsync()"]
    end
    subgraph GameScene["Game"]
        Use["Use save data<br>from Awake()"]
    end
    Recover -- "Load Game" --> Use
    Direct["Play directly from Game in the Editor"] -. "Sync Initialize()" .-> Use
```

The dotted line is the path when you press Play directly from `Game` in the Editor. See [Playing directly from a game scene in the Editor](#playing-directly-from-a-game-scene-in-the-editor).

[Set up the Dialog Presenter](../dialogs/#enabling-dialogs), register your types, and then call these in order.

```csharp
await SavenManager.InitializeAsync();
// If you use cloud integration, try restoring here.
await SavenManager.RecoverPendingLoadsAsync();
```

If you use cloud saves, try [restoring saves that failed to load](../cloud-save/#restoring-saves-that-failed-to-load) after `InitializeAsync()`.

`RecoverPendingLoadsAsync()` completes immediately if no save is waiting for recovery. If any are, it waits until all of them are resolved.

<details>
<summary>View sample code (move to the game scene while keeping the loading screen shown)</summary>

1. Prepare `PlayerProgress` from the [Quick start](../#quick-start), and add `Loading` and then `Game` to the scene list in the build settings. Remove `SaveExample`, and `SaveStartup` and `LevelDisplay` from the previous example, from `Game`.
2. Create an empty GameObject at the root of the `Loading` scene and attach the following `LoadObject.cs`. Put a Canvas for the loading screen under it as a child, and set its **Render Mode** to **Screen Space - Overlay**.
3. Set the **Dialog Presenter** by following the steps for the [standard recovery dialog](../dialogs/#enabling-dialogs). In this example, the game waits in `RecoverPendingLoadsAsync()` until all recovery is finished before moving to the game scene. Make sure the loading screen does not get in the way of showing or using the dialog.

```csharp
using Saven;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class LoadObject : MonoBehaviour
{
    [SerializeField] bool unloadUnusedAssets = false;

    static void RegisterSaves()
    {
        SavenManager.Register<PlayerProgress>("progress.dat");
    }

    async void Awake()
    {
        DontDestroyOnLoad(gameObject);

        // Show the loading screen first
        await Awaitable.NextFrameAsync();

        RegisterSaves();
        await SavenManager.InitializeAsync();
        await SavenManager.RecoverPendingLoadsAsync();

        await SceneManager.LoadSceneAsync("Game", LoadSceneMode.Single);

        if (unloadUnusedAssets)
            await Resources.UnloadUnusedAssets();

        Destroy(gameObject);
    }
}
```

With `DontDestroyOnLoad`, the child Canvas stays while scenes change. Deleting `LoadObject` together with its GameObject at the end also closes the loading screen. There is no need to repeat save registration or initialization in `Game`.

With `LoadSceneMode.Single`, Unity frees unused assets automatically. Normally leave **Unload Unused Assets** off, and turn it on only if you need extra freeing after the transition.

</details>

To show the level in the game scene, add the following `GameLevelDisplay.cs` to an empty GameObject in `Game`. It needs neither a reference to the startup code nor `await`.

```csharp
using Saven;
using UnityEngine;

public sealed class GameLevelDisplay : MonoBehaviour
{
    void Awake()
    {
        var progress = SavenManager.Get<PlayerProgress>();
        Debug.Log($"Level {progress.Level}");
    }
}
```

### Playing directly from a game scene in the Editor

A startup scene keeps the game code simple. However, if you open `Game` and press Play as is, the initialization that should happen in `Loading` is skipped.

So that you don't have to reopen `Loading` every time, **load with the sync `Initialize()` only when Play starts from a scene other than `Loading` in the Editor**. The sync version doesn't move on until loading is finished, so the `GameLevelDisplay` above works as is.

1. Open "View sample code" above and prepare `LoadObject.cs`.
2. Add the following code inside the `LoadObject` class. Paste it below `RegisterSaves()` and before `Awake()`. You don't need to add `LoadObject` to `Game`.

```csharp
#if UNITY_EDITOR
[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
static void InitializeForDirectPlay()
{
    // When Play starts from the startup scene, leave it to the normal startup flow
    if (SceneManager.GetActiveScene().name == "Loading")
        return;

    RegisterSaves();
    SavenManager.Initialize();
}
#endif
```

3. Open only `Game`, press Play, and check that the saved level (1 the first time) appears in the Console. If you rename the scenes, change `"Loading"` above and `LoadSceneAsync("Game", ...)` to match. Even with multiple game scenes, this code runs whenever Play starts from a scene other than `Loading`.

The part inside `#if UNITY_EDITOR` is not included in builds. With [`BeforeSceneLoad`](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/RuntimeInitializeLoadType.BeforeSceneLoad.html), it runs once when Play starts, before `Awake()` in the first scene. Both paths use the same `RegisterSaves()`, so when you add a type to save, you change only one place.

| What you want to check | Scene to start Play from |
| --- | --- |
| Level display or character movement | Play directly from `Game` |
| Recovery dialog, restoring from the cloud, scene transitions | Play from `Loading` |

Direct Play logs an error and starts over with fresh defaults if backup recovery fails. Saven preserves the original data. To test the recovery dialog or a cloud restore, **start from `Loading` first**. Also start from `Loading` if you use an [async Importer](../importer/).

<details>
<summary>Option: place an AppBootstrapper in every scene</summary>

This approach gathers initialization needed only once for the whole game (Saven, shared plugins, and so on) into an `AppBootstrapper` placed in each scene. One component handles both the startup scene flow and direct Play. With this approach, `LoadObject` and the `InitializeForDirectPlay()` above are not needed.

1. Attach the following `AppBootstrapper.cs` to an empty GameObject and make it a Prefab. Don't put other components on the same GameObject.
2. Place the Prefab at the root of every scene in the build's scene list, and turn on **Is Boot Scene** only for the instance in `Loading`.

- **`Loading`**: Loads saves asynchronously, waits for recovery, and then loads `Game`.
- **Other scenes**: If the game has gone through `Loading`, it is deleted without doing anything. Only when Play starts directly in the Editor does it load synchronously.

```csharp
using System;
using Saven;
using UnityEngine;
using UnityEngine.SceneManagement;

// Run Awake() before other scripts (a value that also runs before DI containers)
[DefaultExecutionOrder(-1_000_000_100)]
public sealed class AppBootstrapper : MonoBehaviour
{
    [SerializeField] bool _isBootScene;

    static AppBootstrapper s_instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetInstance() => s_instance = null;

    static void RegisterSaves()
    {
        SavenManager.Register<PlayerProgress>("progress.dat");
    }

    void Awake()
    {
        if (s_instance != null)
        {
            Destroy(gameObject);
            return;
        }

        s_instance = this;
        DontDestroyOnLoad(gameObject);

        if (_isBootScene)
            Boot();
        else
            InitializeForDirectPlay();
    }

    async void Boot()
    {
        try
        {
            RegisterSaves();
            await SavenManager.InitializeAsync();
            await SavenManager.RecoverPendingLoadsAsync();
            // Also wait here for other one-time initialization, such as shared plugins
            await SceneManager.LoadSceneAsync("Game");
        }
        catch (Exception error)
        {
            Debug.LogException(error);
        }
    }

    static void InitializeForDirectPlay()
    {
#if UNITY_EDITOR
        // Load synchronously only when Play starts directly from a game scene in the Editor
        RegisterSaves();
        SavenManager.Initialize();
#endif
    }
}
```

- **Execution order**: Scripts in `Game` use save data in `Awake()`, so `AppBootstrapper`'s `Awake()` must run before them. Unlike the approach above that uses `BeforeSceneLoad`, this one guarantees the order with `DefaultExecutionOrder`.
- **Forgetting to place it**: If you press Play directly in the Editor on a scene where you forgot to place `AppBootstrapper`, an exception is thrown where save data is used, so you notice right away. Builds always start from `Loading`, so forgetting it doesn't change their behavior.
- **Scene names**: Whether a scene is the startup scene is determined by **Is Boot Scene**, not the scene name, so adding scenes requires no code changes.

When combining this with DI, see [DI integration](../di/#when-using-appbootstrapper).

</details>

## How saving works

In a manual save, the values to save are extracted on the main thread, and the file is usually written in the background. On WebGL, in the Editor when not playing, and while paused, the write is synchronous. Additional save requests during a save wait until the previous write finishes, and waiting requests are merged into one.

For how files are swapped and verified after writing, see [How backups and verification work](../data-safety/).

## Choosing a serializer

The default is JsonUtility. To save a `Dictionary` as JSON, consider Newtonsoft.Json; if processing time or size matters, consider MemoryPack or MessagePack v3. Check the [values that can be saved](../serializers/#values-that-can-be-saved) and the [comparison on real devices](../serializers/#speed-and-size), then lock the format in [Release mode](../settings/#release-mode) before release.

## Installing a fixed version

Append `#` and the release tag or commit hash you want to use to the end of the [Git URL for installation](../#installation).

## AI coding skill

Saven includes a skill for AI coding agents. With the skill loaded, an agent writes code for registering models, initializing, saving, recovery, auto-save, schema migration, and DI integration the way Saven expects.

Unity AI Assistant discovers the skill in the package automatically, so no setup is needed. For Claude Code and other external coding agents, select **Window > Saven > Copy AI Skill** in the Unity Editor and choose a destination folder.

- The skill is copied to `.claude/skills/saven/` and `.agents/skills/saven/` under the chosen folder, and the result is reported in the Console. Usually you choose the Unity project root (the parent of `Assets/`). When Saven finds a parent Git repository, select **Open Git Root** in the first dialog to start the folder picker at its root. The folder you choose is remembered for next time.
- Commit the copied folders to your repository so that everyone on the team uses the same skill.
- After updating Saven, run the menu again. If the copied skill is older than the installed Saven package, the Editor warns in the Console at startup.
- Running the menu again replaces both `saven/` folders, including files removed from the new version. Put project-specific instructions in a separate skill or file.

## Related

- [Auto-save](../auto-save/)
- [DI integration](../di/)
- [Dialogs when saving fails](../dialogs/)
