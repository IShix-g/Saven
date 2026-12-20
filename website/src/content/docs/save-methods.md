---
title: "How to Save Game Data in Unity: PlayerPrefs vs JSON vs Binary vs SQLite"
description: "Compare PlayerPrefs, JSON, binary formats, and SQLite for Unity save data with code examples. See real-device numbers for MemoryPack and MessagePack, how Easy Save 3 and Saven differ, and how to pick the right approach for your game."
---

Say you're making a puzzle game and want to save the next unlocked stage and the player's coins. Two integers in `PlayerPrefs` seem like all you need.

Then the requests start: stars per stage, first-clear rewards, personal best times. Next comes "Show me only the stages without three stars, sorted by best time."

At that point, the right choice depends on **what you save together, and how you need to read it back.** Let's compare the options using one example: the player clears stage 12 and earns 100 coins.

## Which approach fits your game?

A *serializer* is what converts your data into a storable format such as JSON or binary.

| What you want to do | Start with | How to inspect it during development |
| --- | --- | --- |
| Keep a few values like volume or a high score | PlayerPrefs | Read a value by its key |
| Save progress and inventory together, and read the file directly | JSON | Open the file in a text editor |
| Inventory keeps growing, and saves cause hitches or large files | Binary (MemoryPack, MessagePack) | Load it back with the same serializer |
| Search or update just a few rows in a large set of records | SQLite | Query it with SQL |

You also need to decide whether to write the file handling and failure recovery yourself or hand them to a save management library. This article looks at Easy Save 3 from the Asset Store and Saven, the library this site documents. Libraries and formats can be combined. For example, Saven can manage saving while MemoryPack handles the binary conversion.

The code below focuses on how each approach represents the same progress. Before the clear, the player is on stage 12 with 400 coins. After it, they're on stage 13 with 500 coins.

## PlayerPrefs: one value per key

