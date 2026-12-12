# 設定と Release モード

**Window → Saven → Settings** で設定します。最初に **Create Settings** を押すと `Assets/Resources/SavenSettings.asset` が作られ、実行時はここから読み込まれます。

<img src="../images/settings-window.webp" alt="Saven Settings ウィンドウ" width="320">

*保存先・保存形式・暗号化・自動保存などを、1 つの画面で設定できます。*

## 設定項目

| 設定 | 初期値 | 内容 | 詳細 |
| --- | --- | --- | --- |
| Settings Mode | Development | Release にすると重要な設定をロック | [下記](#release-モード) |
| Save Folder Name | `Saven` | `Application.persistentDataPath` 配下の保存フォルダー | |
| Serializer | JSON | セーブの保存形式 | [シリアライザ](serializers.md) |
| Editor Serializer Override | None | Editor だけ別の形式で保存 | [シリアライザ](serializers.md#editor-だけ別の形式で保存する) |
| Encrypt Saves | オフ | iOS・Android でセーブを暗号化 | [暗号化](encryption.md) |
| Verify After Save | オン | 保存後にファイルを検証 | [セーブを壊さない仕組み](data-safety.md) |
| Allow Worker Deserialization | オン | 非同期初期化でワーカースレッドを使う | [基本](getting-started.md#同期と非同期の初期化) |
| Save Interval | Off | プレイ中の定期保存 | [自動保存](auto-save.md) |
| Save On Pause | オン | バックグラウンド移行時の保存 | [自動保存](auto-save.md) |
| Pause on Save Error | オン | 保存できないときにゲーム内時間を止める | [ダイアログ](dialogs.md#設定) |
| Startup Space (MB) | 50 | 起動時に空き容量を案内する基準 | [ダイアログ](dialogs.md#設定) |
| Recovery Dialog Mode | Saven Default | 復旧画面を Saven とゲームのどちらが出すか | [ダイアログ](dialogs.md) |
| Dialog Presenter | なし | ダイアログの表示方法 | [ダイアログ](dialogs.md) |

コードから設定を読む場合は `SavenSettings.LoadFromResources()` を使います。アセットがなければ `null` を返します。

アプリで独自の暗号化を使う場合は、**Encrypt Saves** をオフにして `SavenConfiguration.SetSaveProtectorFactory` で設定します。Editor のテキスト JSON 保存を有効にすると、Editor 専用ファイルが平文で保存されます。[独自の暗号化](encryption.md#独自の暗号化)

## Release モード

リリース後に保存先や保存形式を変えてしまうと、既存のセーブが読めなくなります。**Settings Mode** を **Release** にすると、次の設定が変更できなくなります。

- **Save Folder Name**
- **Serializer**（個別のオプションを含む）
- **Encrypt Saves**
- **Android Write Permission → Build Policy**

**Editor Serializer Override** と自動保存の設定は、Release でも変更できます。

- モードは `ProjectSettings/SavenEditorSettings.asset` に保存されるので、Git でチームと共有できます。
- **Development** に戻すときは確認が表示されます。モードを切り替えても設定値は変わりません。

### Release 基準値

初めて **Release** にしたとき、次の値を基準値として記録します。暗号化セーブの鍵や保存先に関わる値です。

| 項目 | 基準値と違うとき |
| --- | --- |
| iOS の Signing Team ID | ビルド時に警告します（ビルドは続行）。Keychain の鍵にアクセスできなくなるおそれがあります |
| Android の Storage Location（Unity 6.3 以降） | Android ビルドを失敗させます。基準値が未記録の場合も失敗します |

基準値を変えるときは **Settings Mode → Update Release Baseline…** で、記録値と現在値を確認して承認します。公開済みアプリで変える場合は、承認する前に旧バージョンからのアップデートで既存のセーブを読めるか、実機で確認してください。
