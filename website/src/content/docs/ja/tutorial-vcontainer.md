---
title: "VContainer でコインゲームのセーブ機能を作ろう"
description: 起動シーンでセーブの読み込みと復旧を済ませ、ゲームシーンでは VContainer から取得した CoinService を CoinView に渡します。Editor ではゲームシーンから直接 Play できます。
---

[基本編](../tutorial/) と同じように、コインを 30 枚集めて保存し、Save File Viewer で 999 枚に書き換えてから 30 枚に戻します。今回はシーンを 2 つに分け、所持金の変更は `CoinService`、保存のタイミングは `CoinView` が担当します。

| Play を始める場所 | ゲームが始まるまでの流れ |
| --- | --- |
| `Loading`（通常起動） | 非同期で読み込み、必要なら復旧ダイアログでプレイヤーの選択を待ってから `Game` に移ります。 |
| `Game`（Editor での動作確認） | VContainer の `Awake()` で同期的に読み込み、すぐにコインを集められます。 |

## 1. シーンとセーブデータを用意する

### Saven と VContainer を導入する

Unity 6 に [Saven をインストール](../#インストール) し、**Create Settings** まで済ませます。基本編で作った設定はそのまま使えます。

VContainer 1.19.0 以降がまだ入っていない場合は、**Window → Package Manager** の **+** から Git URL でのインストールを選び、次の URL を入力して追加します。

```text
https://github.com/hadashiA/VContainer.git?path=VContainer/Assets/VContainer#1.19.0
```

Package Manager の **In Project** に **VContainer** が表示されたら導入完了です。Saven の [VContainer 連携](../di/) は自動で有効になります。[VContainer 公式のインストール手順](https://vcontainer.hadashikick.jp/getting-started/installation) も参照できます。

### 復旧ダイアログの設定を確認する

**Window → Saven → Settings → Dialogs** を開きます。既定の **Dialog Presenter** は **UI Toolkit Prefab** です。**Prefab** と **Dialog Texts** の両方にアセットが入っていれば準備完了です。

**Recovery Dialog Mode** は既定の **Saven Default** のままにします。この設定では、設定済みの画面を表示できないとき同梱の復旧画面を試します。[ダイアログの設定](../dialogs/#使えるようにする)を参照してください。

### Game と Loading を作る

まず、次のどちらかの方法で `Game` を用意します。

- **基本編のシーンを使う場合**は、`CoinGame` を開き、**File → Save As** で `Game` として保存します。`Game` の Canvas から **Coin Game** コンポーネントを外して保存します。テキスト、ボタン、EventSystem は残します。
- **新しく作る場合**は、**File → New Scene** で空のシーンを作り、`Game` として保存します。画面は手順 4 で作ります。

次に **File → New Scene** で別の空のシーンを作り、`Loading` として保存します。**File → Build Profiles → Scene List** に両方のシーンを追加し、**先頭を `Loading`、その次を `Game`** にします。手順 2 で使うので、`Loading` を開いたままにします。

### セーブデータを登録する

次の 5 つのスクリプトを Assets に作ります。まず `CoinSaves.cs` に、どちらの起動方法でも使う登録処理を書きます。基本編のデータを残せるよう、別のファイル名を使います。

この例の `CoinData` は、Saven の既定のシリアライザ `JsonUtility` で JSON 形式に保存するモデルです。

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

## 2. Loading で読み込みと復旧を待つ

`CoinStartup.cs` を作り、`Loading` の空の GameObject にアタッチします。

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

`InitializeAsync()` はバックアップからの自動復旧まで行います。それでも読み込めない場合は、`RecoverPendingLoadsAsync()` がダイアログを表示し、復旧が終わるまで待ちます。問題がなければダイアログは出ず、そのまま `Game` に進みます。

この順序なら、復旧前の所持金を画面に表示せずに済みます。初期化や復旧で例外が出た場合は `Loading` に留まるので、Console を確認してください。

## 3. CoinService で所持金を管理する

`CoinService.cs` は通常の C# クラスです。コンストラクタで受け取るのは、読み込み済みのデータを参照する `SaveState<CoinData>` だけです。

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

`AddCoins()` はメモリ上の所持金を増やします。保存のタイミングをボタン操作からステージクリア時に変えても、`CoinService` はそのまま使えます。

復旧やリセットでデータが差し替わっても最新の値を使えるように、毎回 `_state.Model` を参照します。

## 4. Game の Canvas にサービスをつなぐ

`Loading` を保存して `Game` を開きます。基本編の Canvas を再利用する場合は、そのまま `CoinView.cs` の作成に進みます。

新しく作ったシーンでは、Hierarchy で **UI → Canvas** を選び、**EventSystem** もあることを確認します。続けて基本編の [テキストとボタンを配置する](../tutorial/#テキストとボタンを配置する) で 4 つの UI を作り、「スクリプトにつなぐ」の手前でこのページに戻ってください。

`CoinView.cs` を作ります。`CoinView` は `Initialize()` で `CoinService` を受け取ったら、すぐにレベルと所持金を表示します。`Start()` ではボタンを押したときの処理を登録します。**+10 Coins** を押すと `CoinService` で所持金を増やし、**Save** を押すと `CoinView` から `SavenManager.SaveAsync<CoinData>()` を呼び出します。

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

`await` で書き込みの完了を待ち、成功したときだけ **Saved!** と表示します。失敗した場合は画面にメッセージを表示し、例外を Console に記録します。保存中は両方のボタンを無効にし、成功・失敗にかかわらず `finally` で操作できる状態に戻します。

Canvas に **Coin View** を追加し、Inspector の **Progress Text**、**Status Text**、**Add Button**、**Save Button** に、それぞれ `ProgressText`、`StatusText`、`AddButton`、`SaveButton` をドラッグします。ボタンの **On Click ()** は空のままにします。

## 5. GameLifetimeScope でサービスを登録する

`GameLifetimeScope.cs` を作ります。Canvas にある `CoinView` を Inspector で指定できるように、`[SerializeField]` を付けたフィールドを用意します。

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

1. `Game` シーンのルートに空の GameObject を作り、名前を `GameLifetimeScope` にします。
2. この GameObject に `GameLifetimeScope.cs` をアタッチします。**Auto Run** はオンのままにしてください。
3. Inspector の **Coin View** 欄に、Hierarchy から `CoinView` が付いた **Canvas** をドラッグします。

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

`base.Awake()` で VContainer がコンテナを組み立てます。構築が完了すると、`RegisterBuildCallback()` に登録した処理が `CoinService` を取得し、`_coinView.Initialize()` に渡します。これで `CoinView` は VContainer に依存せず、`Start()` の前に初期表示を済ませられます。

`Configure()` で読み込み済みのデータを登録するため、**Saven の初期化は `base.Awake()` より前に**済ませます。

- `Loading` を通った場合は `IsInitialized` が `true` なので、二重に初期化しません。
- Editor で `Game` から直接 Play した場合だけ、`Initialize()` で同じファイルを読み込みます。
- ビルドには `Awake()` のオーバーライドが含まれず、通常の `LifetimeScope.Awake()` が動きます。

:::caution[復旧ダイアログを確認するときは Loading から]
直接 Play では、バックアップからも復旧できないとエラーを記録し、元データを保護して初期データで開始します。復旧ダイアログやクラウド復元を試すときは、**最初から `Loading` を開いて** Play してください。
:::

## 6. どちらのシーンからも続きを遊ぶ

両方のシーンを保存し、まず `Loading` だけを開きます。

1. **Play** を押します。`Game` に切り替わり、初回は **Level 1** と **Coins 0** と表示されます。
2. **+10 Coins** を 3 回押し、**Save** を押します。**Saved!** が出たら Play を止めます。
3. 今度は `Game` だけを開いて **Play** を押します。**Coins 30** から始まれば、直接 Play でも同じファイルを読み込めています。Play を止めます。
4. **Window → Saven → Save File Viewer** で `coin-vcontainer.dat` を選び、**Snapshots → Create Snapshot…** から「コイン 30 枚」を作成します。
5. **Snapshots** をもう一度押して一覧を閉じます。Viewer 上部のツールバー右端にある鍵が閉じていたら、クリックして解除します。
6. **Edit Mode** をオンにし、`Coins` を `999` に変えて Viewer の **Save** を押します。`Game` から Play して **Coins 999** を確認し、停止します。
7. Viewer の **Snapshots** で「コイン 30 枚」を選び、**Restore…** で復元します。`Loading` から Play して **Coins 30** に戻れば完了です。

:::note[この例で JSON を使う理由]
このチュートリアルでは、追加のパッケージや設定なしで試せるように、Saven の既定のシリアライザ `JsonUtility` を使って JSON 形式で保存します。すべてのゲームに JSON を推奨しているわけではありません。実際のゲームでは、保存したいデータの型や、読み込み速度、ファイルサイズに応じて [シリアライザを選んでください](../serializers/)。
:::

:::note[セーブデータの分け方]
まずは、レベル、所持金、アイテムなど、ゲームの進行に関わるデータを 1 つのモデルにまとめることをおすすめします。

ファイルを分けると、`SaveAll()` で一括保存しても、一部のファイルだけ保存に失敗することがあります。たとえば、アイテムの購入後にゲームを再開すると、所持金は減っているのに、購入したアイテムがないという状況が起こり得ます。

音量や画面設定など、ゲームの進行とは独立して保存・復元できるデータは、必要に応じて別のモデルに分けてください。
:::

[スナップショットの操作例](../save-file-viewer/#スナップショット) · [起動時の復旧ダイアログ](../dialogs/#起動時に読み込めなかったとき) · [VContainer の登録方法](../di/#vcontainer)
