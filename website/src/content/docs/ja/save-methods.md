---
title: "セーブデータの保存方法を比較"
description: "Unity の PlayerPrefs、JSON、バイナリ、SQLite をコード例で比較。MemoryPack と MessagePack の実機計測や、Easy Save 3 と Saven の使い方から、ゲームに合う保存方法を選びます。"
---

パズルゲームで、次に遊べるステージと所持コインを保存したい。最初は `PlayerPrefs` に整数を 2 つ書くだけで済みそうです。

そこに、ステージごとの星の数、初回クリア報酬、自己ベストが加わったらどうでしょう。さらに「星を 3 つ取れていないステージだけを、自己ベスト順に並べたい」という要望が来ました。

こうなると、選ぶ手がかりは **何をまとめて保存し、次にどう取り出すか** です。ステージ 12 をクリアしてコインを 100 枚受け取るゲームを例に、保存方法を比べてみましょう。

## 1. Unity のセーブにはどの方法が向いている？

データを JSON やバイナリなどの保存形式に変換する仕組みを「シリアライザ」と呼びます。

| やりたいこと | 最初に試す方法 | 開発中の確認方法 |
| --- | --- | --- |
| 音量や最高スコアを数個だけ残す | PlayerPrefs | キーを指定して値を取得する |
| 進行や所持品をまとめて保存し、中身を直接読みたい | JSON | テキストエディターでファイルを開く |
| 所持品が増え、保存時のカクつきや容量が気になる | バイナリ（MemoryPack、MessagePack） | 対応するシリアライザで読み戻す |
| 大量の記録から必要な行だけを検索・更新したい | SQLite | SQL で条件を指定して調べる |

もう一つ、ファイルの書き込みや読み込み、失敗時の復旧をどこまで自分で実装するかも決めます。ここで候補になるのが Easy Save 3 や Saven です。例えば「Saven で保存を管理し、データは MemoryPack でバイナリに変換する」という組み合わせができます。

以下のコードは、各方式で同じ進行をどう表すかに絞った例です。保存前はステージ 12、コイン 400 枚。クリア後はステージ 13、コイン 500 枚とします。

## 2. PlayerPrefs でキーごとに保存する

