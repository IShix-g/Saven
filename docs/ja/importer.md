# 旧セーブからの引っ越しとクラウド連携

Importer を使うと、Saven のセーブがないときに、PlayerPrefs や独自形式の旧セーブからデータを取り込めます。クラウドのバイナリは、初期化後に `RestoreFromCloudBinaryAsync<T>` で復元できます。

## 旧セーブから引っ越す

### Importer の種類

| Importer | `Initialize()` | `InitializeAsync()` |
| --- | --- | --- |
| 同期 `ISavenSyncImporter<T>` | 初期化中に実行 | 初期化中に実行 |
| 非同期 `ISavenImporter<T>` | 読み込み前に `InvalidOperationException` | 初期化中に実行 |

PlayerPrefs やローカルファイルのように、その場で読めるなら同期版を使ってください。通信など待ちが必要な場合だけ非同期版を使います。

### 1. Importer を実装する

旧セーブを読み込み、現在の保存モデルに変換して返します。旧セーブがなければ `null` を返します。読み込みや変換に失敗したときは `null` ではなく例外を投げてください（再試行できるようになります）。

```csharp
using Saven;
using UnityEngine;

public sealed class ImportLegacy : ISavenSyncImporter<PlayerProgress>
{
    public PlayerProgress TryImport()
    {
        if (!PlayerPrefs.HasKey("level"))
            return null; // 旧セーブなし → 新規作成へ

        return new PlayerProgress { level = PlayerPrefs.GetInt("level") };
    }
}
```

非同期版は `ISavenImporter<T>` の `Task<T> TryImportAsync()` を実装します。

### 2. 登録する

```csharp
var configuration = new SavenConfiguration();
configuration.Register<PlayerProgress>("progress.dat")
    .WithImporter(new ImportLegacy());
SavenManager.Initialize(configuration);
```

どちらの Importer も `WithImporter` で登録します。非同期版を登録した場合は `await SavenManager.InitializeAsync(configuration)` を使ってください。Saven のセーブがすでにあっても、同期の `Initialize()` は読み込み前に例外を投げます。同期で初期化する場合は `ISavenSyncImporter<T>` を登録してください。

### 動き

1. Saven はまず、本体・バックアップ・復旧できる一時ファイルを読み込みます。
2. どれもなかった場合だけ、Importer を呼びます。
3. モデルが返れば Saven 形式で保存し、`LoadStatus` が `Imported` になります。`null` なら通常の新規作成に進みます。

引っ越しに成功した後は、Saven のセーブがあるので Importer は呼ばれません。

### 失敗したとき

