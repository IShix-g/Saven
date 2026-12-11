# 旧セーブからの引っ越しとクラウド連携

Importer を使うと、Saven のセーブがないときに、PlayerPrefs や独自形式の旧セーブからデータを取り込めます。クラウドからの復元は、初期化の後に `RestoreFromCloudAsync` で行います。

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

Saven はクラウド SDK を内蔵していません。お使いの SDK と次のように組み合わせます。

### アップロード

保存の成功を `SaveCompleted` で受け取り、クラウドに送ります。

```csharp
SavenManager.SaveCompleted += (modelType, success) =>
{
    if (success && modelType == typeof(PlayerProgress))
        cloud.UploadAsync(SavenManager.Get<PlayerProgress>());
};
```

### 復元

初期化の後、プレイヤーがアカウントや進行を選んだタイミングなどで、SDK からモデルを取得して渡します。Unity のメインスレッドで呼んでください。

```csharp
var restored = await cloud.LoadProgressAsync();
await SavenManager.RestoreFromCloudAsync(restored);
```

- 書き込みに成功してから、既存の `SaveState<T>` の `Model` が差し替わり、`LoadStatus` が `RestoredFromCloud` になります。
- 差し替わると `SaveState<T>.Reloaded` が呼ばれます。モデルを保持している画面は、ここで取得し直してください。
- 復旧待ちの壊れたファイルがあれば、先に `CorruptSaves/` へ退避します。
- 書き込みに失敗すると例外が返り、モデルは差し替わりません。保存先の問題を解消してから、もう一度呼んでください。

### 注意

- [暗号化](encryption.md)を使う場合、端末の鍵は別の端末で使えません。クラウドには、セーブファイルではなくモデルの値を送ってください。
