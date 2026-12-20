---
title: "Why You Shouldn't Save Only on Quit"
description: "Why does saving work in the Unity Editor but lose progress on phones? Learn how OnApplicationQuit and OnApplicationPause differ, what to watch out for with async saves, and how to test on real devices."
---

You clear a stage and stop Play Mode in the Unity Editor. You press Play again, and the next stage is ready to go. But then a player on a phone writes in: "It sent me back to a stage I already cleared."

When this happens, the first thing to check is where you call your save code.

```csharp
void OnApplicationQuit()
{
    Save();
}
```

**If you only save on quit, a game on a phone can close without saving even once.** Keep the save on quit, but also save at the moments where players feel they've made progress.

## The game ends without the player ever coming back

Picture someone playing your puzzle game on a train.

1. They clear stage 12 and collect the coin reward.
2. They tap a message notification and reply.
3. They reach their station and open a map app.
4. Meanwhile, the OS kills the game in the background to free memory.

The last thing the player saw in the game was collecting the coins. But when did the game last manage to save?

In the Editor, stopping Play Mode calls `OnApplicationQuit()`. On phones, if the game is paused and then killed, Unity isn't guaranteed to get a quit notification. If the last save was before stage 12 started, the player has to play stage 12 again on the next launch. [Unity: OnApplicationQuit](https://docs.unity3d.com/ScriptReference/MonoBehaviour.OnApplicationQuit.html)

## Which Unity event should you save on?

Several events fire when the player leaves the app. Their names are similar, but each means something slightly different.

| Event | What happened | Watch out when saving |
| --- | --- | --- |
| [OnApplicationQuit](https://docs.unity3d.com/ScriptReference/MonoBehaviour.OnApplicationQuit.html) | Unity is about to quit the app | May not be called when the OS kills the app |
| [OnApplicationPause](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/MonoBehaviour.OnApplicationPause.html) | The app is pausing or resuming | To save on pause, act only when the argument is `true` |
| [OnApplicationFocus](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/MonoBehaviour.OnApplicationFocus.html) | The app gained or lost focus | On Android, just opening the on-screen keyboard sends `false` |
| [OnDestroy](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/MonoBehaviour.OnDestroy.html) | The object is being destroyed | Also called on scene changes. Can't tell you the app is quitting |

If the game saves every time the player taps the name field, check whether `OnApplicationFocus(false)` is triggering it.

## Is saving when the app goes to the background enough?

In the train example, leaving the game to reply to the message is another chance to save. With your own save code, you can catch the pause like this:

```csharp
void OnApplicationPause(bool paused)
{
    if (paused)
        Save();
}
```

Now the game tries to save when it's paused. But what if the game crashes during the clear animation? The player hasn't switched apps yet, so the pause save never ran.

So save once as soon as the clear is recorded and the reward is added. Pausing then gives you one more chance to save anything that happened after that.

## The OS won't wait for your await

To keep the screen from freezing during a save, you make the write asynchronous:

```csharp
async void OnApplicationPause(bool paused)
{
    if (!paused)
        return;

    await SaveAsync();
    Debug.Log("Save complete");
}
```

`await` makes the next line (`Debug.Log`) wait until the save finishes. Meanwhile, the rest of Unity keeps running. [C#: the await operator](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/operators/await)

**`await` only makes code inside your game wait. The OS won't wait for it before closing the app.** If the app is killed before the write finishes, the latest progress can be lost.

A synchronous write doesn't move on until it's done. In exchange, the bigger the data, the longer the screen freezes. Even a synchronous save can't survive a force-quit or full storage, so don't design your game so that a long stretch of progress gets written for the first time on pause.

## Where in the game should you save?

If you're not sure when to save, ask yourself: "If the player closed the game on this screen, what would they expect to still be there next time?"

| Genre | When to save | What to check on resume |
| --- | --- | --- |
| RPG | When a chest is opened and the item is received | The chest is open and the item is in the inventory |
| Puzzle | When the clear record and reward are applied | The next stage is unlocked and coins went up |
| Idle game | When upgrading a building, and on a timer | Building level and remaining balance match |
| Visual novel | When a choice is confirmed | The story continues from the chosen branch |
| Roguelike | When moving to the next floor | Floor reached and carried-over gear match |

For example, if you save right after the chest opens and only then hand over the item, the player can come back to an empty chest and no item. Keep the "opened" flag and the inventory in the same save, update both, then save.

In parts of the game where natural break points are far apart, like long exploration or gathering, add interval saves too. A good starting point for the interval: "If the game crashed mid-exploration, how many minutes of replay would be acceptable?"

## Does saving more often slow the game down?

If the game hitches on every save, shorter intervals mean more hitches. Start by measuring how long one save pauses the game.

In [Saven's device test](../autosave-performance/), a Pixel 3a saved 10,000 inventory items as pretty-printed JSON (1.42 MB). These are medians at 30 fps, with encryption off and post-save verification on.

| How it saves | Until control returns to the game | Until post-save verification finishes |
| --- | ---: | ---: |
| Synchronous | 170 ms | 233 ms |
| File write on a background thread | 68 ms | 234 ms |

Moving the write to a background thread returned control to the game about 100 ms sooner. The time until verification finished was almost the same, though. Once the screen starts moving again, verification may still be running.

At 30 fps, one frame is about 33 ms, so even 68 ms is more than two frames. In your own game, use late-game data with a full inventory and check on your target devices for hitches during play.

## Setting up auto-save in Saven

After [registering and initializing your classes](../getting-started/), open **Window → Saven → Settings** in Unity. To save every minute during play, plus on pause and on quit, set **Auto Save** like this:

![Saven's Settings window](../../assets/images/settings-window.webp)

| Setting | Default | Value here |
| --- | --- | --- |
| Save Interval | Off | **1 min** |
| Save On Pause | On | On |
| Save On Quit | On | On |

Interval saves usually write the file on a background thread. Saves on pause and quit write synchronously. If both are on and the app quits while paused, the quit save is skipped to avoid saving twice. With these settings, you don't need to add your own `OnApplicationPause` or `OnApplicationQuit` handlers.

Saving on stage clear is up to your game. In this example, the class you save, `PlayerProgress`, has `Level` for the next stage to play and `Coins`. Call this method when a stage is cleared:

```csharp
using Saven;

public static class StageRewards
{
    // Call exactly once when the stage clear is confirmed
    public static void CompleteStage(int reward)
    {
        var progress = SavenManager.Get<PlayerProgress>();
        progress.Level++;
        progress.Coins += reward;
        SavenManager.Save<PlayerProgress>();
    }
}
```

### Check before stopping Play Mode

If you stop Play Mode before checking the file, a successful quit save can make it look like the interval save worked. Test each one separately:

1. **Interval save.** Change a value during Play Mode, then wait at least a minute without saving manually or changing scenes. Before stopping Play Mode, confirm the write succeeded with the [SaveCompleted log](../auto-save/#checking-that-a-save-happened).
2. **Save on pause.** On a real device, temporarily set the interval save to Off, change a value without saving manually, and go to the home screen. Confirm the pause save with the [Save Test sample](https://github.com/IShix-g/Saven/blob/main/Packages/com.ishix.saven/Samples~/SaveTest/README.md) (instructions in Japanese), then restore the setting.
3. **Save on clear.** For this test, turn off all three auto-save settings and clear stage 12. Restart the game, and check that it starts at stage 13 and the reward was added exactly once. Restore the settings afterward.

If progress still rolls back, also look into full storage and overwrites on load. [Why Save Data Gets Lost or Corrupted](../save-data-loss/) lists what to check for each symptom.
