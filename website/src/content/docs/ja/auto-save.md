---
title: "自動保存"
---

Saven は次の 3 つのタイミングで自動保存します。どれも登録済みのモデルを一括保存します。

| タイミング | 設定（**Window → Saven → Settings → Auto Save**） | 初期値 | 動作 |
| --- | --- | --- | --- |
| 一定間隔 | Save Interval | Off | プレイ中、30 秒・1 分・2 分ごとに保存 |
| バックグラウンド移行時 | Save On Pause | オン | アプリがバックグラウンドに移ったときに保存 |
| アプリ終了時 | なし（常に有効） | — | Unity がアプリを終了するときに保存 |

たとえば 1 分ごとに保存するには、**Save Interval** を **1 min** に変更します。[モデルの登録と初期化](../getting-started/) が済んでいれば、タイマーを自分で用意する必要はありません。バックグラウンド移行時の保存は、一定間隔の保存とは別にオン・オフできます。

### アプリ終了時の保存

Unity がアプリを終了するとき（`OnApplicationQuit`）に、同期で一括保存します。設定はなく、常に有効です。

- Editor では **Play を止めたとき** にも実行されます。
- 直前にバックグラウンド移行時の保存が済んでいる場合は、重複して保存しません。
- モバイルでは、アプリをタスク一覧から閉じたり OS に終了されたりすると、終了時の処理が呼ばれないことがよくあります。モバイルでは **Save On Pause** が主な保険になります。

## 保存されたことを確認する

[設定画面](../settings/#設定画面) で **Save Interval** を **30 sec** にします。次のコードを初期化後に実行し、手動で保存せずに Play を続けます。約 30 秒後に Console に `True` と表示されれば書き込みは成功です。Play を止めると [終了時の保存](#アプリ終了時の保存) が実行されるので、一定間隔の保存を確かめるときは Play を止める前に Console を確認してください。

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

## コードから一時的に止める

ここで止めるのはバックグラウンド移行時の保存です。定期保存の間隔は **Save Interval** で設定します。

`SavenManager.SaveOnPause` に代入すると、実行中だけ設定を上書きできます。

```csharp
SavenManager.SaveOnPause = false; // 再開するときは true
```

## 注意

- [復旧待ち](../getting-started/#セーブが壊れていたとき) のモデルが 1 つでもあると、自動保存は実行されません。
- アプリが強制終了されると、バックグラウンド移行時や終了時の保存は呼ばれないことがあります。重要な進行はその場で `Save<T>()` を呼んでください。
- 定期保存では通常、ファイルの書き込みをワーカースレッドで行います。バックグラウンド移行時と終了時は同期で書き込みます。[自動保存の実機テスト](../autosave-performance/)

`SaveSession<T>` を直接使う場合の自動保存は [低レベル API](../advanced-api/#自動保存) を参照してください。
