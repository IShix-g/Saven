---
title: "セーブデータの読み込み・保存フロー"
---

起動時の読み込みとプレイ中の保存の流れを図で示します。失敗したときに表示される画面と、プレイヤーが選べる操作も確認できます。

起動と復旧の方式を選ぶには、[セーブデータの保護レベルと復旧方法](../save-protection/)を参照してください。

[起動時の読み込み](#起動時の読み込み) · [保存の失敗](#プレイ中の保存) · [再試行](#保存を再試行する) · [空き容量の案内](#起動時の空き容量案内)

図と同じ画面を出すには、[標準ダイアログの設定](../dialogs/#使えるようにする) で **Dialog Presenter** を選びます。未設定でも、復旧待ちのセーブは保護されます。

図の平行四辺形はプレイヤーの操作、四角は Saven の処理、ひし形は結果による分岐です。

図は Saven 標準のダイアログとゲーム内時間の停止を使う場合の流れです。[Unity での設定](#unity-での設定)

## 起動時の読み込み

同期の `Initialize()` は、復旧できないセーブの元データを保護し、初期データを自動で保存します。書き込めない場合は保存を保留し、再試行できます。

次の図は **`InitializeAsync()` を使う場合**です。セーブを読み込めたら、その進行で始めます。セーブがなければ、初期データを用意します。読み込めないセーブを自動で復旧できなかったときは、初期データを用意して初期化を完了し、復旧が済むまで対象の保存を止めます。ゲーム側は先に[クラウドから復元](../cloud-save/#読み込みに失敗したセーブを復元する)を試すか、`RecoverPendingLoadsAsync()` を呼んで残ったセーブに標準ダイアログを表示できます。

```mermaid
flowchart LR
    start["セーブを読み込む<br/>必要に応じて自動復旧"] --> load{"読み込み結果"}
    load -->|読めた| ready["読み込んだ進行で開始"]
    load -->|セーブがない| prepare["初期データを用意する"]
    prepare -->|成功| first_run["初期データで開始"]
    prepare -->|失敗| failed["初期データの作成失敗をゲーム側へ通知"]
    load -->|復旧できない| protected["初期データを用意・保存を保護"]
    protected -->|クラウドから復元できた| ready
    protected -->|ゲームが RecoverPendingLoadsAsync を呼ぶ| dialog["ダイアログを表示<br/>セーブデータを読み込めませんでした"]
    dialog --> reset_button[/"ユーザー操作<br/>「はじめから遊ぶ」を押す"/]
    dialog --> retry_button[/"ユーザー操作<br/>「もう一度読み込む」を押す"/]
    retry_button --> start
    reset_button --> reset_save["セーブデータを初期化する"]
    reset_save -->|成功| new_game["初期データで開始"]
    reset_save -->|失敗| protected
```

- **もう一度読み込む**を押すと、その場で読み込みをやり直します。
- **はじめから遊ぶ**を押すと、元のセーブを別の場所に残してから、初期データを新しいセーブとして保存します。

## プレイ中の保存

保存できなかったときは、Saven が書き込む予定だった進行を保持します。空き容量不足以外のエラーでは、条件に応じて[別の保存先](../data-safety/#別の保存先への切り替え)も試します。保存できない場合は、原因に応じたダイアログを表示します。

```mermaid
flowchart LR
    write["進行を保存する"] --> result{"書き込み結果"}
    result -->|成功| done["保存完了"]
    result -->|空き容量不足| pending["未保存の進行を保持"]
    result -->|その他の書き込みエラー| fallback{"通常の保存先で失敗したか"}
    fallback -->|はい| alternate["別の保存先に書き込む"]
    fallback -->|いいえ| pending
    alternate -->|書き込みと検証が成功| switched["以後は別の保存先を使う"]
    alternate -->|失敗| pending
    switched --> done
    pending --> paused["ゲーム内時間を一時停止<br/>Time.timeScale = 0"]
    paused -->|空き容量不足| storage_notice["ダイアログを表示<br/>空き容量が足りず、セーブできませんでした<br/>「もう一度セーブ」ボタン"]
    paused -->|その他の書き込みエラー| save_notice["ダイアログを表示<br/>セーブできませんでした<br/>「もう一度セーブ」ボタン"]
```

### 保存を再試行する

どちらのダイアログも、初回は **もう一度セーブ** ボタンだけを表示します。空き容量が不足したときは、アプリを終了せずに空き容量を増やし、アプリに戻るだけでも自動で再試行されます。

```mermaid
flowchart LR
    paused["保存できず、ゲーム内時間を停止中"] --> retry_button[/"ユーザー操作<br/>「もう一度セーブ」を押す"/]
    paused --> foreground[/"ユーザー操作<br/>アプリに戻る"/]
    paused -->|空き容量不足| free_space[/"ユーザー操作<br/>端末の空き容量を増やす"/]
    free_space --> foreground
    retry_button --> retry["未保存の進行をもう一度保存する"]
    foreground -->|自動で再試行| retry
    retry --> result{"保存できたか"}
    result -->|はい| resume["保存完了<br/>Time.timeScale を停止前の値に戻す"]
    result -->|いいえ| dialog["再試行に失敗<br/>選択ダイアログを表示"]
    dialog --> retry_button
    dialog --> skip_button[/"ユーザー操作<br/>「セーブせずに続ける」を押す"/]
    skip_button --> continue_play["未保存の進行でプレイを続ける<br/>Time.timeScale を停止前の値に戻す"]
    continue_play --> next_save["次の通常の保存では最新の進行を使う"]
```

一度でも再試行に失敗すると、**セーブせずに続ける** を選べます。保存に成功する前にアプリを終了すると、未保存の進行は失われます。

## 起動時の空き容量案内

Android・iOS では、**Show Startup Storage Warning** をオンにして **Dialog Presenter** を設定すると、起動時に空き容量を一度確認します。空き容量が少ないと **「空き容量が少なくなっています」** と表示します。プレイヤーは **OK** で案内を閉じ、そのままプレイできます。

## 設定と実装の補足

### Unity での設定

- **Window → Saven → Settings → Dialogs** の **Recovery Dialog Mode** は、プレイ中の保存失敗の画面を Saven が自動表示するか、ゲームが扱うかを決めます。
- 起動時の復旧画面は、どちらのモードでも非同期初期化の後に `RecoverPendingLoadsAsync()` を呼んだときに表示されます。復旧が成功するまでセーブの保護は続きます。モードごとの違いは [Recovery Dialog Mode の違い](../dialogs/#recovery-dialog-mode-の違い) を参照してください。[標準の復旧画面](../dialogs/#起動時に読み込めなかったとき) · [ゲーム独自の復旧画面](../dialogs/#ゲーム独自の画面を出す)
- **Save Settings → Pause Time On Save Failure** でゲーム内時間の停止をオン・オフできます。図は既定のオンの動作です。オフでもダイアログと再試行は動作します。
- **Dialogs → Show Startup Storage Warning** で起動時の案内をオン・オフできます。既定はオンで、表示には **Dialog Presenter** が必要です。**Save Settings → Startup Space** の既定値は 50 MB です。`0` でも案内を無効にできます。既存セーブの書き直しに設定値より多くの容量が必要と見込まれる場合は、その容量を基準にします。案内中もゲーム内時間と保存処理は動作します。

### 復旧時のデータと API

- セーブがない状態で始めた場合、初期データは通常の保存時に書き込みます。**はじめから遊ぶ** を選んだ場合は、本体・バックアップ・一時ファイルを `CorruptSaves/<ID>/` に移し、その場で新しいセーブを書き込みます。結果は `GetState<T>().LoadStatus` の `DefaultedAfterInvalidData` で確認できます。
- ファイルのアクセス権限のエラーなど、空き容量不足以外の理由で通常の保存先に書き込めない場合は、`Recovery/` 内の同じファイル名で保存を試みます。書き込みと検証に成功すると、次回の起動時もそのファイルを使います。
- 再試行はメモリに保持した書き込み用データを使います。[`BeforeSave`](../auto-save/#保存の前に準備する) は再実行しません。独自の画面から再試行する場合は `SavenManager.RetryPendingStorageSavesAsync()` を呼びます。復旧中にゲーム側の処理や入力を止める場合は `SavenManager.IsStorageSaveBlocked` を確認します。

### 表示と動作を確認する

Dialog Test の **Load recovery** と **Startup storage warning** で、選んだ言語の文言とボタンをプレビューできます。セーブを壊したり端末の空き容量を調整したりする必要はありません。[Dialog Test の使い方](https://github.com/IShix-g/Saven/blob/main/Packages/com.ishix.saven/Samples~/DialogTest/README.md)

2026 年 12 月 6 日に、Unity 6.3 の Android・iOS 実機で、破損セーブの再試行、元ファイルの退避、新しいセーブの再起動後の読み込みを確認しました。

**Game Managed** では、プレイ中に保存できなかったときに両端末で標準の保存失敗ダイアログが出ず、書き込みエラーを解消してアプリに戻るだけで、保持していた進行が保存されることを確認しました。
