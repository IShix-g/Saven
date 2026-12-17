---
title: "Save File Viewer"
---

The Save File Viewer is a Unity Editor-only feature. Open it from **Window → Saven → Save File Viewer** to view, search, and edit the contents of save files.

**Stop Play to edit saved values.** During Play, you can [preview values in memory](#play-mode-preview). To keep states for testing, use [snapshots](#snapshots).

## Viewing

1. During Play, load or save once, then stop Play.
2. Open the Save File Viewer and select a file name.
3. Expand nested items with the arrows to check values.

- Hold **Option** (macOS) / **Alt** (Windows) while clicking an arrow to expand or collapse that whole branch.
- **Refresh** reloads the file and the list.
- **Last save** shows the time of the last save and what triggered it (manual, auto, on pause, and so on), and **Last recovery** shows the recovery history.

The Viewer records files that were successfully loaded or saved in the Editor in `Assets/Editor/SavenSaveCatalog.asset` and opens them from there. You can share this asset with Git.

### When a file doesn't appear in the list

First, press Play on the [Quick start](../#quick-start) and check that "Saved Level" appears, then stop Play and press **Refresh**. If you use an Editor-only save format, also check the [Editor Serializer Override](../serializers/#saving-in-a-different-format-only-in-the-editor) and the save location.

## Editing

1. If the lock at the right end of the toolbar is closed, click it to unlock.
2. Click the value you want to change and edit it.
3. Press **Save** to overwrite the file.

![Searching fields and editing a value in the Save File Viewer](../../assets/images/viewer-edit.gif)

| What you can edit | What you can't edit |
| --- | --- |
| Strings, numbers, booleans, enums | The number and order of array and list elements |
| Public fields of nested classes and structs | Dictionary keys; adding or removing entries |
| Existing elements of arrays and `List<T>`, Dictionary values | |

- The file before overwriting is kept as `.before-edit.bak`.
- The lock at the right end of the toolbar locks editing, saving, and restoring or deleting snapshots.
- With `JsonUtility`, unsupported types such as dates, GUIDs, and Dictionaries are shown as `(unsupported by JsonUtility)`.

## Searching

In the search field above the table, enter a field name, a path such as `player.inventory[3].count`, a type name, or a value.

- Case is ignored. Collapsed items are searched too.
- Move between results with **↓** / **↑**, or Enter / Shift+Enter.

## Snapshots

You can keep a save under a name, such as "Before the boss fight".

![List of snapshots](../../assets/images/viewer-snapshots.webp)

*An example with **Snapshots** at the top right open. The saved "Stage 1" appears under **Saved Snapshots**.*

1. Press **Snapshots** at the right end of the **Save File** row.
2. With **Create Snapshot…**, enter a title and press **Create**.
3. Press a row in the list to see its contents. **Restore…** restores it and **Delete…** deletes it.

When you restore, the file being overwritten is moved aside as `.before-restore.bak`.

### Creating from code

You can call it from the main thread at any point during Play. In a built app (Player), it does nothing and completes immediately.

To continue without waiting for the snapshot, use the following call. Errors are logged to the Unity Console.

```csharp
SavenManager.SaveSnapshotOnEditor<PlayerProgress>("Before the boss fight");
```

To wait for both the save file and the snapshot to be written or to handle errors yourself, use the async version.

```csharp
await SavenManager.SaveSnapshotAsyncOnEditor<PlayerProgress>("Before the boss fight");
```

## Play Mode Preview

When Play starts, the Viewer switches to **Play Mode Preview** and shows the values of the models in memory instead of the save file. You can also see changes that haven't been saved yet. Values can't be edited.

![Preview during Play](../../assets/images/viewer-playmode.webp)

*Choose the target from **Preview Model** at the top. **Refresh** at the top left reloads the current values.*

- Turn on **Auto Refresh** to reload values every second.
- During Play, you can still search and create or delete snapshots. Restore after stopping Play.
- When Play stops, the Viewer switches to the file of the model you were viewing.

With **Saven → Samples → ViewerPreview**, you can try changing values from the Game view.
