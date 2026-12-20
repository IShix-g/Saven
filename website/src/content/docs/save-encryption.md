---
title: "Encrypting Save Data: How It Works and What Can Go Wrong"
description: "What to know before encrypting Unity save data: where to keep the key, why saves can become unreadable after a phone upgrade or reinstall, and how to carry progress over through the cloud. Includes Saven's settings and how to test on real devices."
---

A player who reached level 35 moves the game to a new phone. The save file and its backup are both there, yet neither will load. On the old phone, the game still continues just fine.

What happened?

If the save was encrypted with a key that only exists on the old phone, **copying every file still leaves the new phone without the key to open them.**

When you add encryption, plan two things together: how you protect saves day to day, and how players keep their progress when they switch devices.

If you use Saven, the save management library this site documents, on iOS or Android, you can jump straight to [setting up encryption and testing it on a device](#encrypting-save-data-with-saven).

## Does saving in binary protect the contents?

If you save progress as JSON, anyone can read it in a text editor:

```json
{
    "Level": 35,
    "Coins": 12800,
    "Gems": 100
}
```

Saving in a binary format such as [MemoryPack or MessagePack](../save-methods/) makes the values harder to read in a text editor. But anyone who loads it with the same format can still get the original values back.

| Operation | What it's for |
| --- | --- |
| Converting to JSON | Represents data as text |
| Converting to binary | Represents data as bytes, and depending on the format, saves time and space |
| Converting to Base64 | Lets you handle bytes as a string |
| Compression | Makes data smaller |
| Encryption | Makes contents hard to read without the key |

To protect what's in the file, pick your save format first, then encrypt the data you write to the file.

## Encryption, tamper detection, and backups

Let's use the player's coin balance to see what each one does.

| Problem | Solution | What it does |
| --- | --- | --- |
| Opening the file reveals the coin balance | Encryption | Without the key, the amount can't be read |
| The saved data was changed afterward | Tamper detection | The game can refuse to use data that was modified |
| The latest file won't load | Backup | The player continues from an earlier state that loads |

Some encryption methods do encryption and tamper detection at once. Saven's encryption on iOS and Android is one of them: when it decrypts the data, it also checks that the contents weren't modified.

Detecting tampering doesn't tell you what the correct balance was. Data can also fail to load because the file is damaged or the key doesn't match. So when you tell the player, don't assume the cause, and offer [options to reload or recover](../dialogs/).

## Where do you keep the encryption key?

Encrypting and decrypting need the same key. If the game generates a new key every launch, it can't read what it saved last time.

So should you put one shared key in the source code of the app you ship to every player? That ships the key along with the app, and if it leaks, everyone who uses that key is affected. Unity's [PlayerPrefs](https://docs.unity3d.com/ScriptReference/PlayerPrefs.html) also stores values unencrypted, so it's no place for a secret key either.

With Saven on iOS 13+ and Android API 23+, the OS manages a key that belongs to that device. Your game doesn't have to provide a key. [How each OS stores the key](../encryption/#encrypting-with-device-keys)

## When backups can't save you

Say the player from the opening saved once at level 34 and again at level 35.

```text
Key A, available only on the old phone
├─ Latest save   Level 35, encrypted with key A
└─ Backup        Level 34, encrypted with key A
```

If only the latest file is damaged, key A can still decrypt the level 34 backup. But if key A is gone, neither can be decrypted. **No matter how many backups you keep, they won't help if they're all encrypted with the key you lost.**

### Switching phones and reinstalling

A device key only works for that app on that phone. It doesn't move to a new phone, and it can be lost when the app is reinstalled. **Without any extra setup, the old save can't be read and the game starts over from default data.**

To let players continue on a new phone, also save their progress to the cloud in a form any device can read. See [What should you store in the cloud for phone upgrades?](#what-should-you-store-in-the-cloud-for-phone-upgrades)

### When you change iOS signing settings

Even on the same device, changing the Team ID used to sign the app or the Keychain Sharing settings can cut off access to the old key.

In Saven's [Release mode](../settings/#release-baseline), the build warns you if the Team ID differs from the recorded one, but the build still continues. Whenever you change signing, Keychain Sharing included, install the new build over the released version and check on a real device that old saves still load.

## What happens to existing saves if you turn on encryption after release?

With Saven, turning on encryption after release doesn't break existing saves. They load as before, and **the new setting applies from the next save.**

| Change in the update | Loading an existing save | Next save |
| --- | --- | --- |
| Off → On | Loads it unencrypted | Writes it encrypted |
| On → Off | Decrypts it with the original key | Writes it unencrypted |

"Unencrypted" here includes binary formats. **Turning encryption back off won't make up for a lost key.**

To test the migration, save 12,800 coins in the old version. Update to the new version without deleting the app, and once it loads the 12,800 coins, add 1 and save. If you see 12,801 after launching again, you've confirmed that the old format loads and that saving and reloading with the new setting both work.

## What should you store in the cloud for phone upgrades?

A file encrypted with the old phone's device key can't be decrypted on a new phone, even if you copy it to the cloud. Store progress in the cloud **in a form any device can read**.

Saven can create transfer data for moving progress to another device, and restore progress from that data. The transfer data isn't encrypted, even when encryption is on. Uploading to and downloading from the cloud is up to your game, using your service's SDK or similar.

```text
Load level 35 on the old phone
    ↓
Create transfer data with Saven, and upload it from your game
    ↓
Sign in to the same account on the new phone and download the data
    ↓
Restore level 35 from the transfer data
    ↓
Save it locally with the new phone's key
```

Protect the transfer data in the cloud in one of two ways:

| Approach | What to do | When to use it |
| --- | --- | --- |
| Store it unencrypted | Use HTTPS, and set up access control so players can only read and write their own data | Enough for most games |
| Encrypt it with a cloud key | Set up a key that works on all of the account's devices, separate from the device key | When the contents shouldn't be readable even in the cloud |

If the connection fails on the new phone, you don't yet know whether progress exists in the cloud. Make sure the game can retry the download before it uploads fresh level 1 data. [Sending and restoring cloud saves](../cloud-save/)

## Does encryption stop cheating?

Suppose a bug in your game lets the player claim a stage-clear reward twice. If the game then saves normally with 100 extra coins, that value gets encrypted and passes the check on the next launch.

A file that decrypts correctly doesn't tell you whether the player actually earned the reward.

- For **online leaderboards**, check on the server that a submitted score follows the game's rules before recording it.
- For **purchased currency**, verify purchases, prevent the same transaction from being granted twice, and manage balances on the server.

Separating on-device progress from records that affect other players or purchases makes it easier to decide what the server should manage. [Unity: managing game state on the server](https://docs.unity.com/en-us/cloud-code/3.1.0/game-state-management)

## Encrypting save data with Saven

1. In Unity, open **Window → Saven → Settings**. If you haven't created settings yet, click **Create Settings**.
2. Turn on **Save Settings → Encrypt Local Saves**. It's off by default and locked in Release mode.
3. Build for iOS or Android, save on a real device, and restart the app.

![Saven's Settings window. Set it with Encrypt Local Saves under Save Settings](../../assets/images/settings-window.webp)

In the included [Save Test sample](https://github.com/IShix-g/Saven/blob/main/Packages/com.ishix.saven/Samples~/SaveTest/README.md) (instructions in Japanese), check that the startup result shows **(AES-GCM)** and that saved values come back after a restart.

The sample saves to a different file depending on whether encryption is on. Run the migration test from the previous section with your own game's save, not the sample.

### Readable JSON in the Editor doesn't mean the setting is wrong

Encryption with the device key applies to apps built for iOS and Android. If you've turned on JSON saving in the Editor (**Editor Serializer Override**), the Editor's `.editor.json` stays unencrypted even with encryption on. To encrypt on PC or in the Editor too, see [setting up custom encryption](../encryption/#custom-encryption).

## Before you add encryption

When you encrypt save data, picture these three situations:

- A player buys a new phone
- A player deletes the app and installs it again
- An update cuts off access to the old encryption key

Can the player still continue where they left off?

**Protecting save data from other people matters. So does protecting the progress players have built up.**
