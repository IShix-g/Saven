# 旧セーブからの引っ越しとクラウド連携

Importer を使うと、Saven のセーブがないときに、PlayerPrefs や独自形式の旧セーブからデータを取り込めます。クラウドのバイナリは、初期化後に `RestoreFromCloudBinaryAsync<T>` で復元できます。

## 旧セーブから引っ越す

### Importer の種類

`Initialize()` なら同期 Importer、`InitializeAsync()` なら非同期 Importer を使ってください。

| 初期化 | Importer | 実装するメソッド |
| --- | --- | --- |
| `Initialize()` | 同期 `ISavenImporter<T>` | `T TryImport()` |
| `InitializeAsync()` | 非同期 `ISavenAsyncImporter<T>` | `Task<T> TryImportAsync()` |

PlayerPrefs やローカルファイルのようにその場で読める旧セーブなら、同期 Importer で足ります。通信などで待つ必要があるときだけ非同期 Importer を使います。

非同期 Importer を登録したまま `Initialize()` を呼ぶと、`InvalidOperationException` になります。同期 Importer は `InitializeAsync()` でも動きます。

### 1. Importer を実装する

旧セーブを読み込み、現在の保存モデルに変換して返します。旧セーブがなければ `null` を返します。読み込みや変換に失敗したときは `null` ではなく例外を投げてください（再試行できるようになります）。

```csharp
using Saven;
using UnityEngine;

public sealed class ImportLegacy : ISavenImporter<PlayerProgress>
{
    public PlayerProgress TryImport()
    {
        if (!PlayerPrefs.HasKey("level"))
            return null; // 旧セーブなし → 新規作成へ

        return new PlayerProgress { level = PlayerPrefs.GetInt("level") };
    }
}
```

非同期 Importer は、`ISavenAsyncImporter<T>` の `Task<T> TryImportAsync()` を同じ考え方で実装します。

### 2. 登録する

同期・非同期のどちらも `WithImporter` で登録します。

```csharp
var configuration = new SavenConfiguration();
configuration.Register<PlayerProgress>("progress.dat")
    .WithImporter(new ImportLegacy());
SavenManager.Initialize(configuration); // 非同期 Importer なら await SavenManager.InitializeAsync(configuration);
```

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

Saven はクラウドセーブの利用を推奨します。ローカルのセーブは、機種変更、アンインストール、端末の故障で失われることがあります。**Encrypt Saves** で暗号化したファイルは端末の鍵に結び付きます。

Saven は型ごとに、ローカルとクラウドが最後に一致したときのセーブを **同期点** として記録します。ローカルとクラウドをそれぞれ同期点と比べることで、どちらが新しく変わったかを判定します（Git のマージで使う「共通の祖先」と同じ考え方です）。

例：端末 A でアップロードすると、そのセーブが同期点になります。その後、端末 A だけで遊ぶとローカルが同期点から変わるので `LocalAhead`（アップロード）です。別の端末 B で遊んでアップロードすると、端末 A から見てクラウドが同期点から変わるので `CloudAhead`（復元）です。両方で遊ぶと `Conflict` になります。

同期点は、保存回数と UTC の保存時刻の組で識別します。記録はローカルの保存先にある `.saven-cloud-sync/` に置かれます。Saven のバックアップ、Save File Viewer、スナップショットではセーブ本体を扱います。SDK での送受信、タイミング、再送、競合や Reset 時の判断はアプリで実装します。

### 同期状態の確認と復元

初期化後に、SDK から受け取ったデータを `GetCloudSyncStatus<T>` に渡します。クラウドにデータがないと確認できたときは `null` を渡します。通信に失敗した場合は、取得エラーとしてアプリで扱ってください。Saven のセーブ API は Unity のメインスレッドで呼んでください。

ローカルとクラウドのどちらのセーブを採用するかは、進行度やプレイ時間などゲームごとの基準に沿ってアプリが決めます。次の表とコードは、同期状態に応じたアプリ側の処理例です。

| 状態 | 意味と処理 |
| --- | --- |
| `NoData` | 両方にセーブがありません。 |
| `InSync` | 両方が同期点と一致しています。 |
| `LocalAhead` / `LocalOnly` | ローカルだけが同期点から変わったか、クラウドにデータがありません。アップロードします。 |
| `CloudAhead` / `CloudOnly` | クラウドだけが同期点から変わったか、ローカルにデータがありません。復元します。 |
| `Conflict` | 両方が同期点から変わった場合、両方にセーブがあり同期点がない場合、または中断された復元で一致を確認できない場合です。アプリが採用するセーブを決めます。 |
| `Reset` | ローカルを意図的に消しました。新しい進行を送るか、明示的にクラウドから復元するかをアプリで決めます。 |

```csharp
SavenManager.Initialize(); // 先にローカルのセーブを読み込む

var downloaded = await cloud.DownloadAsync(); // お使いの SDK を呼ぶアプリ側の処理
var status = SavenManager.GetCloudSyncStatus<PlayerProgress>(downloaded);
if (status is SavenCloudSyncStatus.CloudOnly or SavenCloudSyncStatus.CloudAhead)
    await SavenManager.RestoreFromCloudBinaryAsync<PlayerProgress>(downloaded);
```

