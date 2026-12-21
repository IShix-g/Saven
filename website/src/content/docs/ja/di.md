---
title: "DI 連携（VContainer / Reflex）"
---

通常の C# クラスに、読み込み済みの `SaveState<T>` をコンストラクタで注入できます。

| コンテナ | 対応バージョン | 名前空間 |
| --- | --- | --- |
| VContainer | 1.19.0 以降 | `Saven.Integrations.VContainer` |
| Reflex | 14.5.0 以降 | `Saven.Integrations.Reflex` |

パッケージがプロジェクトにあれば、連携コードが自動で有効になります。独自の asmdef を使う場合は、`Saven` とコンテナのアセンブリ（`VContainer` / `Reflex`）を参照に追加してください。

## 初期化の流れ

Saven の初期化では、ファイルの読み込みと自動復旧を行います。コンテナはシーンを読み込んだ直後の `Awake()` で組み立てられるため、そこで初期化を待つことはできません。

そのため、**起動シーンで Saven の初期化を完了させてから、次のシーンのコンテナに登録する**のが基本の使い方です。この手順では、最初に開くシーンを `Loading`、実際に遊ぶシーンを `Game` とします。

| シーン | 行うこと |
| --- | --- |
| `Loading` | `InitializeAsync()` で初期化し、`RecoverPendingLoadsAsync()` で復旧待ちのセーブを解決してから `Game` を読み込む |
| `Game` | コンテナで、読み込み済みの `SaveState<T>` を登録する |

```mermaid
flowchart LR
    subgraph LoadingScene["Loading（起動シーン）"]
        Init["InitializeAsync()"] --> Recover["RecoverPendingLoadsAsync()<br>復旧待ちがあればダイアログを表示"]
    end
    subgraph GameScene["Game"]
        Build["コンテナを<br>組み立てる<br>Awake()"] --> Register["SaveState を登録して注入"]
    end
    Recover -- "Game を読み込む" --> Build
    Direct["Editor で Game から直接 Play"] -. "同期の Initialize()" .-> Build
```

