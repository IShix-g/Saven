---
title: "Save a coin game in 10 minutes"
description: Collect coins in Unity, save your progress, and pick up where you left off. Edit the coin count in Save File Viewer and restore a snapshot.
---

Build a small game where you collect coins. Once you’ve saved **30 coins**, you’ll use the Unity Editor to change your balance to **999 coins**. Then you’ll restore a snapshot to get back to **30**.

[Install Saven](../#installation) in Unity 6 and open an empty scene. You can skip the quick start.

## 1. Define the level and coin count

In the Project window, create `CoinGame.cs` under **Assets** and replace its contents with the code below. In the next step, you’ll add text and buttons to a Canvas and connect them to this script.

```csharp
using Saven;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

[System.Serializable]
public sealed class CoinProgress
{
    public int Level = 1;
    public int Coins = 0;
}

public sealed class CoinGame : MonoBehaviour
{
    [SerializeField] TMP_Text _progressText;
    [SerializeField] TMP_Text _statusText;
    [SerializeField] Button _addButton;
    [SerializeField] Button _saveButton;

    CoinProgress _progress;

    void Awake()
    {
        SavenManager.Register<CoinProgress>("coin-tutorial.dat");
        SavenManager.Initialize();
        _progress = SavenManager.Get<CoinProgress>();
    }

    void Start()
    {
        RefreshDisplay();
        _addButton.onClick.AddListener(AddCoins);
        _saveButton.onClick.AddListener(SaveCoins);
    }

    void RefreshDisplay()
    {
        _progressText.text = $"Level {_progress.Level}    Coins {_progress.Coins}";
        _statusText.text = "";
    }

    void AddCoins()
    {
        _progress.Coins += 10;
        RefreshDisplay();
    }

    async void SaveCoins()
    {
        _addButton.interactable = _saveButton.interactable = false;
        _statusText.text = "Saving...";
        try
        {
            await SavenManager.SaveAsync<CoinProgress>();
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

`CoinProgress` holds the data you save. The first time you play, you start at level 1 with no coins. `CoinGame` handles the buttons and displays the save status.

## 2. Build the UI and load your progress

Right-click in the Hierarchy and choose **UI → Canvas**. Leave **Render Mode** set to **Screen Space - Overlay**. Check that the Hierarchy also contains an **EventSystem** so the buttons can receive clicks.

### Add the text and buttons

Right-click the Canvas to create each of these four objects as a direct child. If the TextMesh Pro importer opens, click **Import TMP Essentials**.

| Name | Menu | Pos Y | Width × Height |
| --- | --- | ---: | --- |
| `ProgressText` | UI → Text - TextMeshPro | 90 | 400 × 50 |
| `AddButton` | UI → Button - TextMeshPro | 30 | 180 × 44 |
| `SaveButton` | UI → Button - TextMeshPro | -30 | 180 × 44 |
| `StatusText` | UI → Text - TextMeshPro | -90 | 400 × 50 |

- In each **Rect Transform**, use the middle-center anchor, set **Pos X** to 0, and enter **Pos Y**, **Width**, and **Height** from the table.
- For `ProgressText` and `StatusText`, set **Font Size** to 24 and center **Alignment** horizontally and vertically. The script fills in the text when you start the game.
- Expand each button in the Hierarchy. Set the text on its **Text (TMP)** child to **+10 Coins** for `AddButton` and **Save** for `SaveButton`.

### Connect the script

1. Drag `CoinGame.cs` onto the **Canvas** in the Hierarchy.
2. Select the Canvas. In the Inspector, under **Coin Game**, drag `ProgressText` into **Progress Text** and `StatusText` into **Status Text**.
3. Drag `AddButton` into **Add Button** and `SaveButton` into **Save Button**. Leave **On Click ()** empty on both buttons. `Start()` registers the click handlers.
4. Choose **File → Save As** and save the scene as `CoinGame` in Assets. You can reuse it in the [VContainer tutorial](../tutorial-vcontainer/).
5. Click **Play**. The first time you play, you should see **Level 1** and **Coins 0** above the buttons in the Game view.

If you see your previous balance, Saven has loaded an existing save. To start at zero, stop Play mode and change the filename in `Register` in `CoinGame.cs` to an unused name such as `coin-tutorial-2.dat`. Save the script and click Play again. Use the new filename in step 5 as well.

`Awake()` prepares the data for the screen, and `Start()` updates the display and registers the buttons.

| Call | What it does |
| --- | --- |
| `Register<CoinProgress>` | Associates the data type with `coin-tutorial.dat`. |
| `Initialize()` | Loads the file if it exists or creates new data on the first run. |
| `Get<CoinProgress>()` | Returns the model the game uses while you play. |

## 3. Collect 30 coins

Click **+10 Coins** three times. Each click runs `AddCoins()` to add 10 coins. `RefreshDisplay()` updates the count from **10** to **20** to **30**.

So far, you’ve changed the value in memory. Stay in Play mode for the next step so you can write it to disk.

## 4. Save and resume

1. Click **Save** and wait for **Saved!** to appear below the buttons.
2. Stop Play mode and click Play again.
3. If you start with **Coins 30**, you’ve loaded your save. Stop Play mode.

In `SaveCoins()`, `await SavenManager.SaveAsync<CoinProgress>()` waits for the write to finish. The game displays **Saved!** only if the write succeeds.

## 5. Give yourself 999 coins

Imagine you want to test buying an expensive item. You can edit your balance instead of collecting hundreds of coins. First, take a snapshot so you can return to 30 coins later.

1. With Play mode stopped, open **Window → Saven → Save File Viewer**. Under **Save File**, select `coin-tutorial.dat`. Click **Refresh** if it’s missing.
2. Click **Snapshots → Create Snapshot…**, enter **30 coins** as the title, and click **Create**.

![The Snapshots button and the list of saved snapshots in Save File Viewer](../../assets/images/viewer-snapshots.webp)

*Your snapshot appears as “30 coins” where the screenshot shows “Stage 1”.*

3. Click **Snapshots** again to close the list. If the padlock at the far right of the top toolbar is closed, click it to unlock editing.
4. Turn on **Edit Mode** in the toolbar, change `Coins` from `30` to `999`, and click **Save** in the viewer.
5. Click Play and check that the game starts with **Coins 999**.

## 6. Restore the 30-coin snapshot

1. Stop Play mode and open **Snapshots** for the same file in Save File Viewer.
2. Under **Saved Snapshots**, select **30 coins** and click **Restore…** to confirm the restore.
3. Click Play again. You should be back at **Level 1** with **Coins 30**.

You can use the same technique to test a boss fight or an item purchase repeatedly from the same starting point.

## Use this in your game

:::caution[If the save fails to load]
This example uses synchronous `Initialize()`. If backup recovery fails, Saven logs an error in the Console, preserves the original file, and automatically starts over at **Level 1** with **Coins 0**.

Once Saven writes the defaults, you can collect coins and click **Save** as usual.

To let players retry loading or start over, use `InitializeAsync()`. See [Using the recovery dialog in a single-scene game](../getting-started/#using-the-recovery-dialog-in-a-single-scene-game).
:::

:::note[When to use separate save models]
We recommend keeping related data such as the player’s level, coins, and inventory in a single model.

If you split this data across files, `SaveAll()` can succeed for some files and fail for others. For example, after buying an item, a player could reload the game to find that the coins are gone but the item is missing.

Use a separate model for settings such as volume or screen resolution if you want to save and restore them independently of game progress.
:::

- Try startup recovery in the same coin game with the [VContainer tutorial](../tutorial-vcontainer/). You can also start directly in the game scene in the Editor.
- Save volume settings separately from progress with [Basics of Saving and Loading](../getting-started/).
- Set up [Auto-Save](../auto-save/) to save at intervals or when the app goes into the background.
- Use the [Save File Viewer](../save-file-viewer/) preview to compare the values in memory during Play mode with those on disk.
