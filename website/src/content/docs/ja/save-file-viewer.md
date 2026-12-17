---
title: "Save File Viewer"
---

Save File Viewer は Unity Editor 専用の機能です。**Window → Saven → Save File Viewer** から開くと、セーブファイルの内容を表示・検索・編集できます。

**保存済みの値を編集するには Play を止めます。** Play 中は [メモリ上の値をプレビュー](#play-中のプレビュー) できます。テスト用の状態を残すには [スナップショット](#スナップショット) を使います。

## 表示する

1. Play 中に一度セーブを読み込むか保存し、Play を終了します。
2. Save File Viewer を開き、ファイル名を選びます。
3. 矢印で入れ子を開いて値を確認します。

- **Option**（macOS）/ **Alt**（Windows）を押しながら矢印をクリックすると、その枝をまとめて開閉します。
- **Refresh** でファイルと一覧を読み直します。
- **Last save** に最後の保存時刻ときっかけ（手動・自動・休止時など）が、**Last recovery** に復旧の履歴が表示されます。

Viewer は Editor で読み込み・保存に成功したファイルを `Assets/Editor/SavenSaveCatalog.asset` に記録して開きます。このアセットは Git で共有できます。

### 一覧にファイルが出ないとき

まず [クイックスタート](../#クイックスタート) を Play し、「保存 Level」の表示を確認してから Play を止めて **Refresh** を押します。Editor 専用の保存形式を使っている場合は、[Editor Serializer Override](../serializers/#editor-だけ別の形式で保存する) と保存先も確認してください。

## 編集する

1. ツールバー右端の鍵が閉じている場合は、クリックしてロックを解除します。
2. 変更したい値をクリックして編集します。
3. **Save** を押して上書きします。

![Save File Viewer でフィールドを検索し、値を編集する様子](../../../assets/images/viewer-edit.gif)

| 編集できるもの | 編集できないもの |
| --- | --- |
| 文字列・数値・真偽値・enum | 配列・リストの要素数と順番 |
| 入れ子のクラス・構造体の公開フィールド | Dictionary のキー、項目の追加・削除 |
| 配列・`List<T>` の既存要素、Dictionary の値 | |

- 上書き前のファイルは `.before-edit.bak` に残ります。
- ツールバー右端の鍵で、編集・保存・スナップショットの復元と削除をロックできます。
- `JsonUtility` では、日時・GUID・Dictionary などの未対応の型は `(unsupported by JsonUtility)` と表示されます。

## 検索する

テーブル上の検索欄に、フィールド名・`player.inventory[3].count` のようなパス・型名・値を入力します。

- 大文字と小文字は区別しません。折りたたまれた項目も検索します。
- **↓** / **↑**、または Enter / Shift+Enter で結果を移動します。

## スナップショット

「ボス戦直前」のように、名前を付けてセーブを残しておけます。

![スナップショットの一覧](../../../assets/images/viewer-snapshots.webp)

*右上の **Snapshots** を開いた例です。保存済みの「Stage 1」が **Saved Snapshots** に表示されています。*

1. **Save File** 行の右端にある **Snapshots** を押します。
2. **Create Snapshot…** でタイトルを入力し、**Create** を押します。
3. 一覧の行を押すと中身が表示され、**Restore…** で復元、**Delete…** で削除できます。

復元すると、上書きされるファイルは `.before-restore.bak` に退避されます。

### コードから作る

Play 中の好きなタイミングで、メインスレッドから呼べます。ビルドしたアプリ（Player）では何もせず、すぐに完了します。

保存完了を待たずに処理を続ける場合は、次のように呼びます。失敗すると Unity Console に例外が記録されます。

```csharp
SavenManager.SaveSnapshotOnEditor<PlayerProgress>("ボス戦直前");
```

セーブファイルとスナップショットの両方が書き込まれるまで待つ場合や、例外を呼び出し側で処理する場合は、次のように呼びます。

```csharp
await SavenManager.SaveSnapshotAsyncOnEditor<PlayerProgress>("ボス戦直前");
```

## Play 中のプレビュー

Play を始めると、Viewer は **Play Mode Preview** に切り替わり、セーブファイルではなくメモリ上のモデルの値を表示します。まだ保存していない変更も確認できます。値の編集はできません。

![Play 中のプレビュー](../../../assets/images/viewer-playmode.webp)

*上部の **Preview Model** から対象を選びます。左上の **Refresh** で現在値を読み直せます。*

- **Auto Refresh** をオンにすると、1 秒ごとに値を読み直します。
- Play 中も検索とスナップショットの作成・削除ができます。復元は Play を止めてから行います。
- Play を止めると、見ていたモデルのファイルに切り替わります。

**Saven → Samples → ViewerPreview** で、Game ビューから値を変えて試せます。
