---
title: "スキーマの移行"
---

アップデートで保存モデルの形が変わっても、旧バージョンのセーブを読み込めるようにする仕組みです。

enum の並べ替えやステージ追加で起きる問題と、旧版からの更新テストは「[アップデートでセーブデータが壊れる？更新前に確認すること](../save-migration/)」で紹介しています。

PlayerPrefs などから初めて Saven に移す場合は [Importer](../importer/) を使います。

**ファイル名と保存形式は維持したまま**、スキーマ番号を上げて変換を登録します。変換後のデータは次の保存時に書き込まれます。複数の旧バージョンがある場合は [移行元ごとに変換を登録](#何世代も前から移行する) します。

## 例：`Gold` を `Coins` に変える

スキーマ 1 のモデルと、スキーマ 2 のモデルを用意します。

```csharp
[System.Serializable]
public sealed class ProgressV1
{
    public int Gold;
}

[System.Serializable]
public sealed class ProgressV2
{
    public int Coins;
}
```

現行のモデルを新しいスキーマ番号で登録し、旧モデルからの変換を `RegisterMigration` で登録します。

```csharp
var configuration = new SavenConfiguration();
configuration.Register<ProgressV2>("progress.dat", schemaVersion: 2);
configuration.RegisterMigration<ProgressV1, ProgressV2>(
    old => new ProgressV2 { Coins = old.Gold });
SavenManager.Initialize(configuration);
```

スキーマ 1 のセーブがあれば、起動時に `ProgressV2` へ変換されます。テスト用に旧版で `Gold = 100` を保存し、同じ保存先で新版を起動して、次のコードを初期化直後に実行します。

```csharp
var state = SavenManager.GetState<ProgressV2>();
Debug.Log($"{state.LoadStatus} / Coins = {state.Model.Coins}");
```

`Coins = 100` を確認したら、新版で保存して再起動し、同じ値が読み込めることも確認します。

## ルール

- `RegisterMigration` は、現行モデルの `Register` の後に呼びます。
- ファイル名とシリアライザは、旧バージョンと同じものを使います。
- 移行元を省略すると、直前のスキーマ（現行が 2 なら 1）から移行します。

## 何世代も前から移行する

変換は自動でつながらないため、旧スキーマごとに「現行モデルへの変換」を登録します。移行元は `fromSchemaVersion` で指定します。

```mermaid
flowchart LR
    v1["旧スキーマ 1<br/>ProgressV1"] -->|"V1 から V3 への変換"| v3["現行のスキーマ 3<br/>ProgressV3"]
    v2["旧スキーマ 2<br/>ProgressV2"] -->|"V2 から V3 への変換"| v3
    v1 -.-x|"V1 → V2 → V3 とは<br/>つながらない"| v2
```

たとえば、スキーマ 3 で所持金を `long` 型に変える場合は、次のクラスを追加します。

```csharp
[System.Serializable]
public sealed class ProgressV3
{
    public long Coins;
}
```

スキーマ 2 の登録・初期化を以下に置き換えます。

```csharp
var configuration = new SavenConfiguration();
configuration.Register<ProgressV3>("progress.dat", schemaVersion: 3);
configuration.RegisterMigration<ProgressV2, ProgressV3>(
    old => new ProgressV3 { Coins = old.Coins });
configuration.RegisterMigration<ProgressV1, ProgressV3>(
    old => new ProgressV3 { Coins = old.Gold }, fromSchemaVersion: 1);
SavenManager.Initialize(configuration);
```

## 型を変えずに値だけ直す

2 つの型引数に同じ型を指定できます。次の例では [GameSettings](../getting-started/#流れ) の音量を 0〜1 に収めます。

```csharp
var configuration = new SavenConfiguration();
configuration.Register<GameSettings>("settings.dat", schemaVersion: 2);
configuration.RegisterMigration<GameSettings, GameSettings>(old =>
{
    old.Volume = Mathf.Clamp01(old.Volume);
    return old;
});
SavenManager.Initialize(configuration);
```

## 移行のタイミングと失敗

- 読み込んだ時点では、旧ファイルはそのまま残ります。次に保存したときに、新しいスキーマで書き換わります。
- 変換が例外を投げるか `null` を返すと、同期の `Initialize()` は旧データを退避して初期データでやり直します。
- 移行の再試行やプレイヤーの選択を待つには `InitializeAsync()` を使います。失敗時は `RecoveryPending` になり、元のセーブとバックアップが保護されます。**Dialog Presenter** を設定して `RecoverPendingLoadsAsync()` を呼ぶと、[復旧ダイアログ](../dialogs/#起動時に読み込めなかったとき) を表示できます。
- 移行を登録したセーブは、ワーカースレッドではなく、初期化を呼んだスレッドで読み込みます。

[`SaveStore`](../advanced-api/#savestore) を直接使う場合は、読み込みの前に `store.RegisterMigration<ProgressV1, ProgressV2>(1, migrate)` を呼びます。
