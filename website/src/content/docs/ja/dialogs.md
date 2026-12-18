---
title: "保存できないときのダイアログ"
---

セーブを読めない・書けないときに、Saven がプレイヤーへ案内を表示し、選んだ操作で復旧します。流れは [読み込み・保存フロー（図解）](../save-recovery/) にまとめています。

起動方式の選び方と保存失敗時の動作は、[セーブデータの保護レベルと復旧方法](../save-protection/)を参照してください。わからない用語は [用語](../guides/#用語) を参照してください。

## 使えるようにする

**Create Settings** で新規作成した場合は **UI Toolkit Prefab** が設定済みです。既存プロジェクトで表示されない場合は、次の項目を確認してください。

1. **Window → Saven → Settings → Dialogs** を開きます。
2. プレイ中に保存できなかったとき Saven の画面を自動表示する場合は、**Recovery Dialog Mode** を **Saven Default**（既定）にします。違いは [Recovery Dialog Mode の違い](#recovery-dialog-mode-の違い) を参照してください。
3. **Dialog Presenter** で **Canvas Prefab** か **UI Toolkit Prefab** を選びます。
4. **Prefab** と **Dialog Texts** にアセットが入っていることを確認します。標準の文言は **DefaultDialogTexts** です。

起動時の復旧ダイアログは、設定だけでは表示されません。`await SavenManager.InitializeAsync()` の後に `await SavenManager.RecoverPendingLoadsAsync()` を呼んだときに表示されます。同期の `Initialize()` ではダイアログを出さずに初期データで始めます（[同期と非同期の初期化](../getting-started/#同期と非同期の初期化)）。

### Recovery Dialog Mode の違い

**Recovery Dialog Mode** が決めるのは、主に **プレイ中に保存できなかったとき** の画面を誰が出すかです。起動時に読み込めなかったときの復旧画面は、どちらのモードでもゲームが `RecoverPendingLoadsAsync()` を呼んだときだけ表示されます。

| 場面 | Saven Default（既定） | Game Managed |
| --- | --- | --- |
| プレイ中に保存できなかった | Saven が **Dialog Presenter** の画面を自動表示 | Saven は画面を出しません。ゲームが [独自の画面](#ゲーム独自の画面を出す) を出します |
| 起動時に読み込めず `RecoverPendingLoadsAsync()` を呼んだ | **Dialog Presenter** の画面を表示。表示できなければ同梱の画面を試します | **Dialog Presenter** の画面を表示。未設定だと、復旧待ちがなくても `InvalidOperationException` |
| 起動時の復旧を独自画面で行う | `RecoverLoadAsync<T>()` を使えます | `RecoverLoadAsync<T>()` または `InitializeAsyncWithRecovery()` を使えます |
| 起動時の空き容量案内 | **Show Startup Storage Warning** で別に設定します | 同左 |

**Game Managed** で起動時の復旧も独自画面で行う場合は、`RecoverPendingLoadsAsync()` を呼ばず、[ゲーム独自の画面](#ゲーム独自の画面を出す) の手順で選択を渡してください。

[設定画面の例](../settings/#設定画面) では下部の **Dialogs** に **UI Toolkit Prefab** を選んでいます。表示だけを試すには [Dialog Test](#表示を確認する) を使います。

[起動時の復旧](#起動時に読み込めなかったとき) · [保存の再試行](#プレイ中に保存できなかったとき) · [独自画面の実装](#ゲーム独自の画面を出す) · [翻訳](#文言と対応言語) · [RTL 表示](#rtl右から左へ書く言語の表示)

## 表示される場面

| 場面 | 表示 | プレイヤーの操作 |
| --- | --- | --- |
| 起動時に空き容量が少ない | 端末の空き容量が少なくなっています | OK |
| 保存中に容量が足りない | 空き容量が足りず、セーブできませんでした | もう一度セーブ |
| どこにも書き込めない | セーブできませんでした | もう一度セーブ |
| 再試行にも失敗した | 同じダイアログに選択肢を追加 | もう一度セーブ / セーブせずに続ける |
| 自動復旧できないセーブがあり、`RecoverPendingLoadsAsync()` を呼んだ | セーブデータを読み込めませんでした | もう一度読み込む / はじめから遊ぶ |

![復旧できなかったときのダイアログ](../../../assets/images/dialog-recovery.webp)

*英語表示の例です。「Load again」で再読み込み、「Start over」で最初からやり直します。*

## 起動時に読み込めなかったとき

非同期の `InitializeAsync()` で復旧できなかったモデルは、初期データで `RecoveryPending` になります。解決するまで保存・リセット・一括保存は止まります。

初期化後のメインスレッドで `await SavenManager.RecoverPendingLoadsAsync()` を呼んでください。復旧待ちがなければ即時に完了し、残っていればすべて解決するまで待ちます。複数回呼ぶと進行中の同じ処理を待ちます。画面を表示できない場合は Task が失敗し、復旧待ちのセーブは保護されます（**Saven Default** では同梱の画面も試した後）。表示の問題を解消して再度呼び出せます。モードごとの違いは [Recovery Dialog Mode の違い](#recovery-dialog-mode-の違い) を参照してください。1.0.0 の `RecoverAsync()` は同じ動作の旧名で、非推奨です。[先にクラウドから復元する方法](../cloud-save/#読み込みに失敗したセーブを復元する)

- **もう一度読み込む** — その場で読み込みをやり直します。失敗して復旧待ちが続く間は、次の選択を待ちます。
- **はじめから遊ぶ** — 元のファイルを `CorruptSaves/<ID>/` に移してから、初期データで新しいセーブを作ります。結果は `GetState<T>().LoadStatus` が `DefaultedAfterInvalidData` になります。
- 退避や書き込みに失敗した場合はエラーが返り、保護は続きます。問題を解消して `RecoverPendingLoadsAsync()` をもう一度呼べます。
- 復旧で `Model` が差し替わると `SaveState<T>.Reloaded` が呼ばれます。

## プレイ中に保存できなかったとき

保存できなかった進行はメモリに保持され、既定ではゲーム内時間が止まります（`Time.timeScale = 0`）。

**Saven Default** で両方の復旧画面を表示できない場合は、Saven が停止したゲーム内時間を元に戻し、`SavenManager.SaveRecoveryDialogFailed` を通知します。未保存データと `PendingStorageSaveError` は保持されます。ゲーム側から `RetryPendingStorageSavesAsync()` で再試行できます。

![容量不足のダイアログ](../../../assets/images/dialog-storage-full.webp)

*画像は再試行にも失敗した後の画面です。最初は「Save again」だけが表示され、再試行に失敗すると「Continue without saving」が加わります。*

- **もう一度セーブ**：保持していた進行をもう一度保存します。成功すると時間が元に戻ります。
- **容量不足の場合**：アプリを閉じずに容量を空けて戻るだけで、自動で再試行します。
- **セーブせずに続ける**：再試行に一度失敗すると選べます。プレイを再開し、次の保存で最新の進行を書き込みます。

復旧画面を表示している間は、時間の影響を受けないゲーム操作や処理をゲーム側で止めてください。保存に成功する前にアプリが終了すると、未保存の進行は失われます。

ファイルのアクセス権限のエラーなど、空き容量不足以外の理由で通常の保存先に書けなかった場合、Saven はまず `Recovery/` への退避を試みます。退避に成功した場合、ダイアログは出ません。[セーブを壊さない仕組み](../data-safety/)

## 設定

| 設定 | 初期値 | 内容 |
| --- | --- | --- |
| Dialogs → Recovery Dialog Mode | Saven Default | プレイ中の保存失敗の画面を Saven が自動表示するか、ゲームが扱うか。[違い](#recovery-dialog-mode-の違い) |
| Dialogs → Dialog Presenter | UI Toolkit Prefab | Canvas Prefab / UI Toolkit Prefab |
| Dialogs → Show Startup Storage Warning | オン | 起動時の空き容量の案内 |
| Save Settings → Startup Space | 50 MB | 案内を出す空き容量の基準。`0` で無効 |
| Save Settings → Pause Time On Save Failure | オン | 保存できないときにゲーム内時間を止める |

## ゲーム独自の画面を出す

プレイ中の保存失敗をゲーム側の画面で扱うには、**Recovery Dialog Mode** を **Game Managed** にします。起動時の読み込み失敗は、どちらのモードでも `RecoverLoadAsync<T>()` で選択を渡せば独自画面で扱えます。[起動時の空き容量案内](../save-recovery/#起動時の空き容量案内) は別設定です。案内もゲーム側で行う場合は **Show Startup Storage Warning** をオフにします。

**起動時**は、初期化の後にモデルごとの状態を調べ、プレイヤーの選択を渡します。

[クイックスタート](../#クイックスタート) の `void Start()` を `async void Start()` に変え、登録と初期化の 2 行を次のコードに置き換えます。`myDialog.AskStartOverAsync(Exception)` はゲーム側で用意する画面です。明示的に「はじめから遊ぶ」を選んだ場合だけ `true`、再読み込みなら `false` を返す `Task<bool>` とします。

```csharp
SavenManager.Register<PlayerProgress>("progress.dat");
await SavenManager.InitializeAsync();

var state = SavenManager.GetState<PlayerProgress>();
while (state.PendingLoadError is { } error)
{
    var startOver = await myDialog.AskStartOverAsync(error);
    var action = startOver ? SavenLoadRecoveryAction.StartOver : SavenLoadRecoveryAction.Retry;
    await SavenManager.RecoverLoadAsync<PlayerProgress>(action);
}
```

| API | 用途 |
| --- | --- |
| `HasPendingLoadRecovery` | 復旧待ちのモデルが 1 つでもあれば `true` |
| `GetState<T>().PendingLoadError` | 読み込めなかった理由。`null` なら復旧済み |
| `RecoverLoadAsync<T>(action)` | `Retry` で読み込み（または引っ越し）をやり直し、`StartOver` で元のファイルを退避して初期データを保存。復旧できれば `true` |

`StartOver` で退避や書き込みに失敗すると例外が返ります。保護は続くので、もう一度選択を渡せます。

**Game Managed** では、従来の `InitializeAsyncWithRecovery(callback)` も使えます。初期化を終えてから、復旧待ちのモデルごとにコールバックを呼びます。

**プレイ中**は、メインスレッドで次の状態と API を使います。

| API | 用途 |
| --- | --- |
| `IsStorageSaveBlocked` | `true` の間は復旧画面を表示する |
| `PendingStorageSaveError` | 失敗の理由。容量不足は `SavenStorageFullException` |
| `RetryPendingStorageSavesAsync()` | 再試行 |
| `CanContinueWithoutSaving` | `true` なら「セーブせずに続ける」を表示できる |
| `TryContinueWithoutSaving()` | 保存せずに続ける |

たとえば、次のメソッドをゲーム側の「もう一度セーブ」ボタンに接続します。ボタンの無効化はゲーム側で行い、結果は `IsStorageSaveBlocked` で確認します。

```csharp
public async void RetrySave()
{
    if (!SavenManager.IsStorageSaveBlocked)
        return;

    try
    {
        await SavenManager.RetryPendingStorageSavesAsync();
    }
    catch (System.Exception error)
    {
        Debug.LogException(error);
    }
}
```

アプリ復帰時の自動再試行も動くため、`IsStorageSaveBlocked` が `false` になったら画面を閉じてください。

## 文言と対応言語

標準の文言（**Dialogs → Dialog Texts** の `DefaultDialogTexts`）は、次の 32 言語に翻訳済みです。端末の言語（`Application.systemLanguage`）に合わせて表示し、対応していない言語では英語で表示します。

英語、日本語、韓国語、中国語（簡体字）、中国語（繁体字）、フランス語、ドイツ語、イタリア語、スペイン語、ポルトガル語、ロシア語、ウクライナ語、ポーランド語、オランダ語、スウェーデン語、ノルウェー語、デンマーク語、フィンランド語、チェコ語、スロバキア語、スロベニア語、ハンガリー語、ルーマニア語、ギリシャ語、トルコ語、カタルーニャ語、インドネシア語、ベトナム語、タイ語、ヒンディー語、アラビア語、ヘブライ語

文言を変えたい場合は、Dialog Texts のアセットを複製して編集し、**Dialog Texts** に設定します。

## RTL（右から左へ書く言語）の表示

標準の **Dialog Texts** にはアラビア語とヘブライ語が含まれています。表示には Presenter ごとに次の設定が必要です。設定がない場合は英語で表示します。

### Canvas Prefab（uGUI）

1. Package Manager の **+ → Install package from git URL…** で RTLTMPro（4.0.0 以降）を追加します。

   ```text
   https://github.com/hk1ll3r/RTLTMPro.git?path=/UPMPackage
   ```

2. **Saven Settings → Dialogs → RTL Text Shaper** で **RTLTMPro** を選びます。

独自の整形器を使う場合は `ISavenRtlTextShaper` を実装します。`[Serializable]` と引数なしの public コンストラクターがあれば、**RTL Text Shaper** の一覧に表示されます。コードで指定する場合は、初期化の前に `SavenManager.Register(shaper)` を呼びます。

### UI Toolkit Prefab

1. Saven Settings の警告にある **Open UI Toolkit Project Settings** を押します（**Edit → Project Settings → UI Toolkit** と同じ画面です）。
2. **Enable Advanced Text Generator** をオンにします。[Unity マニュアル](https://docs.unity.com/en-us/engine/6000.0/manual/uitoolkits/uielements/uie-work-with-text/uie-advanced-text-generator)

RTLTMPro は不要です。フォントを変える場合は、対象の言語の文字を含む動的フォントアセットを使ってください。

## 表示を確認する

**Dialog Test** では、セーブファイルを変更せずに復旧画面や容量不足の案内を試せます。

1. Package Manager の **Saven → Samples → Dialog Test** をインポートし、`DialogTest.unity` を開いて Play します。
2. **Dialog** で **Load recovery**、**Language** で **Device language** を選びます。下の **Translation** に、実際に使われる言語が表示されます。
3. **Use Saven Settings** を押すと、プロジェクトで選んだ表示方法で復旧画面が開きます。画面で選んだ操作はサンプルの下部に表示されます。

![Dialog Test で Load recovery と Device language を選び、Translation に Japanese と表示された例](../../../assets/images/dialog-test.webp)

**Canvas Prefab** と **UI Toolkit Prefab** を押すと、同じ文言をそれぞれの画面で比較できます。Canvas の確認には Input System が必要です。**Native Prompt** は `com.ishix.nativeprompt` を導入した場合に利用できます。

空き容量の案内を試すには **Dialog** を **Startup storage warning** に変更します。端末の空き容量を減らす必要はありません。[Dialog Test の詳しい使い方](https://github.com/IShix-g/Saven/blob/main/Packages/com.ishix.saven/Samples~/DialogTest/README.md)
