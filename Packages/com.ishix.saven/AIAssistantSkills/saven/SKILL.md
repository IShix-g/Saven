---
name: saven
description: Use when writing or changing Unity code that saves or loads game data with Saven (com.ishix.saven) — defining save models, registering and initializing them, saving, resetting, handling corrupted saves and the recovery dialog, auto-save, schema migration, or injecting SaveState<T> with VContainer / Reflex.
---

# Saven

Saven is a Unity plugin (Unity 6000.0+, iOS 13+, Android API 23+) that stores C# model classes as files on the device and loads them on the next launch. It verifies files after saving, keeps backups, recovers corrupted saves, and can show recovery and low-storage dialogs.

- Namespace: `Saven`. If the game uses its own asmdef, add a reference to `Saven`.
- Docs: https://saven.ishix-jp.com/ · API reference: https://saven.ishix-jp.com/api/
- Settings live in `Assets/Resources/SavenSettings.asset` (**Window → Saven → Settings**). Serializer, save folder, encryption, auto-save, and dialogs are configured there, not in code.

## Minimal usage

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
    void Awake()
    {
        // Register every type once, then initialize once, on the main thread.
        SavenManager.Register<PlayerProgress>("progress.dat");
        SavenManager.Initialize();

        var progress = SavenManager.Get<PlayerProgress>(); // model in memory, not a file read
        progress.Level++;
        SavenManager.Save<PlayerProgress>();               // does not wait for the write
    }
}
```

- `Register<T>(fileName)` creates `new T()` when there is no save. Pass a factory for other defaults: `Register<GameSettings>("settings.dat", () => new GameSettings { Volume = 0.8f })`.
- Files go to `Application.persistentDataPath/Saven/<fileName>` by default.
- To group registrations (needed for DI, migrations, importers), use `SavenConfiguration` and pass it to `Initialize(configuration)` / `InitializeAsync(configuration)`.

## Key types

| Type | Role |
| --- | --- |
| `SavenManager` | Static entry point: `Register`, `Initialize` / `InitializeAsync`, `Get<T>`, `GetState<T>`, `GetStatePart<TParent, TPart>`, `Save<T>`, `SaveAll`, `SaveAsync<T>`, `SaveAllAsync`, `Reset<T>`, `ResetAsync<T>`, `RecoverPendingLoadsAsync`, `WhenInitializedAsync`, `IsInitialized`, `HasPendingLoadRecovery`, `IsSaving`, `SavingStateChanged` |
| `SavenConfiguration` | Groups `Register<T>(...)` and `RegisterMigration<TOld, T>(...)` before initialization |
| `SaveState<T>` | Per-type state: `Model`, `GetPart<TPart>`, `LoadStatus`, `PendingLoadError`, events `BeforeSave`, `SaveCompleted`, `Reloaded`, `ResetCompleted` |
| `SaveStatePart<T>` | Keep this handle and read `.Model` for the current child after a reset or restore. The parent owns the save file and events. |
| `SavenLoadStatus` | `NoSave`, `Loaded`, `RecoveredFromBackup`, `RecoveredFromTemporary`, `Imported`, `RestoredFromCloud`, `RecoveryPending`, `DefaultedAfterInvalidData` |
| `SavenService` | Instance version of the manager; `SavenManager.GetInitializedService()` returns it for DI |
| `ISavenInitialize` | Implement on a model to run `OnSavenInitialize()` after it is loaded or created |

## Saving

| Call | Use it when |
| --- | --- |
| `Save<T>()` / `SaveAll()` | Everyday saves at natural breaks (stage clear, checkpoint). Returns immediately; failures go to `Debug.LogException` and `SaveCompleted` |
| `await SaveAsync<T>()` / `await SaveAllAsync()` | Order matters (save, then change scene or quit), or the game must react to a failure (exceptions are thrown from `await`) |

- `Get<T>()` changes only memory. Nothing is written until a save runs.
- Do not save every frame. Put the value in the model, then save at a break.
- Keep data that must stay consistent (level, coins, inventory) in **one** model. Separate models can be saved partially.
- `SavenManager.BeforeSaveAll` runs right before every save-all (manual, interval, pause, quit). Use it to copy game-side values into models. For single-model saves, use `GetState<T>().BeforeSave`.
- Auto-save (interval, on pause, on quit) is configured in Settings. Don't build your own timer.

## Initialization: sync or async

| | `Initialize()` | `await InitializeAsync()` |
| --- | --- | --- |
| Backup recovery fails | Archives the bad file, logs an error, starts over with defaults | Protects the file, finishes with `LoadStatus == RecoveryPending`, saving for that model is blocked |
| Async importer (`ISavenAsyncImporter<T>`) | Throws | Supported |
| Worker-thread deserialization | No | JsonUtility and Newtonsoft.Json can use a worker when **Allow Worker Deserialization** is enabled, the model has no migrations and the store has no protector. See [platform limits](references/serializers.md). |

With `InitializeAsync()`, **always** follow it with recovery before gameplay:

```csharp
await SavenManager.InitializeAsync();
// Optional: try a cloud restore here.
await SavenManager.RecoverPendingLoadsAsync(); // shows "Load again" / "Start over" only if needed
```

- `InitializeAsync()` alone never shows a dialog. While recovery is pending, `Get<T>()` returns defaults and saves for that model are blocked, so progress the player makes is lost.
- `WhenInitializedAsync()` and `OnInitialized(...)` wait for initialization only, **not** for the recovery choice.
- Other scripts' `Awake()` / `Start()` run while recovery waits. Either make every script that reads saves await a shared "ready" `Task`, or do initialization + recovery in a startup scene (`Loading`) and load the game scene afterwards.
- For Editor Play directly from a game scene, a common pattern is `#if UNITY_EDITOR` + `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]` that calls sync `Initialize()` when the active scene is not the startup scene. Share one registration method between both paths.

