# 変更履歴

## 未リリース

- `SavenManager.IsInitialized` を公開しました。初期化が成功していれば `true` です。`WhenInitializedAsync().IsCompletedSuccessfully` の代わりに使えます。
- Importer のインターフェース名を .NET の慣例に合わせました。同期版は `ISavenImporter<T>`（旧 `ISavenSyncImporter<T>`）、非同期版は `ISavenAsyncImporter<T>`（旧 `ISavenImporter<T>`）です。
- 手動の `SaveAsync<T>()` / `SaveAllAsync()` は、再生中にファイルをバックグラウンドで書き込みます（WebGL を除く）。呼び出しから戻った時点では書き込みの完了を保証しません。シーン遷移や終了の前には `await` で完了を待ってください。
- `SavenManager` と `SavenService` に、完了を待たずに保存を依頼する `Save<T>()` / `SaveAll()` を追加しました。失敗は例外ログに記録されます。
