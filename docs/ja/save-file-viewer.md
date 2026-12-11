# Save File Viewer

**Window → Saven → Save File Viewer** で、保存済みのセーブを Editor 上で表示・検索・編集できます。

<img src="../images/viewer-overview.webp" alt="Save File Viewer" width="500">

*保存済みのセーブを、入れ子の構造のまま確認できます。*

## 表示する

1. Play 中に一度セーブを読み込むか保存し、Play を終了します。
2. Save File Viewer を開き、ファイル名を選びます。
3. 矢印で入れ子を開いて値を確認します。

- **Option**（macOS）/ **Alt**（Windows）を押しながら矢印をクリックすると、その枝をまとめて開閉します。
- **Refresh** でファイルと一覧を読み直します。
- **Last save** に最後の保存時刻ときっかけ（手動・自動・休止時など）が、**Last recovery** に復旧の履歴が表示されます。

Viewer は Editor で読み込み・保存に成功したファイルを `Assets/Editor/SavenSaveCatalog.asset` に記録して開きます。このアセットは Git で共有できます。

## 編集する

1. **Edit Mode** をオンにします。
2. 値を変更し、**Save** で上書きします。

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

<img src="../images/viewer-snapshots.webp" alt="スナップショットの一覧" width="500">

*名前を付けてセーブを残し、いつでもその時点に戻せます。*

1. **Save File** 行の右端にある **Snapshots** を押します。
2. **Create Snapshot…** でタイトルを入力し、**Create** を押します。
3. 一覧の行を押すと中身が表示され、**Restore…** で復元、**Delete…** で削除できます。

復元すると、上書きされるファイルは `.before-restore.bak` に退避されます。編集中の値を含めたい場合は、先に **Save** を押してください。

### コードから作る

Play 中の好きなタイミングで、メインスレッドから呼べます。Player では何もせず、すぐに完了します。

```csharp
await SavenManager.SaveSnapshotAsyncOnEditor<PlayerProgress>("ボス戦直前");
```

## Play 中のプレビュー

Play を始めると、Viewer は **Play Mode Preview** に切り替わり、メモリ上のモデルを読み取り専用で表示します。

<img src="../images/viewer-playmode.webp" alt="Play 中のプレビュー" width="500">

*Play 中は、メモリ上の現在の値をリアルタイムで確認できます。*

- **Auto Refresh** をオンにすると、1 秒ごとに値を読み直します。
- Play 中も検索とスナップショットの作成・削除ができます。復元は Play を止めてから行います。
- Play を止めると、見ていたモデルのファイルに切り替わります。

**Saven → Samples → ViewerPreview** で、Game ビューから値を変えて試せます。
