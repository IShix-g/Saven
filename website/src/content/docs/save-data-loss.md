---
title: "Why Save Data Gets Lost or Corrupted"
description: "Progress rolls back, the game starts over from scratch, or one value vanishes after an update. Narrow down the cause of lost Unity save data from the symptom, and learn how to prevent corrupted files and accidental overwrites."
---

"The stage I cleared yesterday is locked again."

When you get a report like this, start by asking how far back the player went. Losing the last stage and having only coins reset to 0 point to different places in your code.

Once you can reproduce it, **copy the save file and its backups before the next auto-save runs.** Saving after a failed load can wipe out both your clues and progress that could have been recovered.

| What the player reports | Check first |
| --- | --- |
| [The game starts from the beginning](#loading-failed-then-default-data-overwrote-the-save) | Whether the file wasn't found because the [save location](../save-data-location/) changed, or was found but couldn't be read |
| [The save won't load after the app crashed while saving](#the-app-closed-while-the-file-was-being-rewritten) | Whether the file is empty or cut off |
| [The last hour of progress is gone](#the-device-ran-out-of-storage) | When the last successful save happened, and any write errors after it |
| [Closing the app loses the latest progress](#the-game-only-saved-when-the-app-quit) | Whether the game only saves when it quits |
| [Only the coins disappeared after an update](#renaming-a-field-reset-the-players-coins-to-0) | Whether a saved field was renamed or changed type |
| [After an update, only returning players can't open the title list](#an-array-initialized-as-empty-loads-as-null) | Whether an array added later is `null` after loading |
| [Progress didn't carry over to a new phone](#deleting-the-app-or-losing-the-device-took-the-backups-too) | Whether the data exists anywhere outside the old phone, and whether the player signed in with the same account |

## Loading failed, then default data overwrote the save

Have you ever written something like this so the game still starts when loading fails?

```csharp
// Problematic example
try
{
    playerData = Load();
}
catch (Exception)
{
    playerData = new PlayerData();
}
```

Now suppose an update introduces a bug in the loading code. The device still has the level 35 save, but the screen shows level 1. If auto-save runs now, the file holds level 1, and fixing the bug in the next update won't bring level 35 back.

**Treat "a first-time player" and "a player whose save couldn't be loaded" differently.**

- On first launch, if there's no save and no backup, start a new game.
- If the main save can't be read, keep the original file and try the backup.
- If neither can be read, stop saving over that data. Offer a screen where the player can retry or restore from the cloud, and ask before starting over.

Even with auto-save turned off, other code may still save on scene changes or when the app pauses. It's safest to check whether saving is allowed in one place that every write goes through.

## The app closed while the file was being rewritten

Here's a simple example of saving progress as JSON in Unity:

```csharp
var path = Path.Combine(Application.persistentDataPath, "save.json");
var json = JsonUtility.ToJson(playerData);
File.WriteAllText(path, json);
```

When you write straight into the existing file, the app can be killed after the old contents are cleared but before the new ones are fully written. JSON that's cut off like this can't be loaded:

```text
{"level":35,"coins":128
```

### Keep the previous save while writing

Write to a temporary file in the same folder, and swap it in only after the write completes.

| When | Main `save.json` | Temporary `save.tmp` | Backup `save.bak` |
| --- | --- | --- | --- |
| Before saving | Level 34 | None | Level 33 |
| While writing | Level 34 | Writing level 35 | Level 33 |
| After a successful swap | Level 35 | None | Level 34 |

If the app is killed while writing the temporary file, the player can still continue from level 34.

If you delete the main file before swapping, there's a moment with no main file at all until the temporary file is moved. Use a file replace method available on your target platforms (such as .NET's `File.Replace`), and check on real devices that the previous data still loads if the swap fails.

## The device ran out of storage

Auto-saving every minute doesn't help if storage runs out after 5 minutes and every save fails for the next hour. The player can only continue from the 5-minute mark.

Logging an error for developers isn't enough, because the player won't know. Once you've confirmed storage is full, tell the player, for example:

> **Couldn't save**
>
> Your device is out of storage. Free up some space, then try saving again.
>
> [Try again]

Keep the unsaved progress in memory so the save can be retried. When the player comes back after freeing space, show "Saved" only after the retry succeeds.

## The game only saved when the app quit

When you stop Play Mode in the Unity Editor, `OnApplicationQuit()` is called. On phones, though, the OS can kill the game after the player switches to another app, before they come back. In that case, your quit handler may never run. [Unity: OnApplicationQuit](https://docs.unity3d.com/ScriptReference/MonoBehaviour.OnApplicationQuit.html)

Decide when to save based on where players expect to be able to pick up again.

- When a stage is cleared, apply both the clear record and the reward, then save.
- In games with long exploration, also save at checkpoints or on a timer.
- When `OnApplicationPause(true)` is received, try to save any unsaved changes.

On a real device, clear a stage, go straight to the home screen, close the app, and launch it again. Check that the next stage is unlocked and the reward was received.

For caveats about saving asynchronously on pause and combining it with interval saves, see [Why You Shouldn't Save Only on Quit](../save-on-quit/).

## An update changed the save format

### Renaming a field reset the player's coins to 0

Say the old version saved money in a field called `Gold`.

```json
{ "Level": 35, "Gold": 12800 }
```

If the new version renames the field to `Coins` and the loading code doesn't know the old name, the level can stay at 35 while the coins show 0. The file loads without errors, so watching for exceptions won't catch it.

Add a version number to your save format, and when an old version is loaded, copy the `Gold` value into the new `Coins` field. Before release, use a save created with the old version and check three things:

1. The new version loads it with 12,800 coins.
2. After earning 1 coin, saving, and restarting, there are 12,801 coins.
3. Launching again doesn't rerun the migration and reset or add to the coins.

For code examples of renaming fields, see [Will Your Update Break Old Saves? What to Check Before Release](../save-migration/).

### An array initialized as empty loads as null

An update adds titles, and the IDs of earned titles are saved in an array called `TitleIds`. In a new game, the title list says "No titles yet." But when a returning player opens the same screen, `TitleIds.Length` throws a `NullReferenceException`.

Old saves don't have `TitleIds` yet. Even if the field is declared with an empty array, **whether that default survives loading old data depends on the serializer.** An empty array has a `Length` of 0, but `null` has no length at all.

In Saven, a save management library, the class you save can [implement `ISavenInitialize`](../getting-started/#adding-post-load-initialization-to-models). This method is then called both when the data is first created and after it's loaded:

```csharp
public void OnSavenInitialize()
{
    TitleIds ??= System.Array.Empty<string>();
}
```

`??=` fills in an empty array only when the value is `null`. If you assign an empty array with `=` every time, you'll also erase the titles you just loaded.

To test it, open the title list with an old save, earn a title, save, and restart. If the title is still in the list, both the first load and later loads work.

## Deleting the app or losing the device took the backups too

If the main save and its backup are both in the same app-specific folder on the device, deleting the app or a broken phone can take both.

To let players continue after switching phones or reinstalling, also save progress somewhere off the device, such as the cloud. The overwrite problem from the first section applies here too.

For example, suppose the connection drops right after the player signs in on a new phone. You don't know yet whether there's cloud data. Hold off on uploading default data until you can check, and retry fetching when the connection comes back.

## Saving and recovery with Saven

[Saven](../), a save management library for Unity, writes through a temporary file on every normal save and keeps the previous data as a backup. If the main save is corrupted on the next load, it automatically tries to recover from the backup. [How saving and recovery work](../data-safety/)

To let players choose what to do when automatic recovery fails, [set up the recovery dialog](../dialogs/). Then, after registering the classes you save, call these in order:

```csharp
await SavenManager.InitializeAsync();
await SavenManager.RecoverPendingLoadsAsync();
```

Until recovery finishes, that data isn't overwritten. Start the game after recovery is done. For a full example, see [Waiting for recovery in a startup scene](../getting-started/#waiting-for-recovery-in-a-startup-scene).

Depending on your game, also look at [when auto-save runs](../auto-save/), [migrating from older versions](../schema-migration/), and [working with cloud saves](../cloud-save/).