Unity に標準で付いている [PlayerPrefs](https://docs.unity3d.com/jp/current/ScriptReference/PlayerPrefs.html) は、文字列のキーに対して `int`、`float`、`string` の値を保存できます。

```csharp
// ステージクリア時
PlayerPrefs.SetInt("NextStage", 13);
PlayerPrefs.SetInt("Coins", 500);
PlayerPrefs.Save();

// 次回起動時。初めて遊ぶ場合はステージ 1、コイン 0 枚
int nextStage = PlayerPrefs.GetInt("NextStage", 1);
int coins = PlayerPrefs.GetInt("Coins", 0);
```

音量や言語の設定なら、必要なキーだけ読み書きできて便利です。一方、ステージごとに星の数も記録する場合は、`Stage_12_Stars` のように自分でキーの規則を決めることになります。

ここで「最初からやり直す」ボタンを作るとします。音量を残して進行だけ消すには、どのキーがゲームの進行に属するかを管理する必要があります。キーの一覧を何か所にも書き始めたら、まとめて扱うデータを 1 つのクラスにするタイミングです。

既に PlayerPrefs でゲームを公開している場合は、[以前の値を初回だけ取り込む方法](../importer/)もあります。

## 3. JSON で進行をまとめて保存する

ステージ番号とコインを同じクラスにまとめます。後半のライブラリの例でも、このクラスを使います。

```csharp
[System.Serializable]
public sealed class Progress
{
    public int NextStage = 1;
    public int Coins;
}
```

Unity 標準の [JsonUtility](https://docs.unity3d.com/jp/current/ScriptReference/JsonUtility.html) を使うと、モデルと JSON 文字列を相互に変換できます。

```csharp
var progress = new Progress { NextStage = 13, Coins = 500 };
var path = System.IO.Path.Combine(Application.persistentDataPath, "progress.json");

// 保存
string json = JsonUtility.ToJson(progress);
System.IO.File.WriteAllText(path, json);

// 書き込んだファイルを読み戻す
var loaded = JsonUtility.FromJson<Progress>(System.IO.File.ReadAllText(path));
```

[保存フォルダー](../save-data-location/)の `progress.json` を開くと、次のように読めます。

```json
{"NextStage":13,"Coins":500}
```

「ステージは進んだのに報酬が増えていない」とき、ファイルに 400 と書かれているのか、500 と書かれているのに画面では 400 と表示されるのかで、調べる場所を絞れます。

### JsonUtility で保存されない値がある

例えば `public int Coins { get; set; }` と書くと、`Coins` はプロパティになります。JsonUtility はこのプロパティを保存しません。ステージ番号をキーにした `Dictionary<int, int>` もそのままでは保存できません。

JSON を使い続けたい場合は、ステージ番号と星の数を持つクラスの配列にするか、辞書を扱える Newtonsoft.Json を検討します。[JsonUtility の失敗例と修正方法](../jsonutility/) · [保存できる値の比較](../serializers/#保存できる値)

:::caution[実際のゲームでファイルに書き込むとき]
上の例は変換結果を確認するためにファイルへ直接書いています。初回起動時はファイルがまだありません。既存ファイルの上書き中にアプリが終了することもあります。公開前に[一時ファイルとバックアップを使う方法](../save-data-loss/)と、読み込みに失敗したときの処理を決めておきましょう。
:::

## 4. バイナリで保存サイズや処理時間を抑える

ゲームの終盤になると、所持品の数が数千件に増えることがあります。実機でオートセーブのたびに操作が引っかかるなら、同じデータを別の形式に変換して比べてみましょう。

MemoryPack と MessagePack は、どちらもデータをバイト列に変換します。

<details>
<summary>MemoryPack でステージ番号とコインを変換する例</summary>

[MemoryPack](https://github.com/Cysharp/MemoryPack) ではモデルに `[MemoryPackable]` を付け、`partial` を指定します。

```csharp
using MemoryPack;

[MemoryPackable]
public partial class PackedProgress
{
    public int NextStage;
    public int Coins;
}
```

```csharp
var progress = new PackedProgress { NextStage = 13, Coins = 500 };
byte[] bytes = MemoryPackSerializer.Serialize(progress);
var loaded = MemoryPackSerializer.Deserialize<PackedProgress>(bytes);
```

</details>

<details>
<summary>MessagePack でステージ番号とコインを変換する例</summary>

[MessagePack for C#](https://github.com/MessagePack-CSharp/MessagePack-CSharp) では、例えば各フィールドに番号を割り当てます。公開後も同じ番号を同じ意味で使い、削除した項目の番号を別の項目に使い回さないようにします。

```csharp
using MessagePack;

[MessagePackObject]
public class KeyedProgress
{
    [Key(0)] public int NextStage;
    [Key(1)] public int Coins;
}
```

```csharp
var progress = new KeyedProgress { NextStage = 13, Coins = 500 };
byte[] bytes = MessagePackSerializer.Serialize(progress);
var loaded = MessagePackSerializer.Deserialize<KeyedProgress>(bytes);
```

</details>

次回の起動時にも使うには、変換したバイト列をファイルに保存します。Saven を使う場合は、保存用のクラスに属性を付けて[保存形式を設定](../serializers/)すると、変換とファイルの読み書きを任せられます。

### 所持品 10,000 件でどのくらい差が出る？

Saven の実機テストから、Pixel 3a（Android 12、IL2CPP）で所持品 10,000 件を扱った結果を抜き出しました。時間は中央値で、JSON は整形なしです。

| 変換に使ったライブラリ | サイズ | 保存時にゲームが止まる時間 | バイト列をモデルに戻す時間 |
| --- | ---: | ---: | ---: |
| JsonUtility | 680 KB | 56 ms | 58 ms |
| Newtonsoft.Json | 680 KB | 90 ms | 147 ms |
| MemoryPack | 330 KB | 10 ms | 18 ms |
| MessagePack v3 | 200 KB | 15 ms | 31 ms |

保存時はファイルの書き込みを別スレッドで行い、ゲームの処理に戻るまでを測っています。モデルに戻す時間にはファイルの読み出しや復号を含みません。詳しい測定条件は[自動セーブの実機テスト](../autosave-performance/)と[デシリアライズの実機テスト](../deserialization-performance/)を参照してください。

この条件では、ゲームが止まる時間は MemoryPack が最短で、ファイルは MessagePack が最小でした。ステージ番号とコインだけのデータで同じ差が出るとは限りません。自分のゲームで比較するときは、所持品が増えた終盤のセーブを使いましょう。

## 5. SQLite で必要な記録だけを取り出す

ステージが 1,000 個に増えたとします。起動時に全ステージの結果を読み込み、あとはメモリ上で絞り込めるなら、ここまでに紹介したファイル保存でも十分です。

一方、プレイ履歴が毎日増え続け、画面を開くたびに条件を変えて一部だけ読みたい場合は、SQLite が候補になります。Unity から利用するには、対象プラットフォームに対応した SQLite ライブラリを用意します。

例えば、クリアしたステージごとに番号、星の数、自己ベストを `stage_results` テーブルに記録しているとします。星が 3 つに届いていないステージを、クリアタイムが短い順に 10 件取り出す SQL は次のようになります。

```sql
SELECT stage_id, stars, best_time_ms
FROM stage_results
WHERE stars < 3
ORDER BY best_time_ms ASC, stage_id ASC
LIMIT 10;
```

クリア記録とコイン残高を別のテーブルで管理するなら、両方の更新を 1 つの[トランザクション](https://www.sqlite.org/transactional.html)にまとめられます。途中で片方の更新に失敗した場合は、両方を取り消せます。

その分、テーブルの設計や、アップデートで列を追加する手順も必要です。選ぶ目安は件数だけでなく、どの画面でどんな検索や更新を何度行うかです。

## 6. Easy Save 3 と Saven では書き方がどう違う？

同じ `Progress` を保存してみます。どちらもプロジェクトへの導入が済んでいる前提です。

### Easy Save 3 でキーを指定する

```csharp
// クリア時
var progress = new Progress { NextStage = 13, Coins = 500 };
ES3.Save("progress", progress);

// 次回起動時
var loaded = ES3.Load<Progress>("progress", new Progress());
```

`"progress"` というキーでオブジェクトを保存し、同じキーで取り出します。キーがない場合の初期値も読み込み時に渡せます。設定や進行をキーごとに扱いたいときにイメージしやすい書き方です。[ES3.Save](https://docs.moodkie.com/easy-save-3/es3-api/es3-methods/es3-save/)・[ES3.Load](https://docs.moodkie.com/easy-save-3/es3-api/es3-methods/es3-load/)

### Saven でモデルを登録する

Saven では、起動時に型とファイル名を登録します。次の例は `using Saven;` を追加し、[復旧ダイアログ](../dialogs/)を設定したうえで、起動処理の非同期メソッド内で実行します。

```csharp
SavenManager.Register<Progress>("progress.dat");
await SavenManager.InitializeAsync();
await SavenManager.RecoverPendingLoadsAsync();
```

初期化と復旧が終わると、ゲーム中は型を指定して現在のモデルを取得できます。ステージクリア時に、そのモデルを更新して保存します。

```csharp
var progress = SavenManager.Get<Progress>();
progress.NextStage = 13;
progress.Coins += 100;
SavenManager.Save<Progress>();
```

保存後にシーンを切り替えるなど、[書き込みの完了を待ちたい場合](../getting-started/#saveasync-で完了を待つ)は、非同期メソッド内で最後の行を `await SavenManager.SaveAsync<Progress>();` に置き換えます。`Save<Progress>()` は通常、書き込みの完了を待たずに戻ります。

登録したモデルには、[定期保存や休止時の保存](../auto-save/)をまとめて設定できます。[バックアップからの復旧](../data-safety/)や、[Editor でのセーブ内容の確認](../save-file-viewer/)も同じモデルを対象に行えます。

どちらを試すときも、正常に読み書きできることに加えて、ファイルが壊れたときに何が起きるかを確認しましょう。初めて遊ぶ人と、既存のセーブを読み込めなかった人では、ゲーム開始時に必要な案内が違います。

## 7. 自分のゲームならどう選ぶ？

冒頭のパズルゲームなら、音量は PlayerPrefs、次のステージと所持コインは同じ `Progress` にまとめます。星の数や自己ベストも毎回まとめて読むなら、まずはステージごとの記録を配列で持たせ、JSON で保存してみます。

| ゲームの例 | 検討する構成 | 選ぶ理由 |
| --- | --- | --- |
| 短いミニゲーム | PlayerPrefs | 記録するのが自己ベストと音量だけで、個別に更新できる |
| ステージ制パズル | JSON とセーブ管理ライブラリ | 開発中に報酬やクリア状況を読み比べやすく、復旧処理も試せる |
| 所持品が増え続ける RPG | MemoryPack または MessagePack とセーブ管理ライブラリ | 終盤のデータで保存時の停止時間や容量を抑えたい |
| 過去の対戦を条件検索するゲーム | プレイヤーの進行はファイル、対戦履歴は SQLite | 進行はまとめて読み、履歴は必要な試合だけ取り出せる |

迷ったときは、次の 3 つを試すと選びやすくなります。

1. **続きから遊ぶ。** ステージ 12 をクリアして再起動し、ステージ 13 が開いていてコインが 500 枚あるか確認します。
2. **終盤のデータで遊ぶ。** 所持品や履歴を増やし、実機で[プレイ中の保存](../save-on-quit/)が操作の邪魔にならないか確かめます。
3. **古いセーブで遊ぶ。** 更新前のビルドで保存し、新しいビルドで読み込みます。ステージごとの星の数を追加しても、コインが 500 枚のまま残るか確認します。

特に公開後に JSON からバイナリへ切り替える場合は、旧形式を読んで新形式へ書き出す処理が必要です。保存形式を決めたら、次のアップデートのテスト用に、実際のビルドで作ったセーブを 1 つ残しておきましょう。
