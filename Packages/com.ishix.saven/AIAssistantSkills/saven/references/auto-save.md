# Auto-save

Docs: https://saven.ishix-jp.com/auto-save/

Configured in **Window → Saven → Settings → Auto Save**. Each trigger saves all registered models. Don't write your own save timer.

| Setting | Default | Behavior |
| --- | --- | --- |
| Save Interval | Off | Every 30 sec / 1 min / 2 min during play |
| Save On Pause | On | When the app moves to the background |
| Save On Quit | On | On quit, or when Play Mode stops in the Editor. Skipped if a pause save already ran |

Override for the current run from code:

```csharp
SavenManager.SaveOnPause = false;
SavenManager.SaveOnQuit = false;
```

## Writing game state into models before saving

If game code always edits the models from `Get<T>()`, nothing extra is needed. If the game keeps values elsewhere, copy them in right before saving:

```csharp
public sealed class PlayTimeCounter : MonoBehaviour
{
    float _unsavedSeconds;

    void OnEnable() => SavenManager.BeforeSaveAll += Capture;
    void OnDisable() => SavenManager.BeforeSaveAll -= Capture; // avoid calls on destroyed objects

    void Update() => _unsavedSeconds += Time.unscaledDeltaTime;

    void Capture()
    {
        SavenManager.Get<PlayerProgress>().PlayTimeSeconds += _unsavedSeconds;
        _unsavedSeconds = 0;
    }
}
```

| Event | Called |
| --- | --- |
| `SavenManager.BeforePauseSave` | Right before the pause save (before `BeforeSaveAll`) |
| `SavenManager.BeforeSaveAll` | Right before every save-all: manual `SaveAll`, interval, pause, quit |
| `SavenManager.PauseSaveCompleted` | When the pause save finishes (`bool` success) |
| `SavenManager.GetState<T>().BeforeSave` | Right before a single-model save such as `Save<T>()`. Subscribe after initialization |
| `SavenManager.SavingStateChanged` | `bool` on each change in the overall saving state |
| `SavenManager.SaveCompleted` | `(Type type, bool succeeded)` after each model's save |

## Notes

- No auto-save runs while any model is `RecoveryPending`.
- A force-quit may skip the pause save. Save important progress immediately with `Save<T>()`.
- Interval saves serialize on the main thread and write on a worker thread. Pause saves write synchronously. Large JSON saves can drop frames; consider MemoryPack (see `serializers.md`).
- Retries after a failed save reuse the captured data and do not run `BeforeSave` again.

## Saving indicator

Initialize the display from `SavenManager.IsSaving` and update it with `SavingStateChanged` on the Unity main thread. Use the event argument for each transition. Unsubscribe when the display is disabled. The state covers accepted saves including queue and preparation time, automatic saves, write retries, pause/quit, and Editor named snapshots. Each `SavenService` has its own state and event.

`SaveCompleted` reports each model's result while the service is still saving. The final `SavingStateChanged(false)` can arrive before the caller resumes from `await SaveAllAsync()`, and a synchronous save can send both state changes within one call. Use the returned task when the caller needs the result.
