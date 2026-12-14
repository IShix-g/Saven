# Saven Reflex Test

## 準備

- 配布パッケージを使う場合は、Package Manager の Saven → Samples で **Reflex Test** をインポートします。
- [Reflex](https://github.com/gustavopsantos/Reflex) 14.5.0 以降をインストールします。
- `Resources/ReflexSettings.asset` がなければ、Project ウィンドウの `Assets/Resources` で **Create → Reflex → Settings** を選びます。既存の設定も使えます。
- **Window → Saven → Settings** で設定アセットを作成します。標準の JSON で確認できます。
- `ReflexTest.unity` をアクティブな Build Profile の Scene List に追加し、起動時に開くシーンにします。
- iOS と Android にそれぞれビルドして実機にインストールします。Editor で試す場合は Game ビューを **9:16 Portrait** に設定します。

## 実機で確認する手順

1. **Reset test save** を押し、入力欄が空になり、`After reset: Test save reset.` が表示されることを確認します。
2. `first` を入力して **Save**、次に `second` を入力して **Save** を押します。各保存後に **Save notifications** に `1. BeforeSave` と `2. SaveCompleted: success` が順番に表示されます。
3. アプリを完全に終了して、アンインストールせずに起動し直します。起動直後に `second` と `Startup: Loaded from primary save.` が表示されることを確認します。
4. バックアップ復旧の確認では、**Save** で `first` と `second` を続けて保存し、そのまま **Corrupt primary test save** を押します。`first` と `Corrupt primary: Recovered from backup.` が表示されることを確認します。
5. **Reset test save** でテストファイルを削除し、モデルを既定値に戻します。**Reload from disk** でも保存ファイルを読み直して結果を確認できます。

## 暗号化セーブの確認

1. **Window → Saven → Settings** の **Encrypt Local Saves** をオンにして iOS・Android 向けにビルドします。テストには専用の `reflex-test-encrypted.dat` とその `.bak` を使います。
2. 上の実機確認手順を繰り返します。起動時の結果に `(AES-GCM)` が付き、再起動で最新の値、故意にメインファイルを破損させると、その場でバックアップの値が表示されます。
3. オフにしてビルドし直すと、通常のテストファイルに戻ります。暗号化モードは iOS・Android の Player で確認します。

## バックグラウンド移行時の自動保存

1. **Save on background** をオンにして、新しい値を入力します。
2. **Save** は押さず、ホーム画面へ移動してからアプリに戻ります。**Save notifications** に `1. BeforeSave` と `2. SaveCompleted: success` が表示されます。
3. アプリを終了・再起動し、入力した値が自動で読み込まれることを確認します。

トグルは起動時にオフです。

シーンの `ReflexTestInstaller` は、`InstallBindings()` でセーブの構成を用意します。`SavenManager.Initialize(configuration)` を呼び、`SavenManager.GetInitializedService()` で取得したサービスを `RegisterSaveState<ReflexTestData>(saves)` に渡して状態を登録し、画面に渡します。コントローラーの `[SourceGeneratorInjectable]` が注入コードの生成を有効にします。バックグラウンド移行と終了時の保存は Saven が処理します。リセット後も、終了時など次の保存でファイルは作り直されます。手動の再読み込みと破損テストでは、診断用にテストファイルを直接読み込みます。

テストファイルは `Application.persistentDataPath` の設定フォルダー内にある
`reflex-test.dat` と `reflex-test.dat.bak` です。Editor Override 使用時は
`reflex-test.editor.json` とそのバックアップを使います。
