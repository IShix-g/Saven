---
title: "JsonUtility Not Saving? Common Causes and Fixes"
description: "JsonUtility.ToJson returns {}, properties or a Dictionary vanish, or values reset on load. See why values go missing in Unity serialization, with the JSON each case produces and how to fix it."
---

You save with level 35 and 12,800 coins, but after a restart only the player's name is left. The file exists, and the Console shows no errors. Where do you start?

First, look at **the JSON right before it's written to the file.**

```csharp
Debug.Log(JsonUtility.ToJson(data, true));
```

If the coins aren't in there, writing the file again won't help. When Unity converts data to JSON (*serialization*), fields it doesn't support can be dropped without any error.

| Symptom | Check first |
| --- | --- |
| [Only some values are missing from the JSON](#the-name-is-saved-but-level-and-coins-disappear) | Whether they're properties. Also see the [table of what can be saved](#are-private-static-and-readonly-fields-saved) |
| [The inventory disappears](#dictionary-contents-arent-saved) | Whether you're saving a dictionary as-is |
| [Only the equipment is missing](#a-nested-class-is-missing-serializable) | Whether the equipment class also has `[System.Serializable]` |
| [The map disappears](#maps-disappear-with-multidimensional-arrays-or-nested-lists) | Whether you're using multidimensional arrays or nested lists |
| [New fields have odd values in old saves](#what-happens-to-fields-missing-from-old-saves) | Whether values from before loading are left over |
| [`ToJson()` returns `{}`](#passing-an-array-or-list-directly-returns-empty-json) | Whether you passed an array or list directly, and whether the class has fields to save |
| [The JSON has the value, but the game doesn't show it](#testing-that-saved-values-come-back) | The values right after loading, and which object the game actually reads |
| [Sprite or prefab references don't come back after stopping Play Mode](#can-sprites-and-prefabs-be-referenced-after-a-restart) | Whether you're saving references to Unity objects directly |

Saven, the save management library this site documents, has the same limits when it uses its default JsonUtility. To save dictionaries or properties as-is, you can [change the save format](../serializers/). In a released game, you'll also need a way to carry over saves in the old format.

The examples below may need `using UnityEngine;` and `using System.Collections.Generic;`. When a "before" and "after" class share a name, replace the definition to try the fix.

## The name is saved, but level and coins disappear

This class has three values: name, level, and coins. All of them are `public`.

```csharp
[System.Serializable]
public class PlayerData
{
    public string Name;
    public int Level { get; set; }
    public int Coins { get; set; }
}
```

```csharp
var data = new PlayerData { Name = "Hero", Level = 35, Coins = 12800 };
Debug.Log(JsonUtility.ToJson(data, true));
```

Only the name makes it into the JSON:

```json
{
    "Name": "Hero"
}
```

`Name` is a field, while `Level` and `Coins` are properties. [Unity's serializer](https://docs.unity3d.com/6000.0/Documentation/Manual/script-serialization-rules.html) only reads and writes fields. Change the class like this:

```csharp
[System.Serializable]
public class PlayerData
{
    public string Name;
    public int Level;
    public int Coins;
}
```

Run the same code, and all three values are there:

```json
{
    "Name": "Hero",
    "Level": 35,
    "Coins": 12800
}
```

If you don't want other code changing the value, you can keep the saved field separate from a property the game reads:

```csharp
[SerializeField] private int _level = 1;
public int Level => _level;
public void LevelUp() => _level++;
```

In this case, the name in the JSON is `_level`. If released saves already contain `Level`, read about [carrying over old data](../schema-migration/) before renaming.

## Dictionary contents aren't saved

Let's try a dictionary so items can be looked up by ID.

```csharp
[System.Serializable]
public class Inventory
{
    public int Capacity = 100;
    public Dictionary<string, int> Items = new();
}
```

```csharp
var bag = new Inventory();
bag.Items["Potion"] = 10;
bag.Items["Sword"] = 1;
Debug.Log(JsonUtility.ToJson(bag));
```

JsonUtility doesn't support `Dictionary`, so only the capacity is left:

```json
{"Capacity":100}
```

### Option A: store ID and count pairs in a list

If you mostly show the inventory as a list, the game can use the same shape you save.

```csharp
[System.Serializable]
public class ItemStack
{
    public string Id;
    public int Count;
}

[System.Serializable]
public class Inventory
{
    public int Capacity = 100;
    public List<ItemStack> Items = new();
}
```

```csharp
var bag = new Inventory();
bag.Items.Add(new ItemStack { Id = "Potion", Count = 10 });
bag.Items.Add(new ItemStack { Id = "Sword", Count = 1 });
Debug.Log(JsonUtility.ToJson(bag));
```

```json
{"Capacity":100,"Items":[{"Id":"Potion","Count":10},{"Id":"Sword","Count":1}]}
```

If you want dictionary lookups, you can convert to a list only when saving.

<details>
<summary>Option B (advanced): use a dictionary in game, a list when saving</summary>

If you look up item counts by ID a lot, combine the `ItemStack` above with [ISerializationCallbackReceiver](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/ISerializationCallbackReceiver.html). Build the list before writing, and rebuild the dictionary after loading.

```csharp
[System.Serializable]
public class Inventory : ISerializationCallbackReceiver
{
    public int Capacity = 100;
    [System.NonSerialized] public Dictionary<string, int> Items = new();
    [SerializeField] private List<ItemStack> _stacks = new();

    public void OnBeforeSerialize()
    {
        _stacks ??= new List<ItemStack>();
        _stacks.Clear();
        foreach (var pair in Items)
            _stacks.Add(new ItemStack { Id = pair.Key, Count = pair.Value });
    }

    public void OnAfterDeserialize()
    {
        Items = new Dictionary<string, int>();
        if (_stacks == null) return;

        foreach (var stack in _stacks)
        {
            if (stack == null || string.IsNullOrEmpty(stack.Id)) continue;
            Items[stack.Id] = stack.Count;
        }
    }
}
```

If the same ID appears twice, this example keeps the later count. These callbacks may run off the main thread, so only convert data here, and update the inventory screen elsewhere in your game.

</details>

### Option C: use a serializer that supports dictionaries

If several classes use dictionaries and you want to stay with JSON, [Newtonsoft.Json](https://www.newtonsoft.com/json/help/html/SerializeDictionary.htm) is an option. With the original dictionary-based `Inventory` and `bag`, add the package and convert like this:

```csharp
string json = Newtonsoft.Json.JsonConvert.SerializeObject(bag);
var loaded = Newtonsoft.Json.JsonConvert.DeserializeObject<Inventory>(json);
Debug.Assert(loaded.Items["Potion"] == 10);
```

If existing JSON files only contain `Capacity`, switching serializers won't bring the item counts back. Check what's actually in the old files before you switch.

## Passing an array or List directly returns empty JSON

```csharp
int[] scores = { 100, 200, 300 };
Debug.Log(JsonUtility.ToJson(scores)); // {}
```

Passing an array directly to [ToJson](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/JsonUtility.ToJson.html) doesn't give you a JSON array of its elements. To save an array or a `List<int>`, make it a field of a class.

```csharp
[System.Serializable]
public class ScoreData
{
    public int[] Scores;
}
```

```csharp
var data = new ScoreData { Scores = new[] { 100, 200, 300 } };
string json = JsonUtility.ToJson(data);
var loaded = JsonUtility.FromJson<ScoreData>(json);
Debug.Assert(loaded.Scores.Length == 3 && loaded.Scores[2] == 300);
```

```json
{"Scores":[100,200,300]}
```

If an external service sends you `[100,200,300]`, that doesn't match the shape this class expects, since it starts with `[` instead of `{`. If you can't change the incoming format, consider a library that can read top-level arrays.

## A nested class is missing Serializable

If only the equipment slot goes missing, check the class for a single piece of equipment as well as the parent class.

```csharp
[System.Serializable]
public class CharacterData
{
    public int Level;
    public Equipment Weapon;
}

[System.Serializable] // Equipment needs it too
public class Equipment
{
    public string ItemId;
    public int Durability;
}
```

Even with `List<Equipment>` or `Equipment[]`, the element type still needs `[System.Serializable]`.

## Maps disappear with multidimensional arrays or nested Lists

JsonUtility can't save `int[,]`, `int[][]`, or `List<List<int>>` as-is. For a board with a fixed size, store the width and a one-dimensional array, and you can still look up cells by coordinates.

```csharp
[System.Serializable]
public class Board
{
    public int Width;
    public int[] Cells;

    public int GetCell(int x, int y) => Cells[y * Width + x];
}
```

For example, a board 3 cells wide and 2 tall is stored like this:

```json
{"Width":3,"Cells":[1,2,3,4,5,6]}
```

With the top-left at (0, 0), `GetCell(1, 1)` returns 5, the value at index 4. If rows have different lengths, wrap one row's array in a class, like `ScoreData` above, and make an array of that class.

## Are private, static, and readonly fields saved?

A quick reference for declarations in the same class. Each row is a separate example.

| Declaration | In the JSON? |
| --- | --- |
| `public int Level;` | Yes |
| `private int _level;` | No |
| `[SerializeField] private int _level;` | Yes |
| `public int Level { get; set; }` | No |
| `public static int Level;` | No |
| `public readonly int Level;` | No |
| `public int[] Levels;` | Yes |
| `public List<int> Levels;` | Yes |
| `public Dictionary<int, int> Levels;` | No |

`[SerializeField]` lets you save private fields of supported types. Adding it to a dictionary or a `static` field doesn't lift the limits on those types or declarations.

## What happens to fields missing from old saves?

An update adds titles, but old saves only contain the level. Let's compare two ways of loading them.

```csharp
[System.Serializable]
public class Profile
{
    public int Level;
    public string[] TitleIds = System.Array.Empty<string>();
}
```

```csharp
const string oldJson = "{\"Level\":35}";

var fresh = JsonUtility.FromJson<Profile>(oldJson);
Debug.Log(fresh.TitleIds?.Length); // 0

var existing = new Profile { TitleIds = new[] { "champion" } };
JsonUtility.FromJsonOverwrite(oldJson, existing);
Debug.Log(existing.TitleIds.Length); // 1
```

[FromJson](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/JsonUtility.FromJson.html) creates a new instance, so fields missing from the JSON keep the defaults from their declarations. Here, that's an empty array.

[FromJsonOverwrite](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/JsonUtility.FromJsonOverwrite.html), on the other hand, leaves fields missing from the JSON untouched. If you load another player's save into the same object, the previous player's titles can stick around. When you're replacing the data entirely, loading into a new instance makes your intent clearer.

### Filling in null after loading

An array can end up `null`, for example when it has no initializer or another serializer loads it. Fill it in with an empty array before the game uses it.

If you load with JsonUtility yourself, do it right after loading:

```csharp
using System.IO;
using UnityEngine;

[System.Serializable]
public class Profile
{
    public int Level;
    public string[] TitleIds = System.Array.Empty<string>();
}

public static class ProfileStorage
{
    static string FilePath => Path.Combine(Application.persistentDataPath, "profile.json");

    public static Profile Load()
    {
        if (!File.Exists(FilePath))
            return new Profile();

        var profile = JsonUtility.FromJson<Profile>(File.ReadAllText(FilePath));
        profile.TitleIds ??= System.Array.Empty<string>(); // only assigns when null
        return profile;
    }
}
```

`??=` only assigns when the value is `null`, so earned titles are kept.

With Saven, have `Profile` implement `ISavenInitialize`. [Saven calls `OnSavenInitialize()` after loading](../getting-started/#adding-post-load-initialization-to-models), so you don't need to write something like `Load()` above.

```csharp
using Saven;

[System.Serializable]
public class Profile : ISavenInitialize
{
    public int Level;
    public string[] TitleIds = System.Array.Empty<string>();

    public void OnSavenInitialize()
    {
        TitleIds ??= System.Array.Empty<string>();
    }
}
```

## Can Sprites and prefabs be referenced after a restart?

Say you add `public Sprite Icon;` to the class you save, to remember how a piece of equipment looks. A test that loads right after saving might even show the image.

[JsonUtility.ToJson](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/JsonUtility.ToJson.html) stores references to Unity objects as instance IDs that are only valid in the current session. After a restart, there's no guarantee the same image or prefab will be found.

Instead, save the equipment's ID and the values unique to that player, such as durability:

```json
{"ItemId":"iron_sword","Durability":72}
```

At startup, look up `iron_sword` in your game's item list to get its icon and prefab. You can then translate display names without changing the saved ID.

## When to choose something other than JsonUtility

| Serializer | Properties | Dictionary | Output |
| --- | --- | --- | --- |
| JsonUtility | Not supported | Not supported | JSON |
| Newtonsoft.Json | Supported | Supported | JSON |
| MemoryPack | Supported | Supported | Binary |
| MessagePack v3 | Specified with attributes | Supported | Binary |

JsonUtility comes with Unity. The other three need extra packages. With MemoryPack, make the class `partial` and add `[MemoryPackable]`. With MessagePack v3, add `[MessagePackObject]` and a `[Key]` on each member. [Setup in Saven and class examples](../serializers/)

If only one field is missing, start by checking its declaration. If dictionary conversion code keeps piling up, look at Newtonsoft.Json. If save hitches bother you too, see the [speed and size comparison on real devices](../save-methods/). Changing formats in a released game requires migrating from the old format.

## Testing that saved values come back

Finally, let's test only the conversion, before anything is written to a file, using the `PlayerData` fixed in the first section. This is an Edit Mode test for the Unity Test Framework.

```csharp
using NUnit.Framework;
using UnityEngine;

public class PlayerDataTests
{
    [Test]
    public void ProgressSurvivesJsonRoundTrip()
    {
        var before = new PlayerData { Name = "Hero", Level = 35, Coins = 12800 };
        string json = JsonUtility.ToJson(before);
        var after = JsonUtility.FromJson<PlayerData>(json);

        Assert.That(after, Is.Not.Null);
        Assert.That(after.Name, Is.EqualTo(before.Name));
        Assert.That(after.Level, Is.EqualTo(before.Level));
        Assert.That(after.Coins, Is.EqualTo(before.Coins));
    }
}
```

If you test with 0 coins, the test passes even when coins aren't saved and just fall back to the default 0. **Use values that differ from the defaults, and compare them with what you load back.**

Once this test passes, save to an actual file, restart the game, and check that the same values come back. If you check with Saven's [Save File Viewer](../save-file-viewer/), exit Play Mode before opening the saved file. During Play Mode, the preview also shows in-memory values that haven't been written yet.

Saven's post-write verification can't catch coins that were already dropped during conversion. [Post-save verification](../data-safety/#verification-after-saving) checks that the file isn't corrupted, while a test that compares values checks that you can continue from where you saved.
