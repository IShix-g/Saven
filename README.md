![Unity](https://img.shields.io/badge/Unity-6000.0%2B-black)
![iOS 13.0+](https://img.shields.io/badge/iOS-13.0%2B-black)
![Android API 23+](https://img.shields.io/badge/Android-API%2023%2B-black)

# Save Data Plugin for Unity

<p align="center">
  <img src="./docs/saven-logo.webp" alt="Saven ロゴ" width="324">
</p>

**Saven は、Unity のセーブデータを「消えない・壊れない・見える」形で保存するプラグインです。**
C# のクラスを登録するだけで、読み込み・保存・自動保存・破損時の復旧までを引き受けます。

<img src="docs/images/viewer-edit.gif" alt="Save File Viewer でセーブを検索し、値を編集している様子" width="500">

*Save File Viewer で、セーブデータの中身を検索して、その場で値を修正できます。*

- **数行で導入** — モデルを登録して `Initialize()` と `Save()` を呼ぶだけ
- **中身が見える** — Save File Viewer でセーブを表示・検索・編集、スナップショットも保存
- **壊れにくい** — 保存後の検証、バックアップからの自動復旧、容量不足時の再試行ダイアログ（32 言語に翻訳済み）
- **自動保存** — 一定間隔、アプリのバックグラウンド移行時
- **暗号化** — iOS Keychain / Android Keystore の鍵で AES-256-GCM、またはアプリ独自の暗号化
- **クラウド連携** — お使いの SDK で送受信できるセーブバイナリの取得・比較・復元
- **形式を選べる** — JsonUtility / Newtonsoft.Json / MemoryPack / MessagePack v3
- **DI 対応** — VContainer / Reflex

## 目次

**はじめる**
[動作環境](#動作環境) · [インストール](#インストール) · [クイックスタート](#クイックスタート) · [Save File Viewer](#save-file-viewer) · [自動保存](#自動保存) · [保存できないときのダイアログ](#保存できないときのダイアログ) · [設定と Release モード](#設定と-release-モード)

**詳しく知る**
[シリアライザ](#シリアライザ) · [DI 連携](#di-連携) · [旧セーブからの引っ越し](#旧セーブからの引っ越し) · [スキーマの移行](#スキーマの移行) · [クラウドセーブとの連携](#クラウドセーブとの連携) · [暗号化](#暗号化) · [セーブを壊さない仕組み](#セーブを壊さない仕組み) · [今後の予定](#今後の予定)

## 動作環境

| 項目 | 対応 |
| --- | --- |
| Unity | 6.0（6000.0）以降 |
| iOS | 13.0 以降 |
| Android | API 23 以降 |

## インストール

1. **Window → Package Manager** で **+ → Add package from git URL…** を選び、次の URL を入力します。

```text
https://github.com/IShix-g/Saven.git?path=/Packages/com.ishix.saven#v1
```

2. **Window → Saven → Settings** を開き、**Create Settings** を押します。

## クイックスタート

保存したいデータをクラスにして、起動時に登録・初期化します。独自の asmdef を使う場合は `Saven` を参照してください。

```csharp
using System;
using Saven;
using UnityEngine;

[Serializable]
public sealed class PlayerProgress
{
    public int level = 1;
}

public static class ProgressSave
{
    static bool s_isInitialized;

    // 起動時に呼びます
    public static void Initialize()
    {
        if (s_isInitialized)
            return;

        // 1. セーブしたいクラスを、保存するファイル名と一緒に登録します
        SavenManager.Register<PlayerProgress>("progress.dat");

        // 2. 登録が済んだら初期化します（セーブがあれば読み込みます）
        SavenManager.Initialize();
        s_isInitialized = true;
    }

    // 3. 初期化後は、いつでもモデルを取得できます（メモリ上の参照を返すだけなので軽量です）
    public static PlayerProgress Progress => SavenManager.Get<PlayerProgress>();

    // 保存したいタイミングで呼びます
    public static void Save() => SavenManager.Save<PlayerProgress>();

    // Domain Reload を無効にしても、Play のたびにフラグを戻します
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetState() => s_isInitialized = false;
}
```

```csharp
// 起動時に一度初期化します
ProgressSave.Initialize();

// 値はモデルを直接書き換えます
ProgressSave.Progress.level = 5;

// 区切りのよいタイミングで保存します
ProgressSave.Save();
```

- どんな値を保存できるかは、選んだシリアライザによって決まります。既定の JsonUtility は `public` フィールドを保存し、プロパティや `Dictionary` は保存しません（[保存できる値](docs/ja/serializers.md#保存できる値)）。
- 複数のモデルはファイル名を変えて登録できます。保存の際は、`SavenManager.SaveAll()` でまとめて保存できます。
- `Save<T>()` / `SaveAll()` は完了を待たずに戻り、ファイルはバックグラウンドで書き込みます（WebGL を除く）。失敗は例外ログに記録されます。
- 保存してからシーン遷移・終了するなど順番が大事な場合は、`await SavenManager.SaveAsync<T>()` / `await SavenManager.SaveAllAsync()` で完了を待ってください（[SaveAsync で完了を待つ](docs/ja/getting-started.md#saveasync-で完了を待つ)）。
- セーブが壊れて読み込めなくても、初期化は止まりません。そのモデルはいったん初期データで始まり、初期化の後に「もう一度読み込む」か「はじめから遊ぶ」かを選んでもらいます（[復旧ダイアログ](docs/ja/dialogs.md#起動時に読み込めなかったとき)）。
- どちらかが選ばれるまで、そのモデルの保存は失敗します（`Save()` は例外ログ、`SaveAsync()` は例外）。壊れたセーブを初期データで上書きしないためです。
- リセット・復旧・クラウド復元ではモデルが差し替わります。`SavenManager.Get<PlayerProgress>()` から常に取得するのが安全です。

→ [SavenManager の詳しい使い方](docs/ja/getting-started.md) · [Initialize と InitializeAsync の使い分け](docs/ja/getting-started.md#どちらを使うか) · [保存の流れ](docs/ja/getting-started.md#保存の流れ) · [保存の使い方](docs/ja/getting-started.md#保存の使い方)

## Save File Viewer

**Window → Saven → Save File Viewer** で、保存済みファイルの中身をツリー表示します。

- **表示と検索** — フィールド名・パス・型・値で検索
- **編集** — **Edit Mode** をオンにして値を変更し、**Save** で上書き（直前のファイルは自動で退避）
- **スナップショット** — 「ボス戦直前」など名前を付けて残し、いつでも復元
- **Play 中のプレビュー** — メモリ上の現在値をリアルタイムで確認

<img src="docs/images/viewer-snapshots.webp" alt="スナップショットの一覧" width="500">

*名前を付けてセーブを残し、いつでもその時点に戻せます。*

<img src="docs/images/viewer-playmode.webp" alt="Play 中のプレビュー" width="500">

*Play 中は、メモリ上の現在の値をリアルタイムで確認できます。*

コードからスナップショットを作ることもできます（Player では何もしません）。

```csharp
await SavenManager.SaveSnapshotAsyncOnEditor<PlayerProgress>("ボス戦直前");
```

→ [Save File Viewer の詳細](docs/ja/save-file-viewer.md)

## 自動保存

**Window → Saven → Settings → Auto Save** で設定します。

| 設定 | 初期値 | 動作 |
| --- | --- | --- |
| Save Interval | Off | プレイ中、30 秒・1 分・2 分ごとに保存 |
| Save On Pause | オン | アプリがバックグラウンドに移ったときに保存 |

保存の直前に処理を挟みたい場合は `SavenManager.BeforeSaveAll` を使います。

→ [自動保存の詳細](docs/ja/auto-save.md)

## 保存できないときのダイアログ

Saven Settings で Dialog Presenter を設定すると、問題が起きたときにプレイヤーへ案内を表示します。
ダイアログの文言は **32 言語**に翻訳済みで、端末の言語に合わせて表示します。

| 場面 | 表示 | プレイヤーの操作 |
| --- | --- | --- |
| 起動時に空き容量が少ない | 端末の空き容量が少なくなっています | OK |
| 保存中に容量が足りない | 空き容量が足りず、セーブできませんでした（ゲームを一時停止） | もう一度セーブ（容量を空けて戻ると自動で再試行） |
| どこにも書き込めない | セーブできませんでした | もう一度セーブ |
| 再試行にも失敗した | 同じダイアログに選択肢を追加 | もう一度セーブ / セーブせずに続ける |
| セーブを読めず、復旧もできない | セーブデータを読み込めませんでした（初期化の後に表示） | もう一度読み込む / はじめから遊ぶ |

<img src="docs/images/dialog-recovery.webp" alt="復旧できなかったときのダイアログ" width="500">

*セーブを読み込めなかったときは、「もう一度読み込む」か「はじめから遊ぶ」をプレイヤーが選べます。*

<img src="docs/images/dialog-storage-full.webp" alt="容量不足のダイアログ" width="500">

*空き容量が足りないときは、ゲームを止めて保存を待ちます。再試行に失敗すると、「セーブせずに続ける」も選べます。*

復旧を選ぶまで、壊れたセーブは上書きされません。ゲーム独自の画面を出したい場合は、**Recovery Dialog Mode** を **Game Managed** にし、`SavenManager.RecoverLoadAsync<T>()` で選択を渡します。

→ [読み込み・保存の流れ（図解）](docs/ja/save-recovery.md) · [ダイアログの詳細](docs/ja/dialogs.md)

### ダイアログの RTL 表示

Unity Editor で **Window → Saven → Settings** を開き、**Dialogs → Dialog Presenter** で使用する Presenter を選びます。
アラビア語・ヘブライ語の RTL 表示は次の設定で有効になります。

| Dialog Presenter | RTL 表示に必要な設定 |
| --- | --- |
| **Canvas Prefab** | RTLTMPro を UPM で追加してから、**Saven Settings → Dialogs → RTL Text Shaper** で **RTLTMPro** を選びます。Shaperの指定がなければ英語で表示します。 |
| **UI Toolkit Prefab** | Saven Settings の警告にある **Open UI Toolkit Project Settings** を押し、**Enable Advanced Text Generator** をオンにします。オフの場合は英語で表示します。RTLTMPro の追加は不要です。 |

→ [Canvas と UI Toolkit の設定手順](docs/ja/dialogs.md#rtl右から左へ書く言語の表示)

## 設定と Release モード

**Window → Saven → Settings** で、保存先・形式・暗号化・自動保存を設定します。

<img src="docs/images/settings-window.webp" alt="Saven Settings ウィンドウ" width="320">

*保存先・保存形式・暗号化・自動保存などを、1 つの画面で設定できます。*

| 設定 | 初期値 | 用途 |
| --- | --- | --- |
| Settings Mode | Development | Release にすると重要な設定をロック |
| Save Folder Name | `Saven` | `Application.persistentDataPath` 配下の保存フォルダー |
| Serializer | JSON | セーブの保存形式 |
| Editor Serializer Override | None | Editor だけ別の形式（JSON テキストなど）で保存 |
| Encrypt Saves | オフ | iOS・Android でセーブを暗号化 |
| Verify After Save | オン | 保存後にファイルを検証 |

**Release モード**にすると、**Save Folder Name**・**Serializer**・**Encrypt Saves** が変更できなくなります。リリース後にうっかり変えて、既存のセーブを読めなくなる事故を防げます。モードはプロジェクトに記録されるので、Git でチームと共有できます。

→ [設定の詳細](docs/ja/settings.md)

---

ここから先は、より詳しい使い方と内部の仕組みです。

## シリアライザ

| 形式 | 追加パッケージ | 特徴 |
| --- | --- | --- |
| JsonUtility | 不要（既定） | 導入が簡単 |
| Newtonsoft.Json | `com.unity.nuget.newtonsoft-json` 3.0.2 以降 | Dictionary などに対応 |
| [MemoryPack](https://github.com/Cysharp/MemoryPack) | `com.cysharp.memorypack` 1.22.0 以降 | 高速・小サイズ |
| [MessagePack v3](https://github.com/Cysharp/MessagePack-CSharp) | `com.github.messagepack-csharp` 3.1.12 以降 (※3系のみ対応) | 小サイズ |

パッケージを入れると **Serializer** で選べるようになります。保存できる型やメンバーは形式ごとに異なります（[保存できる値](docs/ja/serializers.md#保存できる値)）。JSON 系の読み込みは、非同期初期化のときワーカースレッドで実行され、フレーム落ちを抑えます。

Pixel 3a 実機での計測（所持品 10,000 件のデシリアライズ、中央値）：

| 形式 | サイズ | 時間 |
| --- | ---: | ---: |
| JsonUtility | 680 KB | 58 ms |
| Newtonsoft.Json | 680 KB | 147 ms |
| MemoryPack | 330 KB | 18 ms |
| MessagePack | 200 KB | 31 ms |

→ [シリアライザの選び方](docs/ja/getting-started.md#シリアライザの選び方) · [シリアライザの導入方法](docs/ja/serializers.md) · [デシリアライズの実機テスト](docs/ja/deserialization-performance.md) · [自動保存の実機テスト](docs/ja/autosave-performance.md)

## DI 連携

[VContainer](https://github.com/hadashiA/VContainer) と [Reflex](https://github.com/gustavopsantos/reflex)（14.5.0 以降）に対応しています。パッケージがあれば自動で有効になります。

初期化は同期で終わるので、DI の登録処理の中で初期化して、そのまま登録できます。起動用のシーンは要りません。

```csharp
// VContainer は LifetimeScope.Configure()、Reflex は IInstaller.InstallBindings() に書きます
// GameSaves.Configuration は、セーブの登録を 1 か所にまとめた SavenConfiguration です
SavenManager.Initialize(GameSaves.Configuration);
builder.RegisterSaveState<PlayerProgress>(SavenManager.GetInitializedService());
```

`SaveState<PlayerProgress>` を注入すると、`state.Model` から読み込み済みのデータを使えます。復旧やクラウド復元でモデルが差し替わったときは、`state.Reloaded` で通知されます。

Edit Mode テストでは `SavenManager` の代わりに `SavenInitializer.Initialize(configuration)` を使い、同じ DI 登録をそのまま流用できます。

→ [VContainer・Reflex それぞれの初期化コード](docs/ja/di.md)

## 旧セーブからの引っ越し

PlayerPrefs や独自形式など、今までのセーブを Saven に移せます。Importer を登録すると、Saven のセーブがないときだけ呼ばれ、返したモデルを Saven 形式で保存します。

```csharp
configuration.Register<Progress>("progress.dat")
    .WithImporter(new ImportLegacy()); // 同期・非同期のどちらの Importer も WithImporter で登録します
```

`Initialize()` なら同期 Importer、`InitializeAsync()` なら非同期 Importer を使ってください。

| 初期化 | Importer |
| --- | --- |
| `Initialize()` | 同期 `ISavenImporter<T>` |
| `InitializeAsync()` | 非同期 `ISavenAsyncImporter<T>` |

非同期 Importer を登録したまま `Initialize()` を呼ぶと、`InvalidOperationException` になります。

旧ファイルは変更・削除されません。

→ [Importer の詳細](docs/ja/importer.md)

## スキーマの移行

アップデートで保存モデルの形が変わっても、旧セーブを読み込めます。スキーマのバージョンを上げ、旧モデルから新モデルへの変換を登録します。

```csharp
// v1: public int Gold;  →  v2: public int Coins;
configuration.Register<ProgressV2>("progress.dat", schemaVersion: 2);
configuration.RegisterMigration<ProgressV1, ProgressV2>(
    old => new ProgressV2 { Coins = old.Gold });
```

- `RegisterMigration` は `Register` の後に呼びます。
- 旧ファイルは読み込み時には残り、次の保存で新しいスキーマに書き換わります。
- 変換に失敗しても初期化は初期データで完了し、元のセーブは上書きされずに残ります。
- v1 から v3 に直接移行する場合は `fromSchemaVersion: 1` を指定します。

→ [スキーマ移行の詳細](docs/ja/schema-migration.md)

## クラウドセーブとの連携

Saven はクラウドセーブの利用を推奨します。ローカルのセーブは、機種変更、アンインストール、端末の故障で失われることがあります。**Encrypt Saves** で暗号化したファイルは端末の鍵に結び付きます。Steam Cloud などでファイル自体を同期する場合、独自の暗号化なら同期先でも利用できる鍵を選べます。

Saven は型ごとに最後にクラウドと一致したセーブ（base）を記録します。初期化後、クラウド SDK でダウンロードしたバイナリを `GetCloudSyncStatus<T>` に渡し、同期状態を確認します。

ローカルとクラウドのどちらのセーブを採用するかは、進行度やプレイ時間などゲームごとの基準に沿ってアプリが決めます。次の例では、アプリが同期状態に応じて復元またはアップロードします。Unity のメインスレッドで実行します。

```csharp
var downloaded = await cloud.DownloadAsync(); // クラウドにデータがない場合は null
var status = SavenManager.GetCloudSyncStatus<PlayerProgress>(downloaded);

if (status is SavenCloudSyncStatus.CloudOnly or SavenCloudSyncStatus.CloudAhead)
{
    await SavenManager.RestoreFromCloudBinaryAsync<PlayerProgress>(downloaded);
}
else if ((status is SavenCloudSyncStatus.LocalOnly or SavenCloudSyncStatus.LocalAhead)
         && SavenManager.TryGetCloudSaveBinary<PlayerProgress>(out var binary))
{
    await cloud.UploadAsync(binary);
    SavenManager.MarkCloudSynced<PlayerProgress>(binary);
}
```

`Conflict` はアプリがどちらを採用するか判断します。`Reset` はローカルを意図的に消した状態です。古いクラウドデータの扱いをアプリで決めてください。アップロード後は、成功した転送に使った元の配列を `MarkCloudSynced<T>` に渡します。Reset 前のアップロードが後から完了すると `false` が返ります。Reset を経た型では、アプリの再起動後に配列を取得し直して送信してください。バイナリの復元に成功すると、Saven が base を更新します。

`SaveCompleted` が保存成功を通知した時点でもバイナリを取得できます。API が返すバイナリは平文です。クラウド側の暗号化が必要な場合は、端末間で利用できる鍵を使い、送信前の暗号化と受信後の認証・復号をアプリに実装してください。[独自の暗号化をクラウド転送に使う例](docs/ja/importer.md#暗号化)

→ [クラウド連携の詳細](docs/ja/importer.md#クラウドセーブと連携する)

## 暗号化

**Encrypt Saves** をオンにすると、iOS・Android の Player でセーブを AES-256-GCM で暗号化します。OS が端末の鍵を管理します。

| OS | 鍵の保管 |
| --- | --- |
| iOS 13 以降 | Keychain + CryptoKit |
| Android API 23 以降 | Android Keystore |

- iOS・Android の Player では、途中でオン・オフを切り替えても端末の鍵があれば既存のセーブを読み込めます。
- 端末固有の鍵のため、再インストール後や別端末への復元では読めない場合があります。

### 独自の暗号化

**Encrypt Saves** をオフにし、初期化前に `SavenConfiguration.SetSaveProtectorFactory` で `ISaveProtector` を返す関数を登録します。関数には `Register<T>` で指定したファイル名が渡るので、ファイルごとに鍵を選べます。鍵の管理と暗号化の強さはアプリの責任です。

```csharp
var saves = new SavenConfiguration();
saves.Register<PlayerProgress>("progress.dat");
saves.SetSaveProtectorFactory(fileName => CreateProtectorFor(fileName)); // アプリで実装
await SavenManager.InitializeAsync(saves);
```

- PC や Editor でも使えます。**Editor Serializer Override** でテキスト JSON 保存を有効にすると、Editor 専用の `.editor.json` が平文で保存されます。**Encrypt Saves** と独自の暗号化を両方指定すると初期化でエラーになります。
- `EncryptionId` は `65536` 以上です。`0` は未使用で、`1`〜`65535` は Saven 用の予約範囲です（端末鍵は `1`）。同じ鍵と方式の間は ID を維持し、既存のセーブを読めなくなる変更では新しい ID を割り当てます。異なる ID のセーブは `SavenEncryptionMismatchException` で報告されます。
- Saven はプロテクターを Unity のメインスレッドで呼び出し、初回使用時に暗号化と復号の往復を検証します。`Encrypt` / `Decrypt` は空や `null` を返さず、暗号化したヘッダーは 4096 バイト以内に収めてください。
- 読み込み時の鍵の不一致や改ざんは `InvalidDataException` で報告すると、Saven がバックアップからの復旧を試みます。他の例外による読み込み失敗では自動復旧に進みません。

→ [暗号化の詳細と AES-CBC + HMAC-SHA256 の実装例](docs/ja/encryption.md#独自の暗号化)

## セーブを壊さない仕組み

- **一時ファイル経由の書き込み** — 一時ファイルに書き出した後、本体と差し替えるため、途中で落ちても本体は無事です。
- **保存後の検証** — 保存後にファイルを読み直し、SHA-256 で照合します。
- **バックアップからの自動復旧** — 本体が壊れていれば、検証済みのバックアップから読み込みます。
- **保存先の退避** — 通常の場所に書けなければ `Recovery/` に保存し、以降はそちらを使います。

→ [読み込み・保存の流れ（図解）](docs/ja/save-recovery.md) · [セーブを壊さない仕組みの詳細](docs/ja/data-safety.md)

## 今後の予定

以下は検討中で、時期は未定です。

- PC（Windows / macOS）への対応
- MessagePack V4対応

## サンプルとドキュメント

Package Manager の **Saven → Samples** から、次のサンプルをインポートできます。

- **Save Test** — 基本の保存と読み込み
- **Dialog Test** — 復旧・容量不足のダイアログ
- **VContainer Test** / **Reflex Test** — DI 連携
- **ViewerPreview** — Play 中のプレビュー

### ドキュメント

| はじめる | 詳しく知る |
| --- | --- |
| [保存と読み込みの基本](docs/ja/getting-started.md) | [シリアライザ](docs/ja/serializers.md) |
| [Save File Viewer](docs/ja/save-file-viewer.md) | [DI 連携](docs/ja/di.md) |
| [自動保存](docs/ja/auto-save.md) | [旧セーブからの引っ越しとクラウド連携](docs/ja/importer.md) |
| [保存できないときのダイアログ](docs/ja/dialogs.md) | [スキーマの移行](docs/ja/schema-migration.md) |
| [設定と Release モード](docs/ja/settings.md) | [暗号化](docs/ja/encryption.md) |
| [読み込み・保存の流れ（図解）](docs/ja/save-recovery.md) | [セーブを壊さない仕組み](docs/ja/data-safety.md) |
| | [低レベル API](docs/ja/advanced-api.md) |

## ライセンス

Saven は [MIT ライセンス](LICENSE.md) です。
