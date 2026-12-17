---
title: "Serializers"
---

Choose the save format in **Window → Saven → Settings → Serializer**. The default is JsonUtility, and installing additional packages makes other formats available.

| Format | Additional package | Good for |
| --- | --- | --- |
| JsonUtility | Not needed (default) | Trying Saven first. Easy to set up |
| Newtonsoft.Json | `com.unity.nuget.newtonsoft-json` 3.0.2 or later | Handling Dictionaries and similar types as JSON |
| [MemoryPack](https://github.com/Cysharp/MemoryPack) | `com.cysharp.memorypack` 1.22.0 or later | When speed and size matter |
| [MessagePack v3](https://github.com/MessagePack-CSharp/MessagePack-CSharp) | `com.github.messagepack-csharp` 3.1.12 or later | When size matters |

Changing the format after release makes existing saves unreadable. We recommend locking it with [Release mode](../settings/#release-mode).

## Trying saving and loading

1. Add the package by following [Setup](#setup), and choose the format in **Serialization → Serializer** in the [settings window](../settings/#settings-window).
2. Set up the model's attributes and fields according to the table below. Model examples are in [MemoryPack](#memorypack) and [MessagePack v3](#messagepack-v3).
3. Try [saving and reloading](../#quick-start) with a new file name. To try the same format as the built app (Player) in the Editor, set **Editor Serializer Override** to **None**.

## Values that can be saved

Which types and members can be saved is determined by the serializer you choose. Saven adds no restrictions of its own.

| Format | Members that are saved | Main notes |
| --- | --- | --- |
| JsonUtility | `public` fields and fields with `[SerializeField]` | Properties, `Dictionary`, and multidimensional arrays are not saved. Nested classes also need `[Serializable]` |
| Newtonsoft.Json | `public` fields and properties | `Dictionary` can also be saved |
| MemoryPack | Add `[MemoryPackable]` to the model and make it `partial` | Nested custom classes also need `[MemoryPackable]` |
| MessagePack v3 | Members with `[Key]` | Add `[MessagePackObject]` to the model |

Members that aren't saved may not cause an error. If values don't come back, first check the specification of the serializer you use. See each library's documentation for details.

## Speed and size

With small data, or when adding Saven to a project that already saves as JSON, JSON formats are fine. If saves are likely to get large, or you want to minimize stutter when saving, we recommend the fast **MemoryPack**.

Median values when handling 10,000 inventory items on a Pixel 3a (Android 12, IL2CPP).

| Format | Size | Load time | Time stopped by saving |
| --- | ---: | ---: | ---: |
| JsonUtility | 680 KB | 58 ms | 56 ms |
| Newtonsoft.Json | 680 KB | 147 ms | 90 ms |
| MemoryPack | 330 KB | 18 ms | 10 ms |
| MessagePack | 200 KB | 31 ms | 15 ms |

The time stopped by saving is the time from calling auto-save until control returns to the game (writing happens on a worker thread, so this is mainly serialization time). One frame at 30 fps is about 33 ms, so with JSON formats, saves of this size drop frames when saving.

JsonUtility and Newtonsoft.Json can be converted on a worker thread with `InitializeAsync()`. When **Allow Worker Deserialization** is off, or for models with a registered schema migration, conversion happens on the main thread. For how this differs from `Initialize()` and when to use each, see [Which one to use](../getting-started/#which-one-to-use).

Measurement conditions and full data: [Deserialization device benchmarks](../deserialization-performance/) · [Auto-save device benchmarks](../autosave-performance/)

## Setup

Check each library's official documentation for installation steps, supported versions, and usage notes. The only work needed on Saven's side is to choose the format in **Serializer** after installing the package.

### JsonUtility

No extra work is needed. Add `[Serializable]` to the classes you save, and hold values in fields.

→ [JSON Serialization (Unity Manual)](https://docs.unity3d.com/Manual/json-serialization.html)

### Newtonsoft.Json

If `com.unity.nuget.newtonsoft-json` 3.0.2 or later is in the project, you can choose it in **Serializer**.

→ [Newtonsoft Json Unity Package](https://docs.unity3d.com/Packages/com.unity.nuget.newtonsoft-json@3.2/manual/index.html)

### MemoryPack

1. Install the UPM package `com.cysharp.memorypack` 1.22.0 or later and the matching MemoryPack NuGet package.
2. Choose **MemoryPack** in **Serializer**.
3. Add `[MemoryPackable]` to the model and make it `partial`. The following example can replace `PlayerProgress` from the Quick start. `[System.Serializable]` is added so JsonUtility can also be used in the Editor.

```csharp
[System.Serializable]
[MemoryPack.MemoryPackable]
public sealed partial class PlayerProgress
{
    public int Level = 1;
}
```

→ [Installing MemoryPack in Unity](https://github.com/Cysharp/MemoryPack#unity)

### MessagePack v3

1. Install the UPM package `com.github.messagepack-csharp` (3.x, 3.1.12 or later) and the NuGet packages `MessagePack`, `MessagePack.Annotations`, and `MessagePackAnalyzer`.
2. Choose **MessagePack** in **Serializer**.
3. For IL2CPP, add attributes to the model. Don't change the key numbers after release.

```csharp
[System.Serializable]
[MessagePack.MessagePackObject]
public sealed partial class PlayerProgress
{
    [MessagePack.Key(0)]
    public int Level = 1;
}
```

→ [Installing MessagePack for C# in Unity](https://github.com/MessagePack-CSharp/MessagePack-CSharp#unity)

## Saving in a different format only in the Editor

When you set **Editor Serializer Override**, the Editor saves in a different format and file from the built app. For example, you can use MemoryPack in the built app and readable JSON in the Editor.

- When you choose a JSON format, **Editor Text Saves** is on by default, and formatted JSON is saved to `<file name>.editor.json`.
- Even in projects that use encryption, you can [check unencrypted files in the Editor](../encryption/#checking-in-the-editor).
- Turning on **Minify** for JSON formats removes line breaks and indentation (off by default for JsonUtility, on for Newtonsoft.Json).

## Custom serializers

Put your `ISavenSerializer` implementation in an assembly included in builds (not an Editor-only assembly), and choose it in **Serializer** after compiling. To appear as a candidate, it must be a concrete class with `[Serializable]` and a public parameterless constructor. `MonoBehaviour` and `ScriptableObject` can't be used.

The following example shows where to convert a string to UTF-8 and where to specify your own format ID. For normal JSON saves, you can use the built-in JsonUtility.

```csharp
[System.Serializable]
public sealed class ExampleSerializer : Saven.ISavenSerializer
{
    public string FormatId => "example-json-v1";

    public byte[] Serialize<T>(T value)
        => System.Text.Encoding.UTF8.GetBytes(UnityEngine.JsonUtility.ToJson(value));

    public T Deserialize<T>(byte[] data)
        => UnityEngine.JsonUtility.FromJson<T>(System.Text.Encoding.UTF8.GetString(data));
}
```

`FormatId` is a UTF-8 string of 1–255 bytes that distinguishes it from other formats. A value of only whitespace can't be used. A file can't be loaded if its ID doesn't match the settings.

- For a JSON format, implementing `ISavenJsonSerializer` adds support for text saves in the Editor.
- If it is safe to run loading on a worker thread, also implement `ISavenWorkerDeserialization` and set `PreferWorkerThreadForDeserialization` to `true`.
