---
title: "暗号化"
---

iOS・Android 向けにビルドしたアプリ（Player）では、設定だけで端末の鍵を使えます。PC や Editor でも暗号化する場合は [独自の暗号化](#独自の暗号化)、端末間でデータを引き継ぐ場合は [クラウドとの併用](#クラウドと組み合わせる) を確認してください。

機種変更や公開後のアップデートを予定している場合は、コラム「[セーブデータを暗号化する方法と注意点](../save-encryption/)」で実機テストの手順も確認できます。

## 端末の鍵で暗号化する

**Window → Saven → Settings → Encrypt Local Saves** をオンにすると、セーブを AES-256-GCM で暗号化します（既定はオフ）。鍵は OS の安全な領域に保存されるので、アプリ側で鍵を管理する必要はありません。

| OS | 鍵の保管 |
| --- | --- |
| iOS 13 以降 | Keychain + CryptoKit |
| Android API 23 以降 | Android Keystore |

端末の鍵を使えるのは、iOS・Android 向けにビルドしたアプリだけです。[設定画面](../settings/#設定画面) の **Save Settings** にある項目をオンにし、[Save Test の暗号化セーブの確認](https://github.com/IShix-g/Saven/blob/main/Packages/com.ishix.saven/Samples~/SaveTest/README.md#暗号化セーブの確認) で実機でアプリを再起動した後にも読み込めるか試せます。

**端末の鍵で暗号化したセーブは、別の端末では復号できません。** 機種変更に備えるには、[クラウドセーブ](#クラウドと組み合わせる)を利用してください。

## Editor で確認する

**Editor Serializer Override** でテキスト JSON 保存を有効にすると、暗号化を使う設定でも、Editor 専用の `.editor.json` が平文で保存されます。Editor で暗号化自体を確認するときは、独自のプロテクターを登録してテキスト JSON 保存を無効にします。[シリアライザ](../serializers/#editor-だけ別の形式で保存する)

## リリース後に暗号化のオン・オフを切り替える

アプリのアップデートで暗号化のオン・オフを切り替えても、既存のセーブを引き続き読み込めます。Saven はファイルのヘッダーから暗号化の有無を判別します。

- **オフからオンにした場合**：既存の平文のセーブを読み込み、次の保存から暗号化します。
- **オンからオフにした場合**：暗号化済みのセーブを端末の鍵で復号し、次の保存から平文で書き込みます。アップデート後も[元の鍵](#端末の鍵について)にアクセスできる必要があります。

## 端末の鍵について

**元の鍵がなければ、暗号化したセーブは復号できません。** 同じ鍵で暗号化したバックアップも同様です。

- **機種変更**：OS のバックアップからセーブファイルを復元しても、元の端末の鍵は新しい端末に引き継がれません。
- **再インストール**：同じ端末でも、アプリの削除後に元の鍵を使える保証はありません。

鍵が見つからない場合、Saven は読み込めるバックアップを探します。復旧できなければ、[復旧ダイアログ](../dialogs/#起動時に読み込めなかったとき)の流れになります。

### 署名の設定を変えるとき

iOS では、署名の Team ID や Keychain Sharing を変えると、旧バージョンの鍵にアクセスできなくなるおそれがあります。[Release モード](../settings/#release-基準値)では、Team ID の変更をビルド時に警告します。

## クラウドと組み合わせる

機種変更や再インストールに備えて、元の端末でセーブを読み込めるうちに `TryGetCloudSaveBinary<T>` で転送用データを取得し、クラウドに保存します。

**Encrypt Local Saves** がオンでも、転送用データは平文です。通信には HTTPS などを使い、必要に応じて[クラウド用の鍵で暗号化](../cloud-save/#暗号化)してください。

送信と新しい端末での復元手順は、[クラウドセーブと連携する](../cloud-save/)を参照してください。

## 独自の暗号化

**Encrypt Local Saves** をオフにし、Unity のメインスレッドで `SavenConfiguration.SetSaveProtectorFactory` を呼んでから初期化します。`SavenManager.Initialize` / `InitializeAsync` はこの構成で登録したセーブにプロテクターを使います。Edit Mode では同じ構成を `SavenInitializer.Initialize` / `InitializeAsync` に渡します。Saven Settings でストアを作るオーバーロードを使ってください。

次のコード例で使う鍵管理用のオブジェクト `localKeys` を用意してください。同じファイルを次回も復号できるように、`LoadForFile` は保存時と同じ鍵を返す必要があります。`CbcHmacSaveProtector` の定義と鍵の長さは [実装例](#aes-cbc-と-hmac-sha256-の実装例) を参照してください。

```csharp
var configuration = new SavenConfiguration();
configuration.Register<PlayerProgress>("progress.dat");
configuration.SetSaveProtectorFactory(fileName =>
{
    var keys = localKeys.LoadForFile(fileName); // アプリの鍵管理で実装
    return new CbcHmacSaveProtector(0x10000u, keys.EncryptionKey, keys.AuthenticationKey);
});
await SavenManager.InitializeAsync(configuration);
```

ファクトリーは初期化時に、`Register<T>` で指定したファイル名を受け取ります。ファイルごとに対応する鍵を選んで `ISaveProtector` を返します。**Encrypt Local Saves** との併用や、`null`、利用者範囲外の ID を返す設定は初期化でエラーになります。テキスト JSON の Editor オーバーライドでは、設定を検証したうえで平文の JSON 保存を優先します。独自の暗号化は PC や Editor でも利用できます。

### プロテクターの約束

- `EncryptionId` は `65536`（`0x10000`）以上を割り当てます。`0` は使用せず、`1`〜`65535` は Saven 用の予約範囲です。端末の鍵による方式は `1` を使います。
- 同じセーブを読み書きできる鍵と方式の間は ID を維持します。鍵の切り替えや方式変更で既存のセーブが読めなくなる場合は、新しい ID を割り当てます。設定とファイルの ID が違うと `SavenEncryptionMismatchException` が発生し、書き換えやバックアップからの自動復旧に進みません。
- `Encrypt` / `Decrypt` は空の配列や `null` を返さず、暗号化したヘッダーは 4096 バイト以内に収めます。最初の暗号化・復号時に、Saven がテスト用データの往復を確認します。失敗したファイルの差し替えや、そのモデルの公開に進みません。
- 鍵の不一致や改ざんを検出したときは `InvalidDataException` を投げます。通常の読み込みでこの例外が出ると Saven がバックアップからの復旧を試みます。他の例外は一時的な読み込み失敗として扱い、元の例外を内部例外に残して自動復旧を止めます。
- Saven はファクトリーとプロテクターを Unity のメインスレッドで呼びます。保存 API と `TryGetSaveMetadata` もメインスレッドから呼んでください。

Saven は `TryGetSaveMetadata` でも復号したヘッダーの SHA-256 チェックサムを検証してから、保存回数と UTC の保存時刻を返します。鍵の不一致や改ざんによって復号結果が壊れた場合に検出できます。チェックサムに加え、暗号文には鍵を使った認証を実装してください。鍵の管理と暗号化の強さはアプリの責任です。Saven は独自方式の鍵を同梱しません。

### AES-CBC と HMAC-SHA256 の実装例

暗号化用と認証用に独立した 32 バイトの鍵を用意し、ペアとして選択します。AES-256-CBC には保存のたびに新しい IV を使います。HMAC はバージョン、IV、暗号文をまとめて認証し、復号前に固定時間比較で検証します。コードは Unity の .NET Standard 2.1 API を使います。サンプルに鍵やセーブデータは含まれません。

```csharp
using System;
using System.IO;
using System.Security.Cryptography;
using Saven;

public sealed class CbcHmacSaveProtector : ISaveProtector
{
    const byte Version = 1;
    const int BlockSize = 16;
    const int PrefixSize = 1 + BlockSize;
    const int KeySize = 32;
    const int TagSize = 32;

    readonly byte[] _encryptionKey;
    readonly byte[] _authenticationKey;

    public uint EncryptionId { get; }

    public CbcHmacSaveProtector(uint encryptionId, byte[] encryptionKey, byte[] authenticationKey)
    {
        if (encryptionId < 0x10000u)
            throw new ArgumentOutOfRangeException(nameof(encryptionId));
        if (encryptionKey == null || encryptionKey.Length != KeySize)
            throw new ArgumentException("A 32-byte AES key is required.", nameof(encryptionKey));
        if (authenticationKey == null || authenticationKey.Length != KeySize)
            throw new ArgumentException("A 32-byte HMAC key is required.", nameof(authenticationKey));
        if (CryptographicOperations.FixedTimeEquals(encryptionKey, authenticationKey))
            throw new ArgumentException("Use independent AES and HMAC keys.", nameof(authenticationKey));

        EncryptionId = encryptionId;
        _encryptionKey = (byte[])encryptionKey.Clone();
        _authenticationKey = (byte[])authenticationKey.Clone();
    }

    public byte[] Encrypt(byte[] plaintext)
    {
        if (plaintext == null || plaintext.Length == 0)
            throw new ArgumentException("The plaintext is empty.", nameof(plaintext));

        using var aes = Aes.Create();
        ConfigureAes(aes);
        aes.GenerateIV();
        using var encryptor = aes.CreateEncryptor();
        var ciphertext = encryptor.TransformFinalBlock(plaintext, 0, plaintext.Length);

        var authenticatedLength = checked(PrefixSize + ciphertext.Length);
        var packet = new byte[checked(authenticatedLength + TagSize)];
        packet[0] = Version;
        aes.IV.CopyTo(packet, 1);
        ciphertext.CopyTo(packet, PrefixSize);
        using var hmac = new HMACSHA256(_authenticationKey);
        hmac.ComputeHash(packet, 0, authenticatedLength).CopyTo(packet, authenticatedLength);
        return packet;
    }

    public byte[] Decrypt(byte[] packet)
    {
        if (packet == null || packet.Length < PrefixSize + BlockSize + TagSize ||
            (packet.Length - PrefixSize - TagSize) % BlockSize != 0)
            throw new InvalidDataException("Invalid encrypted data length.");

        var authenticatedLength = packet.Length - TagSize;
        using var hmac = new HMACSHA256(_authenticationKey);
        var expectedTag = hmac.ComputeHash(packet, 0, authenticatedLength);
        if (!CryptographicOperations.FixedTimeEquals(expectedTag, packet.AsSpan(authenticatedLength, TagSize)))
            throw new InvalidDataException("Encrypted data failed authentication.");
        if (packet[0] != Version)
            throw new InvalidDataException("Unsupported encrypted data version.");

        using var aes = Aes.Create();
        ConfigureAes(aes);
        aes.IV = packet.AsSpan(1, BlockSize).ToArray();
        using var decryptor = aes.CreateDecryptor();
        byte[] plaintext;
        try
        {
            plaintext = decryptor.TransformFinalBlock(packet, PrefixSize, authenticatedLength - PrefixSize);
        }
        catch (CryptographicException error)
        {
            throw new InvalidDataException("Authenticated data could not be decrypted.", error);
        }
        if (plaintext.Length == 0)
            throw new InvalidDataException("The plaintext is empty.");
        return plaintext;
    }

    void ConfigureAes(Aes aes)
    {
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        aes.Key = _encryptionKey;
    }
}
```
