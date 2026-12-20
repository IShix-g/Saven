---
title: "ScriptableObjectにセーブできない？ビルドで値が消える理由と対策"
description: "Unity Editor では ScriptableObject の値が残るのに、ビルドしたゲームでは再起動すると元に戻る。その理由と、ScriptableObject とセーブデータの役割の分け方を、コード例で解説します。"
---

所持金を ScriptableObject に入れて、Play 中に増やしてみました。Play を止めて、もう一度 Play しても所持金は増えたままです。「これでセーブできた」と思ってスマートフォン向けにビルドすると、アプリを起動し直すたびに所持金が最初の値に戻ってしまいます。

**ScriptableObject は、ビルドしたゲームでセーブデータの保存先として使えません。** アイテムの性能や敵の強さのように、開発者が用意してプレイ中は変わらないデータ（マスターデータ）の置き場所として使いましょう。プレイヤーの進行は、ファイルなどに保存します。

## 1. ScriptableObject とは

ScriptableObject は、データをアセット（プロジェクトの Assets フォルダーに置くファイル）として保存できる仕組みです。Inspector で値を設定でき、複数のシーンやオブジェクトから同じデータを参照できます。

```csharp
using UnityEngine;

[CreateAssetMenu(menuName = "Game/Wallet")]
public sealed class Wallet : ScriptableObject
{
    public int Coins = 100;
}
```

**Assets → Create → Game → Wallet** でアセットを作り、ゲーム中のスクリプトから `wallet.Coins += 50;` のように書き換えた場合を考えます。

## 2. Editor とビルドで結果が違う理由

| | Unity Editor | ビルドしたゲーム |
| --- | --- | --- |
| Play 中に値を変える | 変わる | 変わる |
| Play を止める・アプリを閉じる | **値が残る** | 値はメモリと一緒に消える |
| 次に起動したとき | 変えたあとの値 | ビルドしたときの値（100） |

Editor では、Play 中に書き換えた値が、プロジェクト内のアセットそのものに反映されます。そのため Play を止めても値が残り、プロジェクトを保存したときなどにアセットファイルにも書き込まれることがあります。

ビルドしたゲームでは、アセットはビルド時の内容で固定されています。ゲーム中に値を変えても、それは実行中のメモリ（アプリが動いている間だけ使う一時的な置き場）の上だけの変更です。アプリを終了すれば消え、次の起動ではビルドしたときの値に戻ります。

