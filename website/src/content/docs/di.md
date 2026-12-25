---
title: "DI Integration (VContainer / Reflex)"
---

You can inject a loaded `SaveState<T>` into ordinary C# classes through their constructors.

| Container | Supported version | Namespace |
| --- | --- | --- |
| VContainer | 1.19.0 or later | `Saven.Integrations.VContainer` |
| Reflex | 14.5.0 or later | `Saven.Integrations.Reflex` |

If the package is in the project, the integration code is enabled automatically. If you use your own asmdef, add `Saven` and the container's assembly (`VContainer` / `Reflex`) to its references.

## Initialization flow

Saven's initialization loads files and performs automatic recovery. Containers are built in `Awake()` right after a scene loads, so they can't wait for initialization there.

Therefore, the basic approach is to **finish Saven's initialization in a startup scene and then register with the container in the next scene**. In these steps, the first scene to open is `Loading` and the scene where the game is played is `Game`.

| Scene | What it does |
| --- | --- |
| `Loading` | Initializes with `InitializeAsync()`, resolves saves awaiting recovery with `RecoverPendingLoadsAsync()`, then loads `Game` |
| `Game` | Registers the loaded `SaveState<T>` with the container |

```mermaid
flowchart LR
    subgraph LoadingScene["Loading (startup scene)"]
        Init["InitializeAsync()"] --> Recover["RecoverPendingLoadsAsync()<br>Shows a dialog only if recovery is pending"]
    end
    subgraph GameScene["Game"]
        Build["Build the container<br>Awake()"] --> Register["Register and inject SaveState"]
    end
    Recover -- "Load Game" --> Build
    Direct["Play directly from Game in the Editor"] -. "Sync Initialize()" .-> Build
```

