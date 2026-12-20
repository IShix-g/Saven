---
title: "Low-Level API"
---

These APIs are for when you want to manage the timing of saving and loading yourself without `SavenManager`. For example, in [DI tests](../di/#edit-mode-tests), you can use them to specify the save location and format without depending on Saven Settings. In games, normally use [SavenManager](../getting-started/).

| API | Role |
| --- | --- |
| `SaveStore` | Reads and writes a single file, with backups and verification |
| `SaveSession<T>` | `SaveStore` plus save events, auto-save, and retries on failure |
| `SaveOnPause<T>` | Saves a `SaveSession<T>` when the app moves to the background |

To use the [standard recovery dialog](../dialogs/#enabling-dialogs) or pause in-game time when a save fails, use `SavenManager`. When using these APIs directly, handle those in your game.

## Before trying the examples

Prepare the [settings asset](../settings/) and [PlayerProgress](../#quick-start), and add `using Saven;` and `using UnityEngine;`. The two examples below are independent of each other. They use different names so that multiple save processes don't write to the same file.

## SaveStore

```csharp
var settings = SavenSettings.LoadFromResources();
var store = settings.CreateSaveStore("store-example.dat");

if (!store.TryLoad<PlayerProgress>(out var data, out var recoveredFromBackup))
{
    // A save file can exist even when it cannot be loaded, for example if the device key is missing.
    if (store.HasSaveFile())
        throw new System.IO.InvalidDataException("A save file exists but could not be loaded. Refusing to overwrite it with new data.");
    data = new PlayerProgress();
}

Debug.Log($"Loaded Level {data.Level} / recovered from backup {recoveredFromBackup}");
data.Level++;
store.Save(data);
```

If you run this at startup, the level goes up by 1 on the next launch each time the save succeeds. If `TryLoad` throws an exception, cancel the save and handle the load failure.

- If you omit the file name, the default save location is `Application.persistentDataPath/Saven/save.dat`.
- `TryLoad` may return `false` not only when creating a new save but also when the device key can't be found. If existing data remains, don't overwrite it; check the [state of the key](../encryption/#about-device-keys). If it was read from a backup, `recoveredFromBackup` is `true`.
- If the file is too corrupted to recover, `InvalidDataException` is thrown; if [the format, schema, or serializer doesn't match](../data-safety/#incompatible-saves), `NotSupportedException` is thrown.
- Calling `Save` without loading overwrites the existing file without checking its format.

## SaveSession&lt;T&gt;

An example that uses events, periodic saves, and saving on pause together. Attach `SessionExample.cs` to an empty GameObject and register `LevelUp` in a button's **On Click**. Set [Save Interval](../auto-save/) to **30 sec** and press the button; after about 30 seconds, you can check the save result in the Console.

```csharp
using Saven;
using UnityEngine;

public sealed class SessionExample : MonoBehaviour
{
    PlayerProgress _progress;
    SaveSession<PlayerProgress> _session;
    SaveOnPause<PlayerProgress> _pauseSave;

    void Awake()
    {
        var settings = SavenSettings.LoadFromResources();
        var store = settings.CreateSaveStore("session-example.dat");
        var saves = new SaveSession<PlayerProgress>(
            store, () => _progress, settings.AutoSaveInterval);

        var (status, loaded) = saves.Initialize();
        _progress = loaded ?? new PlayerProgress();
        Debug.Log($"{status} / Level {_progress.Level}");

        _session = saves;
        _session.BeforeSave += () => Debug.Log($"Before save Level {_progress.Level}");
        _session.SaveCompleted += ok => Debug.Log($"Save result {ok}");
        _session.SaveFailed += OnSaveFailed;
        _pauseSave = new SaveOnPause<PlayerProgress>(_session) { Enabled = settings.SaveOnPause };
    }

    public void LevelUp()
    {
        if (_session == null) return;
        _progress.Level++;
        _session.MarkDirty();
    }

    void Update()
    {
        _session?.TickAutoSave(Time.unscaledDeltaTime);
    }

    void OnSaveFailed(System.Exception error)
    {
        if (error is SavenStorageFullException)
            Debug.Log("Free up storage, then retry the save.");
    }

    void OnDestroy()
    {
        if (_session != null)
            _session.SaveFailed -= OnSaveFailed;
    }

    void OnApplicationPause(bool paused)
    {
        try
        {
            _pauseSave?.HandlePause(paused);
        }
        catch (System.Exception error)
        {
            Debug.LogException(error);
        }
    }
}
```

`() => _progress` is a function that returns the current model when saving. To write synchronously right after the button is pressed, call `_session.Save();` instead of `_session.MarkDirty();`.

- `Initialize()` returns one of: no data, a normal load, recovered from a backup, or recovered from a temporary file (`RecoveredFromTemporary`). If loading fails, it throws an exception, and saving isn't possible until initialization succeeds. Unlike `SavenManager` and `SavenService`, `SaveSession<T>` doesn't automatically complete with initial data.
- `Save()` takes one snapshot after `BeforeSave` and writes it synchronously. `SaveCompleted` receives `true` if the write succeeds and `false` if it fails.
- Calling the same session's synchronous `Save()` from inside a save event throws an exception.

### Handling recovery at startup yourself

With `InitializeWithRecoveryAsync(createDefault, startOver)`, you can pass the player's choice. `startOver` returns `true` for "Start over" and `false` for "Load again".

Change `Awake` in the example above to `async void Awake()`, and replace the `saves.Initialize()` line with the following code. `myDialog` is [your game's choice screen](../dialogs/#showing-your-own-game-screens).

```csharp
var (status, loaded) = await saves.InitializeWithRecoveryAsync(
    () => new PlayerProgress(),
    error => myDialog.AskStartOverAsync(error));
```

### When a save fails

- `SaveFailed` receives the exception that caused each failed save attempt. For low storage, you receive `SavenStorageFullException`. Pausing and resuming are managed by your game.
- When `HasPendingStorageSave` is `true`, `await _session.RetryPendingStorageSaveAsync()` retries with the snapshot being held. If it fails, you also receive the causing exception from `await`.

## Auto-save

The example above passes the interval with `settings.AutoSaveInterval`. With the default **Off**, periodic saves don't run even if you report changes.

- When you change the game state, call `_session.MarkDirty()` on the main thread.
- Call `_session.TickAutoSave(Time.unscaledDeltaTime)` every frame from the synchronous `Update()`.
- A save happens once the interval has passed since the first change. Changes made during a write are included in the next save. If it fails, it retries at the next interval.
- Receive the success or failure of periodic saves through `SaveCompleted`, and the cause of failures through `SaveFailed`. In the example above, these are subscribed after creating the session and unsubscribed when the component is destroyed.
- To request a save and wait for it to complete, for example on a screen transition, use `await _session.RequestSaveAsync()` inside `try` / `catch`. Manual save requests during a write are merged into the next one, and if it fails, you receive the causing exception from `await`.

During play, serialization and encryption usually run on the game thread and file writes on a worker thread. In builds for WebGL and similar, writes are synchronous.

## Saving when moving to the background

`_pauseSave` in the example above receives pauses and resumes. Also forward `OnApplicationPause(false)`. Reporting the resume allows saving the next time the app moves to the background.

- It saves synchronously once each time the app moves to the background.
- To stop it temporarily, set `Enabled` to `false`.
