# Startup flows

Docs: https://saven.ishix-jp.com/getting-started/ · https://saven.ishix-jp.com/save-protection/

## Pick a startup setup

| Setup | Code | When to use |
| --- | --- | --- |
| ① Sync | `SavenManager.Initialize();` | Casual games. If backups can't recover a save, Saven starts over with defaults without asking the player (the original files are kept in `CorruptSaves/<ID>/`) |
| ② Async + recovery | `await SavenManager.InitializeAsync();` then `await SavenManager.RecoverPendingLoadsAsync();` | Progression games. The player chooses "Load again" or "Start over" |
| ③ Async + recovery + cloud | `InitializeAsync()` → your cloud restore → `RecoverPendingLoadsAsync()` | Long-running games or games with purchases. See `cloud-save.md` |

All three run automatic backup recovery first. They differ only when that fails. Call ② and ③ on the main thread, and hold gameplay until recovery finishes.

## Registering

- Register all types before initializing. Each type once, each with its own file name.
- To group registrations, use `SavenConfiguration` and pass it to `Initialize(configuration)` / `InitializeAsync(configuration)`. Use one static place (for example `GameSaves.Configuration` or a `RegisterSaves()` method) and share it between every startup path.
- `Register<T>(fileName, schemaVersion: 1)` needs `T : class, new()`. `Register<T>(fileName, Func<T> createDefault, schemaVersion: 1)` sets other defaults.

## Post-load normalization: `ISavenInitialize`

```csharp
[System.Serializable]
public sealed class Inventory : ISavenInitialize
{
    public List<string> ItemIds = new();
    [System.NonSerialized] HashSet<string> _owned;

    public void OnSavenInitialize()
    {
        ItemIds ??= new List<string>();        // can be null after loading even with an initializer
        _owned = new HashSet<string>(ItemIds); // rebuild non-saved fields
    }
}
```

- Called on the main thread each time a new model is prepared: initialization, import, recovery, cloud restore, reset. Not on save or `Get<T>()`.
- Not called when using `SaveSession<T>` directly.
- Never throw. Correct the values instead. A throw makes that model unusable, and the same save throws on every launch.

## Waiting

| API | Waits for |
| --- | --- |
| `await SavenManager.WhenInitializedAsync()` | Initialization started by another script (rethrows its exception) |
| `SavenManager.IsInitialized` | Check only. `false` before, during, and after a failed initialization |
| `SavenManager.OnInitialized(callback)` | Callback. Dispose the returned `IDisposable` to unregister |
| `await SavenManager.RecoverPendingLoadsAsync()` | The player's recovery choice. None of the above wait for this |

## Single-scene game with the recovery dialog

Other scripts' `Awake()` / `Start()` run while recovery waits, and they would see defaults. Expose one `Task` and make every reader await it:

```csharp
public sealed class SaveStartup : MonoBehaviour
{
    public Task Ready { get; private set; }

    void Awake() => Ready = LoadAsync();

    async Task LoadAsync()
    {
        if (!SavenManager.IsInitialized) // don't repeat when the scene is reopened
        {
            SavenManager.Register<PlayerProgress>("progress.dat");
            await SavenManager.InitializeAsync();
        }
        await SavenManager.RecoverPendingLoadsAsync();
    }
}

// In a reader:
async void Start()
{
    await _startup.Ready;
    if (this == null) return; // destroyed while waiting
    var progress = SavenManager.Get<PlayerProgress>();
}
```

`Update()` and button handlers also run before `Ready` completes. Guard them too.

## Startup scene (recommended when many scripts read saves)

Initialize and recover in `Loading`, then load `Game`. Scripts in `Game` can call `Get<T>()` in `Awake()` with no waiting.

```csharp
public sealed class LoadObject : MonoBehaviour
{
    static void RegisterSaves() => SavenManager.Register<PlayerProgress>("progress.dat");

    async void Awake()
    {
        try
        {
            DontDestroyOnLoad(gameObject);       // keeps a child loading Canvas across the scene change
            await Awaitable.NextFrameAsync();    // show the loading screen first
            RegisterSaves();
            await SavenManager.InitializeAsync();
            await SavenManager.RecoverPendingLoadsAsync();
            await SceneManager.LoadSceneAsync("Game", LoadSceneMode.Single);
            Destroy(gameObject);
        }
        catch (System.Exception error)
        {
            Debug.LogException(error); // exceptions don't escape async void
        }
    }

#if UNITY_EDITOR
    // Play directly from a game scene in the Editor: load synchronously instead.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void InitializeForDirectPlay()
    {
        if (SceneManager.GetActiveScene().name == "Loading")
            return;
        RegisterSaves();
        SavenManager.Initialize();
    }
#endif
}
```

- Direct Play uses sync initialization, so it cannot test the recovery dialog, cloud restore, or an async importer (sync `Initialize()` throws when one is registered). Test those from `Loading`.
- Alternative: an `AppBootstrapper` prefab in every scene with `[DefaultExecutionOrder(-1_000_000_100)]`, a static instance guard, an **Is Boot Scene** flag that runs the async flow, and sync `Initialize()` under `#if UNITY_EDITOR` otherwise. Its order must be earlier than any DI container.

## Load result

`SavenManager.GetState<T>().LoadStatus`:

| Value | Meaning |
| --- | --- |
| `NoSave` | No file; defaults (also right after a reset) |
| `Loaded` | Main file loaded |
| `RecoveredFromBackup` / `RecoveredFromTemporary` | Recovered automatically |
| `Imported` / `RestoredFromCloud` | From an importer / a cloud restore |
| `RecoveryPending` | Load failed; defaults are exposed and saving this model is blocked |
| `DefaultedAfterInvalidData` | Started over (sync auto start-over, or the player chose "Start over") |

## Reset

`Reset<T>()` (fire-and-forget, errors to Console) and `await ResetAsync<T>()` **delete the save**. Only after the player confirms. Read the new model after `ResetCompleted` or after the await. If the save is `RecoveryPending`, use the recovery choice instead.

## Save metadata

`SavenManager.TryGetSaveMetadata<T>(out long saveCount, out DateTime savedUtc)` after initialization, on the main thread. `false` if no file exists yet. Wait for `SaveAsync<T>()` first if you need the values of the save you just made.
