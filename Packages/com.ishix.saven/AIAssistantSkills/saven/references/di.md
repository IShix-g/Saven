# DI integration (VContainer / Reflex)

Docs: https://saven.ishix-jp.com/di/ · Tutorial: https://saven.ishix-jp.com/tutorial-vcontainer/

| Container | Version | Namespace |
| --- | --- | --- |
| VContainer | 1.19.0+ | `Saven.Integrations.VContainer` |
| Reflex | 14.5.0+ | `Saven.Integrations.Reflex` |

The integration compiles automatically when the container package is present. With your own asmdef, reference `Saven` and `VContainer` / `Reflex`.

## Flow

Containers are built in `Awake()` right after a scene loads and cannot wait for Saven. So:

1. `Loading` scene: `await SavenManager.InitializeAsync(GameSaves.Configuration)` → `await SavenManager.RecoverPendingLoadsAsync()` → load `Game`.
2. `Game` scene: register `SaveState<T>` from `SavenManager.GetInitializedService()`.

`GetInitializedService()` throws if Saven is not initialized (for example Play pressed directly in `Game` without the Editor direct-play hook from `setup.md`).

Share registrations:

```csharp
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

## VContainer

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

To also use a container in `Loading`: override `protected override async void Awake()`, await `InitializeAsync(...)`, then call `base.Awake()`. In that case `LoadObject` should await `WhenInitializedAsync()` instead of initializing again.

## Reflex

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

Reflex cannot wait in the startup scene; always initialize before the scene with the container.

## Services

```csharp
public sealed class PlayerProgressService
{
    readonly SaveState<PlayerProgress> _state;

    public PlayerProgressService(SaveState<PlayerProgress> state) => _state = state;

    public int Level => _state.Model.Level;          // read state.Model every time
    public void SetLevel(int level) => _state.Model.Level = level; // memory only; save elsewhere or rely on auto-save
}
```

- `RegisterSaveState<T>(saves)` per type, or `builder.RegisterAllSaveStates(saves)` for all registered types.
- The injected `SaveState<T>` is the same instance as `SavenManager.GetState<T>()`.
- `Model` is replaced by reset, recovery, and cloud restore. Never store `state.Model` in a field. `Reloaded` fires on recovery / cloud restore, `ResetCompleted` on reset.
- While `LoadStatus == RecoveryPending`, the model holds defaults and saving is blocked.
- With an `AppBootstrapper`, use `InitializeAsync(GameSaves.Configuration)` / `Initialize(GameSaves.Configuration)`, and keep its `DefaultExecutionOrder` smaller than the container's (VContainer `-5000`, Reflex `-1,000,000,000`).

## Child models

Docs: https://saven.ishix-jp.com/save-state-part/

Use `SaveStatePart<ItemDatas>` when only the child held by a registered `PlayerProgress` model is needed. Acquire it via `saves.GetState<PlayerProgress>().GetPart(player => player.Items)`, `saves.GetStatePart<PlayerProgress, ItemDatas>(player => player.Items)`, or the same `GetStatePart` call on `SavenManager`.

Register it explicitly on either container after initialization and inject `SaveStatePart<ItemDatas>` through the consumer's constructor.

```csharp
builder.RegisterSaveStatePart<PlayerProgress, ItemDatas>(saves, player => player.Items);
```

- The parent is the registered save model. `RegisterAllSaveStates` does not register parts. If several parts use the same child type, the constructor argument type alone cannot distinguish them.
- Hold the handle and read `.Model` each time. The selector receives the current parent and returns its child reference, including null. After replacement, the same handle returns the new child. Only the child reference previously read from `.Model` still points to the old instance. Selector exceptions propagate and a null selector is rejected at acquisition or registration.
- Load status, file information, and events follow the parent. Direct child replacement does not raise parent events.

## Edit Mode tests

Use a separate `SavenService` per NUnit test. Create an empty temporary folder for `testDirectory` and delete it afterwards.

```csharp
var configuration = new SavenConfiguration(saveDirectoryRoot: testDirectory);
configuration.Register<PlayerProgress>("progress.dat");
var saves = SavenInitializer.Initialize(configuration);
var state = saves.GetState<PlayerProgress>();
var progress = new PlayerProgressService(state);
progress.SetLevel(5);
Assert.That(state.Model.Level, Is.EqualTo(5));
```

Pass the state directly to the service under test. For a child, pass `state.GetPart(player => player.Items)` if the model has an `Items` field. Neither test needs a DI container.

To avoid depending on Saven Settings, build the store yourself:

```csharp
var store = new SaveStore(
    directory: testDirectory,
    serializer: new JsonSavenSerializer(),
    schemaVersion: 1,
    fileName: "progress.dat",
    protector: null);

var saves = new SavenService();
saves.Register<PlayerProgress>(store, () => new PlayerProgress { Level = 1 });
saves.Initialize();
```

To test persistence: `await saves.SaveAsync<PlayerProgress>()`, then initialize a new `SavenService` on the same directory and check the value.
