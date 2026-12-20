---
title: "Encryption"
---

In apps built for iOS and Android (Player), you can use the device's keys just by changing a setting. To encrypt on PC or in the Editor as well, see [custom encryption](#custom-encryption). To carry data over between devices, see [using it with the cloud](#combining-with-the-cloud).

If you expect players to switch phones or plan to update a released game, the article [Encrypting Save Data: How It Works and What Can Go Wrong](../save-encryption/) also walks through testing on real devices.

## Encrypting with device keys

Turn on **Window → Saven → Settings → Encrypt Local Saves** to encrypt saves with AES-256-GCM (off by default). The key is stored in a secure area of the OS, so your app doesn't need to manage it.

| OS | Key storage |
| --- | --- |
| iOS 13 or later | Keychain + CryptoKit |
| Android API 23 or later | Android Keystore |

Device keys are available only in apps built for iOS and Android. Turn on the item under **Save Settings** in the [settings window](../settings/#settings-window), and with [checking encrypted saves in Save Test](https://github.com/IShix-g/Saven/blob/main/Packages/com.ishix.saven/Samples~/SaveTest/README.md#暗号化セーブの確認), you can try whether saves can still be loaded after restarting the app on a real device.

**Saves encrypted with a device key can't be decrypted on another device.** To prepare for a device change, use [cloud saves](#combining-with-the-cloud).

## Checking in the Editor

If you enable text JSON saves with **Editor Serializer Override**, the Editor-only `.editor.json` is saved in plain text, even with settings that use encryption. To check the encryption itself in the Editor, register your own protector and disable text JSON saves. [Serializers](../serializers/#saving-in-a-different-format-only-in-the-editor)

## Turning encryption on or off after release

Even if an app update turns encryption on or off, existing saves can still be loaded. Saven determines whether a file is encrypted from its header.

- **When turned from off to on**: Existing plain-text saves are loaded, and they are encrypted from the next save.
- **When turned from on to off**: Encrypted saves are decrypted with the device key, and they are written in plain text from the next save. The app still needs access to the [original key](#about-device-keys) after the update.

## About device keys

**Without the original key, encrypted saves can't be decrypted.** The same goes for backups encrypted with the same key.

- **Changing devices**: Even if you restore save files from an OS backup, the original device's key is not carried over to the new device.
- **Reinstalling**: Even on the same device, there is no guarantee that the original key can be used after the app is deleted.

If the key can't be found, Saven looks for a backup it can load. If it can't recover, the [recovery dialog](../dialogs/#when-a-save-couldnt-be-loaded-at-startup) flow follows.

### When changing signing settings

On iOS, changing the signing Team ID or Keychain Sharing may make the key from older versions inaccessible. In [Release mode](../settings/#release-baseline), a change to the Team ID is warned about at build time.

## Combining with the cloud

To prepare for device changes and reinstalls, get the transfer data with `TryGetCloudSaveBinary<T>` while the save can still be loaded on the original device, and store it in the cloud.

Even if **Encrypt Local Saves** is on, the transfer data is plain text. Use HTTPS or similar for communication, and [encrypt it with a key for the cloud](../cloud-save/#encryption) if needed.

For the steps to send it and restore it on a new device, see [Cloud save integration](../cloud-save/).

## Custom encryption

Turn off **Encrypt Local Saves**, call `SavenConfiguration.SetSaveProtectorFactory` on Unity's main thread, and then initialize. `SavenManager.Initialize` / `InitializeAsync` use the protector for saves registered in this configuration. In Edit Mode, pass the same configuration to `SavenInitializer.Initialize` / `InitializeAsync`. Use the overload that creates the store from Saven Settings.

Prepare the key management object `localKeys` used in the following code example. So that the same file can be decrypted next time, `LoadForFile` must return the same keys as when saving. For the definition of `CbcHmacSaveProtector` and the key lengths, see the [implementation example](#example-implementation-with-aes-cbc-and-hmac-sha256).

```csharp
var configuration = new SavenConfiguration();
configuration.Register<PlayerProgress>("progress.dat");
configuration.SetSaveProtectorFactory(fileName =>
{
    var keys = localKeys.LoadForFile(fileName); // Implemented by your app's key management
    return new CbcHmacSaveProtector(0x10000u, keys.EncryptionKey, keys.AuthenticationKey);
});
await SavenManager.InitializeAsync(configuration);
```

During initialization, the factory receives the file name specified in `Register<T>`. Choose the key for each file and return an `ISaveProtector`. Combining it with **Encrypt Local Saves**, or returning `null` or an ID outside the user range, causes an error during initialization. With the text JSON Editor override, the settings are validated and then plain-text JSON saves take priority. Custom encryption is also available on PC and in the Editor.

### Protector requirements

- Assign an `EncryptionId` of `65536` (`0x10000`) or higher. Don't use `0`; `1`–`65535` are reserved for Saven. The device key method uses `1`.
- Keep the ID as long as the key and method can read and write the same saves. If switching keys or changing the method would make existing saves unreadable, assign a new ID. If the ID in the settings differs from the file's, `SavenEncryptionMismatchException` is thrown, and Saven doesn't proceed to rewrite the file or recover it automatically from backups.
- `Encrypt` / `Decrypt` must not return an empty array or `null`, and the encrypted header must fit in 4096 bytes. On the first encryption and decryption, Saven checks a round trip of test data. If it fails, Saven doesn't proceed to swap the file or expose that model.
- Throw `InvalidDataException` when you detect a key mismatch or tampering. If this exception occurs during a normal load, Saven tries to recover from backups. Other exceptions are treated as temporary load failures: the original exception is kept as the inner exception, and automatic recovery stops.
- Saven calls the factory and protector on Unity's main thread. Call the save APIs and `TryGetSaveMetadata` from the main thread as well.

Even in `TryGetSaveMetadata`, Saven verifies the SHA-256 checksum of the decrypted header before returning the save count and UTC save time. This detects decryption results corrupted by a key mismatch or tampering. In addition to the checksum, implement keyed authentication for the ciphertext. Key management and encryption strength are your app's responsibility. Saven does not ship keys for custom methods.

### Example implementation with AES-CBC and HMAC-SHA256

Prepare independent 32-byte keys for encryption and authentication, and select them as a pair. AES-256-CBC uses a new IV for every save. HMAC authenticates the version, IV, and ciphertext together, and is verified with a constant-time comparison before decryption. The code uses Unity's .NET Standard 2.1 APIs. The sample contains no keys or save data.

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
