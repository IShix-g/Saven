---
name: saven
description: Use Saven to configure save data, load and save Unity game state, integrate dependency injection, or handle failed loads and recovery.
---

# Saven for Unity

Check the installed Saven version and the project's existing initialization and storage settings before changing save code. The package is `com.ishix.saven` and its C# namespace is `Saven`. Confirm signatures against that version's source or the [Saven API reference](https://saven.ishix-jp.com/api/).

## Register, load, and save

- With `SavenManager`, register each serializable model type once before initialization. Give each a distinct, stable file name. Keep existing file names and serialization settings when updating a released game.
- Initialize at application startup on Unity's main thread before accessing save state. Use the project's existing bootstrapper and choose either `Initialize()` or `await InitializeAsync()`. Await async initialization before reading or modifying loaded data.
- Read a loaded model with `SavenManager.Get<T>()`, change its fields, and call `SavenManager.Save<T>()`. Use `await SavenManager.SaveAsync<T>()` when subsequent logic depends on the write completing.
- For projects using VContainer or Reflex, follow the existing registrations and inject `SaveState<T>` once Saven initializes. See the [DI guide](https://saven.ishix-jp.com/di/).

## Handle failed loads

- Check `SavenManager.GetState<T>().LoadStatus` to distinguish a new save from a load that needs recovery. An in-memory default alone does not establish that the player is starting a new game.
- When using Saven's interactive recovery, await `SavenManager.InitializeAsync()` and then `SavenManager.RecoverPendingLoadsAsync()` before starting gameplay. Configure the dialog presenter for the project's recovery mode. Read the [saving and loading guide](https://saven.ishix-jp.com/getting-started/) and [dialog guide](https://saven.ishix-jp.com/dialogs/) before changing recovery behavior.
- Keep tests isolated from player saves. Verify that existing data loads, intentional changes survive a restart, and load failures preserve the player's recovery options.
