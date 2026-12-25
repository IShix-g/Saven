---
title: "Passing Only Part of the Save Data"
---

For most services, `SaveState<T>` is enough. When a class needs only part of the save data, you can optionally use `SaveStatePart<T>`. It works without a DI container.

## When to use it

Suppose an `InventoryService` only needs the player's items. You can give it access to those items without making it depend on the player's level or the rest of `PlayerProgress`.

This example extends the [`PlayerProgress` class from the overview](../#quick-start) with an `Items` field. `PlayerProgress` is the entire save data, and `ItemDatas`, which holds the player's items, is one part of it.

```csharp
[System.Serializable]
public sealed class PlayerProgress
{
    public int Level = 1;
    public ItemDatas Items = new ItemDatas();
}

[System.Serializable]
public sealed class ItemDatas
{
    public int Count;
}
```

## Using it without DI

`SaveStatePart<ItemDatas>` gives the service access to the current items. `InventoryService` receives it through the constructor, keeps it, and reads its `.Model` whenever it needs the current items. It does not need to know about `PlayerProgress`.

```csharp
using Saven;

public sealed class InventoryService
{
    readonly SaveStatePart<ItemDatas> _items;

    public InventoryService(SaveStatePart<ItemDatas> items) => _items = items;

    public ItemDatas Items => _items.Model;
}
```

To create the service, wait until [Saven is initialized](../getting-started/#flow). Start with `GetState`, then use `GetPart` to select `Items`.

```csharp
var saves = SavenManager.GetInitializedService();
var state = saves.GetState<PlayerProgress>();
var items = state.GetPart(player => player.Items);
var inventory = new InventoryService(items);
```

## What gets saved

The service can still modify the items. Saving writes the entire `PlayerProgress` model, including the items. Saven creates no separate file for them.

```csharp
inventory.Items.Count++;
SavenManager.Save<PlayerProgress>(); // Saves Level and Items together
```

## Registering the part with VContainer or Reflex

To let the container construct `InventoryService`, add this line to the registration code for [VContainer](../di/#vcontainer) or [Reflex](../di/#reflex). Both integrations use the same call. `saves` is the service that the registration code gets from `SavenManager.GetInitializedService()`.

```csharp
builder.RegisterSaveStatePart<PlayerProgress, ItemDatas>(saves, player => player.Items);
```

Register `InventoryService` the same way the linked code registers `PlayerProgressService`.

- `RegisterAllSaveStates` does not register parts.
- If you register multiple parts of the same child type, the constructor parameter type alone cannot distinguish them.

## Other ways to get a part

After initialization, you can also get the part directly from either `SavenService` or `SavenManager`. Choose one of these calls.

```csharp
var fromService = saves.GetStatePart<PlayerProgress, ItemDatas>(player => player.Items);
var fromManager = SavenManager.GetStatePart<PlayerProgress, ItemDatas>(player => player.Items);
```

## How it behaves

- Each call creates a new `SaveStatePart`. Each read of `.Model` runs the selector (`player => player.Items`) on the current parent. After a reset or restore, read `.Model` on the same `SaveStatePart<ItemDatas>` to get the current items. An `ItemDatas` reference saved earlier still points to the old instance.
- The selector should return the child reference held by the parent. Its result may be null, and exceptions from the selector propagate to the reader. Passing a null selector throws `ArgumentNullException` at acquisition or registration.
- `LoadStatus`, `FilePath`, and `HasSaveFile()` reflect the parent. `BeforeSave`, `SaveCompleted`, `ResetCompleted`, and `Reloaded` follow the parent's save lifecycle. Directly replacing `Items` does not raise these events.

## Edit Mode tests

This test checks that the same `InventoryService` returns the new items after they are replaced. You can run it without a container or a scene.

Use this code inside an NUnit test method. The required `using` directives and the setup and cleanup of the temporary directory (`testDirectory`) are the same as in [Edit Mode tests for DI](../di/#edit-mode-tests).

```csharp
var configuration = new SavenConfiguration(saveDirectoryRoot: testDirectory);
configuration.Register<PlayerProgress>("progress.dat");
var saves = SavenInitializer.Initialize(configuration);

var state = saves.GetState<PlayerProgress>();
var inventory = new InventoryService(state.GetPart(player => player.Items));
var original = inventory.Items;
Assert.That(original, Is.SameAs(state.Model.Items));

state.Model.Items = new ItemDatas();

Assert.That(inventory.Items, Is.SameAs(state.Model.Items));
Assert.That(inventory.Items, Is.Not.SameAs(original));
```
