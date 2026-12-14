# Saven Save Test

## 準備

- **Window → Saven → Settings** で設定アセットを作成します。標準の JSON で確認できます。
- `SaveTest.unity` をアクティブな Build Profile の Scene List に追加し、起動時に開くシーンにします。
- iOS と Android にそれぞれビルドして実機にインストールします。Editor で試す場合は Game ビューを **9:16 Portrait** に設定します。

## 実機で確認する手順

1. **Delete test saves** を押し、`After deletion: No test save found.` を確認します。
2. `first` を入力して **Save**、次に `second` を入力して **Save** を押します。各保存後に **Save notifications** に `1. BeforeSave` と `2. SaveCompleted: success` が順番に表示されます。
3. アプリを完全に終了して、アンインストールせずに起動し直します。起動直後に `second` と `Startup: Loaded from primary save.` が表示されることを確認します。
4. バックアップ復旧の確認では、**Save** で `first` と `second` を続けて保存し、そのまま **Corrupt primary test save** を押します。`first` と `Corrupt primary: Recovered from backup.` が表示されることを確認します。
5. **Delete test saves** でテストファイルを削除します。**Reload from disk** でも保存ファイルを読み直して結果を確認できます。

## 暗号化セーブの確認

1. **Window → Saven → Settings** の **Encrypt Local Saves** をオンにして iOS・Android 向けにビルドします。テストには専用の `save-test-encrypted.dat` とその `.bak` を使います。
2. 上の実機確認手順を繰り返します。起動時の結果に `(AES-GCM)` が付き、再起動で最新の値、故意にメインファイルを破損させると、その場でバックアップの値が表示されます。
3. オフにしてビルドし直すと、通常のテストファイルに戻ります。暗号化モードは iOS・Android の Player で確認します。

## バックグラウンド移行時の自動保存

1. **Save on background** をオンにして、新しい値を入力します。
2. **Save** は押さず、ホーム画面へ移動してからアプリに戻ります。**Save notifications** に `1. BeforeSave` と `2. SaveCompleted: success` が表示されます。
3. アプリを終了・再起動し、入力した値が自動で読み込まれることを確認します。

トグルは起動時にオフです。バックアップ復旧の手順では、保存間隔を **Off** にしておくと定期保存が割り込みません。

起動時の読み込みと通常の保存には `SavenManager` を使います。Managerは終了時にも保存するため、削除したファイルは次の保存で作り直されます。手動の再読み込みと破損テストでは、診断用にテストファイルを直接読み込みます。

テストファイルは `Application.persistentDataPath` の設定フォルダー内にある
`save-test.dat` と `save-test.dat.bak` です。Editor Override 使用時は
`save-test.editor.dat` とそのバックアップを使います。
