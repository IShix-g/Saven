---
title: "自動保存"
---

登録済みのモデルを一括保存するタイミングは、次の 3 つから個別に設定できます。

| タイミング | 設定（**Window → Saven → Settings → Auto Save**） | 初期値 | 動作 |
| --- | --- | --- | --- |
| 一定間隔 | Save Interval | Off | プレイ中、30 秒・1 分・2 分ごとに保存 |
| バックグラウンド移行時 | Save On Pause | オン | アプリがバックグラウンドに移ったときに保存 |
| アプリ終了時 | Save On Quit | オン | Unity がアプリを終了するときに保存 |

たとえば 1 分ごとに保存するには、**Save Interval** を **1 min** に変更します。[モデルの登録と初期化](../getting-started/) が済んでいれば、タイマーを自分で用意する必要はありません。

### アプリ終了時の保存

**Save On Quit** がオンのとき、アプリの終了時（`OnApplicationQuit`）に同期で一括保存します。

- Editor では **Play を止めたとき** にも実行されます。
- **Save On Pause** がオンで、アプリがバックグラウンドにあるまま終了した場合は、重複を防ぐため終了時の保存を省略します。
- モバイルでは、アプリをタスク一覧から閉じたり OS に終了されたりすると、終了時の処理が呼ばれないことがよくあります。モバイルでは **Save On Pause** が主な保険になります。

## 保存されたことを確認する

[設定画面](../settings/#設定画面) で **Save Interval** を **30 sec** にします。次のコードを初期化後に実行し、手動で保存せずに Play を続けます。約 30 秒後に Console に `True` と表示されれば書き込みは成功です。**Save On Quit** がオンの場合は Play を止めると [終了時の保存](#アプリ終了時の保存) が実行されるので、一定間隔の保存を確かめるときは Play を止める前に Console を確認してください。

```csharp
SavenManager.SaveCompleted += LogSave;
SavenManager.Get<PlayerProgress>().Level++;

void LogSave(System.Type type, bool succeeded)
{
    if (type != typeof(PlayerProgress))
        return;

    SavenManager.SaveCompleted -= LogSave;
    Debug.Log($"PlayerProgress の保存結果 {succeeded}");
}
```

この例は最初の保存結果だけを記録します。Play 中の [Viewer のプレビュー](../save-file-viewer/#play-中のプレビュー) はメモリ上の値なので、書き込み前でも変化します。

バックグラウンド移行時の保存は [Save Test の実機手順](https://github.com/IShix-g/Saven/blob/main/Packages/com.ishix.saven/Samples~/SaveTest/README.md#バックグラウンド移行時の自動保存) で確認できます。

## 保存中アイコンを表示する

アイコンの表示を始めるときに `SavenManager.IsSaving` を読み、その後の変化を `SavenManager.SavingStateChanged` で購読します。次のコンポーネントを、アイコンを隠している間も有効なオブジェクトに付け、Inspector で別のアイコン用オブジェクトを割り当てます。

```csharp
using Saven;
using UnityEngine;

public sealed class SavingIndicator : MonoBehaviour
{
    [SerializeField] GameObject indicator;

    void OnEnable()
    {
        SavenManager.SavingStateChanged += Show;
        Show(SavenManager.IsSaving);
    }

    void OnDisable() => SavenManager.SavingStateChanged -= Show;

    void Show(bool saving) => indicator.SetActive(saving);
}
```

受付からキュー待ち、準備、結果の確定までを保存中として扱います。個別・一括の手動保存、間隔指定の自動保存、書き込みの再試行、Pause・Quit 時の保存、Editor での名前付きスナップショットが対象です。初期化、Reset、クラウド復元、受付前に拒否された要求、対象のない再試行は状態を変えません。`SavenService` を直接使う場合、そのインスタンスの `IsSaving` と `SavingStateChanged` で自身の保存を追跡できます。

通知は Unity メインスレッドで届きます。表示の更新にはイベントの引数を使います。購読者が別の保存を始めると、`IsSaving` がすでに次の状態に変わっている場合があります。各モデルの `SaveCompleted` ハンドラ内では `true` のままです。すべての要求の結果が確定すると、成功・失敗を問わず `false` になります。`await SaveAllAsync()` の呼び出し元が再開する前にこの終了通知が届く場合があります。Pause や Quit などの同期保存では、開始と終了の通知が同じ呼び出し内で届くことがあります。

## 保存の前に準備する

普段から `Get<T>()` で取得したモデルを利用していれば、追加のコードは不要です。ゲーム内の値を別に管理している場合は、一括保存の直前にモデルへコピーします。

たとえば、プレイ時間を記録する場合は、[PlayerProgress](../#クイックスタート) に `public double PlayTimeSeconds;` を追加します。プレイ時間は毎フレーム増えるので、ゲーム側で数えておき、保存の直前にだけモデルへ足します。次のスクリプトをシーンに置きます。シーンの切り替えで古いオブジェクトが呼ばれないように、無効になったら登録を解除します。

```csharp
using Saven;
using UnityEngine;

public sealed class PlayTimeCounter : MonoBehaviour
{
    float _unsavedSeconds;

    void OnEnable() => SavenManager.BeforeSaveAll += Capture;
    void OnDisable() => SavenManager.BeforeSaveAll -= Capture;

    void Update() => _unsavedSeconds += Time.unscaledDeltaTime;

    void Capture()
    {
        SavenManager.Get<PlayerProgress>().PlayTimeSeconds += _unsavedSeconds;
        _unsavedSeconds = 0;
    }
}
```

保存に失敗しても、足した時間はメモリ上のモデルに残り、次の保存で書き込まれます。

`Save<PlayerProgress>()` のように 1 件だけ保存するときも反映するには、初期化後に `SavenManager.GetState<PlayerProgress>().BeforeSave` に登録します。

| イベント | 呼ばれるタイミング |
| --- | --- |
| `BeforePauseSave` | バックグラウンド移行時の保存の直前（`BeforeSaveAll` より先） |
| `BeforeSaveAll` | 一括保存（手動・一定間隔・バックグラウンド移行時・終了時）の直前 |
| `PauseSaveCompleted` | バックグラウンド移行時の保存が終わったとき |

## 実行中にコードから切り替える

`SavenManager.SaveOnPause` または `SavenManager.SaveOnQuit` に代入すると、対応する設定を実行中だけ上書きできます。それぞれの保存を有効に戻すには `true` を代入します。一定間隔の保存は **Save Interval** で設定します。

```csharp
SavenManager.SaveOnPause = false;
SavenManager.SaveOnQuit = false;
```

## 注意

- [復旧待ち](../getting-started/#セーブが壊れていたとき) のモデルが 1 つでもあると、自動保存は実行されません。
- アプリが強制終了されると、バックグラウンド移行時や終了時の保存は呼ばれないことがあります。重要な進行はその場で `Save<T>()` を呼んでください。
- 定期保存では通常、ファイルの書き込みをワーカースレッドで行います。バックグラウンド移行時と終了時は同期で書き込みます。[自動保存の実機テスト](../autosave-performance/)

`SaveSession<T>` を直接使う場合の自動保存は [低レベル API](../advanced-api/#自動保存) を参照してください。