The dotted line is the path when you press Play directly from `Game` in the Editor. See [Playing directly from a game scene in the Editor](#playing-directly-from-a-game-scene-in-the-editor).

## Quick start

Change the level with `PlayerProgressService`, save on the Unity side, and check that it is loaded on the next launch.

1. Prepare the [settings asset](../#installation) and [`PlayerProgress`](../#quick-start) by following the overview steps. Initialization is done in these steps, so if you added `SaveExample` to the scene, remove it.
2. Save the [shared initialization code](#shared-initialization-code) as `GameSaves.cs` and the [service that manages progress](#a-service-that-manages-progress) as `PlayerProgressService.cs`.
3. Add `Loading` and then `Game` to the scene list in the build settings, and add the [startup scene code](#initializing-in-the-startup-scene) to `Loading`.
4. Following the steps for [VContainer](#vcontainer) or [Reflex](#reflex), add the component that initializes the container to `Game`.
5. Press Play from `Loading`, and call `SetLevel(5)` on the injected `PlayerProgressService`.
6. On the Unity side, call `SavenManager.Save<PlayerProgress>()`, for example when a stage is cleared. If `Level` is 5 on the next launch before changing the level, it worked.

## Shared initialization code

Gather save registrations in a `SavenConfiguration`. The same registrations are used both in the startup scene and when [playing directly from a game scene in the Editor](#playing-directly-from-a-game-scene-in-the-editor).

```csharp
using Saven;

public static class GameSaves
{
    public static readonly SavenConfiguration Configuration = CreateConfiguration();

    static SavenConfiguration CreateConfiguration()
    {
        var configuration = new SavenConfiguration();
        configuration.Register<PlayerProgress>("progress.dat");
        return configuration;
    }
}
```

## A service that manages progress

`PlayerProgressService` receives only `SaveState<PlayerProgress>`. `SetLevel()` changes only the value in memory. Decide when to save on the Unity side, or leave it to Saven's [auto-save](../auto-save/).

```csharp
using Saven;

public sealed class PlayerProgressService
{
    readonly SaveState<PlayerProgress> _state;

    public PlayerProgressService(SaveState<PlayerProgress> state)
    {
        _state = state;
    }

    public int Level => _state.Model.Level;

    public void SetLevel(int level)
    {
        _state.Model.Level = level;
    }
}
```

## Initializing in the startup scene

Create an empty GameObject at the root of `Loading` and attach the following `LoadObject.cs`. When initialization finishes, it loads `Game`. It has the same role as `LoadObject` in [Basics of saving and loading](../getting-started/#waiting-for-recovery-in-a-startup-scene), in a version that uses `GameSaves.Configuration` for registration.

```csharp
using System;
using Saven;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class LoadObject : MonoBehaviour
{
    async void Awake()
    {
        try
        {
            await SavenManager.InitializeAsync(GameSaves.Configuration);
            // Shows the recovery dialog and waits only when a save couldn't be recovered automatically
            await SavenManager.RecoverPendingLoadsAsync();
            await SceneManager.LoadSceneAsync("Game");
        }
        catch (Exception error)
        {
            Debug.LogException(error);
        }
    }
}
```

`async void Awake()` returns at the first `await`, and Unity moves on to other scripts without waiting for it to finish. This is fine because `Loading` has no scripts that use save data. Exceptions don’t reach the caller of an `async void` method, so `try` / `catch` logs them.

Even when automatic recovery isn't possible, initialization completes with initial data. `RecoverPendingLoadsAsync()` shows the [recovery dialog](../dialogs/) only when such saves remain, and waits until all of them are resolved. If nothing is waiting for recovery, it completes immediately. In **Saven Default**, Saven tries its built-in dialog if the configured one is unavailable. **Game Managed** requires a **Dialog Presenter** for this call. For moving to the next scene while keeping the loading screen shown, see [Waiting for recovery in a startup scene](../getting-started/#waiting-for-recovery-in-a-startup-scene).

## VContainer

Save the following code as `GameLifetimeScope.cs` and attach `GameLifetimeScope` to an empty GameObject in `Game`.

```csharp
using Saven;
using Saven.Integrations.VContainer;
using VContainer;
using VContainer.Unity;

public sealed class GameLifetimeScope : LifetimeScope
{
    protected override void Configure(IContainerBuilder builder)
    {
        var saves = SavenManager.GetInitializedService();
        builder.RegisterSaveState<PlayerProgress>(saves);
        builder.Register<PlayerProgressService>(Lifetime.Singleton);
    }
}
```

If you press Play without going through `Loading`, `GetInitializedService()` throws an exception. For how to press Play directly from `Game` in the Editor, see [here](#playing-directly-from-a-game-scene-in-the-editor).

<details>
<summary>Using a container in the startup scene too</summary>

With VContainer, if you wait for Saven's initialization in `Awake()` and then call `base.Awake()`, you can also register with the startup scene's container. Save the following code as `LoadingLifetimeScope.cs` and attach it to an empty GameObject in `Loading`.

```csharp
using System;
using Saven;
using Saven.Integrations.VContainer;
using UnityEngine;
using VContainer;
using VContainer.Unity;

public sealed class LoadingLifetimeScope : LifetimeScope
{
    protected override async void Awake()
    {
        try
        {
            await SavenManager.InitializeAsync(GameSaves.Configuration);
            base.Awake();
        }
        catch (Exception error)
        {
            Debug.LogException(error);
        }
    }

    protected override void Configure(IContainerBuilder builder)
    {
        builder.RegisterSaveState<PlayerProgress>(SavenManager.GetInitializedService());
    }
}
```

Initialization is done in this scope, so replace `InitializeAsync(GameSaves.Configuration)` in `LoadObject` with `WhenInitializedAsync()`. Injection into objects in `Loading` happens after Saven's initialization finishes.

</details>

## Reflex

Reflex creates the container when the scene loads, so it can't wait for Saven's initialization. Finish Saven's initialization in the startup scene, then register with the container in the next scene.

Save the following code as `GameInstaller.cs` and attach `GameInstaller` to an empty GameObject in `Game`. Because of `RequireComponent`, `ContainerScope` is also added to the same GameObject automatically.

```csharp
using Reflex.Core;
using Reflex.Enums;
using Saven;
using Saven.Integrations.Reflex;
using UnityEngine;

[RequireComponent(typeof(ContainerScope))]
public sealed class GameInstaller : MonoBehaviour, IInstaller
{
    public void InstallBindings(ContainerBuilder builder)
    {
        var saves = SavenManager.GetInitializedService();
        builder.RegisterSaveState<PlayerProgress>(saves);
        builder.RegisterType(typeof(PlayerProgressService), Lifetime.Singleton, Reflex.Enums.Resolution.Lazy);
    }
}
```

If you press Play without going through `Loading`, `GetInitializedService()` throws an exception. For how to press Play directly from `Game` in the Editor, see [here](#playing-directly-from-a-game-scene-in-the-editor).

## Playing directly from a game scene in the Editor

So that you don't have to reopen `Loading` every time, **load with the sync `Initialize()` only when Play starts from a scene other than `Loading` in the Editor**. Add the following code inside the `LoadObject` class.

```csharp
#if UNITY_EDITOR
[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
static void InitializeForDirectPlay()
{
    // When Play starts from the startup scene, leave it to the normal startup flow
    if (SceneManager.GetActiveScene().name == "Loading")
        return;

    SavenManager.Initialize(GameSaves.Configuration);
}
#endif
```

[`BeforeSceneLoad`](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/RuntimeInitializeLoadType.BeforeSceneLoad.html) runs before `Awake()` in the first scene. Loading finishes before the container is built, so the same code works for both VContainer and Reflex. The part inside `#if UNITY_EDITOR` is not included in builds.

Direct Play logs an error and starts over with fresh defaults if backup recovery fails. Saven preserves the original data. To test the recovery dialog or a cloud restore, **start from `Loading` first**.

If you register an [async Importer](../importer/), the sync `Initialize()` throws an exception, so direct Play can't be used. To try an async Importer, press Play from `Loading`.

### When using AppBootstrapper

You can also combine the startup scene flow and direct Play with an `AppBootstrapper` placed in every scene. For the code and how to place it, see [Place an AppBootstrapper in every scene](../getting-started/#playing-directly-from-a-game-scene-in-the-editor). When combining it with DI, change these two points.

- **Registration and initialization**: Don't call `RegisterSaves()`; use `InitializeAsync(GameSaves.Configuration)` and `Initialize(GameSaves.Configuration)`. If you handle recovery yourself in **Game Managed**, use your recovery flow in place of `RecoverPendingLoadsAsync()`.
- **Execution order**: `AppBootstrapper`'s `Awake()` must run before the container. Make `DefaultExecutionOrder` smaller than the value of the container you use (`-5000` for VContainer, `-1,000,000,000` for Reflex). The value in the getting-started code is smaller than both.

If you press Play directly in the Editor on a scene where you forgot to place `AppBootstrapper`, the container's `GetInitializedService()` throws an exception, so you notice right away.

## Injected values

From `SaveState<T>`, you can get the loaded data from `Model` and the load result from `LoadStatus`.

- To register per type, use `RegisterSaveState<T>(saves)`; for all registered models, use `builder.RegisterAllSaveStates(saves)`.
- The injected `SaveState<T>` is the same instance as `SavenManager.GetState<T>()`.
- `Model` is replaced by resets, recovery, and cloud restores. Get it from `state.Model` each time you read a value.
- When it is replaced by recovery or a cloud restore, `state.Reloaded` is called; for a reset, `state.ResetCompleted` is called.
- While `state.LoadStatus` is `RecoveryPending`, initial data is in use and saving is stopped.

## Edit Mode tests

In the game, the DI container supplies `SaveState<PlayerProgress>`. In a test, call `saves.GetState<PlayerProgress>()` and pass the result directly to the constructor. You can test the service without a container or a scene.

Use this code inside an NUnit test method with `using Saven;` and `using NUnit.Framework;` at the top of the file. Give each test its own empty temporary directory (`testDirectory`) and `SavenService`. Delete the directory after the test. Saven Settings determines the subfolder name and serializer.

For a unique directory path, start the test with `var testDirectory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), System.Guid.NewGuid().ToString("N"));`.

```csharp
var configuration = new SavenConfiguration(saveDirectoryRoot: testDirectory);
configuration.Register<PlayerProgress>("progress.dat");
var saves = SavenInitializer.Initialize(configuration);

var state = saves.GetState<PlayerProgress>();
var progress = new PlayerProgressService(state);

progress.SetLevel(5);

Assert.That(progress.Level, Is.EqualTo(5));
Assert.That(state.Model.Level, Is.EqualTo(5));
```

This checks the level in memory. To test persistence, add `using System.Threading.Tasks;` and call `await saves.SaveAsync<PlayerProgress>()` after `SetLevel(5)` in an `async Task` test method. Initialize a new `SavenService` with the same save location and check the level again.

<details>
<summary>Specifying the save location, save format, and initial values with the low-level API</summary>

To test without depending on Saven Settings, replace the three lines that create the configuration and initialize `saves` in the test above. Specify per-file settings with [SaveStore](../advanced-api/#savestore), register all models, and then load with `Initialize()`.

```csharp
var store = new SaveStore(
    directory: testDirectory,
    serializer: new JsonSavenSerializer(),
    schemaVersion: 1,
    fileName: "progress.dat",
    protector: null); // No encryption

var saves = new SavenService();
saves.Register<PlayerProgress>(store, () => new PlayerProgress { Level = 1 });
saves.Initialize();
```

This loads `progress.dat` directly from `testDirectory`. If the file is missing, the player starts at level 1.

</details>

## Passing only the data a service needs (optional)

<span id="registering-the-part-with-vcontainer-or-reflex"></span>To pass only part of the save data, such as the player's items, use `RegisterSaveStatePart`. For details, see [Passing Only Part of the Save Data](../save-state-part/).

## Samples

With **VContainer Test** and **Reflex Test** in **Saven → Samples**, you can try saving, loading after a restart, and recovering from backups on a real device.

- [VContainer Test](https://github.com/IShix-g/Saven/blob/main/Packages/com.ishix.saven/Samples~/VContainerTest/README.md)
- [Reflex Test](https://github.com/IShix-g/Saven/blob/main/Packages/com.ishix.saven/Samples~/ReflexTest/README.md)

So that they can be tried in a single scene, the samples don't use a startup scene and call the sync `SavenManager.Initialize()` in their registration code.
