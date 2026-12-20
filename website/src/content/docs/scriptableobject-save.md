---
title: "Can You Save to a ScriptableObject? Why Values Reset in Builds"
description: "ScriptableObject values stick around in the Unity Editor, but reset every time a built game restarts. Learn why, and how to split responsibilities between ScriptableObjects and your save data, with code examples."
---

You put the player's coins in a ScriptableObject and add some during Play Mode. You stop and press Play again, and the coins are still there. "Great, it saves," you think. Then you build for mobile, and every time the app restarts, the coins are back to where they started.

**In a built game, a ScriptableObject can't be used to store save data.** Use it for data you set up as a developer that doesn't change during play, like item stats or enemy strength. This is often called *master data*. Save player progress to a file or similar.

## What is a ScriptableObject?

A ScriptableObject lets you store data as an asset, a file in your project's Assets folder. You can set its values in the Inspector, and multiple scenes and objects can reference the same data.

```csharp
using UnityEngine;

[CreateAssetMenu(menuName = "Game/Wallet")]
public sealed class Wallet : ScriptableObject
{
    public int Coins = 100;
}
```

Say you create the asset with **Assets → Create → Game → Wallet**, and a script in your game changes it with something like `wallet.Coins += 50;`.

## Why the Editor and builds behave differently

| | Unity Editor | Built game |
| --- | --- | --- |
| Change a value during play | It changes | It changes |
| Stop Play Mode / close the app | **The value stays** | The value is gone along with memory |
| Next launch | The changed value | The value from the build (100) |

In the Editor, changes made during Play Mode apply to the asset in your project itself. That's why the value survives stopping Play Mode, and it can even be written to the asset file when you save the project.

In a built game, assets are fixed at their contents from build time. Changing a value during play only changes it in memory, the temporary space the app uses while it's running. When the app closes, the change is gone, and the next launch starts from the built value again.

Unity's manual says the same: in a built game you can't save data to ScriptableObjects, but you can read the values you set up during development. [Unity: ScriptableObject](https://docs.unity3d.com/Manual/class-ScriptableObject.html)

## It causes problems in the Editor too

Because values stick in the Editor, you can run into a different problem.

For example, if you play-test many times with a `Wallet` asset whose starting coins are 100, the asset's value creeps up to something like 2,350. If you ship or commit that asset without noticing, new players will start with 2,350 coins.

If a value keeps changing between test runs, that's a sign your code is writing to a ScriptableObject during play.

## Separate fixed data from per-player data

As mentioned at the start, ScriptableObjects are a good home for **master data**.

Values that **change for each player**, like coins or item counts, belong in a save class that you write to a file.

| Example data | Where it goes |
| --- | --- |
| Item names, icons, prices | ScriptableObject |
| Enemy max HP, attack power | ScriptableObject |
| Stage layouts | ScriptableObject |
| Coins, owned items and their counts | Save data |
| Cleared stages, personal bests | Save data |
| Settings like volume | Save data (or PlayerPrefs) |

### Splitting item data, step by step

Put item info in a ScriptableObject and give each item an ID that never changes.

```csharp
using UnityEngine;

[CreateAssetMenu(menuName = "Game/Item")]
public sealed class ItemData : ScriptableObject
{
    public string Id;        // Used in saves. Don't change it after release
    public string DisplayName;
    public Sprite Icon;
    public int Price;
}
```

The save class only holds item IDs and counts.

```csharp
using System.Collections.Generic;

[System.Serializable]
public sealed class PlayerProgress
{
    public int Coins = 100;
    public List<ItemStack> Items = new();
}

[System.Serializable]
public sealed class ItemStack
{
    public string ItemId;
    public int Count;
}
```

When you display an item, look up its info from the saved ID.

```csharp
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public sealed class ItemCatalog : MonoBehaviour
{
    [SerializeField] List<ItemData> items; // Assign every ItemData in the Inspector

    public ItemData Find(string id) => items.FirstOrDefault(item => item.Id == id);
}
```

You save the ID because a reference to a ScriptableObject written to a file isn't guaranteed to point to the same asset on the next launch. It's the same reason [Sprites and prefabs don't survive a restart in JsonUtility](../jsonutility/#can-sprites-and-prefabs-be-referenced-after-a-restart).

With IDs in the save, you can rename items or swap their icons, and players keep everything they own.

## Saving the save class to a file

With Unity's built-in JsonUtility, saving and loading looks like this:

```csharp
var path = System.IO.Path.Combine(Application.persistentDataPath, "progress.json");

// Save
System.IO.File.WriteAllText(path, JsonUtility.ToJson(progress));

// Load on the next launch
var loaded = JsonUtility.FromJson<PlayerProgress>(System.IO.File.ReadAllText(path));
```

A real game also needs to handle a missing file on first launch and the app closing mid-save. [Why Save Data Gets Lost or Corrupted](../save-data-loss/)

With Saven, a save management library, you register your save class at startup and let it handle loading and saving.

```csharp
using Saven;

// Once, at startup
SavenManager.Register<PlayerProgress>("progress.dat");
SavenManager.Initialize();

// During the game
var progress = SavenManager.Get<PlayerProgress>();
progress.Coins += 50;
SavenManager.Save<PlayerProgress>();
```

For details, see [Basics of Saving and Loading](../getting-started/).

## When you need to change ScriptableObject values during play

Sometimes you want to start from a ScriptableObject's value and change it only during a fight, like an enemy's HP. Copy the value and change the copy.

```csharp
public sealed class Enemy : MonoBehaviour
{
    [SerializeField] EnemyData data; // A ScriptableObject with values like max HP
    int currentHp;

    void Start()
    {
        currentHp = data.MaxHp; // Copy the original value and reduce this one
    }

    public void TakeDamage(int damage) => currentHp -= damage;
}
```

Now the asset's max HP stays the same no matter how many times you play-test.

## Summary

- In a built game, values written to a ScriptableObject reset when the app restarts.
- In the Editor, values stick, so play-testing can change an asset's starting values.
- Keep fixed data in ScriptableObjects. Put per-player values in a save class and write it to a file.
- Save IDs for things like items, and look up the ScriptableObject from the ID when you display them.

Test this in a built game. Change a value, close the app, launch it again, and check whether the value is still there.

If you're not sure which way to save, see [How to Save Game Data in Unity](../save-methods/).
