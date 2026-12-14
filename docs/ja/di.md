# DI 連携（VContainer / Reflex）

通常の C# クラスに、読み込み済みの `SaveState<T>` をコンストラクタで注入できます。

| コンテナ | 対応バージョン | 名前空間 |
| --- | --- | --- |
| VContainer | 1.19.0 以降 | `Saven.Integrations.VContainer` |
| Reflex | 14.5.0 以降 | `Saven.Integrations.Reflex` |

パッケージがプロジェクトにあれば、連携コードが自動で有効になります。独自の asmdef を使う場合は、`Saven` とコンテナのアセンブリ（`VContainer` / `Reflex`）を参照に追加してください。

## クイックスタート

`PlayerProgressService` でレベルを変更し、Unity 側で保存して、次の起動時に読み込めることを確認します。

1. README の手順に沿って[設定アセット](../../README.md#インストール)と [`PlayerProgress`](../../README.md#クイックスタート) を用意します。初期化はコンテナ側で行うため、`SaveExample` をシーンに追加している場合は外します。
2. [共通の初期化コード](#共通の初期化コード) を `GameSaves.cs` に、[進行を管理するサービス](#進行を管理するサービス) を `PlayerProgressService.cs` に保存します。
3. [VContainer](#vcontainer) または [Reflex](#reflex) の手順に沿って、コンテナを初期化するコンポーネントをシーンに追加します。
4. 注入された `PlayerProgressService` で `SetLevel(5)` を呼びます。
5. Unity 側でステージクリア時などに `SavenManager.Save<PlayerProgress>()` を呼びます。次の起動時に、レベルを変更する前の `Level` が 5 なら成功です。

[非同期 Importer](#非同期-importer-を登録する場合) を使う場合は、コンテナを組み立てる前に初期化を済ませてください。

## 共通の初期化コード

`SavenManager.Initialize()` は同期で終わります。VContainer の `Configure()`、Reflex の `InstallBindings()` の中で初期化して、そのまま登録できます。起動用のシーンは要りません。

自動復旧できない場合も初期化は初期データで完了します。[復旧ダイアログ](dialogs.md) を使うには **Dialog Presenter** を設定し、初期化後に `await SavenManager.RecoverAsync()` を呼びます。

セーブの登録と初期化は `GameSaves` にまとめます。初回だけ `SavenManager.Initialize()` を呼び、シーンの再読み込みや別のスコープからの呼び出しでは、初期化済みのサービスを返します。

```csharp
using Saven;

public static class GameSaves
{
    public static readonly SavenConfiguration Configuration = CreateConfiguration();

    public static SavenService Initialize()
    {
        if (!SavenManager.WhenInitializedAsync().IsCompletedSuccessfully)
            SavenManager.Initialize(Configuration);

        return SavenManager.GetInitializedService();
    }

    static SavenConfiguration CreateConfiguration()
    {
        var configuration = new SavenConfiguration();
        configuration.Register<PlayerProgress>("progress.dat");
        return configuration;
    }
}
```

## 進行を管理するサービス

`PlayerProgressService` は `SaveState<PlayerProgress>` だけを受け取ります。`SetLevel()` はメモリ上の値だけを変更します。保存のタイミングは Unity 側で決めるか、Saven の[自動保存](auto-save.md)に任せます。

```csharp
using Saven;

public sealed class PlayerProgressService
{
    readonly SaveState<PlayerProgress> _state;

    public PlayerProgressService(SaveState<PlayerProgress> state)
    {
        _state = state;
    }

    public int Level => _state.Model.level;

    public void SetLevel(int level)
    {
        _state.Model.level = level;
    }
}
```

## VContainer

次のコードを `GameLifetimeScope.cs` に保存し、シーン内の空の GameObject に `GameLifetimeScope` をアタッチします。

```csharp
using Saven.Integrations.VContainer;
using VContainer;
using VContainer.Unity;

public sealed class GameLifetimeScope : LifetimeScope
{
    protected override void Configure(IContainerBuilder builder)
    {
        var saves = GameSaves.Initialize();
        builder.RegisterSaveState<PlayerProgress>(saves);
        builder.Register<PlayerProgressService>(Lifetime.Singleton);
    }
}
```

## Reflex

次のコードを `GameInstaller.cs` に保存し、シーン内の空の GameObject に `GameInstaller` をアタッチします。`RequireComponent` により、同じ GameObject に `ContainerScope` も自動で追加されます。

```csharp
using Reflex.Core;
using Reflex.Enums;
using Saven.Integrations.Reflex;
using UnityEngine;

[RequireComponent(typeof(ContainerScope))]
public sealed class GameInstaller : MonoBehaviour, IInstaller
{
    public void InstallBindings(ContainerBuilder builder)
    {
        var saves = GameSaves.Initialize();
        builder.RegisterSaveState<PlayerProgress>(saves);
        builder.RegisterType(typeof(PlayerProgressService), Lifetime.Singleton, Reflex.Enums.Resolution.Lazy);
    }
}
```

## 非同期 Importer を登録する場合

`ISavenAsyncImporter<T>`（非同期）を登録した場合は、コンテナを作る前に `await SavenManager.InitializeAsync(GameSaves.Configuration)` を完了させてください（VContainer なら `Awake` で待ってから `base.Awake()`、Reflex なら起動シーンで待ってからゲームシーンを読み込む）。初期化が完了していれば、上の `GameSaves.Initialize()` はそのまま使えます。[Importer の詳細](importer.md)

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

Saven Settings に依存せずにテストするには、上のコードを次のように置き換えます。[SaveStore](advanced-api.md#savestore) でファイルごとの設定を指定し、すべてのモデルを登録してから `Initialize()` で読み込みます。

```csharp
var store = new SaveStore(
    directory: testDirectory,
    serializer: new JsonSavenSerializer(),
    schemaVersion: 1,
    fileName: "progress.dat",
    protector: null); // 暗号化しない

var saves = new SavenService();
saves.Register<PlayerProgress>(store, () => new PlayerProgress { level = 1 });
saves.Initialize();

builder.RegisterSaveState<PlayerProgress>(saves);
```

この例では `testDirectory` 直下の `progress.dat` を読み込み、ファイルがなければレベル 1 で始めます。`PlayerProgressService` に注入するのは `SaveState<PlayerProgress>` だけです。保存まで確認する場合は、テスト側で `SetLevel(5)` の後に `await saves.SaveAsync<PlayerProgress>()` を呼び、同じ保存先で新しい `SavenService` を初期化してレベルを確認します。

</details>

## サンプル

**Saven → Samples** の **VContainer Test** と **Reflex Test** で、保存・再起動後の読み込み・バックアップからの復旧を実機で試せます。

- [VContainer Test](../../Packages/com.ishix.saven/Samples~/VContainerTest/README.md)
- [Reflex Test](../../Packages/com.ishix.saven/Samples~/ReflexTest/README.md)

サンプルも、登録処理の中で同期の `SavenManager.Initialize()` を呼んでいます。