Unity のマニュアルでも、ビルドしたゲームでは ScriptableObject にデータを保存できず、開発中に設定した値を読むために使うと説明されています。[Unity の ScriptableObject の説明](https://docs.unity3d.com/ja/current/Manual/class-ScriptableObject.html)

## 3. Editor でも困ることがある

Editor では値が残るので、別の問題も起きます。

例えば、所持金の初期値を 100 にした `Wallet` アセットで何度もテストプレイをすると、アセットの値が 2,350 のように変わっていきます。気づかずにこのアセットをビルドやバージョン管理に含めると、新しく遊び始めた人の所持金が 2,350 から始まります。

テストのたびに値が変わっていたら、Play 中に ScriptableObject を書き換えているサインです。

## 4. 変わらないデータと、プレイヤーごとに変わるデータを分ける

冒頭で触れたとおり、ScriptableObject は**マスターデータ**を置くのに向いています。

一方、所持金や所持品の数のように**プレイヤーごとに変わる値**は、セーブ用のクラスにまとめてファイルに保存します。

| データの例 | 置く場所 |
| --- | --- |
| アイテムの名前、アイコン、価格 | ScriptableObject |
| 敵の最大 HP、攻撃力 | ScriptableObject |
| ステージの構成 | ScriptableObject |
| 所持金、所持しているアイテムと個数 | セーブデータ |
| クリアしたステージ、自己ベスト | セーブデータ |
| 音量などの設定 | セーブデータ（または PlayerPrefs） |

### アイテムを例に分けてみる

アイテムの情報は ScriptableObject に置き、それぞれに変わらない ID を付けます。

```csharp
using UnityEngine;

[CreateAssetMenu(menuName = "Game/Item")]
public sealed class ItemData : ScriptableObject
{
    public string Id;        // セーブで使う。公開後は変えない
    public string DisplayName;
    public Sprite Icon;
    public int Price;
}
```

セーブ用のクラスには、アイテムの ID と個数だけを持たせます。

```csharp
using System.Collections.Generic;

[System.Serializable]
public sealed class PlayerProgress
{
    public int Coins = 100;
    public List<ItemStack> Items = new();
}

[System.Serializable]
public sealed class ItemStack
{
    public string ItemId;
    public int Count;
}
```

画面に表示するときは、保存していた ID からアイテムの情報を探します。

```csharp
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public sealed class ItemCatalog : MonoBehaviour
{
    [SerializeField] List<ItemData> items; // Inspector ですべての ItemData を登録

    public ItemData Find(string id) => items.FirstOrDefault(item => item.Id == id);
}
```

セーブに ID を保存するのは、ScriptableObject への参照をファイルに保存しても、次の起動で同じアセットを指せるとは限らないためです。[JsonUtility で Sprite やプレハブを保存したとき](../jsonutility/#8-sprite-やプレハブを再起動後も参照できる)と同じ理由です。

ID で保存しておけば、アイテム名を変えたりアイコンを差し替えたりしても、プレイヤーの所持品はそのまま残ります。

## 5. セーブ用のクラスをファイルに保存する

Unity 標準の JsonUtility を使うと、次のように保存と読み込みができます。

```csharp
var path = System.IO.Path.Combine(Application.persistentDataPath, "progress.json");

// 保存
System.IO.File.WriteAllText(path, JsonUtility.ToJson(progress));

// 次の起動時に読み込む
var loaded = JsonUtility.FromJson<PlayerProgress>(System.IO.File.ReadAllText(path));
```

実際のゲームでは、初回起動でファイルがないときや、保存中にアプリが終了したときの対策も必要です。[セーブデータが消える・壊れる原因と対策](../save-data-loss/)

セーブ管理ライブラリ Saven を使う場合は、起動時にセーブ用のクラスを登録すると、読み込みと保存を任せられます。

```csharp
using Saven;

// 起動時に 1 回だけ
SavenManager.Register<PlayerProgress>("progress.dat");
SavenManager.Initialize();

// ゲーム中
var progress = SavenManager.Get<PlayerProgress>();
progress.Coins += 50;
SavenManager.Save<PlayerProgress>();
```

詳しい使い方は[保存と読み込みの基本](../getting-started/)を参照してください。

## 6. Play 中に ScriptableObject の値を変えたいとき

敵の HP のように、ScriptableObject の値を元にして、戦闘中だけ値を減らしたい場合もあります。そのときは、値をコピーして、コピーのほうを書き換えます。

```csharp
public sealed class Enemy : MonoBehaviour
{
    [SerializeField] EnemyData data; // 最大 HP などを持つ ScriptableObject
    int currentHp;

    void Start()
    {
        currentHp = data.MaxHp; // 元の値をコピーして、こちらを減らす
    }

    public void TakeDamage(int damage) => currentHp -= damage;
}
```

これなら、何度テストプレイしてもアセットの最大 HP は変わりません。

## 7. まとめ

- ビルドしたゲームでは、ScriptableObject に書き込んだ値は再起動すると元に戻る。
- Editor では値が残るため、テストプレイでアセットの初期値が変わってしまうことがある。
- ScriptableObject には変わらないデータを置き、プレイヤーごとに変わる値はセーブ用のクラスに分けてファイルに保存する。
- セーブにはアイテムなどの ID を保存し、表示するときに ID から ScriptableObject を探す。

動作の確認は、ビルドしたゲームで行います。値を変えてアプリを終了し、起動し直して値が残っているかを見てください。

どの保存方法を選ぶか迷ったら、[セーブデータの保存方法を比較](../save-methods/)も参考になります。