- 旧データの読み込み・変換・保存に失敗しても、初期化は初期データで完了します。`LoadStatus` は `RecoveryPending` になり、そのモデルの保存は止まります。
- ファイル名・処理段階・例外を Unity Console に記録します。
- Dialog Presenter を設定していれば、初期化の後に「もう一度読み込む」「はじめから遊ぶ」を表示します。「もう一度読み込む」では旧データの取得からやり直します。
- Game Managed の場合は `SavenManager.RecoverLoadAsync<T>()` で選択を渡します。[ゲーム独自の画面を出す](dialogs.md#ゲーム独自の画面を出す)

### 注意

- 旧ファイルは Saven の保存先とは別の場所に置き、Importer の中で変更・削除しないでください。
- Importer の中で `SavenManager.WhenInitializedAsync()` を待たないでください（初期化が終わらなくなります）。

## クラウドセーブと連携する

Saven はクラウドセーブの利用を推奨します。ローカルのセーブは、機種変更、アンインストール、端末の故障で失われることがあります。**Encrypt Saves** で暗号化したファイルは端末の鍵に結び付きます。Steam Cloud などでファイルを直接同期する場合は、別端末から利用できる鍵を独自の暗号化で指定できます。

Saven は送信用バイナリの取得・復元、保存回数と UTC の保存時刻の取得、新しさの判定を提供します。SDK での送受信、タイミング、再送、受信したセーブを採用するかの判断はアプリで実装します。

### アップロード

`TryGetCloudSaveBinary<T>` は、最後に保存に成功した型のバイナリを返します。保存がまだなければ `false` が返ります。直前の保存を送る場合は、成功した `SaveCompleted` の通知内か、`SaveAsync<T>` の完了後にバイナリを取得してください。通知内で取得した場合は、アプリ側の送信キューなどに渡せます。

```csharp
await SavenManager.SaveAsync<PlayerProgress>();
if (SavenManager.TryGetCloudSaveBinary<PlayerProgress>(out var binary))
    await cloud.UploadAsync(binary); // お使いの SDK を呼ぶアプリ側の処理
```

### 復元

初期化の後、プレイヤーがアカウントや進行を選んだタイミングなどで、SDK からバイナリを受け取ります。Saven のセーブ API は Unity のメインスレッドで呼んでください。

```csharp
var downloaded = await cloud.DownloadAsync(); // お使いの SDK を呼ぶアプリ側の処理
if (SavenManager.TryGetCloudSaveMetadata(downloaded, out var cloudCount, out var cloudUtc))
{
    (long Count, DateTime SavedUtc)? local = null;
    if (SavenManager.TryGetSaveMetadata<PlayerProgress>(out var localCount, out var localUtc))
        local = (localCount, localUtc);

    if (SavenManager.ShouldUseCloudSave(local, (cloudCount, cloudUtc)))
        await SavenManager.RestoreFromCloudBinaryAsync<PlayerProgress>(downloaded);
}
```

`ShouldUseCloudSave` はローカルにセーブがなければクラウドを採用します。両方あれば回数を比較し、回数が同じなら UTC の保存時刻を比較します。回数と時刻がともに同じならローカルを維持します。アプリ独自の基準でも採用を判断できます。比較も復元も、アプリから API を呼び出して実行します。

- 転送形式は、ローカルの暗号化や Editor の JSON 保存に関係なく共通です。ペイロードは Saven Settings の通常の **Serializer** を使います。Editor で別のシリアライザを指定している場合は、モデルが両方の形式に対応している必要があります。送信側と受信側では同じ通常のシリアライザとモデル型を使ってください。
- 復元は破損・形式・スキーマを検証し、登録済みの [スキーマ移行](schema-migration.md) を適用します。別の型・形式、新しすぎるスキーマ、壊れたデータは例外になり、ローカルのセーブとモデルは変わりません。
- 書き込みに成功すると、バイナリの回数と UTC の保存時刻を引き継ぎます。`SaveState<T>.Model` が差し替わり、`LoadStatus` が `RestoredFromCloud` になって `Reloaded` が呼ばれます。
- 書き込みに失敗して保存が保留中なら、保存を再試行してから復元してください。読み込みの復旧待ちなら、元ファイルを `CorruptSaves/` へ退避して反映します。復旧処理の実行中は、完了を待ってから復元してください。

### 旧形式のクラウドデータから引っ越す

`TryGetCloudSaveMetadata` は Saven のクラウドバイナリの識別子がないデータを受け取ると、例外を出さず `false` を返します。Saven の識別子がある破損データや未対応の版は例外になります。

旧形式には保存回数と保存時刻がないため、採用はアプリ側で判断します。採用する場合は、アプリ側で元のシリアライザなどを使ってモデルへ変換し、`RestoreFromCloudAsync<T>(T model)` へ渡します。例えば、以前の仕組みでモデルを JSON として送っていた場合は次のように読み出せます。

```csharp
if (downloaded != null && !SavenManager.TryGetCloudSaveMetadata(downloaded, out _, out _)
    && useLegacySave)
{
    var model = JsonUtility.FromJson<PlayerProgress>(System.Text.Encoding.UTF8.GetString(downloaded));
    await SavenManager.RestoreFromCloudAsync(model);
    if (SavenManager.TryGetCloudSaveBinary<PlayerProgress>(out var converted))
        await cloud.UploadAsync(converted);
}
```

取り込みは新しい保存として扱われ、ローカルの保存回数が進みます。変換後のバイナリをクラウドへ送り直せば、以後は通常の比較と復元を利用できます。

### 暗号化

Saven の取得 API が返す転送バイナリは平文です。アプリが送信前に暗号化し、受信後に認証・復号します。暗号化用と認証用の鍵は、同じアカウントで利用する各端末で取得できるようにし、ローカルセーブ用の鍵とは別に管理します。次の例はローカルセーブと同じ `CbcHmacSaveProtector` をクラウド SDK の呼び出し前後に使います。[プロテクターの実装例](encryption.md#aes-cbc-と-hmac-sha256-の実装例)

```csharp
var keys = cloudKeys.LoadForCurrentAccount(); // アプリの鍵管理で実装
var transfer = new CbcHmacSaveProtector(0x10001u, keys.EncryptionKey, keys.AuthenticationKey);

// アップロード時
await SavenManager.SaveAsync<PlayerProgress>();
if (SavenManager.TryGetCloudSaveBinary<PlayerProgress>(out var binary))
    await cloud.UploadAsync(transfer.Encrypt(binary));

// ダウンロード時。認証・復号に失敗した場合は例外が発生します。
var packet = await cloud.DownloadAsync();
var downloaded = transfer.Decrypt(packet);
if (SavenManager.TryGetCloudSaveMetadata(downloaded, out var count, out var utc))
{
    (long Count, DateTime SavedUtc)? local = null;
    if (SavenManager.TryGetSaveMetadata<PlayerProgress>(out var localCount, out var localUtc))
        local = (localCount, localUtc);
    if (SavenManager.ShouldUseCloudSave(local, (count, utc)))
        await SavenManager.RestoreFromCloudBinaryAsync<PlayerProgress>(downloaded);
}
```

転送用のパケットにはプロテクターの `EncryptionId` が入らないため、複数の鍵や方式を併用する場合はアプリの転送形式で識別します。認証・復号に失敗した場合は SDK 側でエラーを扱い、取得したパケットをそのまま Saven に渡す処理へ進まないでください。
