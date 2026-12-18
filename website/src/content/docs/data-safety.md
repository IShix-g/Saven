---
title: "How Saven Protects Saves"
---

Saven is designed so that saves are not lost even if the app crashes while saving or the storage has a problem. For diagrams, see the [load and save flow](../save-recovery/).

See [Save Protection Levels and Recovery](../save-protection/) to compare what you can recover with each setup.

However, Saven alone can't protect saves 100%. It can't prevent device failure or loss, or the app being deleted, so if you can, combine it with [cloud save](../cloud-save/) ([what local saving can't protect](#what-local-saving-cant-protect)).

[Normal saving](../getting-started/#how-to-save) alone enables backups and recovery on load. Verification after saving is also on by default. To let the player choose how to recover, set up the [Dialog Presenter](../dialogs/#enabling-dialogs) and call `RecoverPendingLoadsAsync()` after `InitializeAsync()`.

[Try backup recovery](https://github.com/IShix-g/Saven/blob/main/Packages/com.ishix.saven/Samples~/SaveTest/README.md#実機で確認する手順) · [Checking when loading fails](../getting-started/#when-a-save-is-corrupted)

## Save flow

```mermaid
flowchart LR
    temp["① Write to a temporary file"] -->|Write complete| swap["② Swap it with the main file"]
    swap -->|Old main file| backup["③ Keep it as a backup"]
    swap -->|New main file, when verification is on| verify["④ Read the main file back<br/>and compare SHA-256"]
```

1. **Write to a temporary file**: Instead of overwriting the main file directly, Saven writes to a temporary file in the same folder.
2. **Swap it with the main file**: The temporary file replaces the main file only after writing finishes. If the app crashes midway, the main file stays as it was.
3. **Keep the old main file as a backup**: The previous main file remains as `*.saven.backup.*`.
4. **Verify after saving**: When verification is on, Saven reads the latest main file back and compares it with the SHA-256 computed when writing.

## Verification after saving

Toggle it with **Settings → Save Settings → Verify After Save** (on by default).

- Verification runs on a worker thread and does not stop the game. Even with encryption, no decryption is needed.
- Even with consecutive saves, backup candidates are usually kept to 3 or fewer. When verification passes, Saven keeps one verified backup and cleans up the rest.
- You can await the result with `GetState<T>().LatestVerification`. `false` means the comparison failed. Even then, the backups remain, and your game decides whether to save again.

### Waiting for the verification result after writing

After waiting for the write with `SaveAsync<T>()`, await `LatestVerification` only if you also need the comparison result. It is `null` if there is no verification result yet, and it may be canceled if a new save replaces the verification in progress.

```csharp
await SavenManager.SaveAsync<PlayerProgress>();
var verification = SavenManager.GetState<PlayerProgress>().LatestVerification;
if (verification != null)
{
    try
    {
        if (!await verification)
            Debug.LogWarning("Could not verify the written file");
    }
    catch (System.OperationCanceledException)
    {
        Debug.Log("Verification of this save was canceled");
    }
}
```

## Automatic recovery on load

If the main file is corrupted, Saven looks for a readable file in this order.

1. Backup candidates (newest first)
2. A temporary file left over from an interrupted write (`<file name>.saven.tmp`; restored as the main file if it passes verification)

If backup recovery fails, synchronous `Initialize()` preserves the unreadable save and tries to save fresh defaults without prompting the player. With `InitializeAsync()`, the save [awaits a recovery choice](../getting-started/#when-a-save-is-corrupted).

## Falling back to another save location

When the normal save location can't be written for reasons other than low storage, such as file permission errors, Saven tries to save with the same file name in `Recovery/` inside the save folder.

- Once writing to and verifying the fallback location succeeds, later loads and saves use the fallback location. This continues after the app restarts.
- If neither location can be written, the [dialog for when saving fails](../dialogs/#when-a-save-fails-during-play) is shown if the standard dialog is enabled.

## Incompatible saves

For a serializer or schema mismatch, `Initialize()` preserves the old files and starts over with defaults. `InitializeAsync()` blocks saving until recovery. Watch for these changes after release.

- Changing the serializer (the error shows the format ID of the file and of the current settings)
- Changing the schema number without registering a [migration](../schema-migration/)

Locking the settings with [Release mode](../settings/#release-mode) before release prevents this.

Turning encryption on or off doesn't cause this: existing saves can still be loaded ([switching after release](../encryption/#turning-encryption-on-or-off-after-release)). If a custom protector's `EncryptionId` differs, initialization throws `SavenEncryptionMismatchException` instead of stopping saves ([protector requirements](../encryption/#protector-requirements)).

This applies to files that Saven saved. When you migrate from PlayerPrefs or similar with an [Importer](../importer/), the Importer reads the old data, so the old data's format doesn't matter.

## What local saving can't protect

Saven's protection guards saves against interrupted writes and corrupted files. If the app is deleted, the player changes devices, or the device breaks or is lost, the saves on the device are lost. To protect players' progress, we recommend combining it with [cloud save](../cloud-save/). Saven doesn't include a cloud storage destination, so the game provides its own.
