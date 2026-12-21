---
title: "Auto-Save"
---

In **Window → Saven → Settings → Auto Save**, you can configure when Saven saves all registered models together.

| Setting | Default | Behavior |
| --- | --- | --- |
| Save Interval | Off | Saves every 30 seconds, 1 minute, or 2 minutes during play |
| Save On Pause | On | Saves when the app moves to the background |
| Save On Quit | On | Saves when the app quits or you stop Play Mode in the Editor |

For example, to save every minute, change **Save Interval** to **1 min**. Once [models are registered and initialized](../getting-started/), you don't need to set up a timer yourself. You can configure each trigger independently. If the app quits while paused with **Save On Pause** enabled, Saven skips the quit save to avoid a duplicate save.

## Checking that a save happened

In the [settings window](../settings/#settings-window), set **Save Interval** to **30 sec**. Run the following code after initialization and keep playing without saving manually. If `True` appears in the Console after about 30 seconds, the write succeeded. A save may also run when Play stops, so check before stopping Play.

```csharp
SavenManager.SaveCompleted += LogSave;
SavenManager.Get<PlayerProgress>().Level++;

void LogSave(System.Type type, bool succeeded)
{
    if (type != typeof(PlayerProgress))
        return;

    SavenManager.SaveCompleted -= LogSave;
    Debug.Log($"PlayerProgress save result {succeeded}");
}
```

This example records only the first save result. The [Viewer preview](../save-file-viewer/#play-mode-preview) during Play shows values in memory, so it changes even before they are written.

You can check saving on pause with the [device steps in Save Test](https://github.com/IShix-g/Saven/blob/main/Packages/com.ishix.saven/Samples~/SaveTest/README.md#バックグラウンド移行時の自動保存).

## Showing a saving indicator

Read `SavenManager.IsSaving` when the indicator is enabled and subscribe to `SavenManager.SavingStateChanged` for updates. For example, attach this component to an object that stays enabled while the indicator is hidden, and assign the separate indicator object in the Inspector.

```csharp
using Saven;
using UnityEngine;

public sealed class SavingIndicator : MonoBehaviour
{
    [SerializeField] GameObject indicator;

    void OnEnable()
    {
        SavenManager.SavingStateChanged += Show;
        Show(SavenManager.IsSaving);
    }

    void OnDisable() => SavenManager.SavingStateChanged -= Show;

    void Show(bool saving) => indicator.SetActive(saving);
}
```

The state covers accepted requests from queueing and preparation through completion. This includes manual saves for one or all models, interval saves, write retries, pause and quit saves, and named snapshots in the Editor. Initialization, resets, cloud restores, rejected requests, and retries with no pending writes leave the state alone. If you use a `SavenService` instance directly, its `IsSaving` and `SavingStateChanged` track that service alone.

Saven sends both state notifications on the Unity main thread. Use the event argument to update the indicator. When a subscriber starts another save, `IsSaving` can already reflect a later transition. The state is still `true` inside each model's `SaveCompleted` handlers. The final `false` reports that all tracked work has settled, regardless of success, and may arrive before the caller resumes from `await SaveAllAsync()`. For synchronous saves, including pause and quit, both state notifications can arrive in the same call.

## Preparing before saving

If you always use the models you get with `Get<T>()`, no extra code is needed. If you manage in-game values separately, copy them into the models right before saving everything.

For example, to record play time, add `public double PlayTimeSeconds;` to [PlayerProgress](../#quick-start). Play time increases every frame, so count it in your game and add it to the model only right before saving. Place the following script in the scene. So that old objects are not called after a scene change, it unregisters when disabled.

```csharp
using Saven;
using UnityEngine;

public sealed class PlayTimeCounter : MonoBehaviour
{
    float _unsavedSeconds;

    void OnEnable() => SavenManager.BeforeSaveAll += Capture;
    void OnDisable() => SavenManager.BeforeSaveAll -= Capture;

    void Update() => _unsavedSeconds += Time.unscaledDeltaTime;

    void Capture()
    {
        SavenManager.Get<PlayerProgress>().PlayTimeSeconds += _unsavedSeconds;
        _unsavedSeconds = 0;
    }
}
```

Even if the save fails, the added time stays in the model in memory and is written by the next save.

To also apply it when saving a single model, as with `Save<PlayerProgress>()`, register with `SavenManager.GetState<PlayerProgress>().BeforeSave` after initialization.

| Event | When it is called |
| --- | --- |
| `BeforePauseSave` | Right before the save when the app moves to the background (before `BeforeSaveAll`) |
| `BeforeSaveAll` | Right before saving everything (manual, interval, on pause, or on quit) |
| `PauseSaveCompleted` | When the save on moving to the background finishes |

## Changing auto-save during play

Assign to `SavenManager.SaveOnPause` or `SavenManager.SaveOnQuit` to override the corresponding setting for the current run. Set either property to `true` to enable that trigger again.

```csharp
SavenManager.SaveOnPause = false;
SavenManager.SaveOnQuit = false;
```

## Notes

- If even one model is [waiting for recovery](../getting-started/#when-a-save-is-corrupted), auto-save does not run.
- If the app is force-quit, the save on moving to the background may not run. Save important progress right away with `Save<T>()`.
- Interval saves usually write the file on a worker thread. Saves on pause are written synchronously. [Auto-save device benchmarks](../autosave-performance/)

For auto-save when using `SaveSession<T>` directly, see the [low-level API](../advanced-api/#auto-save).
