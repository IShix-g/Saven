---
title: "セーブデータの一部だけを渡す"
---

通常は `SaveState<T>` だけで十分です。セーブデータの一部だけをクラスに渡したいときは、任意で `SaveStatePart<T>` を使えます。DI コンテナがなくても使えます。

## どんなときに使うか

所持アイテムを管理する `InventoryService` には、レベルなどの情報は必要ありません。そんなときはアイテムだけを渡せます。

ここでは、[概要ページの `PlayerProgress`](../#クイックスタート) に `Items` を追加した例を使います。セーブデータ全体が `PlayerProgress` で、所持アイテムの `ItemDatas` はその一部です。

```csharp
[System.Serializable]
public sealed class PlayerProgress
{
    public int Level = 1;
    public ItemDatas Items = new ItemDatas();
}

[System.Serializable]
public sealed class ItemDatas
{
    public int Count;
}
```

## DI なしで使う

`SaveStatePart<ItemDatas>` は、現在の所持アイテムを参照するための窓口です。`InventoryService` はこれをコンストラクターで受け取って保持し、アイテムが必要なときに `.Model` を読みます。`PlayerProgress` の型を知る必要はありません。

```csharp
using Saven;

public sealed class InventoryService
{
    readonly SaveStatePart<ItemDatas> _items;

    public InventoryService(SaveStatePart<ItemDatas> items) => _items = items;

    public ItemDatas Items => _items.Model;
}
```

渡す側では、[Saven の初期化](../getting-started/#流れ)が終わった後に `GetState` で進行データの状態を取得し、`GetPart` で `Items` を選びます。

```csharp
var saves = SavenManager.GetInitializedService();
var state = saves.GetState<PlayerProgress>();
var items = state.GetPart(player => player.Items);
var inventory = new InventoryService(items);
```

## 保存の単位

アイテムの値は変更できます。保存するときは、これまでどおり `PlayerProgress` 全体を保存します。アイテム専用のファイルは作られません。

```csharp
inventory.Items.Count++;
SavenManager.Save<PlayerProgress>(); // Level も Items もまとめて保存される
```

## VContainer / Reflex で登録する

コンテナを使う場合は、上の例のように手動で `InventoryService` を作る代わりに、[VContainer](../di/#vcontainer) または [Reflex](../di/#reflex) の登録処理に次の行を追加します。両方のコンテナで同じ書き方です。`saves` は、登録処理の中で `SavenManager.GetInitializedService()` から取得したものです。

```csharp
builder.RegisterSaveStatePart<PlayerProgress, ItemDatas>(saves, player => player.Items);
```

`InventoryService` も、リンク先の `PlayerProgressService` と同じ方法で登録します。

- `RegisterAllSaveStates` は子モデルを自動登録しません。
- 同じ子型を複数登録すると、コンストラクター引数の型だけでは区別できません。

## ほかの取得方法

初期化後は、`SavenService` または `SavenManager` から直接取得することもできます。どちらか一方を使います。

```csharp
var fromService = saves.GetStatePart<PlayerProgress, ItemDatas>(player => player.Items);
var fromManager = SavenManager.GetStatePart<PlayerProgress, ItemDatas>(player => player.Items);
```

## 注意点

- 取得するたびに新しい `SaveStatePart` が作られます。`.Model` を読むたびに、現在の親モデルに対してセレクター（`player => player.Items`）を実行します。リセットや復元の後も、同じ `SaveStatePart<ItemDatas>` から最新のアイテムを取得できます。一方、`.Model` から取り出しておいた `ItemDatas` は元のインスタンスのままです。
- セレクターは親が保持する子の参照を返すようにします。戻り値が null の場合はそのまま返し、セレクターの例外は読み取り元へ伝わります。セレクター自体が null の場合は、取得・登録時に `ArgumentNullException` が発生します。
- `LoadStatus`、`FilePath`、`HasSaveFile()` は親の状態を返します。`BeforeSave`、`SaveCompleted`、`ResetCompleted`、`Reloaded` は親の保存などの操作に応じて発火します。`Items` を直接差し替えるだけでは発火しません。

## Edit Mode テスト

アイテムを差し替えた後も、同じ `InventoryService` から新しいアイテムを取得できることを確認します。コンテナやシーンの準備は不要です。

以下は NUnit のテストメソッド内の例です。必要な `using` と、一時フォルダー `testDirectory` の用意・削除は [DI 連携の Edit Mode テスト](../di/#edit-mode-テスト) と同じです。

```csharp
var configuration = new SavenConfiguration(saveDirectoryRoot: testDirectory);
configuration.Register<PlayerProgress>("progress.dat");
var saves = SavenInitializer.Initialize(configuration);

var state = saves.GetState<PlayerProgress>();
var inventory = new InventoryService(state.GetPart(player => player.Items));
var original = inventory.Items;
Assert.That(original, Is.SameAs(state.Model.Items));

state.Model.Items = new ItemDatas();

Assert.That(inventory.Items, Is.SameAs(state.Model.Items));
Assert.That(inventory.Items, Is.Not.SameAs(original));
```
