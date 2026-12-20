---
title: "JsonUtilityで保存できない？よくある原因と対策"
description: "JsonUtility.ToJson が {} を返す、プロパティや Dictionary が消える、読み込むと初期値に戻る。Unity のシリアライズで値が抜ける原因を、出力される JSON と修正例で解説します。"
---

レベル 35、コイン 12,800 枚の状態でセーブしたのに、再起動すると名前だけが残っている。ファイルは作られていて、Console にエラーも出ていない。どこから調べればよいでしょうか。

まずは **ファイルに書き込む直前の JSON** を見てみましょう。

```csharp
Debug.Log(JsonUtility.ToJson(data, true));
```

ここにコインの値がなければ、何度ファイルに書き込んでも所持金は残りません。Unity がデータを JSON に変換するとき（シリアライズ）、対応していない項目はエラーが出ずに抜けることがあります。

| 症状 | 最初に確認すること |
| --- | --- |
| [一部の値だけ JSON にない](#1-名前は残るのにレベルとコインが消える) | プロパティにしていないか。[保存できる宣言の早見表](#6-privatestaticreadonly-は保存できる)も確認する |
| [所持品が消える](#2-dictionary-の中身が保存されない) | 辞書をそのまま渡していないか |
| [装備だけが抜ける](#4-入れ子のクラスに-serializable-が付いていない) | 装備のクラスにも `[System.Serializable]` があるか |
| [マップが消える](#5-多次元配列や入れ子の-list-でマップが消える) | 多次元配列や入れ子のリストを使っていないか |
| [古いセーブで追加項目の値がおかしい](#7-古いセーブにないフィールドは何になる) | 読み込み前の値が残っていないか |
| [`ToJson()` の結果が `{}` になる](#3-配列や-list-を渡すと--になる) | 配列やリストを直接渡していないか。保存対象のフィールドがあるか |
| [JSON には値があるのに画面に反映されない](#10-保存したかった値が戻るかテストする) | 読み戻した直後の値と、ゲーム側が参照しているオブジェクトを確認する |
| [Play を止めると画像やプレハブの参照が戻らない](#8-sprite-やプレハブを再起動後も参照できる) | Unity オブジェクトの参照をそのまま保存していないか |

このサイトで紹介しているセーブ管理ライブラリ Saven でも、既定の JsonUtility を使う場合は同じ制限があります。辞書やプロパティをそのまま保存したいときは、[保存形式を変更](../serializers/)できます。公開済みのゲームでは旧形式のセーブを引き継ぐ手順も必要です。

以下の例では、必要に応じて `using UnityEngine;` と `using System.Collections.Generic;` を追加してください。修正前と修正後で同じ名前のクラスは、定義を置き換えて試します。

## 1. 名前は残るのに、レベルとコインが消える

次のクラスには、名前、レベル、コインの 3 つの値があります。どれも `public` です。

```csharp
[System.Serializable]
public class PlayerData
{
    public string Name;
    public int Level { get; set; }
    public int Coins { get; set; }
}
```

```csharp
var data = new PlayerData { Name = "Hero", Level = 35, Coins = 12800 };
Debug.Log(JsonUtility.ToJson(data, true));
```

この例で JSON に入るのは名前だけです。

```json
{
    "Name": "Hero"
}
```

`Name` はフィールドで、`Level` と `Coins` はプロパティです。[Unity のシリアライザ](https://docs.unity3d.com/6000.0/Documentation/Manual/script-serialization-rules.html)が読み書きするのはフィールドです。まず、保存用のクラスを次のように変更してみます。

```csharp
[System.Serializable]
public class PlayerData
{
    public string Name;
    public int Level;
    public int Coins;
}
```

同じコードで変換すると、3 つの値がそろいます。

```json
{
    "Name": "Hero",
    "Level": 35,
    "Coins": 12800
}
```

外から値を書き換えられないようにしたい場合は、保存するフィールドと、ゲーム側から値を読むプロパティを分けられます。

```csharp
[SerializeField] private int _level = 1;
public int Level => _level;
public void LevelUp() => _level++;
```

この場合、JSON に出る名前は `_level` です。公開済みのセーブに `Level` が入っている場合は、名前を変える前に[旧データの引き継ぎ](../schema-migration/)も確認してください。

## 2. Dictionary の中身が保存されない

所持アイテムを ID で検索できるように、辞書を使ってみます。

```csharp
[System.Serializable]
public class Inventory
{
    public int Capacity = 100;
    public Dictionary<string, int> Items = new();
}
```

```csharp
var bag = new Inventory();
bag.Items["Potion"] = 10;
bag.Items["Sword"] = 1;
Debug.Log(JsonUtility.ToJson(bag));
```

JsonUtility は `Dictionary` に対応していないため、出力に残るのは所持上限だけです。

```json
{"Capacity":100}
```

### 方法 A. ID と個数を 1 組にしてリストに入れる

所持品を一覧で表示することが多いなら、保存する形をそのままゲームでも使えます。

```csharp
[System.Serializable]
public class ItemStack
{
    public string Id;
    public int Count;
}

[System.Serializable]
public class Inventory
{
    public int Capacity = 100;
    public List<ItemStack> Items = new();
}
```

```csharp
var bag = new Inventory();
bag.Items.Add(new ItemStack { Id = "Potion", Count = 10 });
bag.Items.Add(new ItemStack { Id = "Sword", Count = 1 });
Debug.Log(JsonUtility.ToJson(bag));
```

```json
{"Capacity":100,"Items":[{"Id":"Potion","Count":10},{"Id":"Sword","Count":1}]}
```

辞書で検索したい場合は、保存するときだけリストに変換できます。

<details>
<summary>方法 B（応用）ゲーム中は辞書を使い、保存時だけリストにする</summary>

アイテム ID から個数を何度も調べるなら、先ほどの `ItemStack` と [ISerializationCallbackReceiver](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/ISerializationCallbackReceiver.html) を組み合わせます。書き出す前にリストを作り、読み込んだあとに辞書を組み立てます。

```csharp
[System.Serializable]
public class Inventory : ISerializationCallbackReceiver
{
    public int Capacity = 100;
    [System.NonSerialized] public Dictionary<string, int> Items = new();
    [SerializeField] private List<ItemStack> _stacks = new();

    public void OnBeforeSerialize()
    {
        _stacks ??= new List<ItemStack>();
        _stacks.Clear();
        foreach (var pair in Items)
            _stacks.Add(new ItemStack { Id = pair.Key, Count = pair.Value });
    }

    public void OnAfterDeserialize()
    {
        Items = new Dictionary<string, int>();
        if (_stacks == null) return;

        foreach (var stack in _stacks)
        {
            if (stack == null || string.IsNullOrEmpty(stack.Id)) continue;
            Items[stack.Id] = stack.Count;
        }
    }
}
```

この例では、同じ ID が 2 回出てきたら後の個数を採用します。コールバックはメインスレッド以外で呼ばれることがあるため、ここではデータの変換だけを行い、所持品画面の更新はゲーム側で行います。

</details>

### 方法 C. 辞書に対応したシリアライザを使う

辞書を使うクラスがいくつもあり、JSON を使い続けたい場合は、[Newtonsoft.Json](https://www.newtonsoft.com/json/help/html/SerializeDictionary.htm) も候補です。最初の辞書を使った `Inventory` と `bag` なら、パッケージを追加して次のように変換できます。

```csharp
string json = Newtonsoft.Json.JsonConvert.SerializeObject(bag);
var loaded = Newtonsoft.Json.JsonConvert.DeserializeObject<Inventory>(json);
Debug.Assert(loaded.Items["Potion"] == 10);
```

以前の JSON に `Capacity` しか残っていなければ、シリアライザを切り替えても所持品の数は復元できません。切り替える前に、旧ファイルに何が入っているかを確認しましょう。

## 3. 配列や List を渡すと {} になる

```csharp
int[] scores = { 100, 200, 300 };
Debug.Log(JsonUtility.ToJson(scores)); // {}
```

[ToJson](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/JsonUtility.ToJson.html) に配列を直接渡すと、要素を並べた JSON 配列は得られません。配列や `List<int>` を保存するときは、クラスのフィールドにします。

```csharp
[System.Serializable]
public class ScoreData
{
    public int[] Scores;
}
```

```csharp
var data = new ScoreData { Scores = new[] { 100, 200, 300 } };
string json = JsonUtility.ToJson(data);
var loaded = JsonUtility.FromJson<ScoreData>(json);
Debug.Assert(loaded.Scores.Length == 3 && loaded.Scores[2] == 300);
```

```json
{"Scores":[100,200,300]}
```

外部サービスから `[100,200,300]` が届く場合、このクラスが期待する JSON とは先頭の形が違います。受け取るデータの形式を変えられない場合は、配列を直接読み込めるライブラリも検討してください。

## 4. 入れ子のクラスに Serializable が付いていない

装備欄だけが抜けたら、親クラスの定義に加えて、装備 1 件を表すクラスも確認します。

```csharp
[System.Serializable]
public class CharacterData
{
    public int Level;
    public Equipment Weapon;
}

[System.Serializable] // Equipment 側にも必要
public class Equipment
{
    public string ItemId;
    public int Durability;
}
```

`List<Equipment>` や `Equipment[]` に変更しても、要素の型に付ける `[System.Serializable]` は必要です。

## 5. 多次元配列や入れ子の List でマップが消える

`int[,]`、`int[][]`、`List<List<int>>` は、JsonUtility でそのまま保存できません。縦横のサイズが固定された盤面なら、横幅と一次元配列に分けると、座標から値を取り出せます。

```csharp
[System.Serializable]
public class Board
{
    public int Width;
    public int[] Cells;

    public int GetCell(int x, int y) => Cells[y * Width + x];
}
```

例えば横 3 マス、縦 2 マスの盤面を次のように記録します。

```json
{"Width":3,"Cells":[1,2,3,4,5,6]}
```

左上を座標 (0, 0) とすると、`GetCell(1, 1)` は配列の添字 4 にある値 5 を返します。行ごとに長さが違う場合は、3 章の `ScoreData` のように 1 行分の配列をクラスで包み、そのクラスを配列にする方法もあります。

## 6. private、static、readonly は保存できる？

同じクラスに次の宣言がある場合の早見表です。各行は独立した例です。

| 宣言 | JSON に入るか |
| --- | --- |
| `public int Level;` | 入る |
| `private int _level;` | 入らない |
| `[SerializeField] private int _level;` | 入る |
| `public int Level { get; set; }` | 入らない |
| `public static int Level;` | 入らない |
| `public readonly int Level;` | 入らない |
| `public int[] Levels;` | 入る |
| `public List<int> Levels;` | 入る |
| `public Dictionary<int, int> Levels;` | 入らない |

`[SerializeField]` を付けると、対応する型の非公開フィールドを保存できます。辞書や `static` フィールドに付けても、型や宣言に関する制限は残ります。

## 7. 古いセーブにないフィールドは何になる？

アップデートで称号を追加しました。古いセーブにはレベルしか入っていません。このとき、次の 2 通りの読み込み方を比べてみましょう。

```csharp
[System.Serializable]
public class Profile
{
    public int Level;
    public string[] TitleIds = System.Array.Empty<string>();
}
```

```csharp
const string oldJson = "{\"Level\":35}";

var fresh = JsonUtility.FromJson<Profile>(oldJson);
Debug.Log(fresh.TitleIds?.Length); // 0

var existing = new Profile { TitleIds = new[] { "champion" } };
JsonUtility.FromJsonOverwrite(oldJson, existing);
Debug.Log(existing.TitleIds.Length); // 1
```

[FromJson](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/JsonUtility.FromJson.html) は新しいインスタンスを作るので、JSON にないフィールドは宣言時の初期値のままです。この例では空配列です。

一方、[FromJsonOverwrite](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/JsonUtility.FromJsonOverwrite.html) は、JSON にないフィールドを変更しません。別のプレイヤーのセーブを同じオブジェクトに上書きすると、前のプレイヤーの称号が残る可能性があります。データを丸ごと入れ替える場面では、新しいインスタンスに読み込む方が意図を表しやすくなります。

### 読み込み後に null を補いたい場合

初期化子がない場合や、ほかのシリアライザで読み込む場合などは、配列が `null` になることがあります。ゲームで使う前に、空の配列で補っておきましょう。

JsonUtility で自分で読み込む場合は、読み込んだ直後に補います。

```csharp
using System.IO;
using UnityEngine;

[System.Serializable]
public class Profile
{
    public int Level;
    public string[] TitleIds = System.Array.Empty<string>();
}

public static class ProfileStorage
{
    static string FilePath => Path.Combine(Application.persistentDataPath, "profile.json");

    public static Profile Load()
    {
        if (!File.Exists(FilePath))
            return new Profile();

        var profile = JsonUtility.FromJson<Profile>(File.ReadAllText(FilePath));
        profile.TitleIds ??= System.Array.Empty<string>(); // null のときだけ空配列を入れる
        return profile;
    }
}
```

`??=` は値が `null` のときだけ代入するので、獲得済みの称号は残ります。

Saven で保存する場合は、`Profile` に `ISavenInitialize` を実装します。`OnSavenInitialize()` は [Saven が読み込み後に呼び出す](../getting-started/#モデルに読み込み後の初期化を追加する)ので、上の `Load()` のような処理を自分で書く必要はありません。

```csharp
using Saven;

[System.Serializable]
public class Profile : ISavenInitialize
{
    public int Level;
    public string[] TitleIds = System.Array.Empty<string>();

    public void OnSavenInitialize()
    {
        TitleIds ??= System.Array.Empty<string>();
    }
}
```

## 8. Sprite やプレハブを再起動後も参照できる？

装備品の見た目を保存するために、`public Sprite Icon;` を保存用のクラスに持たせたとします。保存直後に読み戻すテストでは、画像が表示されるかもしれません。

[JsonUtility.ToJson](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/JsonUtility.ToJson.html) は、Unity オブジェクトへの参照をそのセッション内で使うインスタンス ID として記録します。ゲームを再起動しても同じ画像やプレハブが見つかる保証はありません。

例えば、セーブには装備の ID と、そのプレイヤー固有の耐久値を残します。

```json
{"ItemId":"iron_sword","Durability":72}
```

起動時に `iron_sword` をキーにゲーム側のアイテム一覧を引き、対応するアイコンやプレハブを取得します。表示名を翻訳しても、保存に使う ID は変えずに済みます。

## 9. JsonUtility 以外を選ぶ目安

| シリアライザ | プロパティ | Dictionary | 変換結果 |
| --- | --- | --- | --- |
| JsonUtility | 対象外 | 対象外 | JSON |
| Newtonsoft.Json | 対応 | 対応 | JSON |
| MemoryPack | 対応 | 対応 | バイナリ |
| MessagePack v3 | 属性で指定 | 対応 | バイナリ |

JsonUtility は Unity 標準で使えます。ほかの 3 つは追加パッケージが必要です。MemoryPack では保存するクラスを `partial` にして `[MemoryPackable]` を付け、MessagePack v3 では `[MessagePackObject]` と各メンバーの `[Key]` を付けます。[Saven での導入手順とクラスの例](../serializers/)

フィールドが 1 つ抜けているだけなら、まず宣言を見直してみましょう。辞書の変換処理が増えてきたら Newtonsoft.Json、保存時のカクつきも気になるなら[実機での速度とサイズの比較](../save-methods/)も参考になります。公開済みのゲームで形式を変える場合は、旧形式からの移行が必要です。

## 10. 保存したかった値が戻るかテストする

最後に、1 章で修正した `PlayerData` を使い、ファイルに書く前に変換だけをテストします。Unity Test Framework の Edit Mode テストの例です。

```csharp
using NUnit.Framework;
using UnityEngine;

public class PlayerDataTests
{
    [Test]
    public void ProgressSurvivesJsonRoundTrip()
    {
        var before = new PlayerData { Name = "Hero", Level = 35, Coins = 12800 };
        string json = JsonUtility.ToJson(before);
        var after = JsonUtility.FromJson<PlayerData>(json);

        Assert.That(after, Is.Not.Null);
        Assert.That(after.Name, Is.EqualTo(before.Name));
        Assert.That(after.Level, Is.EqualTo(before.Level));
        Assert.That(after.Coins, Is.EqualTo(before.Coins));
    }
}
```

ここでコインを 0 枚にして試すと、保存されずに初期値の 0 に戻ってもテストが通ってしまいます。**初期値と区別できる値を入れて、読み戻した値と比較する**のがポイントです。

このテストが通ったら、次は実際にファイルへ保存し、ゲームを起動し直して同じ値が戻るか確認します。Saven の [Save File Viewer](../save-file-viewer/) で確認する場合は、Play を止めてから保存済みのファイルを開いてください。Play 中のプレビューには、まだ書き込まれていないメモリ上の値も表示されます。

Saven がファイルの書き込みを検証しても、変換時点で抜けたコインの値までは検出できません。ファイルが壊れていないかは[保存後の検証](../data-safety/#保存後の検証)で、保存したところから再開できるかは、値を比較するテストで確認できます。
