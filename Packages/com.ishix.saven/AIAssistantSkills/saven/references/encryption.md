# Encryption

Docs: https://saven.ishix-jp.com/encryption/

## Device keys (iOS / Android builds only)

Turn on **Window → Saven → Settings → Encrypt Local Saves** (off by default). AES-256-GCM with keys in the iOS Keychain (iOS 13+) or Android Keystore (API 23+). No key management in game code.

- Saves encrypted with a device key **cannot be read on another device**, and may not survive a reinstall. Use cloud saves for device changes.
- On iOS, changing the signing Team ID or Keychain Sharing can lose the key. Release mode warns about Team ID changes at build time.
- Turning encryption on or off in an update is safe: Saven reads the header. Off → on encrypts from the next save; on → off still needs the original key to read.
- In the Editor, a JSON **Editor Serializer Override** writes plain `.editor.json` even when encryption is on.

## Custom encryption (any platform, including the Editor)

Turn **Encrypt Local Saves** off and set a protector factory before initializing, on the main thread:

```csharp
var configuration = new SavenConfiguration();
configuration.Register<PlayerProgress>("progress.dat");
configuration.SetSaveProtectorFactory(fileName =>
{
    var keys = localKeys.LoadForFile(fileName); // your key management; must return the same keys every time
    return new CbcHmacSaveProtector(0x10000u, keys.EncryptionKey, keys.AuthenticationKey);
});
await SavenManager.InitializeAsync(configuration);
```

`ISaveProtector` requirements:

- `uint EncryptionId` must be `65536` (`0x10000`) or higher. `0` is invalid; `1`–`65535` are reserved (device keys use `1`).
- Keep the ID while the same key and method can read existing saves. Use a new ID when they can't. A mismatch throws `SavenEncryptionMismatchException` during initialization, with no automatic recovery.
- `Encrypt` / `Decrypt` must not return `null` or an empty array. The encrypted header must fit in 4096 bytes.
- Throw `InvalidDataException` for a wrong key or tampering (Saven then tries backups). Other exceptions are treated as temporary failures and stop automatic recovery.
- Authenticate the ciphertext (for example HMAC-SHA256, constant-time compare). Saven does not ship keys for custom methods.
- Combining a factory with **Encrypt Local Saves**, or returning `null` / a reserved ID, errors at initialization.

A full AES-CBC + HMAC-SHA256 example is in the docs page above.

## Cloud

The cloud transfer binary is never encrypted by Saven. Encrypt it in the game with a separate cloud key before upload, and authenticate / decrypt after download before passing it to Saven.
