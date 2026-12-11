# 自動保存

**Window → Saven → Settings → Auto Save** で、2 種類の自動保存を設定できます。どちらも登録済みのモデルをまとめて保存します。

| 設定 | 初期値 | 動作 |
| --- | --- | --- |
| Save Interval | Off | プレイ中、30 秒・1 分・2 分ごとに保存 |
| Save On Pause | オン | アプリがバックグラウンドに移ったときに保存 |

2 つは独立しているので、片方だけ使うこともできます。

## 保存の前に準備する

保存直前にゲーム状態をモデルへ書き戻したい場合は、イベントを使います。

```csharp
SavenManager.BeforeSaveAll += () =>
{
    SavenManager.Get<PlayerProgress>().position = player.transform.position;
};
```

| イベント | 呼ばれるタイミング |
| --- | --- |
| `BeforePauseSave` | バックグラウンド移行時の保存の直前（`BeforeSaveAll` より先） |
| `BeforeSaveAll` | 一括保存（手動・定期・休止時・終了時）の直前 |
| `PauseSaveCompleted` | バックグラウンド移行時の保存が終わったとき |

## コードから一時的に止める

`SavenManager.SaveOnPause` に代入すると、実行中だけ設定を上書きできます。

```csharp
SavenManager.SaveOnPause = false; // 再開するときは true
```

## 注意

- アプリが強制終了されると、バックグラウンド移行時の保存は呼ばれないことがあります。重要な進行はその場で `Save<T>()` を呼んでください。
- 自動保存の書き込みはワーカースレッドで行うため、ゲームが止まりにくくなっています。[自動保存の実機テスト](autosave-performance.md)

`SaveSession<T>` を直接使う場合の自動保存は [低レベル API](advanced-api.md#自動保存) を参照してください。
