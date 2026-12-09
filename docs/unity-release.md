# Unity パッケージのテストとリリース

## 開発用テスト

新しくチェックアウトしたプロジェクトでは、NuGet for Unity が `Assets/packages.config` を使って依存パッケージを復元します。復元が必要な場合は Unity の **NuGet → Restore Packages** を選びます。

開発用プロジェクトの `Assets/Tests/EditMode` に Edit Mode テストがあります。
Unity の Test Runner の **EditMode** タブで `Saven.Tests.EditMode` を実行するか、
**Window → Saven → Release → Run Edit Mode Tests** を選びます。
リリース画面で実行するテストは同期 NUnit テスト（`[Test]` または `[TestCase]`）として追加します。

**Window → Saven → Release → Sync Samples to Package** で、`Assets/Samples` のうち、
フォルダ直下に `Saven.*.asmdef` があるサンプルをパッケージの `Samples~` に反映できます。確認画面にはコピー・更新する件数と、
配布先から削除する件数が表示されます。開発用サンプルはそのまま残ります。

新しいサンプルを追加するときは、`package.json` の `samples` に表示名、説明、パスを登録します。
照合テストはフォルダーから対象を検出し、ファイル（シーンと `.meta` を含む）の一致と登録漏れを確認します。
`SaveTest` の開発用URPカメラ設定は、配布版を作るときに除外します。

## リリース手順

1. 開発用 Unity プロジェクトで **Window → Saven → Release** を開き、次のバージョンを入力します。
2. **Dry Run** で確認し、**Prepare Release** を押すと Edit Mode テストが実行され、全件成功した場合に `package.json` が更新されます。**Save Test** を実機で開き、[サンプルの手順](../Packages/com.ishix.saven/Samples~/SaveTest/README.md)に沿って再起動後の読み込みとバックアップ復旧を確認します。
3. リリース対象の変更をコミットします。リポジトリのルートで `scripts/release-unity-tag 0.1.1 --dry-run` を実行し、対象コミットを確認してから `--dry-run` を外してローカルタグを作成します。`0.1.1` は対象バージョンに置き換えます。このコマンドには Python 3 と Git が必要です。
4. 公開するときは `git push origin refs/tags/0.1.1` で対象タグを送信し、GitHub の Releases でそのタグを選んでリリースを作成します。Unity の Git URL には `?path=/Packages/com.ishix.saven#0.1.1` を付けます。

GitHub Actions から公開する場合も、タグには `0.1.1` のようなバージョン番号を使います。手動実行では **Manual Release (Merge to Default)** の `tag` に番号を入力します。PR 経由では、既定ブランチにマージする PR のタイトルに `Release 0.1.1` のように番号を含めます。リリースノートは GitHub が自動生成します。手動の `dry-run` ではバージョン更新とマージを確認できます。
