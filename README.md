![Unity](https://img.shields.io/badge/Unity-6000.0%2B-black)
![iOS 13.0+](https://img.shields.io/badge/iOS-13.0%2B-black)
![Android API 23+](https://img.shields.io/badge/Android-API%2023%2B-black)

# Unityのセーブデータ管理プラグイン

<p align="center">
  <img src="./docs/saven-logo.webp" alt="Saven ロゴ" width="324">
</p>

**Saven は、ゲームの進行や設定を端末に保存し、次の起動時に読み込む Unity プラグインです。**
C# のクラスを登録すると、読み込みから自動保存、破損時の復旧までを Saven が担います。

[インストール](#インストール) · [初めての保存](#クイックスタート) · [実機性能](#保存形式と実機性能) · [目的別ガイド](#目的別ガイド) · [サンプル](#サンプル)

<img src="docs/images/viewer-edit.gif" alt="Save File Viewer でセーブを検索し、値を編集している様子" width="500">

*Save File Viewer で、セーブデータを検索してその場で値を変更できます。*

## Saven の特長

- **[数行で導入](#クイックスタート)** — 保存する型とファイル名を登録し、起動時に `Initialize()`、保存時に `Save<T>()` を呼ぶだけ
- **[中身が見える](docs/ja/save-file-viewer.md)** — Save File Viewer で値を検索・編集。スナップショットを残せば、ボス戦直前の状態にも戻せます
- **[壊れにくい](docs/ja/data-safety.md)** — 保存後にファイルを検証し、破損時はバックアップから自動復旧。容量不足時は [32 言語対応のダイアログ](docs/ja/dialogs.md) から再試行
- **[自動保存](docs/ja/auto-save.md)** — 一定間隔での保存と、アプリがバックグラウンドに移るときの保存を個別に設定
- **[暗号化](docs/ja/encryption.md)** — iOS Keychain / Android Keystore の鍵で AES-256-GCM を使用。アプリ独自の暗号化にも対応
- **[クラウド連携](docs/ja/cloud-save.md)** — お使いの SDK でセーブを送受信し、Saven で端末のデータと比較・復元
- **[保存形式を選べる](docs/ja/serializers.md)** — JsonUtility / Newtonsoft.Json / MemoryPack / MessagePack v3
- **[DI 対応](docs/ja/di.md)** — VContainer / Reflex で読み込み済みのセーブを `SaveState<T>` として注入

## インストール

Unity 6.0（6000.0）以降に対応しています。モバイルの対象は iOS 13.0 以降、Android API 23 以降です。

1. **Window → Package Manager** を開き、**+** から Git URL でのインストールを選びます。
2. 次の URL を入力して追加します。

   ```text
   https://github.com/IShix-g/Saven.git?path=/Packages/com.ishix.saven#v1
   ```

3. **Window → Saven → Settings** で **Create Settings** を押します。まずは既定の設定で試せます。

コードを書かずに試すには、Package Manager の **Saven → Samples** から [Save Test](Packages/com.ishix.saven/Samples~/SaveTest/README.md) をインポートし、`SaveTest.unity` を開きます。

## クイックスタート

Play するたびにレベルが 1 ずつ上がる例です。前回保存したレベルを、次の起動時に読み込めることを確認します。

`SaveExample.cs` を作り、次のコードに置き換えて、空の GameObject に 1 つだけ追加してください。独自の asmdef を使う場合は `Saven` を参照に追加します。

```csharp
using Saven;
using UnityEngine;

[System.Serializable]
public sealed class PlayerProgress
{
    public int Level = 1;
}

public sealed class SaveExample : MonoBehaviour
{
    void Start()
    {
        // 起動時に一度だけ、保存する型とファイル名を登録して読み込む
        SavenManager.Register<PlayerProgress>("progress.dat");
        SavenManager.Initialize();

        var progress = SavenManager.Get<PlayerProgress>();
        Debug.Log($"読み込み Level {progress.Level}");

        progress.Level++;
        SavenManager.Save<PlayerProgress>();
        Debug.Log($"保存 Level {progress.Level}");
    }
}
```

1. 初回は Console に「読み込み Level 1」「保存 Level 2」と表示されます。表示を確認したら Play を止めます。
2. もう一度 Play して「読み込み Level 2」と表示されれば成功です。[Save File Viewer](docs/ja/save-file-viewer.md#表示する) で `progress.dat` の中身も確認できます。

### ゲームに組み込むとき

起動時に一度だけ登録と初期化を済ませます。ステージをクリアしたら、次の 2 行でレベルを更新して保存できます。

```csharp
// レベルを上げる（メモリ上の値を変えるだけで、ファイルには書き込みません）
SavenManager.Get<PlayerProgress>().Level++;

// ファイルに保存する
SavenManager.Save<PlayerProgress>();

// 値を変えるたびに保存する必要はありません。
// 保存はファイルへの書き込みを伴うため、ステージクリアなど区切りのよいときに呼びます。
```

- **値を取得する** — `Get<T>()` はメモリ上のモデルへの参照を返します。毎回ファイルを読む処理はありません。
- **保存のタイミング** — `Update()` で毎フレーム呼ぶなど、`Save<T>()` の頻繁な呼び出しは避けてください。たとえば、チェックポイントに到達したときに、その ID をモデルに入れてから保存します。
- **複数のモデルを保存する** — [進行と設定を別々のファイルに保存する場合](docs/ja/getting-started.md#流れ)は、初期化の前に両方の型を登録します。進行だけを保存するには `Save<PlayerProgress>()`、登録したすべてのモデルをまとめて保存するには `SaveAll()` を使います。
- **保存の完了を待つ** — `Save<T>()` と `SaveAll()` は通常、書き込みの完了を待たずに戻ります。保存後にシーンを切り替える場合は、[`SaveAsync<T>()` または `SaveAllAsync()` を `await` します](docs/ja/getting-started.md#saveasync-で完了を待つ)。

## Save File Viewer

**Window → Saven → Save File Viewer** を開きます。Play を止めた状態でファイルを選ぶと、所持金やレベルを変更して **Save** で書き込めます。変更前のファイルは自動で退避されます。

| [スナップショット](docs/ja/save-file-viewer.md#スナップショット) | [Play 中のプレビュー](docs/ja/save-file-viewer.md#play-中のプレビュー) |
| --- | --- |
| <img src="docs/images/viewer-snapshots.webp" alt="名前を付けて保存したスナップショットの一覧" width="420"> | <img src="docs/images/viewer-playmode.webp" alt="Play 中のモデルを表示する Play Mode Preview" width="420"> |
| **Snapshots** で「ボス戦直前」などの名前を付けて保存。Play を止めて **Restore…** を押すと、その時点のセーブに戻せます。 | Play 中は値を変更できませんが、メモリ上のモデルの値を確認できます。保存前の変更も見え、**Auto Refresh** をオンにすると 1 秒ごとに更新します。 |

[編集できる値と検索方法](docs/ja/save-file-viewer.md#編集する) · [コードからスナップショットを作る](docs/ja/save-file-viewer.md#コードから作る)

## セーブを壊さない仕組み

保存中にアプリが終了しても、前回のデータから再開できるように、Saven は次の手順でファイルを保護します。

1. **書き込み中** — 本体を直接書き換えず、一時ファイルに書き終えてから本体と入れ替えます。直前の本体はバックアップに残します。
2. **保存後** — 既定ではファイルを読み直し、書き込み時の SHA-256 と照合します。
3. **次の起動時** — 本体が壊れていれば、新しいバックアップから順に読み込みを試みます。本体と入れ替える前にアプリが終了していた場合は、残った一時ファイルを検証し、正常なら本体に戻します。

ファイルのアクセス権限のエラーなど、空き容量不足以外の理由で保存先に書き込めないときは、保存フォルダー内の `Recovery/` に保存し直し、以降はそちらを使います。

[読み込みと保存の図解](docs/ja/save-recovery.md) · [検証・バックアップ・退避先の詳細](docs/ja/data-safety.md)

## 読み込みに失敗したセーブを復旧する

バックアップからも自動復旧できなかったときは、Saven の復旧ダイアログを表示できます。壊れたセーブをすぐ初期データで上書きせず、「もう一度読み込む」か「はじめから遊ぶ」かをプレイヤーに選んでもらえます。「はじめから遊ぶ」を選んだ場合も、元のファイルは別のフォルダーに退避します。詳しくは[復旧ダイアログの動作](docs/ja/dialogs.md#起動時に読み込めなかったとき)をご覧ください。

[Dialog Presenter の設定](docs/ja/dialogs.md#使えるようにする)を確認し、[クイックスタート](#クイックスタート)の `void Start()` を `async void Start()` に変え、`SavenManager.Initialize();` を次の 2 行に置き換えます。

```csharp
await SavenManager.InitializeAsync(); // セーブを読み込み、自動復旧を試す
await SavenManager.RecoverAsync();    // 必要なときだけダイアログを表示し、復旧を待つ
```

復旧が必要なセーブがなければ、`RecoverAsync()` はすぐに完了します。

### シーンが 1 つのゲームで復旧ダイアログを使いたい場合

復旧ダイアログを表示している間も、ほかのスクリプトの `Awake()` や `Start()` は実行されます。たとえば、プレイヤーが「もう一度読み込む」を選ぶ前にレベルを表示すると、モデルがまだ初期データのままなので「レベル 1」と表示してしまいます。

これを防ぐには、**セーブデータを使うすべてのスクリプトで、初期化と復旧の両方が終わるまで待ちます**。レベル表示や所持品画面など、セーブデータを使う機能を追加するたびに、待機処理も追加します。[復旧完了を待つコード例](docs/ja/getting-started.md#シーンが-1-つのゲームで復旧ダイアログを使いたい場合)

すべての箇所で待つのが難しい場合は、復旧ダイアログを使わず、自動復旧だけにする方法もありますが、その場合、壊れたファイルは上書きされず、そのまま初期データから開始されます。 [セーブが壊れていたとき](docs/ja/getting-started.md#セーブが壊れていたとき)

### 起動シーンで初期化と復旧を済ませる

復旧ダイアログを簡単に実装するには、[起動シーンを用意する方法](docs/ja/getting-started.md#起動シーンで復旧を待つ)がおすすめです。起動シーンは、ロード画面などを表示する、ゲームで最初に開くシーンです。ここで初期化と復旧を済ませてからゲームシーンに移るので、ゲームシーンの各スクリプトは待機処理を入れずに `Awake()` からセーブデータを使えます。

クラウドセーブを使う場合は、ダイアログを表示する前にクラウドから復元することもできます。[クラウドから先に復元する方法](docs/ja/cloud-save.md#読み込みに失敗したセーブを復元する)

### Editor でゲームシーンから直接 Play したい

起動シーンを用意すると、Editor でテストするときも毎回起動シーンから Play することになります。ゲームシーンを開いたまま Play すると、起動シーンで行う初期化が実行されないためです。

この手間を省きたい場合は、ゲームシーンから直接 Play したときだけセーブデータを読み込むコードを追加します。このコードは Editor でだけ動き、ビルドには含まれません。[設定手順とコード例](docs/ja/getting-started.md#editor-でゲームシーンから直接-play-する)

すべてのシーンに `AppBootstrapper` を置いて、起動処理と直接 Play の処理をまとめる方法もあります。[AppBootstrapper のコード例](docs/ja/getting-started.md#editor-でゲームシーンから直接-play-する)

## 読み込み・保存に失敗したときのダイアログ

セーブを読み込めなかったときや、空き容量が足りず保存できなかったときに、Saven の標準ダイアログでプレイヤーに知らせられます。

| 起動時に自動復旧できなかったとき | プレイ中に空き容量が足りないとき |
| --- | --- |
| <img src="docs/images/dialog-recovery.webp" alt="もう一度読み込むか、はじめから遊ぶかを選ぶ画面" width="420"> | <img src="docs/images/dialog-storage-full.webp" alt="端末の空き容量を確保して保存を再試行する画面" width="420"> |
| プレイヤーが「もう一度読み込む」「はじめから遊ぶ」を選べます。最初から遊ぶ場合も元のファイルは退避します。 | 進行をメモリに保持し、既定ではゲーム内時間を止めます。プレイヤーがアプリを終了せずに写真などを削除して戻ると、自動で保存を再試行します。 |

**Create Settings** で新規作成すると、標準ダイアログに **UI Toolkit Prefab** が設定されます。**Window → Saven → Settings → Dialogs → Dialog Presenter** で **Canvas Prefab** にも切り替えられます。

[32 言語の標準メッセージ](docs/ja/dialogs.md#文言と対応言語) · [右から左に書く言語の設定](docs/ja/dialogs.md#rtl右から左へ書く言語の表示) · [ゲーム独自の画面を使う](docs/ja/dialogs.md#ゲーム独自の画面を出す)

## 自動保存

**Window → Saven → Settings → Auto Save** で、登録したモデルをまとめて保存するタイミングを選びます。

| 設定 | 初期値 | 動作 |
| --- | --- | --- |
| Save Interval | Off | プレイ中、30 秒・1 分・2 分のいずれかの間隔で保存 |
| Save On Pause | オン | アプリがバックグラウンドに移るときに保存 |

プレイ時間など、ゲーム側で数えている値を保存直前にモデルへ反映するには [`BeforeSaveAll`](docs/ja/auto-save.md#保存の前に準備する) を使います。アプリが強制終了されると、**Save On Pause** の保存は呼ばれないことがあります。重要な進行は、その場で `Save<T>()` を呼んで保存してください。

## 設定と Release モード

**Window → Saven → Settings** で保存先・保存形式・暗号化・自動保存を設定できます。既定の保存先は `Application.persistentDataPath/Saven/` です。

公開後に保存先や形式を変えると、既存のセーブが読めなくなることがあります。公開前に **Settings Mode** を **Release** に切り替えると、保存先・保存形式・暗号化などの設定をロックできます。

<details>
<summary>Development と Release の設定画面を比較する</summary>

| Development | Release |
| --- | --- |
| <img src="docs/images/settings-window.webp" alt="Development の設定画面" width="320"> | <img src="docs/images/release-mode.webp" alt="Release で保存先や保存形式がロックされた設定画面" width="320"> |

</details>

[設定と初期値の一覧](docs/ja/settings.md) · [Release モードで固定される項目](docs/ja/settings.md#release-モード) · [端末の鍵による暗号化](docs/ja/encryption.md)

## 保存形式と実機性能

追加パッケージなしで始めるなら **JsonUtility**、`Dictionary` を JSON で保存するなら **Newtonsoft.Json** が使えます。データが大きい場合は **MemoryPack** や **MessagePack v3** も選べます。

Pixel 3a で所持品 10,000 件を扱ったときの中央値です。JSON は整形なし、自動保存は保存後の検証を有効にして計測しました。

| 保存形式 | サイズ | 読み込み時の変換時間 | 自動保存でゲームが止まる時間 |
| --- | ---: | ---: | ---: |
| JsonUtility | 680 KB | 58 ms | 56 ms |
| Newtonsoft.Json | 680 KB | 147 ms | 90 ms |
| MemoryPack | 330 KB | 18 ms | 10 ms |
| MessagePack v3 | 200 KB | 31 ms | 15 ms |

自動保存の列は、自動保存を呼び出してからゲームの処理に戻るまでの時間です。バックグラウンドでの書き込みや検証が完了するまでの時間は含みません。

[形式ごとの対応型と導入方法](docs/ja/serializers.md) · [読み込みの計測条件と全結果](docs/ja/deserialization-performance.md) · [自動保存の計測条件と全結果](docs/ja/autosave-performance.md)

## 既存プロジェクトへの導入

### 旧セーブの引き継ぎとスキーマ移行

| やりたいこと | 使う機能 |
| --- | --- |
| PlayerPrefs や独自形式から Saven に移す | [Importer](docs/ja/importer.md) を登録すると、Saven のセーブがないときだけ旧データを取り込みます。 |
| アップデートで保存項目を変更する | [スキーマ移行](docs/ja/schema-migration.md) で、旧モデルの `Gold` を新モデルの `Coins` に引き継ぐなどの変換を登録できます。 |

### DI 連携

VContainer の `Configure()` や Reflex の `InstallBindings()` で、読み込み済みのセーブを登録できます。コンテナを組み立てる前に初期化を終えるため、[起動シーンで初期化](docs/ja/di.md#初期化の流れ)してから、次のシーンのコンテナに登録します。

```csharp
var saves = SavenManager.GetInitializedService();
builder.RegisterSaveState<PlayerProgress>(saves);
```

注入された `SaveState<PlayerProgress>` の `Model` から進行を取得できます。復旧ダイアログで読み込み直したときや、クラウドから復元したときはモデルが差し替わり、`Reloaded` で通知されます。

[VContainer の実装例](docs/ja/di.md#vcontainer) · [Reflex の実装例](docs/ja/di.md#reflex) · [Edit Mode テスト](docs/ja/di.md#edit-mode-テスト)

### クラウドセーブとの連携

スマホとタブレットのように複数の端末で遊ぶ場合に使います。お使いの SDK で取得したセーブを `GetCloudSyncStatus<T>()` に渡すと、前回の同期から端末側とクラウド側のどちらが進んだかを判定できます。たとえば、タブレットで進めてクラウドに送った後に、同期していないスマホでも進めていた場合は `Conflict` を返します。どちらを採用するかはゲーム側で選べます。

端末の暗号化を有効にしていても、**Saven がクラウド用に作るデータは暗号化されません**。送受信と、必要な場合の暗号化はアプリ側で実装します。

[比較・送信・復元のコード例](docs/ja/cloud-save.md) · [クラウド転送の暗号化](docs/ja/cloud-save.md#暗号化)

## 目的別ガイド

### 保存とデバッグ

| やりたいこと | 読むページ |
| --- | --- |
| 進行と設定を分けて保存する | [複数のモデルを登録する](docs/ja/getting-started.md) · [一括保存と完了通知](docs/ja/getting-started.md#まとめて保存する) |
| ロード画面で初期化を待つ | [同期と非同期の選択](docs/ja/getting-started.md#どちらを使うか) · [別のスクリプトで待つ](docs/ja/getting-started.md#初期化の完了を待つ) |
| 復旧ダイアログを使いたい | [シーンが 1 つの場合](#シーンが-1-つのゲームで復旧ダイアログを使いたい場合) · [起動シーンを用意する場合](#起動シーンで初期化と復旧を済ませる) · [Editor での動作確認](#editor-でゲームシーンから直接-play-したい) |
| 一定時間ごとやアプリ休止時に保存する | [自動保存の設定と保存前イベント](docs/ja/auto-save.md) |
| 保存回数や日時を表示する、最初からやり直す | [保存回数と UTC 時刻](docs/ja/getting-started.md#保存回数と-utc-の保存時刻を取得する) · [リセット](docs/ja/getting-started.md#読み込み結果を確認するリセットする) |
| Editor で値を調べる、テスト用の状態を残す | [Play 中のプレビュー](docs/ja/save-file-viewer.md#play-中のプレビュー) · [スナップショット](docs/ja/save-file-viewer.md#スナップショット) |

### 保存できないとき・値が戻らないとき

| 症状や疑問 | 確認するところ |
| --- | --- |
| 一部の値だけ戻らない | 既定の JsonUtility ではプロパティと `Dictionary` は保存されません。[保存できる値の一覧](docs/ja/serializers.md#保存できる値) |
| 初期値で起動し、保存もできない | 復旧待ちのモデルは上書きが止まります。[読み込みエラーの確認](docs/ja/getting-started.md#セーブが壊れていたとき) |
| 容量不足や読み込み失敗をプレイヤーに知らせたい | [標準ダイアログの設定](docs/ja/dialogs.md) · [32 言語の文言](docs/ja/dialogs.md#文言と対応言語) · [ゲーム独自の画面](docs/ja/dialogs.md#ゲーム独自の画面を出す) |
| 保存中にアプリが落ちたらどうなる？ | [読み込みと保存の図解](docs/ja/save-recovery.md) · [検証とバックアップの仕組み](docs/ja/data-safety.md) |

### 導入・移行・リリースの詳細

| やりたいこと | 読むページ |
| --- | --- |
| 保存形式を選ぶ | [JsonUtility・Newtonsoft.Json・MemoryPack・MessagePack v3 の比較](docs/ja/serializers.md) · [独自形式](docs/ja/serializers.md#独自のシリアライザ) |
| 実機での負荷を比べる | [自動保存時のフレーム時間](docs/ja/autosave-performance.md) · [読み込み時間](docs/ja/deserialization-performance.md) |
| PlayerPrefs や独自形式から引き継ぐ | [初回だけ旧セーブを取り込む](docs/ja/importer.md) |
| アップデートで Saven の保存項目を変更する | [スキーマの移行](docs/ja/schema-migration.md) |
| 別の端末に進行を引き継ぐ | [クラウド SDK と連携して比較・送信・復元する](docs/ja/cloud-save.md) |
| 端末のファイルを暗号化する | [iOS・Android の端末鍵と AES-256-GCM](docs/ja/encryption.md) · [独自の暗号化](docs/ja/encryption.md#独自の暗号化) |
| DI でセーブを受け取る | [VContainer](docs/ja/di.md#vcontainer) · [Reflex](docs/ja/di.md#reflex) |
| ファイルの読み書きと復旧を自分で管理する | [低レベル API](docs/ja/advanced-api.md) |
| 公開前に保存先や形式を固定する | [設定一覧](docs/ja/settings.md) · [Release モード](docs/ja/settings.md#release-モード) |

## サンプル

Package Manager の **Saven → Samples** からインポートできます。

- [Save Test](Packages/com.ishix.saven/Samples~/SaveTest/README.md) で保存・再起動・バックアップ復旧を試す
- [ViewerPreview](Packages/com.ishix.saven/Samples~/ViewerPreview/README.md) で Play 中の値を追う
- [Dialog Test](Packages/com.ishix.saven/Samples~/DialogTest/README.md) で復旧や容量不足の画面を確認する（[画面付きの操作手順](docs/ja/dialogs.md#表示を確認する)）
- [VContainer Test](Packages/com.ishix.saven/Samples~/VContainerTest/README.md) / [Reflex Test](Packages/com.ishix.saven/Samples~/ReflexTest/README.md) で DI 連携を試す

## 今後の予定

以下の対応を検討しています。時期は未定です。

- [PC（Windows / macOS）への対応（Issue #13）](https://github.com/IShix-g/Saven/issues/13)
- [MessagePack v4 への対応（Issue #4）](https://github.com/IShix-g/Saven/issues/4) — v3 のサポートも継続
- [Saven Cloud（Issue #12）](https://github.com/IShix-g/Saven/issues/12) — Play Games Services と iCloud でセーブデータを送受信できる別パッケージ

## ライセンス

Saven は [MIT ライセンス](LICENSE.md) です。
