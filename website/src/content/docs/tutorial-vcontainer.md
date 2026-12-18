---
title: "Build a coin game with VContainer"
description: Load and recover saves in a startup scene, then pass CoinService to the game UI with VContainer. In the Unity Editor, you can also start directly in the game scene.
---

As in the [single-scene tutorial](../tutorial/), you’ll collect and save 30 coins, change the balance to 999 in Save File Viewer, then restore it to 30. This time, you’ll use two scenes. `CoinService` changes the balance and `CoinView` decides when to save.

| Where you start | What happens before you play |
| --- | --- |
| `Loading` (normal startup) | Saven loads your progress asynchronously. If recovery needs player input, the game waits for a response before opening `Game`. |
| `Game` (testing in the Editor) | VContainer’s `Awake()` loads your progress synchronously so you can start collecting coins right away. |

## 1. Set up the scenes and save data

### Install Saven and VContainer

[Install Saven](../#installation) in Unity 6, including the **Create Settings** step. You can reuse the settings from the single-scene tutorial.

If you don’t have VContainer 1.19.0 or later, open **Window → Package Manager**, click **+**, choose the option to install from a Git URL, and enter the following URL.

```text
https://github.com/hadashiA/VContainer.git?path=VContainer/Assets/VContainer#1.19.0
```

Check that **VContainer** appears under **In Project** in Package Manager. Saven enables its [VContainer integration](../di/) automatically. For other installation options, see the [VContainer installation guide](https://vcontainer.hadashikick.jp/getting-started/installation).

### Check the recovery dialog settings

Open **Window → Saven → Settings → Dialogs**. The default **Dialog Presenter** is **UI Toolkit Prefab**. Check that both **Prefab** and **Dialog Texts** have assets assigned.

In **Saven Default**, the built-in recovery dialog is available if the configured dialog cannot be shown. See the [dialog settings](../dialogs/#enabling-dialogs).

### Create Game and Loading

Choose one way to set up `Game`.

- **Reuse the single-scene tutorial.** Open `CoinGame` and choose **File → Save As** to save a copy named `Game`. In `Game`, remove the **Coin Game** component from the Canvas and save the scene. Keep the text, buttons, and EventSystem.
- **Start from scratch.** Choose **File → New Scene**, create an empty scene, and save it as `Game`. You’ll build the UI in step 4.

Next, use **File → New Scene** to create another empty scene and save it as `Loading`. Add both scenes to **File → Build Profiles → Scene List**, with **`Loading` first and `Game` second**. Leave `Loading` open for step 2.

### Register the save data

You’ll create five scripts under Assets. Start with `CoinSaves.cs`. Both startup paths use this configuration. The filename is different so you can keep your save from the single-scene tutorial.

This example uses Saven’s default serializer, `JsonUtility`, to save `CoinData` as JSON.

```csharp
using Saven;

[System.Serializable]
public sealed class CoinData
{
    public int Level = 1;
    public int Coins = 0;
}

public static class CoinSaves
{
    public static SavenConfiguration CreateConfiguration()
    {
        var configuration = new SavenConfiguration();
        configuration.Register<CoinData>("coin-vcontainer.dat");
        return configuration;
    }
}
```

## 2. Wait for loading and recovery in Loading

Create `CoinStartup.cs` and attach it to an empty GameObject in `Loading`.

```csharp
using Saven;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class CoinStartup : MonoBehaviour
{
    async void Start()
    {
        try
        {
            await SavenManager.InitializeAsync(CoinSaves.CreateConfiguration());
            await SavenManager.RecoverPendingLoadsAsync();
            await SceneManager.LoadSceneAsync("Game");
        }
        catch (System.Exception error)
        {
            Debug.LogException(error);
        }
    }
}
```

`InitializeAsync()` tries to recover the save from a backup if needed. If Saven still can’t load the data, `RecoverPendingLoadsAsync()` displays a dialog and waits for recovery to finish. If everything loads successfully, the game opens `Game` without showing a dialog.

This keeps the player from seeing a temporary balance before recovery finishes. If initialization or recovery throws an exception, the game stays in `Loading`. Check the Console for details.

## 3. Manage the balance with CoinService

`CoinService.cs` is a plain C# class. Its constructor takes a single argument, `SaveState<CoinData>`, which gives it access to the loaded data.

```csharp
using Saven;

public sealed class CoinService
{
    readonly SaveState<CoinData> _state;

    public CoinService(SaveState<CoinData> state)
    {
        _state = state;
    }

    public int Level => _state.Model.Level;
    public int Coins => _state.Model.Coins;

    public void AddCoins()
    {
        _state.Model.Coins += 10;
    }
}
```

`AddCoins()` changes the balance in memory. You can switch from saving on a button click to saving at the end of a level without changing `CoinService`.

Recovery or a reset can replace the model. Reading `_state.Model` each time gives you the current data.

## 4. Connect the service to the Canvas in Game

Save `Loading` and open `Game`. If you reused the Canvas from the single-scene tutorial, skip ahead to creating `CoinView.cs`.

If you started with an empty scene, right-click in the Hierarchy and choose **UI → Canvas**. Check that you also have an **EventSystem**. Follow [Add the text and buttons](../tutorial/#add-the-text-and-buttons) to create the four UI objects. Return here before “Connect the script”.

Create `CoinView.cs`. As soon as `Initialize()` receives a `CoinService`, the view displays the level and coin count. `Start()` registers the button handlers. **+10 Coins** uses `CoinService` to increase the balance, and **Save** calls `SavenManager.SaveAsync<CoinData>()` from the view.

```csharp
using Saven;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class CoinView : MonoBehaviour
{
    [SerializeField] TMP_Text _progressText;
    [SerializeField] TMP_Text _statusText;
    [SerializeField] Button _addButton;
    [SerializeField] Button _saveButton;

    CoinService _coins;

    public void Initialize(CoinService coins)
    {
        _coins = coins;
        RefreshDisplay();
    }

    void Start()
    {
        _addButton.onClick.AddListener(AddCoins);
        _saveButton.onClick.AddListener(SaveCoins);
    }

    void RefreshDisplay()
    {
        _progressText.text = $"Level {_coins.Level}    Coins {_coins.Coins}";
        _statusText.text = "";
    }

    void AddCoins()
    {
        _coins.AddCoins();
        RefreshDisplay();
    }

    async void SaveCoins()
    {
        _addButton.interactable = _saveButton.interactable = false;
        _statusText.text = "Saving...";
        try
        {
            await SavenManager.SaveAsync<CoinData>();
            _statusText.text = "Saved!";
        }
        catch (System.Exception error)
        {
            _statusText.text = "Save failed. Check Console.";
            Debug.LogException(error);
        }
        finally
        {
            _addButton.interactable = _saveButton.interactable = true;
        }
    }
}
```

`await` waits for the write to finish. The view displays **Saved!** on success. On failure, it shows an error message and logs the exception to the Console. Both buttons are disabled during the write. The `finally` block re-enables them in either case.

Add **Coin View** to the Canvas. In the Inspector, drag `ProgressText`, `StatusText`, `AddButton`, and `SaveButton` into **Progress Text**, **Status Text**, **Add Button**, and **Save Button**, respectively. Leave **On Click ()** empty on both buttons.

## 5. Register the service in GameLifetimeScope

Create `GameLifetimeScope.cs`. The `[SerializeField]` attribute lets you assign the Canvas’s `CoinView` component in the Inspector.

```csharp
using Saven;
using Saven.Integrations.VContainer;
using UnityEngine;
using VContainer;
using VContainer.Unity;

public sealed class GameLifetimeScope : LifetimeScope
{
    [SerializeField] CoinView _coinView;

#if UNITY_EDITOR
    protected override void Awake()
    {
        if (!SavenManager.IsInitialized)
        {
            SavenManager.Initialize(CoinSaves.CreateConfiguration());
        }

        base.Awake();
    }
#endif

    protected override void Configure(IContainerBuilder builder)
    {
        var saves = SavenManager.GetInitializedService();
        builder.RegisterSaveState<CoinData>(saves);
        builder.Register<CoinService>(Lifetime.Singleton);

        builder.RegisterBuildCallback(resolver =>
        {
            _coinView.Initialize(resolver.Resolve<CoinService>());
        });
    }
}
```

1. Create an empty GameObject at the root of `Game` and name it `GameLifetimeScope`.
2. Attach `GameLifetimeScope.cs` to it. Leave **Auto Run** enabled.
3. In the Hierarchy, find the **Canvas** with `CoinView` attached. Drag it into the **Coin View** field on `GameLifetimeScope` in the Inspector.

```text
Game
├── GameLifetimeScope
├── Canvas (CoinView)
│   ├── ProgressText
│   ├── AddButton
│   ├── SaveButton
│   └── StatusText
└── EventSystem
```

VContainer builds the container in `base.Awake()`. Once it’s ready, the callback registered with `RegisterBuildCallback()` resolves `CoinService` and passes it to `_coinView.Initialize()`. This lets `CoinView` display the initial balance before `Start()` without depending on VContainer.

**Initialize Saven before `base.Awake()`** because `Configure()` registers the loaded data.

- If you started in `Loading`, `IsInitialized` is already `true`, so the code skips initialization.
- If you start directly in `Game` in the Editor, `Initialize()` loads the same file synchronously.
- Player builds omit the `Awake()` override and use the standard `LifetimeScope.Awake()`.

:::caution[Start in Loading to test the recovery dialog]
Direct Play logs an error and starts over with fresh defaults if backup recovery fails. Saven preserves the original data. To test the recovery dialog or a cloud restore, **start from `Loading` first**.
:::

## 6. Resume from either scene

Save both scenes and open only `Loading`.

1. Click **Play**. The game switches to `Game`. On the first run, you should see **Level 1** and **Coins 0**.
2. Click **+10 Coins** three times, then **Save**. Stop Play mode once you see **Saved!**.
3. Open only `Game` and click Play. If you see **Coins 30**, both startup paths load the same file. Stop Play mode.
4. Open **Window → Saven → Save File Viewer** and select `coin-vcontainer.dat`. Click **Snapshots → Create Snapshot…**, enter **30 coins**, and click **Create**.
5. Click **Snapshots** again to close the list. If the padlock at the far right of the top toolbar is closed, click it to unlock editing.
6. Turn on **Edit Mode**, change `Coins` to `999`, and click **Save** in the viewer. Start from `Game`, check for **Coins 999**, and stop Play mode.
7. In the viewer, open **Snapshots**, select **30 coins**, and click **Restore…**. Start from `Loading` and check that you’re back at **Coins 30**.

:::note[Why this example uses JSON]
Saven’s default serializer, `JsonUtility`, lets you try the example without installing or configuring another serializer. JSON isn’t a recommendation for every game. [Choose a serializer](../serializers/) based on the types you need to save, loading speed, and file size.
:::

:::note[When to use separate save models]
We recommend keeping related data such as the player’s level, coins, and inventory in a single model.

If you split this data across files, `SaveAll()` can succeed for some files and fail for others. For example, after buying an item, a player could reload the game to find that the coins are gone but the item is missing.

Use a separate model for settings such as volume or screen resolution if you want to save and restore them independently of game progress.
:::

[Working with snapshots](../save-file-viewer/#snapshots) · [Recovery dialog at startup](../dialogs/#when-a-save-couldnt-be-loaded-at-startup) · [VContainer registration](../di/#vcontainer)
