---
title: "Migrating from PlayerPrefs or Custom Formats"
---

An Importer reads old data only when there is no Saven save. Here, `level` in PlayerPrefs is carried over to `PlayerProgress` from the [Quick start](../#quick-start).

To change fields you already save with Saven, see [schema migration](../schema-migration/). To bring in data from another device, see [cloud integration](../cloud-save/).

## Moving from an old save

If the `progress.dat` created in the Quick start remains, the Importer is not called. To try it, register a file name you haven't used yet.

### 1. Implement the Importer

Read the old save, convert it to the current save model, and return it. If there is no old save, return `null`. If reading or conversion fails, throw an exception instead of returning `null` (this makes a retry possible).

```csharp
using Saven;
using UnityEngine;

public sealed class ImportLegacy : ISavenImporter<PlayerProgress>
{
    public PlayerProgress TryImport()
    {
        if (!PlayerPrefs.HasKey("level"))
            return null; // No old save → create a new one

        return new PlayerProgress { Level = PlayerPrefs.GetInt("level") };
    }
}
```

For an async Importer, implement `Task<T> TryImportAsync()` of `ISavenAsyncImporter<T>` in the same way.

### 2. Register it

Replace the registration and initialization at startup with the following code. Both sync and async Importers are registered with `WithImporter`.

```csharp
var configuration = new SavenConfiguration();
configuration.Register<PlayerProgress>("import-example.dat")
    .WithImporter(new ImportLegacy());
SavenManager.Initialize(configuration); // For an async Importer: await SavenManager.InitializeAsync(configuration);
```

### 3. Check with test data

In a test project with no old data, add the following before the registration code above. It creates a value only if `level` doesn't exist. Remove the preparation code after checking the import.

```csharp
if (!PlayerPrefs.HasKey("level"))
{
    PlayerPrefs.SetInt("level", 5);
    PlayerPrefs.Save();
}
```

After initialization, check `SavenManager.GetState<PlayerProgress>().LoadStatus`. If the import succeeds, it is `Imported`, and `SavenManager.Get<PlayerProgress>().Level` holds the value from the old data, which is 5 in the preparation example. Check it before running `Level++` from the Quick start.

## Choosing sync or async

When you use an async Importer, also change initialization to `await SavenManager.InitializeAsync(configuration)`.

| Initialization | Importer | Method to implement |
| --- | --- | --- |
| `Initialize()` or `InitializeAsync()` | Sync `ISavenImporter<T>` | `T TryImport()` |
| `InitializeAsync()` | Async `ISavenAsyncImporter<T>` | `Task<T> TryImportAsync()` |

For old saves that can be read on the spot, such as PlayerPrefs or local files, a sync Importer is enough. Use an async Importer only when you need to wait, for example for network communication.

Calling `Initialize()` with an async Importer registered causes an `InvalidOperationException`. A sync Importer also works with `InitializeAsync()`.

### Example of reading a file asynchronously

An example where the old data is UTF-8 JSON with a `Level` field. Pass `new ImportLegacyJson()` to `WithImporter` instead of `ImportLegacy`, and use `await SavenManager.InitializeAsync(configuration);`.

```csharp
using System.IO;
using System.Threading.Tasks;
using Saven;
using UnityEngine;

public sealed class ImportLegacyJson : ISavenAsyncImporter<PlayerProgress>
{
    public async Task<PlayerProgress> TryImportAsync()
    {
        var path = Path.Combine(Application.persistentDataPath, "legacy.json");
        string json;
        try
        {
            json = await File.ReadAllTextAsync(path);
        }
        catch (FileNotFoundException)
        {
            return null;
        }

        return JsonUtility.FromJson<PlayerProgress>(json)
            ?? throw new InvalidDataException("Could not convert the old save");
    }
}
```

If the old format has required fields or value ranges, validate them before returning.

## When the Importer is called

```mermaid
flowchart LR
    load["Read the main file,<br/>backups, and<br/>recoverable temporary file"] --> found{"Any of them?"}
    found -->|Yes| normal["Load the Saven save<br/>(the Importer is not called)"]
    found -->|None| importer["Call the Importer"]
    importer -->|Returned a model| imported["Save in Saven format<br/>LoadStatus: Imported"]
    importer -->|Returned null| create["Create a new save as usual"]
    importer -->|Sync initialization failed to import| defaults["Keep the legacy data and save defaults"]
    importer -->|Async initialization failed to import| pending["Prepare initial data<br/>LoadStatus: RecoveryPending<br/>Stop saving"]
    pending -->|"Load again<br/>with RecoverPendingLoadsAsync()"| load
```

1. Saven first reads the main file, backups, and any recoverable temporary file.
2. Only if none of them exist is the Importer called.
3. If a model is returned, it is saved in Saven format and `LoadStatus` becomes `Imported`. If `null` is returned, a new save is created as usual.

After a successful migration, a Saven save exists, so the Importer is not called.

## When it fails

- If an import fails during `Initialize()`, Saven leaves the legacy data intact and tries to save fresh defaults. Once the new save exists, the importer no longer runs on startup.
- Use `InitializeAsync()` to allow retries. A failed import sets `LoadStatus` to `RecoveryPending` and blocks saves for that model.
- The file name, processing stage, and exception are logged to the Unity Console.
- If you set a **Dialog Presenter** and call `await SavenManager.RecoverPendingLoadsAsync()` after initialization, "Load again" and "Start over" are shown. "Load again" starts over from getting the old data. [When `InitializeAsync()` completes](../getting-started/#sync-and-async-initialization)
- With your own game screen, pass the choice with `SavenManager.RecoverLoadAsync<T>()`. [Showing your own game screens](../dialogs/#showing-your-own-game-screens)

## Notes

- Keep old files in a location separate from Saven's save location, and don't change or delete them inside the Importer.
- Don't await `SavenManager.WhenInitializedAsync()` inside the Importer (initialization would never finish).

## Cloud save integration

Syncing after initialization has moved to [Cloud save integration](../cloud-save/). To carry over earlier cloud data, see [converting the old format](../cloud-save/#migrating-from-old-format-cloud-data).

### Encryption

See [encrypting cloud transfers](../cloud-save/#encryption).
