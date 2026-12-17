---
title: "PlayerPrefs や独自形式からの引っ越し"
---

Saven のセーブがないときだけ、Importer が旧データを読み込みます。ここでは [クイックスタート](../#クイックスタート) の `PlayerProgress` に PlayerPrefs の `level` を引き継ぎます。

すでに Saven で保存している項目を変更する場合は [スキーマの移行](../schema-migration/)、別端末のデータを取り込む場合は [クラウド連携](../cloud-save/) を参照してください。

## 旧セーブから引っ越す

クイックスタートで作った `progress.dat` が残っていると Importer は呼ばれません。試すときは、まだ使っていないファイル名を登録してください。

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

        return new PlayerProgress { Level = PlayerPrefs.GetInt("level") };
    }
}
```

非同期 Importer は、`ISavenAsyncImporter<T>` の `Task<T> TryImportAsync()` を同じ考え方で実装します。

### 2. 登録する

起動時の登録と初期化を次のコードに置き換えます。同期・非同期のどちらも `WithImporter` で登録します。

```csharp
var configuration = new SavenConfiguration();
configuration.Register<PlayerProgress>("import-example.dat")
    .WithImporter(new ImportLegacy());
SavenManager.Initialize(configuration); // 非同期 Importer なら await SavenManager.InitializeAsync(configuration);
```

### 3. テストデータで確認する

旧データがないテスト用プロジェクトでは、上の登録コードの前に次の処理を追加します。`level` がない場合だけ値を作ります。取り込みの確認後は準備用のコードを外します。

```csharp
if (!PlayerPrefs.HasKey("level"))
{
    PlayerPrefs.SetInt("level", 5);
    PlayerPrefs.Save();
}
```

初期化の後に `SavenManager.GetState<PlayerProgress>().LoadStatus` を確認します。取り込みに成功すると `Imported` になり、`SavenManager.Get<PlayerProgress>().Level` に旧データの値が入ります。準備例なら 5 です。クイックスタートの `Level++` を実行する前に確認してください。

## 同期と非同期の選び方

非同期の Importer を使う場合は、初期化も `await SavenManager.InitializeAsync(configuration)` に変更します。

| 初期化 | Importer | 実装するメソッド |
| --- | --- | --- |
| `Initialize()` または `InitializeAsync()` | 同期 `ISavenImporter<T>` | `T TryImport()` |
| `InitializeAsync()` | 非同期 `ISavenAsyncImporter<T>` | `Task<T> TryImportAsync()` |

PlayerPrefs やローカルファイルのようにその場で読める旧セーブなら、同期 Importer で足ります。通信などで待つ必要があるときだけ非同期 Importer を使います。

非同期 Importer を登録したまま `Initialize()` を呼ぶと、`InvalidOperationException` になります。同期 Importer は `InitializeAsync()` でも動きます。

### 非同期でファイルを読み込む例

旧データが UTF-8 の JSON で、`Level` フィールドを持っている場合の例です。`ImportLegacy` の代わりに `new ImportLegacyJson()` を `WithImporter` に渡し、`await SavenManager.InitializeAsync(configuration);` を使います。

```csharp
using System.IO;
using System.Threading.Tasks;
using Saven;
using UnityEngine;

public sealed class ImportLegacyJson : ISavenAsyncImporter<PlayerProgress>
{
    public async Task<PlayerProgress> TryImportAsync()
    {
        var path = Path.Combine(Application.persistentDataPath, "legacy.json");
        string json;
        try
        {
            json = await File.ReadAllTextAsync(path);
        }
        catch (FileNotFoundException)
        {
            return null;
        }

        return JsonUtility.FromJson<PlayerProgress>(json)
            ?? throw new InvalidDataException("旧セーブを変換できませんでした");
    }
}
```

旧形式に必須の項目や値の範囲がある場合は、返す前に検証してください。

## Importer が呼ばれる条件

```mermaid
flowchart LR
    load["本体・バックアップ・<br/>復旧できる<br/>一時ファイルを読む"] --> found{"どれかある？"}
    found -->|ある| normal["Saven のセーブを<br/>読み込む<br/>（Importer は呼ばない）"]
    found -->|どれもない| importer["Importer を呼ぶ"]
    importer -->|モデルを返した| imported["Saven 形式で保存<br/>LoadStatus: Imported"]
    importer -->|null を返した| create["通常の新規作成"]
    importer -->|同期初期化で失敗| defaults["旧データを残して初期データを保存"]
    importer -->|非同期初期化で失敗| pending["初期データを用意<br/>LoadStatus: RecoveryPending<br/>保存を停止"]
    pending -->|"RecoverPendingLoadsAsync() で<br/>「もう一度読み込む」"| load
```

1. Saven はまず、本体・バックアップ・復旧できる一時ファイルを読み込みます。
2. どれもなかった場合だけ、Importer を呼びます。
3. モデルが返れば Saven 形式で保存し、`LoadStatus` が `Imported` になります。`null` なら通常の新規作成に進みます。

引っ越しに成功した後は、Saven のセーブがあるので Importer は呼ばれません。

## 失敗したとき

- `Initialize()` で取り込みに失敗すると、旧データは残し、初期データで新しいセーブを作ります。保存に成功すると、次回から Importer は呼ばれません。
- 取り込みを再試行したい場合は `InitializeAsync()` を使います。失敗すると `LoadStatus` が `RecoveryPending` になり、そのモデルの保存は止まります。
- ファイル名・処理段階・例外を Unity Console に記録します。
- **Dialog Presenter** を設定し、初期化後に `await SavenManager.RecoverPendingLoadsAsync()` を呼ぶと、「もう一度読み込む」「はじめから遊ぶ」を表示します。「もう一度読み込む」では旧データの取得からやり直します。[`InitializeAsync()` の完了条件](../getting-started/#同期と非同期の初期化)
- ゲーム独自の画面では `SavenManager.RecoverLoadAsync<T>()` で選択を渡します。[ゲーム独自の画面を出す](../dialogs/#ゲーム独自の画面を出す)

## 注意

- 旧ファイルは Saven の保存先とは別の場所に置き、Importer の中で変更・削除しないでください。
- Importer の中で `SavenManager.WhenInitializedAsync()` を待たないでください（初期化が終わらなくなります）。

## クラウドセーブと連携する

初期化後の同期は [クラウドセーブとの連携](../cloud-save/) に移動しました。以前のクラウドデータを引き継ぐ場合は [旧形式の変換](../cloud-save/#旧形式のクラウドデータから引っ越す) を参照してください。

### 暗号化

[クラウド転送の暗号化](../cloud-save/#暗号化) を参照してください。