点線は、Editor で `Game` から直接 Play したときの経路です。[Editor でゲームシーンから直接 Play する](#editor-でゲームシーンから直接-play-する) を参照してください。

## クイックスタート

`PlayerProgressService` でレベルを 1 つ上げて保存し、次の起動時に読み込めることを確認します。

1. 概要ページの手順に沿って[設定アセット](../#インストール)と [`PlayerProgress`](../#クイックスタート) を用意します。初期化はこの手順で行うため、`SaveExample` をシーンに追加している場合は外します。
2. [共通の初期化コード](#共通の初期化コード) を `GameSaves.cs` に、[進行を管理するサービス](#進行を管理するサービス) を `PlayerProgressService.cs` に、[サービスを使う画面](#サービスを使う画面) を `LevelView.cs` に保存します。
3. **File → Build Profiles → Scene List** に `Loading`、`Game` の順に追加し、`Loading` に [起動シーンのコード](#起動シーンで初期化する) を追加します。
4. `Game` の空の GameObject に `LevelView` をアタッチします。
5. [VContainer](#vcontainer) または [Reflex](#reflex) の手順に沿って、コンテナを初期化するコンポーネントを `Game` に追加し、**Level View** 欄に手順 4 の GameObject をドラッグします。
6. `Loading` から Play します。Console に「読み込んだレベル 1」「レベル 2 を保存しました」と表示されたら Play を止めます。
7. もう一度 `Loading` から Play し、「読み込んだレベル 2」と表示されれば成功です。

## 共通の初期化コード

セーブの登録は `SavenConfiguration` にまとめます。起動シーンと、[Editor でゲームシーンから直接 Play する](#editor-でゲームシーンから直接-play-する)ときの両方で、同じ登録を使います。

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

## 進行を管理するサービス

`PlayerProgressService` は `SaveState<PlayerProgress>` だけを受け取ります。`SetLevel()` はメモリ上の値だけを変更します。保存のタイミングは Unity 側で決めるか、Saven の[自動保存](../auto-save/)に任せます。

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

## サービスを使う画面

`LevelView` は、コンテナが組み立てられた後に `Initialize()` で `PlayerProgressService` を受け取ります。`MonoBehaviour` に `[Inject]` を書かずに済み、`LevelView` は DI コンテナに依存しません。サービスを渡す処理は [VContainer](#vcontainer) と [Reflex](#reflex) のコードにあります。

```csharp
using Saven;
using UnityEngine;

public sealed class LevelView : MonoBehaviour
{
    PlayerProgressService _progress;

    public void Initialize(PlayerProgressService progress)
    {
        _progress = progress;
        Debug.Log($"読み込んだレベル {_progress.Level}");

        // 確認のため、受け取った直後にレベルを上げて保存する
        _progress.SetLevel(_progress.Level + 1);
        SavenManager.Save<PlayerProgress>();
        Debug.Log($"レベル {_progress.Level} を保存しました");
    }
}
```

実際のゲームでは、レベルの変更はボタンやステージクリアの処理から呼び、保存はチェックポイントなどの区切りで行います。

## 起動シーンで初期化する

`Loading` のルートに空の GameObject を作り、次の `LoadObject.cs` をアタッチします。初期化が終わると `Game` を読み込みます。[保存と読み込みの基本](../getting-started/#起動シーンで復旧を待つ) の `LoadObject` と役割は同じで、登録に `GameSaves.Configuration` を使う版です。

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
            // 自動復旧できなかったセーブがあるときだけ、復旧ダイアログを表示して解決を待つ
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

`async void Awake()` は最初の `await` で戻り、Unity は完了を待たずにほかのスクリプトの処理へ進みます。`Loading` にはセーブデータを使うスクリプトを置かないので、この書き方で問題ありません。例外は `async void` の呼び出し元へ返らないため、`try` / `catch` で記録します。

自動復旧できない場合も、初期化は初期データで完了します。`RecoverPendingLoadsAsync()` は、そのようなセーブが残っているときだけ [復旧ダイアログ](../dialogs/) を表示し、すべて解決するまで待ちます。復旧待ちがなければすぐに完了します。モードによる違いは [Recovery Dialog Mode の違い](../dialogs/#recovery-dialog-mode-の違い) を参照してください。ロード画面を表示したまま移る方法は [起動シーンで復旧を待つ](../getting-started/#起動シーンで復旧を待つ) を参照してください。

## VContainer

次のコードを `GameLifetimeScope.cs` に保存し、`Game` の空の GameObject に `GameLifetimeScope` をアタッチします。

```csharp
using Saven;
using Saven.Integrations.VContainer;
using UnityEngine;
using VContainer;
using VContainer.Unity;

public sealed class GameLifetimeScope : LifetimeScope
{
    [SerializeField] LevelView _levelView;

    protected override void Configure(IContainerBuilder builder)
    {
        var saves = SavenManager.GetInitializedService();
        builder.RegisterSaveState<PlayerProgress>(saves);
        builder.Register<PlayerProgressService>(Lifetime.Singleton);

        // コンテナができたら、サービスを画面に渡す
        builder.RegisterBuildCallback(resolver =>
        {
            _levelView.Initialize(resolver.Resolve<PlayerProgressService>());
        });
    }
}
```

`Loading` を通らずに Play すると、`GetInitializedService()` が例外を出します。Editor で `Game` から直接 Play する方法は [こちら](#editor-でゲームシーンから直接-play-する)。

<details>
<summary>起動シーンでもコンテナを使う場合</summary>

VContainer では、`Awake()` で Saven の初期化を待ってから `base.Awake()` を呼ぶと、起動シーンのコンテナにも登録できます。次のコードを `LoadingLifetimeScope.cs` に保存し、`Loading` の空の GameObject にアタッチします。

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

初期化はこのスコープで行うので、`LoadObject` の `InitializeAsync(GameSaves.Configuration)` を `WhenInitializedAsync()` に置き換えます。`Loading` のオブジェクトへの注入は、Saven の初期化が終わった後になります。

</details>

## Reflex

Reflex はシーンの読み込み時にコンテナを作るため、Saven の初期化を待てません。Saven の初期化は起動シーンで完了させてから、次のシーンのコンテナに登録してください。

次のコードを `GameInstaller.cs` に保存し、`Game` の空の GameObject に `GameInstaller` をアタッチします。`RequireComponent` により、同じ GameObject に `ContainerScope` も自動で追加されます。

```csharp
using Reflex.Core;
using Reflex.Enums;
using Saven;
using Saven.Integrations.Reflex;
using UnityEngine;

[RequireComponent(typeof(ContainerScope))]
public sealed class GameInstaller : MonoBehaviour, IInstaller
{
    [SerializeField] LevelView _levelView;

    public void InstallBindings(ContainerBuilder builder)
    {
        var saves = SavenManager.GetInitializedService();
        builder.RegisterSaveState<PlayerProgress>(saves);
        builder.RegisterType(typeof(PlayerProgressService), Lifetime.Singleton, Reflex.Enums.Resolution.Lazy);

        // コンテナができたら、サービスを画面に渡す
        builder.OnContainerBuilt += container =>
        {
            _levelView.Initialize(container.Resolve<PlayerProgressService>());
        };
    }
}
```

`Loading` を通らずに Play すると、`GetInitializedService()` が例外を出します。Editor で `Game` から直接 Play する方法は [こちら](#editor-でゲームシーンから直接-play-する)。

## Editor でゲームシーンから直接 Play する

毎回 `Loading` を開き直さずに済むように、**Editor で `Loading` を通らずに Play したときだけ、同期版の `Initialize()` で読み込みを済ませます**。読み込みは、コンテナより先に実行される `Awake()` で行います。

次の `SaveInitializer.cs` を作り、`Game` のルートに置いた空の GameObject にアタッチします。ゲームシーンが複数ある場合は Prefab にして、`Loading` 以外の各シーンに置きます。

```csharp
using Saven;
using UnityEngine;

// コンテナ（VContainer は -5000、Reflex は -1,000,000,000）より先に Awake() を実行する
[DefaultExecutionOrder(-1_000_000_100)]
public sealed class SaveInitializer : MonoBehaviour
{
    void Awake()
    {
#if UNITY_EDITOR
        // Loading を通らずに Play したときだけ、同期で読み込む
        if (!SavenManager.IsInitialized)
            SavenManager.Initialize(GameSaves.Configuration);
#endif
    }
}
```

コンテナを組み立てる前に読み込みが終わるので、VContainer でも Reflex でも同じコードで動きます。`Loading` から Play したときは初期化済みなので何もしません。`#if UNITY_EDITOR` の中はビルドに含まれません。置き忘れたシーンを直接 Play すると、コンテナの `GetInitializedService()` が例外を出すので、すぐに気づけます。

直接 Play は同期の `Initialize()` なので、セーブを復旧できないと確認なしで初期データから始めます。復旧ダイアログやクラウド復元を試すときは、**最初から `Loading` を開いて** Play してください。

[非同期 Importer](../importer/) を登録している場合は、同期の `Initialize()` が例外を出すため、直接 Play は使えません。非同期 Importer を試すときは `Loading` から Play してください。

### AppBootstrapper を使う場合

`LoadObject` と `SaveInitializer` の代わりに、すべてのシーンに置く `AppBootstrapper` 1 つで、起動シーンの処理と直接 Play の処理をまとめることもできます。コードと置き方は [すべてのシーンに AppBootstrapper を置く](../getting-started/#editor-でゲームシーンから直接-play-する) を参照してください。DI と組み合わせる場合は、次の 2 点を変更します。

- **登録と初期化**: `RegisterSaves()` を呼ばず、`InitializeAsync(GameSaves.Configuration)` と `Initialize(GameSaves.Configuration)` を使います。**Game Managed** で独自の復旧処理を用意する場合は、`RecoverPendingLoadsAsync()` の代わりにその処理を呼びます。
- **実行順**: `AppBootstrapper` の `Awake()` は、コンテナより先に実行する必要があります。`DefaultExecutionOrder` は、使うコンテナの値（VContainer は `-5000`、Reflex は `-1,000,000,000`）より小さくしてください。getting-started のコードの値は、どちらよりも小さくしてあります。

`AppBootstrapper` を置き忘れたシーンを Editor から直接 Play すると、コンテナの `GetInitializedService()` が例外を出すので、すぐに気づけます。

## 注入される値

`SaveState<T>` の `Model` から読み込み済みのデータを、`LoadStatus` から読み込み結果を取得できます。

- 型ごとに登録する場合は `RegisterSaveState<T>(saves)`、登録済みの全モデルなら `builder.RegisterAllSaveStates(saves)` を使います。
- 注入された `SaveState<T>` は、`SavenManager.GetState<T>()` と同じインスタンスです。
- リセット・復旧・クラウド復元で `Model` が差し替わります。値を参照するときは、毎回 `state.Model` から取得してください。
- 復旧とクラウド復元で差し替わったときは `state.Reloaded`、リセットでは `state.ResetCompleted` が呼ばれます。
- `state.LoadStatus` が `RecoveryPending` の間は、初期データを使っていて、保存は止まっています。

## Edit Mode テスト

ゲームでは DI コンテナが `SaveState<PlayerProgress>` を渡します。テストでは `saves.GetState<PlayerProgress>()` で同じ型の値を直接取得し、コンストラクターに渡せます。コンテナやシーンの準備は不要です。

以下は NUnit のテストメソッド内の例です（`using Saven;` と `using NUnit.Framework;` が必要です）。テストごとに空の一時フォルダー `testDirectory` と専用の `SavenService` を使い、終了後にフォルダーを削除してください。保存先のサブフォルダー名とシリアライザーは Saven Settings で指定したものを使います。

一時フォルダーのパスは、テストの先頭で `var testDirectory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), System.Guid.NewGuid().ToString("N"));` のように用意できます。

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

ここではメモリ上のレベルを確認しています。保存まで確かめるには、`using System.Threading.Tasks;` を追加し、テストメソッドを `async Task` にして、`SetLevel(5)` の後に `await saves.SaveAsync<PlayerProgress>()` を呼び、同じ保存先で新しい `SavenService` を初期化してレベルを確認します。

<details>
<summary>低レベル API で保存先や保存形式、初期値を指定する</summary>

Saven Settings に依存せずにテストするには、上のテストの初期化部分（`configuration` の作成から `saves` の取得まで）を次のコードに置き換えます。[SaveStore](../advanced-api/#savestore) でファイルごとの設定を指定し、すべてのモデルを登録してから `Initialize()` で読み込みます。

```csharp
var store = new SaveStore(
    directory: testDirectory,
    serializer: new JsonSavenSerializer(),
    schemaVersion: 1,
    fileName: "progress.dat",
    protector: null); // 暗号化しない

var saves = new SavenService();
saves.Register<PlayerProgress>(store, () => new PlayerProgress { Level = 1 });
saves.Initialize();
```

この場合は `testDirectory` 直下の `progress.dat` を読み込みます。ファイルがなければレベル 1 で始まります。

</details>

## 必要なデータだけを渡したい場合（任意）

通常は `SaveState<PlayerProgress>` だけで十分です。ただし、所持アイテムを管理する `InventoryService` には、レベルなどの情報は必要ありません。そんなときはアイテムだけを渡せます。

ここからは、[概要ページの `PlayerProgress`](../#クイックスタート) に `Items` を追加した例を使います。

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

`SaveStatePart<ItemDatas>` は、現在の所持アイテムを参照するための窓口です。別のテストメソッドで、前の例と同じように `saves` を初期化してから試してください。ゲームでは初期化後に `SavenManager.GetInitializedService()` で取得できます。

`GetState` で進行データの状態を取得し、`GetPart` で `Items` を選びます。

```csharp
var state = saves.GetState<PlayerProgress>();
var items = state.GetPart(player => player.Items);
var inventory = new InventoryService(items);
```

`InventoryService` は `PlayerProgress` の型を知る必要がありません。渡された `SaveStatePart<ItemDatas>` を保持し、アイテムが必要なときに `.Model` を読みます。

```csharp
public sealed class InventoryService
{
    readonly SaveStatePart<ItemDatas> _items;

    public InventoryService(SaveStatePart<ItemDatas> items) => _items = items;

    public ItemDatas Items => _items.Model;
}
```

アイテムの値は変更できます。保存するときは、これまでどおり `PlayerProgress` 全体を保存します。アイテム専用のファイルは作られません。

### VContainer / Reflex で登録する

コンテナを使う場合は、上の例のように手動で `InventoryService` を作る代わりに、各コンテナの登録処理に次の行を追加します。両方のコンテナで同じ書き方です。

```csharp
builder.RegisterSaveStatePart<PlayerProgress, ItemDatas>(saves, player => player.Items);
```

`InventoryService` も、先ほどの `PlayerProgressService` と同じ方法で登録します。`RegisterAllSaveStates` は子モデルを自動登録しません。同じ子型を複数登録すると、コンストラクター引数の型だけでは区別できません。

<details>
<summary>ほかの取得方法と注意点</summary>

初期化後は、`SavenService` または `SavenManager` から直接取得することもできます。どちらか一方を使います。

```csharp
var fromService = saves.GetStatePart<PlayerProgress, ItemDatas>(player => player.Items);
var fromManager = SavenManager.GetStatePart<PlayerProgress, ItemDatas>(player => player.Items);
```

- 取得するたびに新しい `SaveStatePart` が作られます。`.Model` を読むたびに、現在の親モデルに対してセレクター（`player => player.Items`）を実行します。リセットや復元の後も、同じ `SaveStatePart<ItemDatas>` から最新のアイテムを取得できます。一方、`.Model` から取り出しておいた `ItemDatas` は元のインスタンスのままです。
- セレクターは親が保持する子の参照を返すようにします。戻り値が null の場合はそのまま返し、セレクターの例外は読み取り元へ伝わります。セレクター自体が null の場合は、取得・登録時に `ArgumentNullException` が発生します。
- `LoadStatus`、`FilePath`、`HasSaveFile()` は親の状態を返します。`BeforeSave`、`SaveCompleted`、`ResetCompleted`、`Reloaded` は親の保存などの操作に応じて発火します。`Items` を直接差し替えるだけでは発火しません。

</details>

<details>
<summary>Edit Mode テストでアイテムの差し替えを確認する</summary>

上の Edit Mode テストで、`var state` から末尾までを次のコードに置き換えます。同じ `InventoryService` から新しいアイテムを取得できることを確認します。

```csharp
var state = saves.GetState<PlayerProgress>();
var inventory = new InventoryService(state.GetPart(player => player.Items));
var original = inventory.Items;
Assert.That(original, Is.SameAs(state.Model.Items));

state.Model.Items = new ItemDatas();

Assert.That(inventory.Items, Is.SameAs(state.Model.Items));
Assert.That(inventory.Items, Is.Not.SameAs(original));
```

</details>

## サンプル

**Saven → Samples** の **VContainer Test** と **Reflex Test** で、保存・再起動後の読み込み・バックアップからの復旧を実機で試せます。

- [VContainer Test](https://github.com/IShix-g/Saven/blob/main/Packages/com.ishix.saven/Samples~/VContainerTest/README.md)
- [Reflex Test](https://github.com/IShix-g/Saven/blob/main/Packages/com.ishix.saven/Samples~/ReflexTest/README.md)

サンプルは 1 つのシーンで試せるように、起動シーンを使わず、登録処理の中で同期の `SavenManager.Initialize()` を呼んでいます。
