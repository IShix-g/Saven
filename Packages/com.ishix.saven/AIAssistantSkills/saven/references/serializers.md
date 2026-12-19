# Serializers and importers

Docs: https://saven.ishix-jp.com/serializers/ · https://saven.ishix-jp.com/importer/

## Choosing a format

Set in **Window → Saven → Settings → Serializer**, not in code. **Never change it after release**; existing saves become unreadable. Lock it with Release mode.

| Format | Package | Saved members | Model requirements |
| --- | --- | --- | --- |
| JsonUtility (default) | none | `public` fields, `[SerializeField]` fields | `[Serializable]` on the model and nested classes. No properties, `Dictionary`, or multidimensional arrays |
| Newtonsoft.Json | `com.unity.nuget.newtonsoft-json` 3.0.2+ | `public` fields and properties | `Dictionary` works |
| MemoryPack | `com.cysharp.memorypack` 1.22.0+ (+ NuGet) | per MemoryPack | `[MemoryPackable]` and `partial`, also on nested custom classes |
| MessagePack v3 | `com.github.messagepack-csharp` 3.1.12+ (+ NuGet) | `[Key(n)]` members | `[MessagePackObject]`. Never change key numbers after release |

Unsupported members are often skipped **silently**. When a value doesn't come back, check the serializer first.

Pixel 3a, 10,000 items: JsonUtility 680 KB / 58 ms load / 56 ms save stall; MemoryPack 330 KB / 18 ms / 10 ms. JSON saves of that size drop frames. Prefer MemoryPack for large data.

```csharp
[System.Serializable]             // keep so JsonUtility works for the Editor override
[MemoryPack.MemoryPackable]
public sealed partial class PlayerProgress
{
    public int Level = 1;
}
```

- **Editor Serializer Override** saves a different format and file in the Editor only (JSON → readable `<file>.editor.json`). Set it to **None** to test the build's format.
- During `InitializeAsync()`, JsonUtility and Newtonsoft.Json can deserialize on a worker thread when **Allow Worker Deserialization** is enabled, the model has no registered migrations and the store has no `ISaveProtector`. This also requires a current synchronization context and worker thread support (unavailable in WebGL builds).
- On iOS and Android players, Saven supplies a device protector even when **Encrypt Local Saves** is off so it can read previously encrypted saves. JSON deserialization stays on the calling thread. A custom protector has the same effect on any platform.
- Custom format: a `[Serializable]` concrete class with a public parameterless constructor implementing `ISavenSerializer` (`FormatId`, `Serialize<T>`, `Deserialize<T>`) in a runtime assembly. `FormatId` is 1–255 UTF-8 bytes and must never change.

## Importers: first-time migration from PlayerPrefs or a custom format

An importer runs **only when no Saven save exists** (no main file, backup, or recoverable temporary file). For changes to models already saved by Saven, use a schema migration.

```csharp
public sealed class ImportLegacy : ISavenImporter<PlayerProgress>
{
    public PlayerProgress TryImport()
    {
        if (!PlayerPrefs.HasKey("level"))
            return null;                       // no old data → normal new save
        return new PlayerProgress { Level = PlayerPrefs.GetInt("level") };
        // throw (don't return null) when reading or converting fails, so it can be retried
    }
}

var configuration = new SavenConfiguration();
configuration.Register<PlayerProgress>("progress.dat").WithImporter(new ImportLegacy());
SavenManager.Initialize(configuration);
```

- Async: implement `ISavenAsyncImporter<T>.TryImportAsync()` and use `InitializeAsync()`. Sync `Initialize()` throws `InvalidOperationException` when an async importer is registered. Use async only when you must wait (for example network).
- Success: saved in Saven format, `LoadStatus == Imported`; the importer never runs again.
- Failure: sync `Initialize()` keeps the legacy data and saves defaults; `InitializeAsync()` sets `RecoveryPending` ("Load again" re-runs the importer).
- Don't modify or delete the old data inside the importer, and keep it outside Saven's save folder.
- Don't await `WhenInitializedAsync()` inside an importer; initialization would never finish.
