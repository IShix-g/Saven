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

`PlayerProgressService` でレベルを変更し、Unity 側で保存して、次の起動時に読み込めることを確認します。

1. 概要ページの手順に沿って[設定アセット](../#インストール)と [`PlayerProgress`](../#クイックスタート) を用意します。初期化はこの手順で行うため、`SaveExample` をシーンに追加している場合は外します。
2. [共通の初期化コード](#共通の初期化コード) を `GameSaves.cs` に、[進行を管理するサービス](#進行を管理するサービス) を `PlayerProgressService.cs` に保存します。
3. ビルドのシーンリストに `Loading`、`Game` の順に追加し、`Loading` に [起動シーンのコード](#起動シーンで初期化する) を追加します。
4. [VContainer](#vcontainer) または [Reflex](#reflex) の手順に沿って、コンテナを初期化するコンポーネントを `Game` に追加します。
5. `Loading` から Play し、注入された `PlayerProgressService` で `SetLevel(5)` を呼びます。
6. Unity 側でステージクリア時などに `SavenManager.Save<PlayerProgress>()` を呼びます。次の起動時に、レベルを変更する前の `Level` が 5 なら成功です。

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

## 起動シーンで初期化する

`Loading` のルートに空の GameObject を作り、次の `LoadObject.cs` をアタッチします。初期化が終わると `Game` を読み込みます。[保存と読み込みの基本](../getting-started/#起動シーンで復旧を待つ) の `LoadObject` と役割は同じで、登録に `GameSaves.Configuration` を使う版です。

```csharp
using System;
using Saven;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class LoadObject : MonoBehaviour
{
    async void Start()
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

自動復旧できない場合も、初期化は初期データで完了します。`RecoverPendingLoadsAsync()` は、そのようなセーブが残っているときだけ [復旧ダイアログ](../dialogs/) を表示し、すべて解決するまで待ちます。復旧待ちがなければすぐに完了します。**Dialog Presenter** が未設定だと例外が発生するため、設定アセットの初期値（UI Toolkit Prefab）のままにしておきます。ロード画面を表示したまま移る方法は [起動シーンで復旧を待つ](../getting-started/#起動シーンで復旧を待つ) を参照してください。

## VContainer

次のコードを `GameLifetimeScope.cs` に保存し、`Game` の空の GameObject に `GameLifetimeScope` をアタッチします。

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
    public void InstallBindings(ContainerBuilder builder)
    {
        var saves = SavenManager.GetInitializedService();
        builder.RegisterSaveState<PlayerProgress>(saves);
        builder.RegisterType(typeof(PlayerProgressService), Lifetime.Singleton, Reflex.Enums.Resolution.Lazy);
    }
}
```

`Loading` を通らずに Play すると、`GetInitializedService()` が例外を出します。Editor で `Game` から直接 Play する方法は [こちら](#editor-でゲームシーンから直接-play-する)。

## Editor でゲームシーンから直接 Play する

毎回 `Loading` を開き直さずに済むように、**Editor で `Loading` 以外から Play したときだけ、同期版の `Initialize()` で読み込みを済ませます**。`LoadObject` クラスの中に次のコードを追加してください。

```csharp
#if UNITY_EDITOR
[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
static void InitializeForDirectPlay()
{
    // 起動シーンから Play したときは、通常の起動処理に任せる
    if (SceneManager.GetActiveScene().name == "Loading")
        return;

    SavenManager.Initialize(GameSaves.Configuration);

    if (SavenManager.HasPendingLoadRecovery)
        Debug.LogWarning("復旧が必要です。Play を止めて Loading から再生してください。");
}
#endif
```

[`BeforeSceneLoad`](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/RuntimeInitializeLoadType.BeforeSceneLoad.html) は、最初のシーンの `Awake()` より先に実行されます。コンテナを組み立てる前に読み込みが終わるので、VContainer でも Reflex でも同じコードで動きます。`#if UNITY_EDITOR` で囲んだ部分はビルドに含まれません。

直接 Play では自動復旧まで行い、復旧ダイアログは表示しません。復旧ダイアログや[クラウドからの復元](../cloud-save/#読み込みに失敗したセーブを復元する)を確認するときは、`Loading` から Play してください。

[非同期 Importer](../importer/) を登録している場合は、同期の `Initialize()` が例外を出すため、直接 Play は使えません。非同期 Importer を試すときは `Loading` から Play してください。

### AppBootstrapper を使う場合

すべてのシーンに置く `AppBootstrapper` で、起動シーンの処理と直接 Play の処理をまとめることもできます。コードと置き方は [すべてのシーンに AppBootstrapper を置く](../getting-started/#editor-でゲームシーンから直接-play-する) を参照してください。DI と組み合わせる場合は、次の 2 点を変更します。

- **登録と初期化**: `RegisterSaves()` を呼ばず、`InitializeAsync(GameSaves.Configuration)` と `Initialize(GameSaves.Configuration)` を使います。**Dialog Presenter** を設定していない場合は `RecoverPendingLoadsAsync()` を外します。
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

Edit Mode では、テストごとに独立した `SavenService` を使います。`SavenInitializer` を使うと、Play Mode の `SavenManager` と同じように `SavenConfiguration` で登録と初期化をまとめられます。

```csharp
var configuration = new SavenConfiguration(saveDirectoryRoot: testDirectory);
configuration.Register<PlayerProgress>("progress.dat");
var saves = SavenInitializer.Initialize(configuration);
builder.RegisterSaveState<PlayerProgress>(saves);
```

`testDirectory` にはテスト用の一時フォルダーを指定し、テストの終了後に削除してください。上の例では、その配下のフォルダー名とシリアライザに Saven Settings の設定を使います。

<details>
<summary>低レベル API で保存先や保存形式、初期値を指定する</summary>

Saven Settings に依存せずにテストするには、上のコードを次のように置き換えます。[SaveStore](../advanced-api/#savestore) でファイルごとの設定を指定し、すべてのモデルを登録してから `Initialize()` で読み込みます。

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

builder.RegisterSaveState<PlayerProgress>(saves);
```

この例では `testDirectory` 直下の `progress.dat` を読み込み、ファイルがなければレベル 1 で始めます。`PlayerProgressService` に注入するのは `SaveState<PlayerProgress>` だけです。保存まで確認する場合は、テスト側で `SetLevel(5)` の後に `await saves.SaveAsync<PlayerProgress>()` を呼び、同じ保存先で新しい `SavenService` を初期化してレベルを確認します。

</details>

## サンプル

**Saven → Samples** の **VContainer Test** と **Reflex Test** で、保存・再起動後の読み込み・バックアップからの復旧を実機で試せます。

- [VContainer Test](https://github.com/IShix-g/Saven/blob/main/Packages/com.ishix.saven/Samples~/VContainerTest/README.md)
- [Reflex Test](https://github.com/IShix-g/Saven/blob/main/Packages/com.ishix.saven/Samples~/ReflexTest/README.md)

サンプルは 1 つのシーンで試せるように、起動シーンを使わず、登録処理の中で同期の `SavenManager.Initialize()` を呼んでいます。