[PlayerPrefs](https://docs.unity3d.com/ScriptReference/PlayerPrefs.html), built into Unity, stores `int`, `float`, and `string` values under string keys.

```csharp
// When the stage is cleared
PlayerPrefs.SetInt("NextStage", 13);
PlayerPrefs.SetInt("Coins", 500);
PlayerPrefs.Save();

// On the next launch. First-time players start at stage 1 with 0 coins
int nextStage = PlayerPrefs.GetInt("NextStage", 1);
int coins = PlayerPrefs.GetInt("Coins", 0);
```

For settings like volume or language, it's convenient to read and write only the keys you need. Once you track stars for every stage, though, you have to invent your own key scheme, such as `Stage_12_Stars`.

Now add a "Start over" button that resets progress but keeps the volume setting. You'll need to track which keys belong to progress. When you find yourself listing those keys in several places, it's time to group the data into one class.

If your game is already out and uses PlayerPrefs, you can [import the old values the first time the new version runs](../importer/).

## JSON: save progress as one object

Put the stage number and coins in one class. The library examples later in this article use it too.

```csharp
[System.Serializable]
public sealed class Progress
{
    public int NextStage = 1;
    public int Coins;
}
```

Unity's built-in [JsonUtility](https://docs.unity3d.com/ScriptReference/JsonUtility.html) converts between a class and a JSON string.

```csharp
var progress = new Progress { NextStage = 13, Coins = 500 };
var path = System.IO.Path.Combine(Application.persistentDataPath, "progress.json");

// Save
string json = JsonUtility.ToJson(progress);
System.IO.File.WriteAllText(path, json);

// Read the file back
var loaded = JsonUtility.FromJson<Progress>(System.IO.File.ReadAllText(path));
```

Open `progress.json` in the [save folder](../save-data-location/) and you'll see:

```json
{"NextStage":13,"Coins":500}
```

If a player reports "I moved to the next stage, but my coins didn't go up," open the file. If it says 400, look at the saving code. If it says 500, look at loading or display.

### Some values aren't saved by JsonUtility

If you write `public int Coins { get; set; }`, `Coins` becomes a property, and JsonUtility doesn't save properties. A `Dictionary<int, int>` keyed by stage number isn't saved as-is either.

To stay with JSON, use an array of small classes that hold a stage number and star count, or consider Newtonsoft.Json, which handles dictionaries. [Common JsonUtility pitfalls and fixes](../jsonutility/) · [Which values each serializer can save](../serializers/#values-that-can-be-saved)

:::caution[Writing files in a real game]
The example above writes the file directly so you can see the result. In a real game, the file won't exist on first launch, and the app can be killed while it's overwriting an existing file. Before release, [write through a temporary file and keep a backup](../save-data-loss/), and decide what happens when loading fails.
:::

## Binary: smaller files and faster saves

Late in a game, the inventory can grow to thousands of items. If auto-save makes the game stutter on real devices, try converting the same data into a different format and compare.

MemoryPack and MessagePack both convert data into a byte array.

<details>
<summary>Converting the stage number and coins with MemoryPack</summary>

With [MemoryPack](https://github.com/Cysharp/MemoryPack), add `[MemoryPackable]` to the class you save and mark it `partial`.

```csharp
using MemoryPack;

[MemoryPackable]
public partial class PackedProgress
{
    public int NextStage;
    public int Coins;
}
```

```csharp
var progress = new PackedProgress { NextStage = 13, Coins = 500 };
byte[] bytes = MemoryPackSerializer.Serialize(progress);
var loaded = MemoryPackSerializer.Deserialize<PackedProgress>(bytes);
```

</details>

<details>
<summary>Converting the stage number and coins with MessagePack</summary>

With [MessagePack for C#](https://github.com/MessagePack-CSharp/MessagePack-CSharp), one option is to give each field a number. After release, keep each number tied to the same meaning, and never reuse the number of a removed field.

```csharp
using MessagePack;

[MessagePackObject]
public class KeyedProgress
{
    [Key(0)] public int NextStage;
    [Key(1)] public int Coins;
}
```

```csharp
var progress = new KeyedProgress { NextStage = 13, Coins = 500 };
byte[] bytes = MessagePackSerializer.Serialize(progress);
var loaded = MessagePackSerializer.Deserialize<KeyedProgress>(bytes);
```

</details>

To keep the data for the next launch, write the bytes to a file. With Saven, you [pick the format with an attribute on the class](../serializers/), and Saven handles both the conversion and the file reads and writes.

### How big is the difference with 10,000 items?

These numbers come from Saven's device tests on a Pixel 3a (Android 12, IL2CPP) with 10,000 inventory items. Times are medians, and the JSON is not pretty-printed.

| Library | Size | Game paused while saving | Time to convert back on load |
| --- | ---: | ---: | ---: |
| JsonUtility | 680 KB | 56 ms | 58 ms |
| Newtonsoft.Json | 680 KB | 90 ms | 147 ms |
| MemoryPack | 330 KB | 10 ms | 18 ms |
| MessagePack v3 | 200 KB | 15 ms | 31 ms |

For saving, the file is written on a background thread, and the time measured is until control returns to the game. Load times don't include reading the file. For full test conditions, see the [auto-save device test](../autosave-performance/) and the [deserialization device test](../deserialization-performance/).

Under these conditions, MemoryPack paused the game the least, and MessagePack produced the smallest file. A save with only a stage number and coins won't necessarily show the same gap. When you compare in your own game, use a late-game save with a full inventory.

### Comparing the four serializers

| Serializer | Setup | Speed | Size | Properties | Dictionary | Text |
| --- | :---: | :---: | :---: | :---: | :---: | :---: |
| JsonUtility | ★★★ | ★★☆ | ★☆☆ | No | No | Yes |
| Newtonsoft.Json | ★★☆ | ★☆☆ | ★☆☆ | Yes | Yes | Yes |
| MemoryPack | ★☆☆ | ★★★ | ★★☆ | Yes | Yes | No |
| MessagePack v3 | ★☆☆ | ★★★ | ★★★ | Opt-in | Yes | No |

- **Setup:** How easy it is to add. ★★★ comes with Unity. ★★ needs a package. ★ needs a package plus attributes or similar on the classes you save.
- **Speed and size:** A rough guide based on the 10,000-item measurements above. The ranking can change with your data and devices.
- **Properties and Dictionary:** Whether they can be saved as-is. "Opt-in" means you mark each member with an attribute.
- **Text:** Whether you can read the saved file in a text editor.

## SQLite: read only the records you need

Suppose your game grows to 1,000 stages. If you can load every stage result at startup and filter in memory, the file-based approaches above are still enough.

But if play history grows every day and each screen needs a different slice of it, SQLite is worth considering. To use it from Unity, add an SQLite library that supports your target platforms.

For example, say you record each cleared stage's number, stars, and best time in a `stage_results` table. This query returns up to 10 stages with fewer than three stars, fastest first:

```sql
SELECT stage_id, stars, best_time_ms
FROM stage_results
WHERE stars < 3
ORDER BY best_time_ms ASC, stage_id ASC
LIMIT 10;
```

If clear records and the coin balance live in separate tables, you can wrap both updates in one [transaction](https://www.sqlite.org/transactional.html). If one update fails partway through, both are rolled back.

The cost is that you have to design tables and plan how to add columns in updates. Base the decision less on record count and more on which screens search or update the data, and how often.

## How do Easy Save 3 and Saven compare?

Let's save the same `Progress` with each. Both examples assume the library is already installed.

### Easy Save 3: save by key

```csharp
// On clear
var progress = new Progress { NextStage = 13, Coins = 500 };
ES3.Save("progress", progress);

// On the next launch
var loaded = ES3.Load<Progress>("progress", new Progress());
```

You save the object under the key `"progress"` and load it with the same key. You can also pass a default for when the key doesn't exist. If you think of settings and progress as key-value pairs, this style feels natural. [ES3.Save](https://docs.moodkie.com/easy-save-3/es3-api/es3-methods/es3-save/) · [ES3.Load](https://docs.moodkie.com/easy-save-3/es3-api/es3-methods/es3-load/)

### Saven: register a class

In Saven, you register the class to save and its file name at startup. Run this code inside an async method when the game starts.

```csharp
using Saven;

// Once, at startup
SavenManager.Register<Progress>("progress.dat");
await SavenManager.InitializeAsync();        // Load saved data
await SavenManager.RecoverPendingLoadsAsync(); // Try to recover data that couldn't be loaded
```

To show players their options when recovery fails, set up the [recovery dialog](../dialogs/).

After startup, you can get the loaded data anywhere in the game by its class. When a stage is cleared, update it and save.

```csharp
var progress = SavenManager.Get<Progress>();
progress.NextStage = 13;
progress.Coins += 100;
SavenManager.Save<Progress>();
```

`Save<Progress>()` usually returns before the write finishes. If you need to [wait for the write to complete](../getting-started/#waiting-for-completion-with-saveasync), for example before switching scenes, replace the last line with `await SavenManager.SaveAsync<Progress>();` inside an async method.

Registered classes can also use [interval saves and saving on pause](../auto-save/), [recovery from backups](../data-safety/), and [save inspection in the Editor](../save-file-viewer/).

Whichever you try, don't stop at checking that saving and loading work. Also check what happens when the file is corrupted. A first-time player and a player whose save couldn't be loaded need different messages when the game starts.

## How would you choose for your game?

For the puzzle game from the start of this article, keep volume in PlayerPrefs and put the next stage and coins together in `Progress`. If you always load stars and best times together too, start by storing per-stage records in an array and saving it all as JSON.

| Example game | Setup to consider | Why |
| --- | --- | --- |
| Short mini-game | PlayerPrefs | Only a high score and volume, each updated on its own |
| Stage-based puzzle game | JSON plus a save management library | Easy to inspect rewards and progress during development, and recovery is testable |
| RPG with an ever-growing inventory | MemoryPack or MessagePack plus a save management library | Keep late-game save pauses and file size down |
| Game that searches past matches | Player progress in a file, match history in SQLite | Load progress all at once and query only the matches you need |

If you're still unsure, run these three tests:

1. **Continue a game.** Clear stage 12, restart the app, and check that stage 13 is unlocked and the player has 500 coins.
2. **Play with late-game data.** Fill up the inventory or history, and check on a real device that [saving during play](../save-on-quit/) doesn't get in the way.
3. **Load an old save.** Save with the previous build and load it in the new one. Check that the 500 coins survive even after you add per-stage stars.

If you switch from JSON to binary after release, you'll need code that reads the old format and writes the new one. Once you've settled on a format, keep a save made with a real build so you can test your next update against it.
