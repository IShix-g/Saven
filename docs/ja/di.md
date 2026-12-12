# DI 連携（VContainer / Reflex）

読み込み済みのセーブを、DI コンテナから `SaveState<T>` として注入できます。

| コンテナ | 対応バージョン | 名前空間 |
| --- | --- | --- |
| VContainer | — | `Saven.Integrations.VContainer` |
| Reflex | 14.5.0 以降 | `Saven.Integrations.Reflex` |

パッケージがプロジェクトにあれば、連携コードが自動で有効になります。独自の asmdef を使う場合は、`Saven` とコンテナのアセンブリ（`VContainer` / `Reflex`）を参照に追加してください。

## 最初に用意するもの

1. [設定アセットと PlayerProgress](../../README.md#クイックスタート) を用意します。登録はコンテナ側で行うため、サンプルの `SaveExample` はシーンから外します。
2. 下の `GameSaves.cs` を作ります。[非同期 Importer](#非同期-importer-を登録する場合) を使う場合は、コンテナを組み立てる前に初期化します。
3. [VContainer](#vcontainer) または [Reflex](#reflex) のどちらか一方の例で `ProgressView` をシーンに追加します。`SaveLevel(5)` を呼んで保存し、次の起動時に `_state.Model.level` が 5 になれば成功です。

## 共通の初期化コード

`SavenManager.Initialize()` は同期で終わります。VContainer の `Configure()`、Reflex の `InstallBindings()` の中で初期化して、そのまま登録できます。起動用のシーンは要りません。

自動復旧できない場合も初期化は初期データで完了します。[復旧ダイアログ](dialogs.md) を使うには Dialog Presenter を設定してください。

まず、セーブの登録を 1 か所にまとめておきます。同じ構成インスタンスを渡すので、2 回目以降（シーンの再読み込みや、複数のスコープからの呼び出し）は何もせずに戻ります。

```csharp
using Saven;

public static class GameSaves
{
    public static readonly SavenConfiguration Configuration = CreateConfiguration();

    public static SavenService Initialize()
    {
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

## VContainer

シーンに `GameLifetimeScope` と `ProgressView` を配置します。先に [共通の GameSaves](#共通の初期化コード) を用意します。

### 1. Configure() で初期化して登録する

```csharp
using Saven;
using Saven.Integrations.VContainer;
using VContainer;
using VContainer.Unity;

public sealed class GameLifetimeScope : LifetimeScope
{
    protected override void Configure(IContainerBuilder builder)
    {
        var saves = GameSaves.Initialize();
        builder.RegisterSaveState<PlayerProgress>(saves); // 読み込み済みのデータ
        builder.RegisterInstance(saves);                   // 保存に使うサービス
        builder.RegisterComponentInHierarchy<ProgressView>();
    }
}
```

### 2. 注入を受け取る

```csharp
using Saven;
using UnityEngine;
using VContainer;

public sealed class ProgressView : MonoBehaviour
{
    SaveState<PlayerProgress> _state;
    SavenService _saves;

    [Inject]
    void Construct(SaveState<PlayerProgress> state, SavenService saves)
    {
        _state = state;
        _saves = saves;
    }

    public void SaveLevel(int level)
    {
        _state.Model.level = level;
        _saves.Save<PlayerProgress>();
    }
}
```

## Reflex

先に [共通の GameSaves](#共通の初期化コード) を用意します。

### 1. InstallBindings() で初期化して登録する

`ContainerScope` と同じ GameObject（または子）に Installer を置きます。

```csharp
using Reflex.Core;
using Saven;
using Saven.Integrations.Reflex;
using UnityEngine;

public sealed class GameInstaller : MonoBehaviour, IInstaller
{
    public void InstallBindings(ContainerBuilder builder)
    {
        var saves = GameSaves.Initialize();
        builder.RegisterSaveState<PlayerProgress>(saves); // 読み込み済みのデータ
        builder.RegisterValue(saves);                      // 保存に使うサービス
    }
}
```

### 2. 注入を受け取る

```csharp
using Reflex.Attributes;
using Saven;
using UnityEngine;

public sealed class ProgressView : MonoBehaviour
{
    SaveState<PlayerProgress> _state;
    SavenService _saves;

    [Inject]
    void Construct(SaveState<PlayerProgress> state, SavenService saves)
    {
        _state = state;
        _saves = saves;
    }

    public void SaveLevel(int level)
    {
        _state.Model.level = level;
        _saves.Save<PlayerProgress>();
    }
}
```

## 非同期 Importer を登録する場合

`ISavenAsyncImporter<T>`（非同期）を登録した場合は、コンテナを作る前に `await SavenManager.InitializeAsync(GameSaves.Configuration)` を完了させてください（VContainer なら `Awake` で待ってから `base.Awake()`、Reflex なら起動シーンで待ってからゲームシーンを読み込む）。初期化後も同期の `Initialize()` は例外を投げるため、上の登録例では `GameSaves.Initialize()` を `SavenManager.GetInitializedService()` に置き換えます。[Importer の詳細](importer.md)

## 注入される値

| 型 | 内容 |
| --- | --- |
| `SaveState<T>` | `Model` に読み込み済みのデータ、`LoadStatus` に読み込み結果 |
| `SavenService` | `Save<T>()` / `SaveAsync<T>()` などの保存 API（`RegisterInstance` / `RegisterValue` で登録した場合） |

- 型ごとに登録する場合は `RegisterSaveState<T>(saves)`、登録済みの全モデルなら `builder.RegisterAllSaveStates(saves)` を使います。
- 注入された `SaveState<T>` は、`SavenManager.GetState<T>()` と同じインスタンスです。
- リセット・復旧・クラウド復元で `Model` が差し替わります。値を参照するときは、毎回 `state.Model` から取得してください。
- 復旧とクラウド復元で差し替わったときは `state.Reloaded`、リセットでは `state.ResetCompleted` が呼ばれます。
- `state.LoadStatus` が `RecoveryPending` の間は、初期データを使っていて、保存は止まっています。

## Edit Mode テスト

Edit Mode では `SavenManager` を使えないため、`SavenInitializer` で初期化します。DI の登録コードはそのまま使えます。

```csharp
var configuration = new SavenConfiguration(saveDirectoryRoot: testDirectory);
configuration.Register<PlayerProgress>("progress.dat");
var saves = SavenInitializer.Initialize(configuration);
builder.RegisterSaveState<PlayerProgress>(saves);
```

- `saveDirectoryRoot` に一時フォルダーを指定し、テストの終わりに削除してください。
- フォルダー名とシリアライザは Saven Settings の値を使います。

## サンプル

**Saven → Samples** の **VContainer Test** と **Reflex Test** で、保存・再起動後の読み込み・バックアップからの復旧を実機で試せます。

- [VContainer Test](../../Packages/com.ishix.saven/Samples~/VContainerTest/README.md)
- [Reflex Test](../../Packages/com.ishix.saven/Samples~/ReflexTest/README.md)

サンプルも、登録処理の中で同期の `SavenManager.Initialize()` を呼んでいます。
