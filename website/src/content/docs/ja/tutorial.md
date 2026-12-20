---
title: "10 分でゲームのセーブ機能を作ろう"
description: Unity でコインを集めて保存し、次の起動で続きを遊びます。Save File Viewer で所持金を編集し、スナップショットから元に戻します。
---

コインを集めるミニゲームを作ります。**30 枚**集めて保存したら、Unity のエディターで所持金を **999 枚**に書き換えてみましょう。最後に、スナップショットを使って **30 枚**の時点に戻します。

Unity 6 で [Saven をインストール](../#インストール) したら、空のシーンを開いてください。クイックスタートは飛ばしても大丈夫です。

## 1. レベルと所持金を決める

Project ウィンドウの **Assets** に `CoinGame.cs` を作り、中身を次のコードに置き換えます。次の手順で Canvas にテキストとボタンを配置し、このスクリプトにつなぎます。

```csharp
using Saven;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

[System.Serializable]
public sealed class CoinProgress
{
    public int Level = 1;
    public int Coins = 0;
}

public sealed class CoinGame : MonoBehaviour
{
    [SerializeField] TMP_Text _progressText;
    [SerializeField] TMP_Text _statusText;
    [SerializeField] Button _addButton;
    [SerializeField] Button _saveButton;

    CoinProgress _progress;

    void Awake()
    {
        SavenManager.Register<CoinProgress>("coin-tutorial.dat");
        SavenManager.Initialize();
        _progress = SavenManager.Get<CoinProgress>();
    }

    void Start()
    {
        RefreshDisplay();
        _addButton.onClick.AddListener(AddCoins);
        _saveButton.onClick.AddListener(SaveCoins);
    }

    void RefreshDisplay()
    {
        _progressText.text = $"Level {_progress.Level}    Coins {_progress.Coins}";
        _statusText.text = "";
    }

    void AddCoins()
    {
        _progress.Coins += 10;
        RefreshDisplay();
    }

    async void SaveCoins()
    {
        _addButton.interactable = _saveButton.interactable = false;
        _statusText.text = "Saving...";
        try
        {
            await SavenManager.SaveAsync<CoinProgress>();
            _statusText.text = "Saved!";
        }
        catch (System.Exception error)
        {
            _statusText.text = "Save failed. Check Console.";
            Debug.LogException(error);
        }
        finally
        {
            _addButton.interactable = _saveButton.interactable = true;
        }
    }
}
```

先頭の `CoinProgress` が保存するデータです。初めて遊ぶときはレベル 1、所持金 0 枚で始まります。ボタンや「保存中」の表示は、画面を担当する `CoinGame` にまとめました。

## 2. Canvas に画面を作って起動時に読み込む

Hierarchy で **UI → Canvas** を選びます。Canvas の **Render Mode** は **Screen Space - Overlay** のままにします。ボタンの操作に使う **EventSystem** も Hierarchy にあることを確認してください。

### テキストとボタンを配置する

Canvas を右クリックして、次の 4 つをすべて Canvas の直下に作ります。初めて TextMesh Pro を使うときにインポート画面が開いたら、**Import TMP Essentials** を押してください。

| 名前 | 作成メニュー | Pos Y | 幅 × 高さ |
| --- | --- | ---: | --- |
| `ProgressText` | UI → Text - TextMeshPro | 90 | 400 × 50 |
| `AddButton` | UI → Button - TextMeshPro | 30 | 180 × 44 |
| `SaveButton` | UI → Button - TextMeshPro | -30 | 180 × 44 |
| `StatusText` | UI → Text - TextMeshPro | -90 | 400 × 50 |

- **Rect Transform** で中央のアンカーを使い、**Pos X** を 0 にして、表の **Pos Y**、**Width**、**Height** を入力します。
- `ProgressText` と `StatusText` の **Font Size** を 24 にし、**Alignment** を上下左右とも中央にします。表示内容は起動時にコードで更新します。
- 各ボタンを展開し、子の **Text (TMP)** の文字をそれぞれ **+10 Coins**、**Save** に変更します。

### スクリプトにつなぐ

1. `CoinGame.cs` を Hierarchy の **Canvas** にドラッグします。
2. Canvas の Inspector で、**Coin Game** の **Progress Text** に `ProgressText`、**Status Text** に `StatusText` をドラッグします。
3. **Add Button** に `AddButton`、**Save Button** に `SaveButton` をドラッグします。ボタンを押したときの処理は `Start()` で登録するので、Inspector の **On Click ()** は空のままで大丈夫です。
4. **File → Save As** でシーンを `CoinGame` という名前で Assets に保存します。あとで [VContainer 編](../tutorial-vcontainer/) でもこのシーンを使えます。
5. **Play** を押します。初回は Game ビューのボタンの上に **Level 1** と **Coins 0** が表示されます。

以前の所持金が表示されたら、前回のセーブを読み込めています。0 枚から試すには、Play を止めて `CoinGame.cs` の `Register` に指定したファイル名を `coin-tutorial-2.dat` など未使用の名前に変え、保存してもう一度 Play を押します。手順 5 でも変更後のファイル名を選んでください。

`Awake()` で画面に表示するデータを用意し、`Start()` で表示の更新とボタンの登録をしています。

| 呼び出し | 役割 |
| --- | --- |
| `Register<CoinProgress>` | 保存する型とファイル名 `coin-tutorial.dat` を結び付けます。 |
| `Initialize()` | ファイルがあれば読み込み、初回は新しいデータを作ります。 |
| `Get<CoinProgress>()` | ゲーム中に使うデータを受け取ります。 |

## 3. コインを 30 枚集める

**+10 Coins** を 3 回押します。押すたびに `AddCoins()` が所持金を 10 枚増やし、`RefreshDisplay()` で表示が **Coins 10 → 20 → 30** と変わります。

ここで変えたのはメモリ上の値です。Play は止めずに、次の手順でファイルに書き込みましょう。

## 4. 保存して続きを遊ぶ

1. **Save** を押し、ボタンの下に **Saved!** と表示されるまで待ちます。
2. Play を止め、もう一度 Play を押します。
3. **Coins 30** から始まれば成功です。確認したら Play を止めます。

`SaveCoins()` では `await SavenManager.SaveAsync<CoinProgress>()` で書き込みの完了を待ち、成功したときだけ **Saved!** と表示しています。

## 5. 所持金を 999 枚にする

高価なアイテムを買えるか試すときは、コインを集め直す手間を省けます。まず、今の 30 枚の状態に戻れるようにしておきます。

1. Play を止めた状態で **Window → Saven → Save File Viewer** を開き、**Save File** で `coin-tutorial.dat` を選びます。一覧に出ない場合は **Refresh** を押します。
2. **Snapshots → Create Snapshot…** を押し、タイトルに「コイン 30 枚」と入力して **Create** を押します。

![Save File Viewer の右上にある Snapshots と保存済みの一覧](../../../assets/images/viewer-snapshots.webp)

*画像の例では「Stage 1」と表示されているところに「コイン 30 枚」が並びます。*

3. **Snapshots** をもう一度押して一覧を閉じます。Viewer 上部のツールバー右端にある鍵が閉じていたら、クリックして解除します。
4. ツールバーの **Edit Mode** をオンにし、`Coins` の値を `30` から `999` に変え、Viewer の **Save** を押します。
5. Play を押し、ゲームが **Coins 999** で始まることを確認します。

## 6. スナップショットから 30 枚に戻す

1. Play を止め、Save File Viewer で同じファイルの **Snapshots** を開きます。
2. **Saved Snapshots** から「コイン 30 枚」を選び、**Restore…** を押して復元します。
3. もう一度 Play を押します。**Level 1** と **Coins 30** に戻っていれば完了です。

同じ方法で「ボス戦直前」や「アイテム購入前」の状態を残しておくと、何度でも同じ条件でテストできます。

## 自分のゲームに組み込むには

:::caution[セーブデータを読み込めなかったとき]
この例は同期の `Initialize()` を使います。バックアップからも復旧できない場合は、Console にエラーを記録し、元ファイルを退避して **Level 1**、**Coins 0** から自動でやり直します。

初期データの書き込みに成功すれば、そのままコインを集めて **Save** で保存できます。

プレイヤーに「もう一度読み込む」「はじめから遊ぶ」を選んでもらうには `InitializeAsync()` を使います。[シーンが 1 つのゲームで復旧ダイアログを使う手順](../getting-started/#シーンが-1-つのゲームで復旧ダイアログを使いたい場合) をご覧ください。
:::

:::note[セーブデータの分け方]
まずは、レベル、所持金、アイテムなど、ゲームの進行に関わるデータを 1 つのモデルにまとめることをおすすめします。

ファイルを分けると、`SaveAll()` で一括保存しても、一部のファイルだけ保存に失敗することがあります。たとえば、アイテムの購入後にゲームを再開すると、所持金は減っているのに、購入したアイテムがないという状況が起こり得ます。

音量や画面設定など、ゲームの進行とは独立して保存・復元できるデータは、必要に応じて別のモデルに分けてください。
:::

- 同じコインゲームで起動時の復旧を試すには、[VContainer 編](../tutorial-vcontainer/) に進んでください。Editor ではゲームシーンから直接 Play できます。
- 音量をゲームの進行と分けて保存するには、[保存と読み込みの基本](../getting-started/) をご覧ください。
- 一定時間ごとやアプリを離れたときに保存するには、[自動保存](../auto-save/) を設定します。
- Play 中の値と保存済みの値を見比べるには、[Save File Viewer](../save-file-viewer/) のプレビューを使えます。