## Rules and pitfalls

- **Register each type once, with a unique file name, before initializing.** Don't re-register when a scene is reopened; guard with `SavenManager.IsInitialized` or register in one startup place.
- **Initialize once, on Unity's main thread.**
- **Read the model again after it is replaced.** Reset, recovery, and cloud restore replace `Model`. Don't cache the model instance across those; read `state.Model` or `Get<T>()` again, or listen to `Reloaded` / `ResetCompleted`.
- **`Reset<T>()` deletes the save.** Call it only after the player confirms. Use `await ResetAsync<T>()` if you need the new model right away.
- **Never throw from `OnSavenInitialize()`.** Fix invalid values instead (for example `Items ??= new List<string>();`). A throw makes initialization fail on every launch.
- **Fields with initializers can still be `null` after loading.** Normalize them in `OnSavenInitialize()`.
- **The serializer decides what is saved.** The default JsonUtility saves `public` fields and `[SerializeField]` fields only — not properties, `Dictionary`, or multidimensional arrays — and nested classes need `[Serializable]`. Missing members fail silently.
- **Release mode locks Save Folder Name, Serializer and Encrypt Local Saves.** Changing the folder or serializer can prevent Saven from finding or reading existing saves.
- **On iOS and Android, Saven reads the file header to detect encryption.** Turning device encryption on or off changes how Saven writes the next save. Reading an encrypted save still requires the original device key.
- **Changing a saved model's shape after release needs a schema migration**: keep the same file name and serializer, raise `schemaVersion`, register `RegisterMigration<TOld, TNew>`. Migrations are not chained; register one per old version with `fromSchemaVersion`.
- **Moving from PlayerPrefs or a custom format** is an Importer, not a migration.
- **No auto-save runs while any model is `RecoveryPending`.**

## DI (VContainer / Reflex)

Containers are built in `Awake()` and cannot wait for Saven. Finish `InitializeAsync()` + `RecoverPendingLoadsAsync()` in a startup scene, then register in the game scene:

```csharp
// VContainer (using Saven.Integrations.VContainer)
protected override void Configure(IContainerBuilder builder)
{
    var saves = SavenManager.GetInitializedService(); // throws if Saven is not initialized
    builder.RegisterSaveState<PlayerProgress>(saves);  // or builder.RegisterAllSaveStates(saves)
    builder.Register<PlayerProgressService>(Lifetime.Singleton);
}
```

Services take `SaveState<T>` in the constructor and read `state.Model` each time. For child models (`RegisterSaveStatePart`), Reflex, and Edit Mode tests, see `references/di.md`.

## Where to read more

| Topic | Read |
| --- | --- |
| Startup flows, recovery dialog, single-scene vs. startup scene | `references/setup.md` |
| VContainer / Reflex details, Edit Mode tests | `references/di.md` |
| Auto-save settings, save events, and saving indicators | `references/auto-save.md` |
| Changing saved fields after release | `references/schema-migration.md` |
| Corrupted saves, recovery, dialogs, low storage | `references/recovery.md` |
| Cloud save integration | `references/cloud-save.md` |
| Encryption | `references/encryption.md` |
| Serializers and importers from PlayerPrefs | `references/serializers.md` |
| Exact signatures | https://saven.ishix-jp.com/api/ |
