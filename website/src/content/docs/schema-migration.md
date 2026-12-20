---
title: "Schema Migration"
---

Schema migration lets you keep loading saves from older versions even when an update changes the shape of the save model.

For problems caused by reordering enums or adding stages, and how to test updating from an older version, see [Will Your Update Break Old Saves? What to Check Before Release](../save-migration/).

When moving to Saven for the first time from PlayerPrefs or similar, use an [Importer](../importer/).

**Keep the file name and save format the same**, raise the schema number, and register a conversion. The converted data is written at the next save. If there are multiple old versions, [register a conversion for each source version](#migrating-from-several-versions-back).

## Example: renaming `Gold` to `Coins`

Prepare a model for schema 1 and a model for schema 2.

```csharp
[System.Serializable]
public sealed class ProgressV1
{
    public int Gold;
}

[System.Serializable]
public sealed class ProgressV2
{
    public int Coins;
}
```

Register the current model with the new schema number, and register the conversion from the old model with `RegisterMigration`.

```csharp
var configuration = new SavenConfiguration();
configuration.Register<ProgressV2>("progress.dat", schemaVersion: 2);
configuration.RegisterMigration<ProgressV1, ProgressV2>(
    old => new ProgressV2 { Coins = old.Gold });
SavenManager.Initialize(configuration);
```

If a schema 1 save exists, it is converted to `ProgressV2` at startup. For testing, save `Gold = 100` with the old version, launch the new version with the same save location, and run the following code right after initialization.

```csharp
var state = SavenManager.GetState<ProgressV2>();
Debug.Log($"{state.LoadStatus} / Coins = {state.Model.Coins}");
```

Once you see `Coins = 100`, save with the new version, restart, and check that the same value is loaded.

## Rules

- Call `RegisterMigration` after `Register` for the current model.
- Use the same file name and serializer as the old version.
- If you omit the source version, the migration is from the previous schema (1 if the current one is 2).

## Migrating from several versions back

Conversions are not chained automatically, so register a "conversion to the current model" for each old schema. Specify the source with `fromSchemaVersion`.

```mermaid
flowchart LR
    v1["Old schema 1<br/>ProgressV1"] -->|"Conversion from V1 to V3"| v3["Current schema 3<br/>ProgressV3"]
    v2["Old schema 2<br/>ProgressV2"] -->|"Conversion from V2 to V3"| v3
    v1 -.-x|"Not chained as<br/>V1 → V2 → V3"| v2
```

For example, to change the money to a `long` in schema 3, add the following class.

```csharp
[System.Serializable]
public sealed class ProgressV3
{
    public long Coins;
}
```

Replace the schema 2 registration and initialization with the following.

```csharp
var configuration = new SavenConfiguration();
configuration.Register<ProgressV3>("progress.dat", schemaVersion: 3);
configuration.RegisterMigration<ProgressV2, ProgressV3>(
    old => new ProgressV3 { Coins = old.Coins });
configuration.RegisterMigration<ProgressV1, ProgressV3>(
    old => new ProgressV3 { Coins = old.Gold }, fromSchemaVersion: 1);
SavenManager.Initialize(configuration);
```

## Fixing values without changing the type

You can specify the same type for both type arguments. The following example keeps the volume of [GameSettings](../getting-started/#flow) within 0–1.

```csharp
var configuration = new SavenConfiguration();
configuration.Register<GameSettings>("settings.dat", schemaVersion: 2);
configuration.RegisterMigration<GameSettings, GameSettings>(old =>
{
    old.Volume = Mathf.Clamp01(old.Volume);
    return old;
});
SavenManager.Initialize(configuration);
```

## When migration happens and failures

- When the save is loaded, the old file stays as it is. It is rewritten with the new schema the next time you save.
- If a conversion throws or returns `null`, synchronous `Initialize()` preserves the old files and starts over with fresh defaults.
- To retry migration or let the player choose, use `InitializeAsync()`. A failed migration sets `RecoveryPending` and protects the original save and backups. Configure a **Dialog Presenter** and call `RecoverPendingLoadsAsync()` to show the [recovery dialog](../dialogs/#when-a-save-couldnt-be-loaded-at-startup).
- Saves with a registered migration are loaded on the thread that called initialization, not on a worker thread.

When using [`SaveStore`](../advanced-api/#savestore) directly, call `store.RegisterMigration<ProgressV1, ProgressV2>(1, migrate)` before loading.
