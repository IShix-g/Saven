---
title: "クラウドセーブと連携する"
---

Saven は端末とクラウドのセーブを比較し、送信用のデータを作成したり、受信したデータを復元したりできます。

端末内の復旧にクラウドを組み合わせると何を守れるかは、[セーブデータの保護レベルと復旧方法](../save-protection/)を参照してください。わからない用語は [用語](../guides/#用語) を参照してください。

:::caution
Saven 自体には、クラウドとのデータ送受信機能はありません。ダウンロード、アップロード、通信失敗時の再試行は、ご利用のクラウド SDK などを使って実装してください。
:::

[同期状態の一覧](#同期状態の見方) · [送信のタイミング](#アップロード) · [リセット後の扱い](#同期点とリセット) · [旧形式からの移行](#旧形式のクラウドデータから引っ越す)

**初回の同期は、初期値を保存する前に行います。** 新しい端末で先に初期値を保存すると、端末とクラウドの両方にデータがあり、同期点がないため `Conflict` になることがあります。

## 同期状態の確認と復元

[起動時の登録と初期化](../getting-started/) を済ませてから、Unity のメインスレッドで次の処理を行います。[クイックスタート](../#クイックスタート) で試す場合は、初期化後のレベル変更と保存を次の処理に置き換えてください。

次の例は `await` を使うので、クイックスタートの `void Awake()` を `async void Awake()` に変えてください。読み込めなかったセーブをクラウドから復元したい場合は、初期化も `SavenManager.Initialize();` から `await SavenManager.InitializeAsync();` に変更します（[読み込みに失敗したセーブを復元する](#読み込みに失敗したセーブを復元する)）。

`cloud` は、ご利用のクラウド SDK を呼び出すために用意するオブジェクトです。`DownloadAsync()` は `Task<byte[]>`、`UploadAsync(byte[] data)` は `Task` を返し、通信が失敗した場合は例外を投げる想定です。

1. クラウドから取得したデータを `GetCloudSyncStatus<T>` に渡します。**データがないと確認できた場合だけ** `null` を渡します。通信エラーなら同期を中断します。
2. クラウド側だけが進んでいれば復元し、端末側だけが進んでいれば最後に保存した内容を送ります。
3. **クラウド SDK でアップロードの成功を確認した後にだけ**、送信に使った配列を `MarkCloudSynced<T>` に渡して、端末に同期点を記録します。

**転送用のデータは平文です。** 端末の **Encrypt Local Saves** を有効にしていても同じです。[転送時の暗号化](#暗号化)

```csharp
var cloudBinary = await cloud.DownloadAsync(); // ご利用のクラウド SDK でセーブデータを取得
var status = SavenManager.GetCloudSyncStatus<PlayerProgress>(cloudBinary);

if (status is SavenCloudSyncStatus.CloudOnly or SavenCloudSyncStatus.CloudAhead)
{
    await SavenManager.RestoreFromCloudBinaryAsync<PlayerProgress>(cloudBinary);
}
else if ((status is SavenCloudSyncStatus.LocalOnly or SavenCloudSyncStatus.LocalAhead)
         && SavenManager.TryGetCloudSaveBinary<PlayerProgress>(out var binary))
{
    await cloud.UploadAsync(binary); // ご利用のクラウド SDK でセーブデータを送信
    // クラウド SDK でアップロードの成功を確認できたら、同期済みとしてマーク
    if (!SavenManager.MarkCloudSynced<PlayerProgress>(binary))
        Debug.LogWarning("同期を記録できませんでした");
}
```

この例で `RecoveryPending` が返った場合は、[読み込みに失敗したセーブの復元](#読み込みに失敗したセーブを復元する)を参照してください。`Conflict` が返った場合は、[競合を解決する](#競合を解決する) を参照してください。`Reset` が返った場合は、[リセット後の扱い](#同期点とリセット) を参照してください。旧形式も扱う場合は、状態を判定する前に [形式を確認](#旧形式のクラウドデータから引っ越す) します。

## 読み込みに失敗したセーブを復元する

クラウドからの復元を先に試す場合は **`InitializeAsync()`** を使います。同期の `Initialize()` は自動で初期データからやり直します。

初期化を終えた後、標準の復旧ダイアログを呼ぶ前にクラウド復元を試せます。読み込みに失敗した型は、ローカルのヘッダーを読める場合でも `GetCloudSyncStatus<T>()` が `RecoveryPending` を返します。`TryGetCloudSaveBinary<T>()` は `false` と `null` を返し、`MarkCloudSynced<T>()` は `false` を返して同期点を維持します。ほかの型は通常どおり同期できます。

クラウドにセーブがあれば、復旧待ちの型でも `ReadCloudSave<T>()` で中身を確認でき、既存の復元 API で採用できます。バイナリからの復元に成功すると、保存回数と UTC の保存時刻を引き継いで対象の復旧待ちを解除します。復元に失敗した場合は保護が続きます。

```csharp
await SavenManager.InitializeAsync();

var cloudBinary = await cloud.DownloadAsync(); // データなしと確認した場合は null、通信失敗は例外
if (cloudBinary != null && SavenManager.GetCloudSyncStatus<PlayerProgress>(cloudBinary)
    == SavenCloudSyncStatus.RecoveryPending)
{
    await SavenManager.RestoreFromCloudBinaryAsync<PlayerProgress>(cloudBinary);
}

await SavenManager.RecoverPendingLoadsAsync(); // Dialog Presenter を設定しておく
```

複数の型を扱う場合は、ダイアログを呼ぶ前に対象ごとの復元を試します。`RecoverPendingLoadsAsync()` は未解決の型だけを表示します。通信エラーや復元エラーの場合は、ゲーム側で再試行するか、標準復旧に進むかを選びます。通信失敗とクラウドにデータがない場合を区別し、新規開始はプレイヤーの明示的な選択で行います。[標準ダイアログの設定](../dialogs/#使えるようにする)

## テスト用データで同期を確認する

1. クラウドにデータのないテスト用アカウントで、端末 A にだけ進行を保存します。同期時に `LocalOnly` となり、送信と同期点の記録が成功することを確認します。
2. 新しい端末 B で初期化し、ローカルに保存する前に同じアカウントで同期します。`CloudOnly` の復元後に `SavenManager.Get<PlayerProgress>().Level` を取得し、端末 A と同じ値になったか確認します。
3. どちらも追加の保存をせず、同じバイナリで再度判定します。`InSync` なら同期点が一致しています。

## 同期状態の見方

最後に端末とクラウドが一致したときのセーブを「同期点」と呼びます。`GetCloudSyncStatus<T>()` は、端末とクラウドそれぞれの**保存回数と保存時刻の組**が同期点と一致するかを調べます。

```mermaid
flowchart LR
    start["GetCloudSyncStatus()"] --> pending{"ローカルが<br/>復旧待ち？"}
    pending -->|はい| recovery["RecoveryPending<br/>クラウドからの<br/>復元を試す"]
    pending -->|いいえ| reset{"ResetAsync で<br/>消去した？"}
    reset -->|はい| resetState["Reset<br/>新しい進行を送るか<br/>クラウドから<br/>復元するかを決める"]
    reset -->|いいえ| exists{"セーブがあるのは？"}
    exists -->|どちらにもない| noData["NoData"]
    exists -->|クラウドだけ| cloudOnly["CloudOnly<br/>復元する"]
    exists -->|ローカルだけ| localOnly["LocalOnly<br/>アップロードする"]
    exists -->|両方| changed{"同期点から<br/>変わったのは？"}
    changed -->|どちらも変わっていない| inSync["InSync"]
    changed -->|ローカルだけ| localAhead["LocalAhead<br/>アップロードする"]
    changed -->|クラウドだけ| cloudAhead["CloudAhead<br/>復元する"]
    changed -->|両方、または同期点がない| conflict["Conflict<br/>採用するセーブを決める"]
```

中断された復元で一致を確認できない場合も `Conflict` になります（図では省略しています）。

| 状態 | 意味と処理 |
| --- | --- |
| `NoData` | 両方にセーブがありません。 |
| `InSync` | 両方が同期点と一致しています。 |
| `LocalAhead` / `LocalOnly` | ローカルだけが同期点から変わったか、クラウドにデータがありません。アップロードします。 |
| `CloudAhead` / `CloudOnly` | クラウドだけが同期点から変わったか、ローカルにデータがありません。復元します。 |
| `Conflict` | 両方が同期点から変わった場合、両方にセーブがあり同期点がない場合、または中断された復元で一致を確認できない場合です。アプリ側で採用するセーブを決めてください。[競合を解決する](#競合を解決する) |
| `Reset` | ローカルを意図的に消去した状態です。新しい進行を送るか、明示的にクラウドから復元するかを決めてください。 |
| `RecoveryPending` | ローカルの読み込みに失敗し、復旧を待っています。同期の比較と送信を止め、利用できるクラウドセーブを確認して復元できます。 |

## 競合を解決する

同じセーブから始めても、レベル5のまま自動保存を繰り返した端末の方が、レベル6で一度だけ保存した端末より保存回数が多く、保存時刻も新しいことがあります。進行を優先するなら、レベルなどを直接比べます。

### 比較する値を選ぶ

`ReadCloudSave<T>` は、バイナリを検証して、スキーマ移行を適用した `Model`、保存回数 `SaveCount`、UTC の保存時刻 `SavedUtc` を返します。読み取り中は端末のモデル、セーブファイル、同期点を変更しません。

| 残したいセーブ | 比較方法と注意点 |
| --- | --- |
| ゲームがより進んでいる方 | `Model` のレベルやクリア済みのステージ数など、進行に応じて増える値を比べます。 |
| 保存回数が多い方 | `local.SaveCount > downloaded.SaveCount` なら端末の方が多いと分かります。たとえば、ステージを初めてクリアしたときだけ 1 回保存するゲームなら、回数を進行の目安にできます。 |
| 最後に保存した方 | `local.SavedUtc > downloaded.SavedUtc` なら端末の記録時刻が新しいと分かります。保存時刻は各端末の時計を使うため、時計がずれていると実際の保存順と前後します。 |

### レベルが高い方を採用する例

次の分岐を[同期状態の確認と復元](#同期状態の確認と復元)の例に追加します。`local` は端末で最後に保存したデータ、`downloaded` はクラウドから取得したデータです。両方の `Model.Level` を比べ、同じレベルならどちらも上書きしません。

```csharp
if (status == SavenCloudSyncStatus.Conflict && cloudBinary != null
    && SavenManager.TryGetCloudSaveBinary<PlayerProgress>(out var localBinary))
{
    var local = SavenManager.ReadCloudSave<PlayerProgress>(localBinary);
    var downloaded = SavenManager.ReadCloudSave<PlayerProgress>(cloudBinary);

    if (local.Model.Level > downloaded.Model.Level)
    {
        // 端末の方が進んでいるので、クラウドを更新
        await cloud.UploadAsync(localBinary);
        // アップロードに成功したら、同期済みとしてマーク
        if (!SavenManager.MarkCloudSynced<PlayerProgress>(localBinary))
            Debug.LogWarning("同期を記録できませんでした");
    }
    else if (downloaded.Model.Level > local.Model.Level)
    {
        // クラウドの方が進んでいるので、端末に復元
        await SavenManager.RestoreFromCloudAsync(downloaded);
    }
}
```

`RestoreFromCloudAsync` に読み取り結果を渡すと、比較用の `Model` を編集していても、読み取り時のバイナリから復元します。

保存回数や保存時刻で選ぶ場合は、上の `if` と `else if` の比較式で、左右の `Model.Level` を `SaveCount` または `SavedUtc` に置き換えます。値が同じ場合や、自動で判断しにくい場合は、両方の進行度と保存時刻をプレイヤーに表示します。端末を選んだらアップロードし、クラウドを選んだら端末に復元します。

## 独自の基準でセーブデータを選ぶ

端末とクラウドの両方にセーブがあるとき、常にレベルで選ぶこともできます。[同期状態の確認と復元](#同期状態の確認と復元)の例では、自動で復元・送信する対象を `CloudOnly` と `LocalOnly` に絞ります。次に、上の例の `status == SavenCloudSyncStatus.Conflict` を次の条件に置き換えます。

```csharp
(status is SavenCloudSyncStatus.InSync or SavenCloudSyncStatus.LocalAhead
    or SavenCloudSyncStatus.CloudAhead or SavenCloudSyncStatus.Conflict)
```

## 復元後のモデルとファイル

- 転送形式は、ローカルの暗号化や Editor の JSON 保存に関係なく共通です。ペイロードは Saven Settings の通常の **Serializer** を使います。Editor で別のシリアライザを指定している場合は、モデルが両方の形式に対応している必要があります。送信側と受信側では同じ通常のシリアライザとモデル型を使ってください。
- 状態の判定と復元では、別の型・形式、未対応のスキーマ、壊れたデータを例外として報告します。復元では、登録済みのスキーマ移行を適用します。[スキーマの移行](../schema-migration/)
- 書き込みに成功すると、バイナリの回数と UTC の保存時刻を引き継ぎ、同期点として記録します。`SaveState<T>.Model` が差し替わり、`LoadStatus` が `RestoredFromCloud` になって `Reloaded` が呼ばれます。
- 書き込みに失敗して保存が保留中なら、保存を再試行してから復元してください。読み込みの復旧待ちなら、元ファイルを `CorruptSaves/` へ退避して反映します。復旧処理の実行中は、完了を待ってから復元してください。

## アップロード

`TryGetCloudSaveBinary<T>` は、型ごとに最後に保存に成功したバイナリを返します。保存がまだない場合や対象の型が復旧待ちの場合は、`false` と `null` が返ります。直前の保存を送る場合は、成功した `SaveCompleted` の通知内か、`SaveAsync<T>` の完了後にバイナリを取得してください。

クラウド SDK がアップロード成功を確認したら、取得した元の配列を変更せず `MarkCloudSynced<T>` に渡します。送信中にローカルが保存されても、同期点には送った時点の識別子が記録されます。同じ型のアップロードは、送信と確認が順番どおりに完了するよう直列化してください。

## 同期点とリセット

たとえば、端末 A と端末 B が同じセーブから始めた場合、端末 A から見た状態は次のように変わります。

- A だけで進めて保存すると `LocalAhead` です。
- B だけで進めてアップロードすると `CloudAhead` です。
- A で保存し、B でも別に進めてアップロードすると `Conflict` です。

同期点は、保存回数と UTC の保存時刻の組で識別します。記録はローカルの保存先にある `.saven-cloud-sync/` に置かれます。Saven のバックアップ、[Save File Viewer](../save-file-viewer/)、スナップショットではセーブ本体を扱います。SDK での送受信、タイミング、再送、競合や Reset 時の判断はアプリで実装します。

`ResetAsync<T>` の印は、アプリを開き直した後も残ります。Reset を経た型をアップロードするときは、アプリを再起動しないうちに取得した配列を送信し、同じ配列で確認してください。アプリの再起動をまたいだ場合は、バイナリを取得し直して送信してください。Reset 前のアップロード完了や、元の配列を確認できない場合は `MarkCloudSynced<T>` が `false` を返します。`Reset` から通常の同期判定に戻るのは、新しいアップロードを確認したときか、明示的なバイナリ復元が成功したときです。

### 同期の Initialize() が初期データからやり直したとき

同期の `Initialize()` で自動的に初期データからやり直すと、以前の同期点は無効になります。たとえば、クラウドにレベル 100 のデータが残り、端末がレベル 1 に戻った場合、判定は **`Conflict`** です。[最初の例](#同期状態の確認と復元) では自動送信しないので、[どちらのデータを使うか選びます](#競合を解決する)。再起動しても、復元またはアップロードの確認が済むまでこの判定は続きます。

やり直す前に送信したデータの完了通知が後から届いても、`MarkCloudSynced<T>()` は `false` を返します。端末のデータを採用するときは、やり直した後に `TryGetCloudSaveBinary<T>()` で取得し直した配列を送信し、アプリを終了する前に同じ配列を `MarkCloudSynced<T>()` に渡して同期を記録してください。

### 同期記録が壊れているとき

同期記録が対応版の書式で、内容が壊れている場合は、明示的な `ResetAsync<T>` でローカルを消去して同期記録を作り直せます。書式や版を確認できない記録、未対応版、読み書きできない記録がある場合は、ローカルを消去する前にエラーになります。

## 旧形式のクラウドデータから引っ越す

`TryGetCloudSaveMetadata` は Saven のクラウドバイナリの識別子がないデータを受け取ると、例外を出さず `false` を返します。Saven の識別子がある破損データや未対応の版は例外になります。

旧形式には保存回数と保存時刻がないため、旧データを採用するかどうかを判断してください。採用する場合は、元のシリアライザなどを使ってモデルへ変換し、`RestoreFromCloudAsync<T>(T model)` へ渡します。たとえば、以前の仕組みでモデルを JSON として送っていた場合は次のように読み出せます。

次の分岐は `DownloadAsync()` の直後、`GetCloudSyncStatus<T>()` の前に挿入します。この確認を挟まずに旧データを `GetCloudSyncStatus<T>()` や `ReadCloudSave<T>()` に渡すと、`InvalidDataException` になります。`useLegacySave` はアプリが旧データの形式と内容を確認して採用を決めたときに `true` にします。識別子がないだけでは、旧形式の JSON かどうかは判断できません。

```csharp
if (cloudBinary != null && !SavenManager.TryGetCloudSaveMetadata(cloudBinary, out _, out _))
{
    if (!useLegacySave) // 旧データを採用しない場合
        return;
    // 旧形式の JSON をモデルに変換
    var model = JsonUtility.FromJson<PlayerProgress>(System.Text.Encoding.UTF8.GetString(cloudBinary));
    await SavenManager.RestoreFromCloudAsync(model);
    if (SavenManager.TryGetCloudSaveBinary<PlayerProgress>(out var converted))
    {
        await cloud.UploadAsync(converted); // ご利用のクラウド SDK でセーブデータを送信
        // クラウド SDK でアップロードの成功を確認できたら、同期済みとしてマーク
        if (!SavenManager.MarkCloudSynced<PlayerProgress>(converted))
            Debug.LogWarning("同期を記録できませんでした");
    }
    return;
}
```

取り込みは新しい保存として扱われ、ローカルの保存回数が進みます。変換後のバイナリをクラウドへ送り、成功時に同期点を記録すれば、以後は通常の同期状態の判定と復元を利用できます。

## 暗号化

Saven がクラウド用に返すバイナリは暗号化していません。端末の鍵で暗号化したローカルファイルは、別の端末では読み込めない場合があります。

クラウド上のデータも暗号化したい場合は、アプリで送信前に暗号化し、受信後に認証・復号してから Saven に渡してください。Saven の呼び出し方は変わりません。鍵は同じアカウントの各端末で取得できるようにし、ローカルセーブ用とは別に管理します。[プロテクターの実装例](../encryption/#aes-cbc-と-hmac-sha256-の実装例)
