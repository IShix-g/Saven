---
title: "自動保存"
---

**Window → Saven → Settings → Auto Save** で、登録済みのモデルをまとめて保存するタイミングを設定できます。

| 設定 | 初期値 | 動作 |
| --- | --- | --- |
| Save Interval | Off | プレイ中、30 秒・1 分・2 分ごとに保存 |
| Save On Pause | オン | アプリがバックグラウンドに移ったときに保存 |
| Save On Quit | オン | アプリの終了時や Editor で Play Mode を止めたときに保存 |

例えば 1 分ごとに保存するには、**Save Interval** を **1 min** に変更します。[モデルの登録と初期化](../getting-started/) が済んでいれば、タイマーを自分で用意する必要はありません。保存のタイミングはそれぞれ個別に設定できます。**Save On Pause** がオンの状態で休止中にアプリが終了すると、重複を防ぐため終了時の保存を省略します。

## 保存されたことを確認する

[設定画面](../settings/#設定画面) で **Save Interval** を **30 sec** にします。次のコードを初期化後に実行し、手動で保存せずに Play を続けます。約 30 秒後に Console に `True` と表示されれば書き込みは成功です。終了時にも保存が走ることがあるので、Play を止める前に確認してください。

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

休止時の保存は [Save Test の実機手順](https://github.com/IShix-g/Saven/blob/main/Packages/com.ishix.saven/Samples~/SaveTest/README.md#バックグラウンド移行時の自動保存) で確認できます。

## 保存の前に準備する

普段から `Get<T>()` で取得したモデルを利用していれば、追加のコードは不要です。ゲーム内の値を別に管理している場合は、一括保存の直前にモデルへコピーします。

例えば、プレイ時間を記録する場合は、[PlayerProgress](../#クイックスタート) に `public double PlayTimeSeconds;` を追加します。プレイ時間は毎フレーム増えるので、ゲーム側で数えておき、保存の直前にだけモデルへ足します。次のスクリプトをシーンに置きます。シーンの切り替えで古いオブジェクトが呼ばれないように、無効になったら登録を解除します。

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
| `BeforeSaveAll` | 一括保存（手動・定期・休止時・終了時）の直前 |
| `PauseSaveCompleted` | バックグラウンド移行時の保存が終わったとき |

## 実行中にコードから切り替える

`SavenManager.SaveOnPause` または `SavenManager.SaveOnQuit` に代入すると、対応する設定を実行中だけ上書きできます。それぞれの保存を有効に戻すには `true` を代入します。

```csharp
SavenManager.SaveOnPause = false;
SavenManager.SaveOnQuit = false;
```

## 注意

- [復旧待ち](../getting-started/#セーブが壊れていたとき) のモデルが 1 つでもあると、自動保存は実行されません。
- アプリが強制終了されると、バックグラウンド移行時の保存は呼ばれないことがあります。重要な進行はその場で `Save<T>()` を呼んでください。
- 定期保存では通常、ファイルの書き込みをワーカースレッドで行います。休止時は同期で書き込みます。[自動保存の実機テスト](../autosave-performance/)

`SaveSession<T>` を直接使う場合の自動保存は [低レベル API](../advanced-api/#自動保存) を参照してください。
