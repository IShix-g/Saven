---
title: "Will Your Update Break Old Saves? What to Check Before Release"
description: "Coins vanish after an update, a sword turns into another item, new stages throw errors. Learn how to design saves that carry over, migrate data across several versions with Saven, and test updates on real devices."
---

**Be careful with save data, especially after release.** During development, you can delete it and start fresh. Once the game is out, players' devices hold progress saved by older versions.

For example, you add 50 stages to a 100-stage game, and the stage select screen starts throwing errors, but only for players who updated from the old version. A new game creates an array for 150 stages, while old saves only have 100. On your development device, where you reinstalled the app, it never happens.

**To test an update, you need a save made with the previous version.** This article shows how to convert old saves into the new shape so progress carries over.

## Which changes affect save data?

Start by checking where the new version reads each old value from, and how it interprets it.

| What you changed | What can happen with old saves |
| --- | --- |
| Added a field | The new field stays empty, and opening a screen throws an exception |
| Removed a field | Saving again erases information another feature still needed |
| Renamed a field or changed its type | Coins reset to the default, or loading fails |
| Added or reordered stages | Array index out of range, or clear records land on the wrong stage |
| Changed enum order or item IDs | A saved sword turns into a different item |
| Changed the save folder or file name | [The old file can't be found](../save-data-location/) |
| Changed the serializer | [The old format can't be read](../serializers/) |
| Lost access to the encryption key | [The file is there but can't be decrypted](../save-encryption/) |

If the file can't be found, check the save location first. If it can't be decrypted, check the key. The rest of this article assumes the old data can be read.

## Renaming Gold to Coins made the coins disappear

Version 1.0 saved the level and money like this:

```json
{"Level":35,"Gold":12800}
```

In version 1.1, you standardize the currency name and rename the saved field from `Gold` to `Coins`. With formats that match values by field name, a new version that doesn't know the old name may load it like this:

| Value on screen | Before update | After update |
| --- | ---: | ---: |
| Level | 35 | 35 |
| Coins | 12,800 | 0 |

If the game saves now, the next launch finds a file with 0 `Coins`. First, ask whether changing only the display name is enough. The screen can say "Coins" while the saved field stays `Gold`.

If you do rename the saved field, read `Gold` from the old class and assign it to `Coins` in the new one. Converting old records into a new structure like this is called *migration*.

## Adding an enum value turned swords into potions

**Give every value of a serialized enum an explicit number from the start. Never change a number once it's used, and don't reuse the number of a removed value.**

This isn't just about save data. If you set a treasure chest's contents to `Sword` in Unity's Inspector and save it in a scene or prefab, changing what the [enum's numbers](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/SerializedPropertyType.Enum.html) mean will make the chest drop a different item. It can happen even before your first release.

Say item types are saved as integers. With this definition, `Potion` is 0, `Sword` is 1, and `Shield` is 2.

```csharp
public enum ItemType { Potion, Sword, Shield }
```

To list healing items together, you add `HiPotion` right after `Potion`.

```csharp
public enum ItemType { Potion, HiPotion, Sword, Shield }
```

Loading the old numbers in the new version changes their meaning:

| Saved integer | Old version | New version |
| ---: | --- | --- |
| 0 | Potion | Potion |
| 1 | Sword | HiPotion |
| 2 | Shield | Sword |

Every number is still valid, so no load error will warn you. If your enum already relies on automatic numbering, look up each value as it was before your change and write it into the code. Give the new `HiPotion` the unused number 3.

```csharp
// Stored in save data, scenes, and prefabs. Never change or reuse existing numbers.
public enum ItemType
{
    Potion = 0,
    HiPotion = 3,
    Sword = 1,
    Shield = 2
}
```

`HiPotion` is second in the list, but its saved value is 3. With the numbers and the comment in place, the next person who edits this code can see that renumbering from the top would break existing data.

To test, check both the inventory of a player who had a sword in the old version and a chest set up in a prefab from before the change.

## Growing clear records from 100 stages to 150

Back to the opening example. Even if the new version declares `new bool[150]`, loading an old save replaces it with the saved 100-entry array. Code that only checks for `null` won't catch this.

If you keep the existing stage order and add new stages at the end, extend the array only when the loaded one is too short. With Saven, a save management library, the class you save can implement [ISavenInitialize](../getting-started/#adding-post-load-initialization-to-models) to handle this before any screen uses the values.

```csharp
[System.Serializable]
public sealed class StageProgress : Saven.ISavenInitialize
{
    const int StageCount = 150;
    public bool[] ClearedStages = new bool[StageCount];

    public void OnSavenInitialize()
    {
        if (ClearedStages == null || ClearedStages.Length < StageCount)
            System.Array.Resize(ref ClearedStages, StageCount);
    }
}
```

If stage 1 is stored at index 0, check these three things:

- Clear status up to stage 100 (index 99) is unchanged.
- New stages 101–150 (indexes 100–149) all start uncleared.
- After clearing stage 101 and saving, it's still cleared after a restart.

What if you insert a new stage between stages 10 and 11? Just making the array longer would attach the old stage 11's clear record to the new stage. When inserting stages in the middle, move the records using a table that maps old numbers to new ones, or track progress by stage IDs that don't depend on display order.

## Version your save data separately from your game

The rules that define the structure and meaning of your save data are called a *schema*. The number that identifies which rules a save was written with is the *schema version*.

| Game version | Progress schema | What changed |
| --- | ---: | --- |
| 1.0.0 | 1 | Coins saved as `int Gold` |
| 1.0.1 | 1 | Fixed a bug in the clear animation |
| 1.1.0 | 2 | Renamed `Gold` to `Coins` |
| 1.1.1 | 2 | Improved the settings screen |
| 2.0.0 | 3 | Changed to `long Coins` to raise the coin cap |

When a saved value's name or meaning changes, bump the schema version and add a conversion. For example, if you change volume from 0–100 to 0–1, a saved value of 1 could mean "almost silent" or "full volume." Without a version number, you can't tell which.

On the other hand, if the data itself tells you what to do, like the array length above, and running the fix twice gives the same result, post-load initialization may be all you need.

## Converting old classes to new ones with Saven

When Saven loads an old save, it calls the conversion you registered. In your game, you specify which values carry over where with [`RegisterMigration`](../schema-migration/).

For the coins example, prepare the old and new classes. These examples use Saven's default JsonUtility and save to `progress.dat` in both versions.

```csharp
[System.Serializable]
public sealed class ProgressV1
{
    public int Level = 1;
    public int Gold;
}

[System.Serializable]
public sealed class ProgressV2
{
    public int Level = 1;
    public int Coins;
}
```

Set up the [recovery dialog](../dialogs/), and add `using Saven;` at the top of the file. Run this code inside an async method at startup.

```csharp
var configuration = new SavenConfiguration();
configuration.Register<ProgressV2>("progress.dat", schemaVersion: 2);
configuration.RegisterMigration<ProgressV1, ProgressV2>(
    old => new ProgressV2 { Level = old.Level, Coins = old.Gold });

await SavenManager.InitializeAsync(configuration);
await SavenManager.RecoverPendingLoadsAsync();
```

It's easy to focus on the coins, but `Level = old.Level` matters just as much. Forget to copy it into the new instance, and the player gets their 12,800 coins back but restarts at level 1.

Migration keeps the same file name and save format as the old version. If you're moving to Saven for the first time from PlayerPrefs or your own file format, use the [Importer](../importer/) instead.

## Players returning after six months skip updates in between

The latest version is now 2.0.0. Players who played yesterday have schema 2 saves. Players returning after six months have schema 1 saves.

```text
Game 1.0.0 / 1.0.1  →  Schema 1 Gold  ─┐
                                        ├→ Schema 3 Coins (long)
Game 1.1.0 / 1.1.1  →  Schema 2 Coins ─┘
```

Saven doesn't automatically chain 1 → 2 and 2 → 3. **For each old schema you support, register a conversion that goes straight to the current class.**

<details>
<summary>Migrating both schema 1 and schema 2 to schema 3</summary>

First, add this class:

```csharp
[System.Serializable]
public sealed class ProgressV3
{
    public int Level = 1;
    public long Coins;
}
```

Replace the registration and initialization code from the previous section with this:

```csharp
var configuration = new SavenConfiguration();
configuration.Register<ProgressV3>("progress.dat", schemaVersion: 3);

configuration.RegisterMigration<ProgressV1, ProgressV3>(
    old => new ProgressV3 { Level = old.Level, Coins = old.Gold },
    fromSchemaVersion: 1);

configuration.RegisterMigration<ProgressV2, ProgressV3>(
    old => new ProgressV3 { Level = old.Level, Coins = old.Coins },
    fromSchemaVersion: 2);

await SavenManager.InitializeAsync(configuration);
await SavenManager.RecoverPendingLoadsAsync();
```

</details>

Keep the old classes so the old files can still be read. If a bulk rename turns `Gold` in `ProgressV1` into `Coins` too, the conversion you kept can no longer read the original coins.

## If the app closes before saving, does the migration run again?

Saven converts the data in memory when it loads. The file only switches to the new schema **the next time the converted data is saved.**

| When | In memory | File |
| --- | --- | --- |
| Saved in the old version | Gold 12,800 | Schema 1 |
| Loaded and converted in the new version | Coins 12,800 | Schema 1 |
| Earned 1 coin and saved successfully | Coins 12,801 | Schema 3 |

If the app closes at the second row without saving, the next launch converts from the old file again. As long as the conversion always produces the same result from the same input, the player has 12,800 coins no matter how many times it reruns.

### Giving 1,000 bonus coins for the update

If you just build the new class with 12,800 + 1,000 coins, converting the same old file any number of times still gives 13,800. But if each conversion adds coins to a separate wallet save or calls an external reward service, a failed progress save can lead to granting the bonus twice.

To grant it locally, record claimed reward IDs in the same save as the balance, and check the ID before granting. Keep in mind that restoring an old cloud save rolls that record back too. For rewards that should be granted once per account, track the account and reward ID on the server.

## How do you protect the original data if migration fails?

In Saven, what happens when a conversion throws an exception or returns `null` depends on how you initialize.

| Initialization | When migration fails |
| --- | --- |
| `Initialize()` | Moves the old data aside and starts with default data |
| `InitializeAsync()` | Waits for recovery, keeping the original save and backup and blocking saves for that data |

To wait for recovery, call `RecoverPendingLoadsAsync()` after `InitializeAsync()`, as in the examples above. Even while recovery is pending, the default data can still be read, so [wait for recovery in a startup scene](../getting-started/#waiting-for-recovery-in-a-startup-scene) before starting the game.

For example, if your conversion always throws on a retired item ID, reloading in the same version will never fix it. Keep the original save, test your fix with data that contains that ID, and ship a fixed version that can carry it over.

## Pre-release checklist

Give each generation of test data different values, so you can tell which migration path broke.

| Test save | Expected in the latest version |
| --- | --- |
| No save | Level 1, 0 coins |
| Schema 1, level 35, Gold 12,800 | Level 35, Coins 12,800 |
| Schema 2, level 48, Coins 23,400 | Level 48, Coins 23,400 |

- [ ] New players and every supported old schema can start the game.
- [ ] Not just coins, but equipment types and cleared stages also match.
- [ ] Newly added stages are playable, and new fields start with the intended defaults.
- [ ] After migration, earning 1 coin, saving, and restarting twice leaves the balance unchanged.
- [ ] Test data that failed to convert can continue from its original progress in the fixed version.
- [ ] You repeated these steps on a real device by updating over the old version without deleting it.

In the Editor, give [Save File Viewer snapshots](../save-file-viewer/#snapshots) names like "1.0.0 – stage 100 cleared" so you can retry from the same state. Exit Play Mode before restoring one.

With every release, keep a test save from a real build together with the values you expect after continuing from it. The next time you add stages, this 150-stage version becomes the starting point for your migration tests.
