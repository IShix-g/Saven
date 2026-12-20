---
title: "シーンを切り替えるとデータが消える？受け渡しとセーブの違い"
description: "Unity でシーンを切り替えるとスコアや所持金が 0 に戻る。static、DontDestroyOnLoad、ScriptableObject でシーン間に値を渡す方法と、アプリを閉じても残すためのセーブとの違いを解説します。"
---

タイトル画面でキャラクターを選び、ゲーム画面に切り替えたら、選んだはずのキャラクターが初期値に戻っていた。ゲーム画面で集めたコインが、リザルト画面では 0 になっていた。

Unity を始めたばかりの人がよくつまずくところです。ここでは、次の 2 つの「消える」を分けて考えます。

| 消えるタイミング | 必要なこと |
| --- | --- |
| シーンを切り替えたとき | シーン間で値を**受け渡す** |
| アプリを閉じたとき | 値をファイルなどに**セーブする** |

## 1. なぜシーンを切り替えると値が消えるのか

`SceneManager.LoadScene("Game")` で次のシーンを読み込むと、前のシーンにあった GameObject は通常すべて破棄されます。GameObject に付けたスクリプトも一緒に破棄されるので、スクリプトの変数に入れていた値も消えます。

```csharp
public sealed class CoinCounter : MonoBehaviour
{
    public int Coins; // このオブジェクトが破棄されると、値も消える
}
```

リザルト画面に同じ `CoinCounter` を置いても、新しく作られた別のオブジェクトになるので、`Coins` は 0 から始まります。

## 2. シーン間で値を受け渡す 3 つの方法

| 方法 | 手軽さ | 注意点 |
| --- | --- | --- |
| static 変数 | 簡単 | どこからでも書き換えられるので、増えすぎると管理しにくい |
| DontDestroyOnLoad | 普通 | 同じシーンに戻ると、オブジェクトが 2 つになることがある |
| ScriptableObject | 普通 | Editor では Play を止めても値が残る |

どれもシーンの切り替えでは消えませんが、**アプリを閉じれば消えます。** 次回の起動でも残したい値は、4 章のようにセーブします。

### static 変数

`static` を付けた変数は、どのオブジェクトにも属さず、アプリが動いている間ずっと残ります。

```csharp
public static class GameSession
{
    public static int SelectedCharacter;
    public static int Coins;
}
```

```csharp
// タイトル画面
GameSession.SelectedCharacter = 2;
SceneManager.LoadScene("Game");

// ゲーム画面
Debug.Log(GameSession.SelectedCharacter); // 2
```

一番手軽な方法です。ただし、どのスクリプトからでも書き換えられるので、値が増えてくると「どこで変わったのか」を追いにくくなります。

:::note[Editor で前回の値が残る場合]
Unity の **Project Settings → Editor → Enter Play Mode Settings** で、Play 開始時にスクリプトを読み込み直さない設定にしていると、前回の Play の値が static 変数に残ります。その場合は、ゲーム開始時に値を初期化してください。
:::

### DontDestroyOnLoad

`DontDestroyOnLoad` を呼ぶと、その GameObject はシーンを切り替えても破棄されなくなります。

```csharp
using UnityEngine;

public sealed class GameSession : MonoBehaviour
{
    public static GameSession Instance { get; private set; }

    public int SelectedCharacter;
    public int Coins;

    void Awake()
    {
        // タイトル画面に戻ってきたときに 2 つ目ができないようにする
        if (Instance != null)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
    }
}
```

タイトル画面に空の GameObject を置いてこのスクリプトを付け、ほかのシーンからは `GameSession.Instance.Coins` のように使います。

`Awake()` の最初の確認を書き忘れると、タイトル画面に戻るたびに `GameSession` が増え、どれの値を見ているのかわからなくなります。

### ScriptableObject

アセットとして作った ScriptableObject を、各シーンのスクリプトから Inspector で参照する方法です。

```csharp
using UnityEngine;

[CreateAssetMenu(menuName = "Game/Game Session")]
public sealed class GameSessionData : ScriptableObject
{
    public int SelectedCharacter;
    public int Coins;
}
```

複数のシーンから同じアセットを参照すれば、同じ値を読み書きできます。

ただし、Editor では Play を止めても値が残り、ビルドしたゲームでは再起動すると元に戻ります。また、どのシーンからも参照されなくなると、アセットがメモリから外れて値が元に戻ることがあります。詳しくは [ScriptableObject にセーブできない？](../scriptableobject-save/) を参照してください。