- 転送形式は、ローカルの暗号化や Editor の JSON 保存に関係なく共通です。ペイロードは Saven Settings の通常の **Serializer** を使います。Editor で別のシリアライザを指定している場合は、モデルが両方の形式に対応している必要があります。送信側と受信側では同じ通常のシリアライザとモデル型を使ってください。
- 状態の判定と復元では、別の型・形式、未対応のスキーマ、壊れたデータを例外として報告します。復元では、登録済みのスキーマ移行を適用します。[スキーマの移行](schema-migration.md)
- 書き込みに成功すると、バイナリの回数と UTC の保存時刻を引き継ぎ、同期点として記録します。`SaveState<T>.Model` が差し替わり、`LoadStatus` が `RestoredFromCloud` になって `Reloaded` が呼ばれます。
- 書き込みに失敗して保存が保留中なら、保存を再試行してから復元してください。読み込みの復旧待ちなら、元ファイルを `CorruptSaves/` へ退避して反映します。復旧処理の実行中は、完了を待ってから復元してください。

### アップロード

`TryGetCloudSaveBinary<T>` は、型ごとに最後に保存に成功したバイナリを返します。保存がまだなければ `false` が返ります。直前の保存を送る場合は、成功した `SaveCompleted` の通知内か、`SaveAsync<T>` の完了後にバイナリを取得してください。

```csharp
if ((status is SavenCloudSyncStatus.LocalOnly or SavenCloudSyncStatus.LocalAhead)
    && SavenManager.TryGetCloudSaveBinary<PlayerProgress>(out var binary))
{
    await cloud.UploadAsync(binary); // アップロードが失敗した場合は例外になるアプリ側の処理
    SavenManager.MarkCloudSynced<PlayerProgress>(binary);
}
```

クラウド SDK がアップロード成功を確認したら、取得した元の配列を変更せず `MarkCloudSynced<T>` に渡します。送信中にローカルが保存されても、同期点には送った時点の識別子が記録されます。同じ型のアップロードは、送信と確認が順番どおりに完了するようアプリ側で直列化してください。

`ResetAsync<T>` の印は、アプリを開き直した後も残ります。Reset を経た型のアップロードは、同じサービス実行内で取得した元の配列を使って送信し、確認してください。アプリの再起動をまたいだ場合は、バイナリを取得し直して送信してください。Reset 前のアップロード完了や、元の配列を確認できない場合は `MarkCloudSynced<T>` が `false` を返します。`Reset` から通常の同期判定に戻るのは、新しいアップロードを確認したときか、明示的なバイナリ復元が成功したときです。

同期記録が対応版の書式で、内容が壊れている場合は、明示的な `ResetAsync<T>` でローカルを消去して同期記録を作り直せます。書式や版を確認できない記録、未対応版、読み書きできない記録がある場合は、ローカルを消去する前にエラーになります。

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
    {
        await cloud.UploadAsync(converted);
        SavenManager.MarkCloudSynced<PlayerProgress>(converted);
    }
}
```

取り込みは新しい保存として扱われ、ローカルの保存回数が進みます。変換後のバイナリをクラウドへ送り、成功時に同期点を記録すれば、以後は通常の同期状態の判定と復元を利用できます。

### 暗号化

Saven の取得 API が返す転送バイナリは平文です。アプリが送信前に暗号化し、受信後に認証・復号します。暗号化用と認証用の鍵は、同じアカウントで利用する各端末で取得できるようにし、ローカルセーブ用の鍵とは別に管理します。次の例はローカルセーブと同じ `CbcHmacSaveProtector` をクラウド SDK の呼び出し前後に使います。[プロテクターの実装例](encryption.md#aes-cbc-と-hmac-sha256-の実装例)

```csharp
var keys = cloudKeys.LoadForCurrentAccount(); // アプリの鍵管理で実装
var transfer = new CbcHmacSaveProtector(0x10001u, keys.EncryptionKey, keys.AuthenticationKey);

// ダウンロード時。認証・復号に失敗した場合は例外が発生します。
var packet = await cloud.DownloadAsync();
var downloaded = packet == null ? null : transfer.Decrypt(packet);
var status = SavenManager.GetCloudSyncStatus<PlayerProgress>(downloaded);
if (status is SavenCloudSyncStatus.CloudOnly or SavenCloudSyncStatus.CloudAhead)
    await SavenManager.RestoreFromCloudBinaryAsync<PlayerProgress>(downloaded);

// アップロード時。成功後に、暗号化する前の配列で確認します。
if ((status is SavenCloudSyncStatus.LocalOnly or SavenCloudSyncStatus.LocalAhead)
    && SavenManager.TryGetCloudSaveBinary<PlayerProgress>(out var binary))
{
    await cloud.UploadAsync(transfer.Encrypt(binary));
    SavenManager.MarkCloudSynced<PlayerProgress>(binary);
}
```

転送用のパケットにはプロテクターの `EncryptionId` が入らないため、複数の鍵や方式を併用する場合はアプリの転送形式で識別します。認証・復号に失敗した場合は SDK 側でエラーを扱い、取得したパケットをそのまま Saven に渡す処理へ進まないでください。
