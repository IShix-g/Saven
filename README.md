![Unity](https://img.shields.io/badge/Unity-6000.0%2B-black)
![iOS 13.0+](https://img.shields.io/badge/iOS-13.0%2B-black)
![Android API 23+](https://img.shields.io/badge/Android-API%2023%2B-black)

# Saven

<p align="center">
  <img src="./docs/saven-logo.webp" alt="Saven ロゴ" width="324">
</p>

Saven は、ゲームの進行状況や設定を端末に保存し、Unity アプリの次回起動時に読み込めるプラグインです。C# のクラスを保存モデルとして登録でき、手動保存、定期保存、バックグラウンド移行時の保存、バックアップからの復旧に対応します。

- **対象 Unity** は 6.0（6000.0）以降です。
- **保存形式** は標準 JSON が既定です。追加パッケージを導入すると Newtonsoft.Json、MemoryPack、MessagePack を選べます。
- **端末暗号化** は iOS 13 以降と Android API 23 以降の Player で利用できます。

## インストール

1. Unity の **Window → Package Manager** を開き、**+ → Add package from git URL…** を選びます。
2. 次の URL から Saven を追加します。

```text
https://github.com/IShix-g/Saven.git?path=/Packages/com.ishix.saven#v1
```

3. **Window → Saven → Settings** を開き、**Create Settings** を押します。`Assets/Resources/SavenSettings.asset` が作成されます。

公開タグでバージョンを固定する場合は、Saven の Git URL の末尾に `#<バージョン>` を付けます。たとえば `0.1.0` なら `#0.1.0` です。

## 初期化・読み込み・保存

保存対象をクラスのフィールドとして定義します。この例は既定の JSON を使います。独自の asmdef を使う場合は `Saven` を参照します。

```csharp
using System;
using System.Threading.Tasks;
using Saven;

[Serializable]
public sealed class PlayerProgress
{
    public int level = 1;
}

public static class ProgressSave
{
    // Unity のメインスレッドで起動時に一度呼び出し、完了を await します。
    public static async Task<PlayerProgress> InitializeAsync()
    {
        SavenManager.Register<PlayerProgress>("progress.dat");
        await SavenManager.InitializeAsync();
        return SavenManager.Get<PlayerProgress>();
    }

    // ゲーム側の保存処理から呼び出し、完了を await します。
    public static Task SaveLevelAsync(int level)
    {
        SavenManager.Get<PlayerProgress>().level = level;
        return SavenManager.SaveAsync<PlayerProgress>();
    }
}
```

`await ProgressSave.InitializeAsync()` で既存のセーブを読み込みます。初回起動でファイルがなければ、`level` が `1` のモデルを取得できます。既定の保存先は `Application.persistentDataPath/Saven/progress.dat` です。

復旧できなかった場合に「再試行」と「最初から始める」を表示するには、Saven Settings で Dialog Presenter を設定します。「最初から始める」を選ぶと、元のファイルを退避し、初期データを保存してから初期化が完了します。[復旧時の動作](docs/unity-usage.md#保存セッション)

### クラウドへのバックアップと復元

ゲーム側で `SavenManager.SaveCompleted` の成功通知を受け取り、利用中のクラウド SDK で保存データをアップロードできます。復元先にローカルセーブがない場合は、`ISavenImporter<T>` でクラウドから取得したデータを保存モデルとして返すと、Saven が初期化時にローカルへ保存します。[Importer の登録方法](docs/unity-usage.md#旧セーブをsavenへ引っ越す)

端末暗号化を使う場合は、別端末で読み込める形式でクラウドに保存してください。[ローカルセーブの暗号化](docs/unity-usage.md#ローカルセーブの暗号化)

## DI を使った初期化・読み込み・保存

VContainer と Reflex は任意です。使うコンテナを追加すると、対応する連携コードが有効になります。DI を使わない場合は Saven だけで利用できます。

| 対応 DI | 登録する場所 | 拡張メソッドの名前空間 |
| --- | --- | --- |
| VContainer | `LifetimeScope.Configure()` | `Saven.Integrations.VContainer` |
| Reflex 14.5.0 以降 | `IInstaller.InstallBindings()` | `Saven.Integrations.Reflex` |

ランタイムでは DI を使う場合も `SavenManager` で初期化します。DI の登録処理には初期化済みのサービスを渡します。

```csharp
var configuration = new SavenConfiguration();
configuration.Register<PlayerProgress>("progress.dat");
SavenManager.Initialize(configuration);
var saves = SavenManager.GetInitializedService();
builder.RegisterSaveState<PlayerProgress>(saves);
```

`SaveState<PlayerProgress>` をコンテナから注入すると、`state.Model` に初期化時に読み込んだデータが入っています。モデルを更新して保存します。

```csharp
state.Model.level = level;
await SavenManager.SaveAsync<PlayerProgress>();
```

コンテナごとの導入と注入方法は [DI コンテナから読み込んだデータを使う](docs/unity-usage.md#di-コンテナから読み込んだデータを使う) を参照してください。
Saven 標準の復旧画面を使う場合は、コンテナを構築する前に `await SavenManager.InitializeAsync(configuration)` を完了させます。

## ダイアログの RTL 表示

Unity Editor で **Window → Saven → Settings** を開き、**Dialogs → Dialog Presenter** で使用する Presenter を選びます。
アラビア語・ヘブライ語の RTL 表示は次の設定で有効になります。起動コードへの整形器の登録は不要です。

| Dialog Presenter | RTL 表示に必要な設定 |
| --- | --- |
| **Canvas Prefab** | RTLTMPro を UPM で追加してから、**Saven Settings → Dialogs → RTL Text Shaper** で **RTLTMPro** を選びます。整形器の指定がなければ英語で表示します。 |
| **UI Toolkit Prefab** | Saven Settings の警告にある **Open UI Toolkit Project Settings** を押し、**Enable Advanced Text Generator** をオンにします。オフの場合は英語で表示します。RTLTMPro の追加は不要です。 |

→ [Canvas と UI Toolkit の設定手順](docs/unity-usage.md#ダイアログの-rtl-表示)

## 設定

**Window → Saven → Settings** で、保存先や保存するタイミングを設定できます。

| 設定 | 初期値 | 用途 |
| --- | --- | --- |
| Save Folder Name | `Saven` | `Application.persistentDataPath` 配下の保存フォルダー |
| Verify After Save | オン | 保存後にファイルを検証してバックアップを整理 |
| Allow Worker Deserialization | オン | 非同期初期化で対応するセーブのワーカーロードを許可 |
| Encrypt Saves | オフ | 対応する iOS・Android Player のセーブを端末の鍵で暗号化 |
| Save Interval | Off | プレイ中に保存する間隔。30 秒、1 分、2 分から選択 |
| Save On Pause | オン | バックグラウンド移行時に登録済みデータを保存 |
| Serializer | JSON | セーブデータの保存形式 |
| Editor Serializer Override | None | Editor 専用の保存形式。JSON 系を選ぶとテキスト保存も可能 |

## サンプルとドキュメント

- Package Manager の **Saven → Samples** から、**Dialog Test**、**Save Test**、**VContainer Test**、**Reflex Test**、**ViewerPreview** をインポートできます。
- 保存形式の追加、復旧時の挙動、自動保存、暗号化の詳細は [Saven の使い方](docs/unity-usage.md) を参照してください。
- 開発用テスト、サンプル同期、公開タグの作成手順は [Unity パッケージのテストとリリース](docs/unity-release.md) を参照してください。
- [自動セーブの実機テスト結果](docs/autosave-performance.md)

## ライセンス

Saven は [MIT ライセンス](LICENSE.md) です。
