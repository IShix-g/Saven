---
title: "低レベル API"
---

`SavenManager` を使わず、保存と読み込みのタイミングを自分で管理したい場合の API です。たとえば [DI のテスト](../di/#edit-mode-テスト) で、Saven Settings に依存せずに保存先や保存形式を指定したいときに使えます。ゲームでは通常、[SavenManager](../getting-started/) を使ってください。

| API | 役割 |
| --- | --- |
| `SaveStore` | 1 つのファイルの読み書き。バックアップと検証付き |
| `SaveSession<T>` | `SaveStore` に、保存イベント・自動保存・失敗時の再試行を加えたもの |
| `SaveOnPause<T>` | `SaveSession<T>` をバックグラウンド移行時に保存する |

[標準の復旧ダイアログ](../dialogs/#使えるようにする)や、保存失敗時のゲーム内時間の停止を使う場合は `SavenManager` を使います。これらの API を直接使う場合はゲーム側で処理してください。

## 例を試す前に

[設定アセット](../settings/) と [PlayerProgress](../#クイックスタート) を用意し、`using Saven;` と `using UnityEngine;` を追加します。次の 2 例はそれぞれ独立しています。同じファイルに複数の保存処理が書き込まないよう、名前を分けています。

## SaveStore

```csharp
var settings = SavenSettings.LoadFromResources();
var store = settings.CreateSaveStore("store-example.dat");

if (!store.TryLoad<PlayerProgress>(out var data, out var recoveredFromBackup))
{
    // 端末の鍵がないなど、セーブファイルがあっても読み込めない場合があります。
    if (store.HasSaveFile())
        throw new System.IO.InvalidDataException("セーブファイルはありますが読み込めません。新規データでの上書きを中止します。");
    data = new PlayerProgress();
}

Debug.Log($"読み込み Level {data.Level} / バックアップから復旧 {recoveredFromBackup}");
data.Level++;
store.Save(data);
```

起動時に実行すると、保存に成功するたびに次回のレベルが 1 ずつ上がります。`TryLoad` が例外を投げたときは保存を中止し、読み込みの失敗を処理してください。

- ファイル名を省略した場合の既定の保存先は `Application.persistentDataPath/Saven/save.dat` です。
- `TryLoad` は新規作成時のほか、端末の鍵が見つからない場合にも `false` を返すことがあります。既存データが残っている場合は上書きせず、[鍵の状態](../encryption/#端末の鍵について) を確認します。バックアップから読めた場合は `recoveredFromBackup` が `true` になります。
- 復旧できないほど壊れている場合は `InvalidDataException`、[形式・スキーマ・シリアライザが合わない](../data-safety/#互換性のないセーブ)場合は `NotSupportedException` が発生します。
- 読み込まずに `Save` を呼ぶと、既存ファイルの形式を確認せずに上書きします。

## SaveSession&lt;T&gt;

イベント・定期保存・休止時の保存をまとめて使う例です。`SessionExample.cs` を空の GameObject に付け、ボタンの **On Click** に `LevelUp` を登録します。[Save Interval](../auto-save/) を **30 sec** に設定してボタンを押すと、約 30 秒後に Console で保存結果を確認できます。

```csharp
using Saven;
using UnityEngine;

public sealed class SessionExample : MonoBehaviour
{
    PlayerProgress _progress;
    SaveSession<PlayerProgress> _session;
    SaveOnPause<PlayerProgress> _pauseSave;

    void Awake()
    {
        var settings = SavenSettings.LoadFromResources();
        var store = settings.CreateSaveStore("session-example.dat");
        var saves = new SaveSession<PlayerProgress>(
            store, () => _progress, settings.AutoSaveInterval);

        var (status, loaded) = saves.Initialize();
        _progress = loaded ?? new PlayerProgress();
        Debug.Log($"{status} / Level {_progress.Level}");

        _session = saves;
        _session.BeforeSave += OnBeforeSave;
        _session.SaveCompleted += OnSaveCompleted;
        _session.SaveFailed += OnSaveFailed;
        _pauseSave = new SaveOnPause<PlayerProgress>(_session) { Enabled = settings.SaveOnPause };
    }

    public void LevelUp()
    {
        if (_session == null) return;
        _progress.Level++;
        _session.MarkDirty();
    }

    void Update()
    {
        _session?.TickAutoSave(Time.unscaledDeltaTime);
    }

    void OnBeforeSave() => Debug.Log($"保存前 Level {_progress.Level}");

    void OnSaveCompleted(bool ok) => Debug.Log($"保存結果 {ok}");

    void OnSaveFailed(System.Exception error)
    {
        if (error is SavenStorageFullException)
            Debug.Log("空き容量を確保してから保存を再試行してください。");
    }

    void OnDestroy()
    {
        if (_session == null) return;
        _session.BeforeSave -= OnBeforeSave;
        _session.SaveCompleted -= OnSaveCompleted;
        _session.SaveFailed -= OnSaveFailed;
    }

    void OnApplicationPause(bool paused)
    {
        try
        {
            _pauseSave?.HandlePause(paused);
        }
        catch (System.Exception error)
        {
            Debug.LogException(error);
        }
    }
}
```

`() => _progress` は保存時に現在のモデルを返す関数です。ボタンを押した直後に同期で書き込むには、`_session.MarkDirty();` の代わりに `_session.Save();` を呼びます。

- `Initialize()` は、データなし・通常の読み込み・バックアップから復旧・一時ファイルから復旧（`RecoveredFromTemporary`）のいずれかを返します。読み込みに失敗すると例外になり、初期化に成功するまで保存できません。`SavenManager` や `SavenService` と違い、`SaveSession<T>` は初期データでの自動完了を行いません。
- `Save()` は `BeforeSave` の後にスナップショットを 1 回取得し、同期で書き込みます。`SaveCompleted` には書き込みが成功すると `true`、失敗すると `false` が渡ります。
- 保存イベントの中から同じセッションの同期保存 `Save()` を呼ぶと例外になります。

### 起動時の復旧を自前で行う

`InitializeWithRecoveryAsync(createDefault, startOver)` で、プレイヤーの選択を渡せます。`startOver` は「はじめから遊ぶ」なら `true`、「もう一度読み込む」なら `false` を返します。

上の例の `Awake` を `async void Awake()` に変更し、`saves.Initialize()` の行を次のコードに置き換えます。`myDialog` は [ゲーム側の選択画面](../dialogs/#ゲーム独自の画面を出す) です。

```csharp
var (status, loaded) = await saves.InitializeWithRecoveryAsync(
    () => new PlayerProgress(),
    error => myDialog.AskStartOverAsync(error));
```

### 保存に失敗したとき

- `SaveFailed` には各保存試行が失敗した原因の例外が渡ります。容量不足では `SavenStorageFullException` を受け取れます。一時停止と復帰はゲーム側で管理します。
- `HasPendingStorageSave` が `true` のときに `await _session.RetryPendingStorageSaveAsync()` を使うと、保持中のスナップショットで再試行できます。失敗した場合は `await` からも原因の例外を受け取れます。

## 自動保存

上の例では `settings.AutoSaveInterval` で間隔を渡しています。既定の **Off** では、変更を通知しても定期保存は実行されません。

- ゲーム状態を変えたら、メインスレッドで `_session.MarkDirty()` を呼びます。
- 同期の `Update()` から毎フレーム `_session.TickAutoSave(Time.unscaledDeltaTime)` を呼びます。
- 最初の変更から間隔が経つと保存します。書き込み中に発生した変更は次の保存対象になります。失敗した場合は、次の間隔で再試行します。
- 定期保存の成否は `SaveCompleted`、失敗の原因は `SaveFailed` で受け取ります。上の例ではセッションを作成した後に購読し、コンポーネントの破棄時に解除します。
- 画面遷移などで保存を要求し、その完了を待つときは `try` / `catch` 内で `await _session.RequestSaveAsync()` を使います。書き込み中の手動保存要求は次の 1 回にまとめられ、失敗した場合は `await` から原因の例外を受け取れます。

再生中は通常、シリアライズと暗号化をゲームスレッドで、ファイルの書き込みをワーカースレッドで行います。WebGL 向けのビルドなどでは同期書き込みになります。

## バックグラウンド移行時の保存

上の例の `_pauseSave` が休止と復帰を受け取ります。`OnApplicationPause(false)` も転送してください。復帰を通知すると、次にバックグラウンドに移ったときも保存できます。

- バックグラウンドへの移行ごとに 1 回、同期で保存します。
- 一時的に止めるには `Enabled` を `false` にします。
