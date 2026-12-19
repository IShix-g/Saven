# Schema migration

Docs: https://saven.ishix-jp.com/schema-migration/

Use this when an update changes the shape of a model that Saven already saves. For data from PlayerPrefs or another format, use an Importer instead (`serializers.md`).

## Rules

- Keep the **same file name and serializer** as the old version.
- Raise `schemaVersion` on the current registration, then call `RegisterMigration` **after** `Register`.
- Omitting `fromSchemaVersion` means "from the previous version" (2 → from 1).
- Migrations are **not chained**. Register one conversion to the current model for each old version.
- Migrated data is written at the next save; the old file stays until then.
- Models with a registered migration load on the calling thread, not a worker thread.

## Rename a field (schema 1 → 2)

```csharp
[System.Serializable] public sealed class ProgressV1 { public int Gold; }
[System.Serializable] public sealed class ProgressV2 { public int Coins; }

var configuration = new SavenConfiguration();
configuration.Register<ProgressV2>("progress.dat", schemaVersion: 2);
configuration.RegisterMigration<ProgressV1, ProgressV2>(old => new ProgressV2 { Coins = old.Gold });
SavenManager.Initialize(configuration);
```

## Several versions back (current schema 3)

```csharp
var configuration = new SavenConfiguration();
configuration.Register<ProgressV3>("progress.dat", schemaVersion: 3);
configuration.RegisterMigration<ProgressV2, ProgressV3>(old => new ProgressV3 { Coins = old.Coins });
configuration.RegisterMigration<ProgressV1, ProgressV3>(old => new ProgressV3 { Coins = old.Gold }, fromSchemaVersion: 1);
SavenManager.Initialize(configuration);
```

Keep the old model classes in the project as long as old saves may exist.

## Fix values without changing the type

```csharp
configuration.Register<GameSettings>("settings.dat", schemaVersion: 2);
configuration.RegisterMigration<GameSettings, GameSettings>(old =>
{
    old.Volume = Mathf.Clamp01(old.Volume);
    return old;
});
```

## Failures

- A conversion that throws or returns `null`:
  - sync `Initialize()`: keeps the old files and starts over with defaults.
  - `InitializeAsync()`: `LoadStatus` becomes `RecoveryPending`, the original and backups are protected, and `RecoverPendingLoadsAsync()` shows the recovery dialog. Restarting the same version runs the same conversion, so a migration bug needs a fixed app version.
- With `SaveStore` directly: `store.RegisterMigration<ProgressV1, ProgressV2>(1, migrate)` before loading.

## Test

Save with the old version (for example `Gold = 100`), run the new version on the same save location, then check right after initialization:

```csharp
var state = SavenManager.GetState<ProgressV2>();
Debug.Log($"{state.LoadStatus} / Coins = {state.Model.Coins}");
```

Then save with the new version, restart, and check the value again.