## 3. 受け渡しとセーブの違い

ここまでの方法で値を持っておける場所を「メモリ」と呼びます。アプリが動いている間だけ使う、一時的な置き場です。

| | メモリ（受け渡し） | ファイル（セーブ） |
| --- | --- | --- |
| シーンを切り替えたとき | 残る | 残る |
| アプリを閉じたとき | 消える | 残る |
| スマートフォンで別のアプリに切り替え、OS にゲームを終了されたとき | 消える | 残る |
| 読み書きの速さ | 速い | メモリより遅い |

例えば、ステージ選択画面で選んだステージ番号は、ゲーム画面に渡せれば十分です。一方、クリアしたステージや所持金は、次に遊ぶときにも残っていてほしい値なので、セーブが必要です。

| データの例 | 受け渡しだけでよい | セーブが必要 |
| --- | :---: | :---: |
| ステージ選択画面で選んだステージ番号 | ○ | |
| 今回のバトルで受けたダメージ | ○ | |
| クリアしたステージ | | ○ |
| 所持金、所持品 | | ○ |
| 音量などの設定 | | ○ |

## 4. セーブするデータを、どのシーンからでも使う

セーブが必要なデータは、セーブ用のクラスにまとめます。起動時にファイルから読み込み、ゲーム中はそのクラスをどのシーンからも使えるようにすれば、受け渡しとセーブを一度に解決できます。

```csharp
[System.Serializable]
public sealed class PlayerProgress
{
    public int Coins;
    public int ClearedStage;
}
```

自分で作る場合は、`DontDestroyOnLoad` や static 変数でこのクラスを持っておき、起動時に読み込み、ステージクリア時などにファイルへ書き込みます。ファイルへの書き込み方は[セーブデータの保存方法を比較](../save-methods/)で紹介しています。

### Saven を使う場合

セーブ管理ライブラリ Saven では、起動時にセーブ用のクラスを登録して読み込むと、どのシーンからでも `SavenManager.Get<T>()` で同じデータを取得できます。シーンを切り替えても、読み込んだデータはそのまま残ります。

最初に読み込まれるシーン（タイトル画面など）で、1 回だけ登録と読み込みを行います。

```csharp
using Saven;
using UnityEngine;

public sealed class Boot : MonoBehaviour
{
    void Awake()
    {
        SavenManager.Register<PlayerProgress>("progress.dat");
        SavenManager.Initialize(); // 保存済みのデータを読み込む
    }
}
```

ゲーム画面でもリザルト画面でも、同じように取得して使います。

```csharp
// ゲーム画面: コインを拾ったとき
SavenManager.Get<PlayerProgress>().Coins += 10;

// ゲーム画面: ステージをクリアしたとき
var progress = SavenManager.Get<PlayerProgress>();
progress.ClearedStage = 3;
SavenManager.Save<PlayerProgress>(); // ファイルに保存する

// リザルト画面
Debug.Log(SavenManager.Get<PlayerProgress>().Coins);
```

`Register` と `Initialize` は、起動時に 1 回だけ呼びます。この例の `Initialize()` は、セーブを読み込めなかったときに初期データで始めます。プレイヤーに選んでもらう方法は[同期と非同期の初期化](../getting-started/#同期と非同期の初期化)を参照してください。また Editor でゲーム画面から直接 Play すると、タイトル画面での読み込みが行われません。対処方法は[Editor でゲームシーンから直接 Play する](../getting-started/#editor-でゲームシーンから直接-play-する)を参照してください。

## 5. まとめ

- シーンを切り替えると、前のシーンの GameObject と一緒に変数の値も消える。
- シーン間で値を渡すだけなら、static 変数、DontDestroyOnLoad、ScriptableObject が使える。
- どの方法も、アプリを閉じれば値は消える。次の起動でも残したい値はセーブする。
- セーブするデータは 1 つのクラスにまとめ、起動時に読み込んで、どのシーンからも同じものを使う。

値が消えたときは、まず「シーンを切り替えたときに消えたのか」「アプリを閉じたときに消えたのか」を確かめてください。どちらかによって、直す場所が変わります。

アプリを閉じるときにだけ保存している場合は、スマートフォンで保存されないことがあります。[アプリ終了時にセーブするのは危険？](../save-on-quit/)も確認してください。
