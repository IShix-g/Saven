# ViewerPreview サンプル

Package Manager の **Saven → Samples → ViewerPreview** をインポートします。
**Window → Saven → Viewer Preview Sample** で `ViewerPreview.unity` を開きます。
現在の Saven 設定に対応する `viewer-play-preview-test` の主セーブがなければ作成します。
テストには Editor Serializer Override の **Newtonsoft.Json** または **JsonUtility** を使えます。
Editor でロードまたは保存に成功すると、ファイルは `Assets/Editor/SavenSaveCatalog.asset` に自動登録されます。

## Game ビューの編集を Viewer で確認する

1. Play を開始します。Game ビューに **Viewer Preview Test** が出ます。
2. **Turns**、**Player Name**、**Stamina**、**Ready**、**Weather** のいずれかを変更します。
3. Save File Viewer の **Refresh** を押します。**Preview Model** でテストモデルを選ぶと、変更した値が読み取り専用で表示されます。**Ready** は操作できないチェックボックス、**Weather** は操作できないプルダウンで表示されます。
4. **Auto Refresh** をオンにして、Game ビューで値をもう一度変更します。手動で Refresh を押さなくても1秒ごとに反映され、ツリーの開閉とスクロール位置が維持されることを確認します。

Game ビューで値を変えた時点ではメモリだけが変わります。**Save Runtime Value** を押すとディスクにも保存します。

## Play 中に作ったスナップショットを確認する

1. Editor で Play を開始し、Game ビューで **Turns** などの値を変更します。
2. **Create Snapshot** を押します。現在の値が保存され、**Play Snapshot · Turns 42** のように、そのときの Turns を含むタイトルで履歴に残ります。
3. Play 中は **Save File Viewer** の **Preview Model** でテストモデルを選び、**Snapshots** から保存時点の値を確認できます。同じモデルの一覧を開いたまま Game ビューから作成すると、自動で新しい行が追加されます。
4. **Delete…** は Play 中も使えます。**Snapshots** を開いたまま Play を停止すると、`viewer-play-preview-test` のセーブが選ばれ、一覧が開いた状態で復元を試せます。

## 未保存の編集とファイル削除を確認する

1. Play 停止中に Viewer でテストファイルを選び、**Edit Mode** で値を変更します。Save は押さずに Play を開始します。
2. Game ビューで値を変え、Viewer の **Refresh** でその値を確認します。
3. Play を停止すると閲覧モードに戻ります。元ファイルに変更がなければ手順 1 の未保存の編集が戻り、**Edit Mode** をオンにすると保存できます。
4. 手順 1〜2 を繰り返し、Play 中に **Save Runtime Value** または **Delete Test File on Disk** を押してから停止します。
   削除後も Play 中はメモリの値を確認できます。停止後は Save が無効になり、**Copy Pending Edits** で退避した値を取り出せます。
