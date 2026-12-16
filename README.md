English | [日本語](README_ja.md)

![Unity](https://img.shields.io/badge/Unity-6000.0%2B-black)
![iOS 13.0+](https://img.shields.io/badge/iOS-13.0%2B-black)
![Android API 23+](https://img.shields.io/badge/Android-API%2023%2B-black)

# Hard to break, easy to inspect. Save management for Unity

<p align="center">
  <img src="./website/src/assets/saven-logo.webp" alt="Saven logo" width="324">
</p>

**Saven is a Unity plugin that stores game progress and settings on the device and loads them on the next launch.**
Register your C# classes, and Saven handles everything from loading and auto-save to recovering corrupted files.

📖 **Documentation: [ishix-g.github.io/Saven](https://ishix-g.github.io/Saven/)**

[Installation](#installation) · [Your first save](#quick-start) · [Documentation](#documentation)

<img src="website/src/assets/images/viewer-edit.gif" alt="Searching saves and editing values in the Save File Viewer" width="500">

*In the Save File Viewer, you can search save data and change values on the spot.*

## Features

- **[A few lines to set up](#quick-start)** — Register the types to save and their file names, then just call `Initialize()` at startup and `Save<T>()` when saving
- **[See inside your saves](https://ishix-g.github.io/Saven/save-file-viewer/)** — Search and edit values in the Save File Viewer. Take snapshots to jump back to the moment before a boss fight
- **[Hard to break](https://ishix-g.github.io/Saven/data-safety/)** — Files are verified after saving and recovered automatically from backups if corrupted. When storage is low, players can retry from [dialogs in 32 languages](https://ishix-g.github.io/Saven/dialogs/)
- **[Auto-save](https://ishix-g.github.io/Saven/auto-save/)** — Set saving at regular intervals and saving when the app moves to the background separately
- **[Encryption](https://ishix-g.github.io/Saven/encryption/)** — AES-256-GCM with keys from the iOS Keychain / Android Keystore. Your own encryption is supported too
- **[Cloud integration](https://ishix-g.github.io/Saven/cloud-save/)** — Send and receive saves with your SDK, and let Saven compare them with the device's data and restore
- **[Choose your save format](https://ishix-g.github.io/Saven/serializers/)** — JsonUtility / Newtonsoft.Json / MemoryPack / MessagePack v3
- **[DI support](https://ishix-g.github.io/Saven/di/)** — Inject loaded saves as `SaveState<T>` with VContainer / Reflex

**Saven alone can't protect saves 100%.** It can't prevent device failure or loss, or the app being deleted, so if you can, combine it with [cloud save](https://ishix-g.github.io/Saven/cloud-save/).

## Installation

Saven supports Unity 6.0 (6000.0) or later. Mobile targets are iOS 13.0 or later and Android API 23 or later.

1. Open **Window → Package Manager**, and choose installing from a Git URL under **+**.
2. Enter the following URL and add it.

   ```text
   https://github.com/IShix-g/Saven.git?path=/Packages/com.ishix.saven#v1
   ```

3. In **Window → Saven → Settings**, press **Create Settings**. You can start with the default settings.

To try it without writing code, import [Save Test](Packages/com.ishix.saven/Samples~/SaveTest/README.md) from **Saven → Samples** in the Package Manager and open `SaveTest.unity`.

## Quick start

In this example, the level goes up by 1 each time you press Play. You check that the level saved last time is loaded on the next launch.

Create `SaveExample.cs`, replace its contents with the following code, and add it to exactly one empty GameObject. If you use your own asmdef, add `Saven` to its references.

```csharp
using Saven;
using UnityEngine;

[System.Serializable]
public sealed class PlayerProgress
{
    public int Level = 1;
}

public sealed class SaveExample : MonoBehaviour
{
    void Start()
    {
        // Once at startup, register the type to save and its file name, then load
        SavenManager.Register<PlayerProgress>("progress.dat");
        SavenManager.Initialize();

        var progress = SavenManager.Get<PlayerProgress>();
        Debug.Log($"Loaded Level {progress.Level}");

        progress.Level++;
        SavenManager.Save<PlayerProgress>();
        Debug.Log($"Saved Level {progress.Level}");
    }
}
```

1. The first time, the Console shows "Loaded Level 1" and "Saved Level 2". Once you see them, stop Play.
2. Press Play again. If it shows "Loaded Level 2", it worked. You can also check the contents of `progress.dat` in the [Save File Viewer](https://ishix-g.github.io/Saven/save-file-viewer/#viewing).

How to add it to your game, when to save, and how to use the recovery dialog are explained [after the quick start in the documentation](https://ishix-g.github.io/Saven/#adding-it-to-your-game).

## Documentation

Usage details, settings, device benchmarks, and sample descriptions are on the documentation site.

- [Documentation (English)](https://ishix-g.github.io/Saven/)
- [ドキュメント（日本語）](https://ishix-g.github.io/Saven/ja/)

Popular pages:

- [Basics of Saving and Loading](https://ishix-g.github.io/Saven/getting-started/)
- [How Saven Protects Saves](https://ishix-g.github.io/Saven/data-safety/)
- [Settings and Release Mode](https://ishix-g.github.io/Saven/settings/)
- [Guides by goal](https://ishix-g.github.io/Saven/guides/)

## License

Saven is under the [MIT License](LICENSE.md).
