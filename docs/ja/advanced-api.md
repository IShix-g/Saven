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
- `Save()` は `BeforeSave` の後にスナップショットを 1 回取得し、同期で書き込みます。`SaveCompleted` には書き込みが成功すると `true`、失敗すると `false` が渡ります。
- 保存イベントの中から同じセッションの同期保存 `Save()` を呼ぶと例外になります。

### 起動時の復旧を自前で行う

`InitializeWithRecoveryAsync(createDefault, startOver)` で、プレイヤーの選択を渡せます。`startOver` は「はじめから遊ぶ」なら `true`、「もう一度読み込む」なら `false` を返します。

### 保存に失敗したとき

- `SaveFailed` には各保存試行が失敗した原因の例外が渡ります。容量不足では `SavenStorageFullException` を受け取れます。一時停止と復帰はゲーム側で管理します。
- `HasPendingStorageSave` が `true` のときに `await session.RetryPendingStorageSaveAsync()` を使うと、保持中のスナップショットで再試行できます。失敗した場合は `await` からも原因の例外を受け取れます。

## 自動保存

設定の **Save Interval** をセッションに渡します。次の例は `MonoBehaviour` のメンバーです。

```csharp
SaveSession<GameSaveData> _session;

void Awake()
{
    var settings = SavenSettings.LoadFromResources();
    var store = settings.CreateSaveStore(schemaVersion: 1);
    _session = new SaveSession<GameSaveData>(store, CaptureSnapshot, settings.AutoSaveInterval);
    var (_, data) = _session.Initialize();
    ApplySaveData(data ?? new GameSaveData { level = 1 });
}

void OnEnable() => _session.SaveFailed += OnSaveFailed;

void OnDisable() => _session.SaveFailed -= OnSaveFailed;

void Update() => _session.TickAutoSave(Time.unscaledDeltaTime);

void OnSaveFailed(Exception error)
{
    if (error is SavenStorageFullException)
        ShowStorageFullMessage();
}
```

- ゲーム状態を変えたら、メインスレッドで `session.MarkDirty()` を呼びます。
- 最初の変更から間隔が経つと保存します。書き込み中に発生した変更は次の保存対象になります。失敗した場合は、次の間隔で再試行します。
- 定期保存の結果は `SaveCompleted` と `SaveFailed` で受け取れます。画面遷移などで保存完了を待つときは、`try` / `catch` 内で `await session.RequestSaveAsync()` を使います。書き込み中の手動保存要求は次の 1 回にまとめられ、失敗した場合は `await` から原因の例外を受け取れます。

シリアライズはゲームスレッドで行います。ワーカースレッドが使えるプレイ環境ではファイルの書き込みをワーカーに渡します。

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
