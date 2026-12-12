# 暗号化

**Window → Saven → Settings → Encrypt Saves** をオンにすると、セーブを AES-256-GCM で暗号化します（既定はオフ）。鍵は OS の安全な領域に保存されるので、アプリ側で鍵を管理する必要はありません。

| OS | 鍵の保管 |
| --- | --- |
| iOS 13 以降 | Keychain + CryptoKit |
| Android API 23 以降 | Android Keystore |

暗号化されるのは iOS・Android の Player だけです。

## Editor で確認する

Editor では暗号化されません。**Editor Serializer Override** を設定すると、Editor 専用のファイルで動作を確認できます。[シリアライザ](serializers.md#editor-だけ別の形式で保存する)

## オン・オフを切り替える

リリース後に切り替えても、既存のセーブは読み込めます。

- ファイルごとにヘッダーで暗号化の有無を判断して読み込みます。
- 次の保存から、現在の設定で書き込みます。

## 端末の鍵について

鍵は端末に結び付いています。そのため、次の場合は読み込めないことがあります。

- アプリを完全に削除して入れ直した
- 別の端末にデータを移した（OS のバックアップからの復元を含む）

鍵が見つからない場合は、バックアップからの復旧を試します。復旧できなければ、[復旧ダイアログ](dialogs.md#起動時に読み込めなかったとき)の流れになります。

### OS のバックアップから外す

暗号化したセーブが別の端末に復元されないよう、保存フォルダーを OS のバックアップ対象から外すことをおすすめします。

| OS | 方法 |
| --- | --- |
| iOS | `isExcludedFromBackup` |
| Android | `fullBackupContent` / `dataExtractionRules`（対象 API に応じて） |

### 署名の設定を変えるとき

- **iOS**：署名の Team ID や Keychain Sharing を変えると、旧バージョンの鍵にアクセスできなくなるおそれがあります。[Release モード](settings.md#release-基準値)では、Team ID の変更をビルド時に警告します。
- **Android**：R8 の Minify を有効にしても、Saven が同梱する保持ルールが適用されます。

## クラウドと組み合わせる

Saven は機種変更、アンインストール、端末の故障に備えてクラウドセーブを推奨します。iOS Keychain や Android Keystore の端末の鍵は別の端末へ移せず、その鍵で暗号化したデータは再インストール後も読めなくなることがあります。

クラウドへは `TryGetCloudSaveBinary<T>` が返す暗号化なしの転送バイナリを送ります。暗号化が必要な場合は、アプリで管理する鍵を使い、SDK で送る前の暗号化と受信後の復号をアプリ側で実装してください。[クラウドセーブとの連携](importer.md#クラウドセーブと連携する)
