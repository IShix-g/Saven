# 低レベル API

`SavenManager` を使わず、保存と読み込みのタイミングを自分で管理したい場合の API です。通常は [SavenManager](getting-started.md) を使ってください。

| API | 役割 |
| --- | --- |
| `SaveStore` | 1 つのファイルの読み書き。バックアップと検証付き |
| `SaveSession<T>` | `SaveStore` に、保存イベント・自動保存・失敗時の再試行を加えたもの |
| `SaveOnPause<T>` | `SaveSession<T>` をバックグラウンド移行時に保存する |

`SavenManager` が自動で行う復旧ダイアログや時間の停止は、これらの API では行いません。ゲーム側で処理してください。

## SaveStore

```csharp
var settings = SavenSettings.LoadFromResources();
var store = settings.CreateSaveStore(schemaVersion: 1);

if (!store.TryLoad<GameSaveData>(out var data, out var recoveredFromBackup))
    data = new GameSaveData { level = 1 };

store.Save(data);
```

- 既定の保存先は `Application.persistentDataPath/Saven/save.dat` です。
- `TryLoad` が `false` を返すのは、本体もバックアップもない場合です。バックアップから読めた場合は `recoveredFromBackup` が `true` になります。
- 復旧できないほど壊れている場合は `InvalidDataException`、形式・スキーマ・シリアライザが合わない場合は `NotSupportedException` が発生します。
- 読み込まずに `Save` を呼ぶと、既存ファイルの形式を確認せずに上書きします。

## SaveSession&lt;T&gt;

ゲーム状態を保存用のクラスにまとめる関数を渡して作ります。

```csharp
var session = new SaveSession<GameSaveData>(store, CaptureSnapshot);
session.BeforeSave += PrepareGameState;
session.SaveCompleted += OnSaveCompleted;

var (status, data) = session.Initialize();
ApplySaveData(data ?? new GameSaveData { level = 1 });

session.Save();
```

- `Initialize()` は、データなし・通常の読み込み・バックアップから復旧・一時ファイルから復旧（`RecoveredFromTemporary`）のいずれかを返します。読み込みに失敗すると例外になり、初期化に成功するまで保存できません。`SavenManager` や `SavenService` と違い、`SaveSession<T>` は初期データでの自動完了を行いません。
- `Save()` は `BeforeSave` の後にスナップショットを 1 回取得します。`SaveCompleted` には成功なら `true` が渡ります。
- 保存イベントの中から同じセッションの保存を呼ぶと例外になります。

### 起動時の復旧を自前で行う

`InitializeWithRecoveryAsync(createDefault, startOver)` で、プレイヤーの選択を渡せます。`startOver` は「はじめから遊ぶ」なら `true`、「もう一度読み込む」なら `false` を返します。

### 保存に失敗したとき

- 容量不足では `SavenStorageFullException` が発生します。一時停止と復帰はゲーム側で管理します。
- `HasPendingStorageSave` が `true` の間に `RetryPendingStorageSaveAsync()` を呼ぶと、保持中のデータで再試行します。

## 自動保存

設定の **Save Interval** をセッションに渡します。

```csharp
var session = new SaveSession<GameSaveData>(store, CaptureSnapshot, settings.AutoSaveInterval);
```

- ゲーム状態を変えたら、メインスレッドで `session.MarkDirty()` を呼びます。
- `Update` から `await session.UpdateAutoSave(Time.unscaledDeltaTime)` を呼び、例外を処理します。最初の変更から間隔が経つと保存します。失敗した場合は、次の間隔で再試行します。
- 手動で保存する場合は `await session.RequestSaveAsync()` を使います。書き込み中の要求は次の 1 回にまとめられます。

シリアライズと暗号化はゲームスレッド、ファイルの書き込みはワーカースレッドで行います。

## バックグラウンド移行時の保存

`SaveOnPause<T>` に初期化済みのセッションを渡し、`OnApplicationPause` を転送します。

```csharp
_saveOnPause = new SaveOnPause<GameSaveData>(session);

void OnApplicationPause(bool paused)
{
    try
    {
        _saveOnPause?.HandlePause(paused);
    }
    catch (Exception error)
    {
        Debug.LogException(error);
    }
}
```

- バックグラウンドへの移行ごとに 1 回、同期で保存します。
- 一時的に止めるには `Enabled` を `false` にします。
