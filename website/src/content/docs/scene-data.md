---
title: "Data Lost When Switching Scenes? Passing Data vs Saving It"
description: "Switch scenes in Unity and your score or coins reset to 0. Learn how to pass values between scenes with static variables, DontDestroyOnLoad, and ScriptableObjects, and how that differs from saving data so it survives closing the app."
---

You pick a character on the title screen, switch to the game scene, and your choice is back to the default. You collect coins in the game scene, and the results screen says 0.

This trips up a lot of people new to Unity. It helps to separate two different kinds of "disappearing":

| When it disappears | What you need |
| --- | --- |
| When you switch scenes | **Pass** values between scenes |
| When you close the app | **Save** values to a file or similar |

## Why values disappear when you switch scenes

When you load the next scene with `SceneManager.LoadScene("Game")`, every GameObject in the previous scene is normally destroyed. The scripts attached to them go too, along with any values in their variables.

```csharp
public sealed class CoinCounter : MonoBehaviour
{
    public int Coins; // Gone when this object is destroyed
}
```

Even if you put the same `CoinCounter` in the results scene, it's a brand-new object, so `Coins` starts at 0.

## Three ways to pass values between scenes

| Method | Ease | Watch out for |
| --- | --- | --- |
| Static variables | Easy | Any code can change them, so they get hard to track as they multiply |
| DontDestroyOnLoad | Moderate | Returning to the same scene can create a second copy |
| ScriptableObject | Moderate | In the Editor, values stay after you stop Play Mode |

None of these lose values when you switch scenes, but **all of them lose values when the app closes.** For values you want on the next launch, save them as shown [later in this article](#using-saved-data-from-any-scene).

### Static variables

A variable marked `static` doesn't belong to any object and lasts as long as the app is running.

```csharp
public static class GameSession
{
    public static int SelectedCharacter;
    public static int Coins;
}
```

```csharp
// Title scene
GameSession.SelectedCharacter = 2;
SceneManager.LoadScene("Game");

// Game scene
Debug.Log(GameSession.SelectedCharacter); // 2
```

This is the simplest approach. But since any script can change these values, it gets harder to track down where a value changed as you add more of them.

:::note[If values from the last Play session stick around in the Editor]
If you've set Unity's **Project Settings → Editor → Enter Play Mode Settings** to skip reloading scripts when entering Play Mode, static variables keep their values from the previous session. In that case, reset them when the game starts.
:::

### DontDestroyOnLoad

Calling `DontDestroyOnLoad` keeps a GameObject alive across scene changes.

```csharp
using UnityEngine;

public sealed class GameSession : MonoBehaviour
{
    public static GameSession Instance { get; private set; }

    public int SelectedCharacter;
    public int Coins;

    void Awake()
    {
        // Prevent a second copy when returning to the title scene
        if (Instance != null)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
    }
}
```

Put an empty GameObject in the title scene, attach this script, and use it from other scenes with something like `GameSession.Instance.Coins`.

If you forget the check at the start of `Awake()`, a new `GameSession` appears every time you return to the title scene, and you can't tell which one's values you're looking at.

### ScriptableObject

Create a ScriptableObject asset and reference it from scripts in each scene through the Inspector.

```csharp
using UnityEngine;

[CreateAssetMenu(menuName = "Game/Game Session")]
public sealed class GameSessionData : ScriptableObject
{
    public int SelectedCharacter;
    public int Coins;
}
```

If several scenes reference the same asset, they all read and write the same values.

In the Editor, though, values stay after you stop Play Mode, and in a built game they reset when the app restarts. Also, if no scene references the asset anymore, it can be unloaded from memory and its values reset. For more, see [Can You Save to a ScriptableObject?](../scriptableobject-save/)

## Passing data vs saving it

All of these methods keep values in *memory*, a temporary space the app uses only while it's running.

| | Memory (passing) | File (saving) |
| --- | --- | --- |
| Switching scenes | Kept | Kept |
| Closing the app | Lost | Kept |
| The OS closes the game after the player switches apps on a phone | Lost | Kept |
| Read/write speed | Fast | Slower than memory |

For example, the stage number picked on the stage select screen only needs to reach the game scene. Cleared stages and coins, on the other hand, should still be there next time, so they need saving.

| Example data | Passing is enough | Needs saving |
| --- | :---: | :---: |
| Stage number picked on the stage select screen | ✓ | |
| Damage taken in this battle | ✓ | |
| Cleared stages | | ✓ |
| Coins and inventory | | ✓ |
| Settings like volume | | ✓ |

## Using saved data from any scene

Group the data that needs saving into a save class. Load it from a file at startup and make that class available from every scene, and you've solved both passing and saving at once.

```csharp
[System.Serializable]
public sealed class PlayerProgress
{
    public int Coins;
    public int ClearedStage;
}
```

If you build this yourself, hold the class in a `DontDestroyOnLoad` object or a static variable, load it at startup, and write it to a file at moments like a stage clear. For how to write files, see [How to Save Game Data in Unity](../save-methods/).

### With Saven

In Saven, a save management library, you register and load your save class at startup, and then `SavenManager.Get<T>()` returns the same data from any scene. The loaded data stays in place across scene changes.

Register and load once, in the first scene that loads (such as the title scene).

```csharp
using Saven;
using UnityEngine;

public sealed class Boot : MonoBehaviour
{
    void Awake()
    {
        SavenManager.Register<PlayerProgress>("progress.dat");
        SavenManager.Initialize(); // Load saved data
    }
}
```

Get and use it the same way in the game scene and the results scene.

```csharp
// Game scene: picking up a coin
SavenManager.Get<PlayerProgress>().Coins += 10;

// Game scene: clearing a stage
var progress = SavenManager.Get<PlayerProgress>();
progress.ClearedStage = 3;
SavenManager.Save<PlayerProgress>(); // Write to the file

// Results scene
Debug.Log(SavenManager.Get<PlayerProgress>().Coins);
```

Call `Register` and `Initialize` only once, at startup. The `Initialize()` in this example starts with default data if the save can't be loaded. To let players choose what to do instead, see [Sync and async initialization](../getting-started/#sync-and-async-initialization). Also, if you press Play directly from the game scene in the Editor, the title scene's loading never runs. For a fix, see [Playing directly from a game scene in the Editor](../getting-started/#playing-directly-from-a-game-scene-in-the-editor).

## Summary

- Switching scenes destroys the previous scene's GameObjects, along with the values in their variables.
- To pass values between scenes, use static variables, DontDestroyOnLoad, or a ScriptableObject.
- All of these lose their values when the app closes. Save anything you want on the next launch.
- Put save data in one class, load it at startup, and use the same instance from every scene.

When a value disappears, first check whether it vanished when you switched scenes or when you closed the app. The answer tells you where to fix it.

If you only save when the app quits, phones may never save at all. See [Why You Shouldn't Save Only on Quit](../save-on-quit/) as well.
