---
title: "Where Does Unity Store Save Data? Locations by OS"
description: "Find Application.persistentDataPath on Windows, macOS, iOS, and Android. Learn how Android's internal and external storage work, how Write Permission differs from Storage Location, and how to keep an update from moving your players' saves."
---

The folder Unity games usually save files to is given by `Application.persistentDataPath`. Find your platform in the [table of save locations by OS](#save-locations-by-os).

Saven, the save management library this site documents, saves to a `Saven` folder inside it by default. This page also covers [Saven's file names and how to inspect them in the Editor](#where-are-savens-save-files).

In a game that's already released, changing the save location setting can make existing saves impossible to find. Before changing anything, check the actual path.

## How to find the save location

When you save game progress to a file in Unity, `Application.persistentDataPath` is the usual choice. Add this script to an active GameObject in your scene and run it to log the folder.

```csharp
using UnityEngine;

public sealed class SaveLocationCheck : MonoBehaviour
{
    void Start()
    {
        Debug.Log($"persistentDataPath = {Application.persistentDataPath}");
    }
}
```

In the Editor, Play Mode logs a path on your development PC. **To see where a phone saves, run a build on that device and check the device's log.** On Android, search for `persistentDataPath` in Android Studio's Logcat.

This tells you the folder for your files. The file names and subfolders come from your saving code. For example, with the code below, look for `progress.json` in a `Saves` folder under the logged path.

```csharp
var path = System.IO.Path.Combine(
    Application.persistentDataPath, "Saves", "progress.json");
```

Values saved with `PlayerPrefs.SetInt()` and similar methods live somewhere else: the registry on Windows and SharedPreferences on Android, for example. [Unity's PlayerPrefs reference](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/PlayerPrefs.html)

## Save locations by OS

Typical paths, based on [Unity's persistentDataPath reference](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Application-persistentDataPath.html). The parts in angle brackets depend on your project and device.

| Platform | Example path |
| --- | --- |
| Windows (Editor and standard PC builds) | `%USERPROFILE%\AppData\LocalLow\<CompanyName>\<ProductName>` |
| macOS | `~/Library/Application Support/unity.<CompanyName>.<ProductName>` |
| iOS | `/var/mobile/Containers/Data/Application/<GUID>/Documents` |
| Android (app-specific folder on external storage) | `/storage/emulated/<user ID>/Android/data/<package name>/files` |
| Android (app-specific folder on internal storage) | `/data/user/0/<package name>/files` or similar |

Paths vary by device and settings. If you hard-code a path from this table, the game may only work on your own device. Build the path from `Application.persistentDataPath` every time you save or load.

## Opening the folder on Windows and macOS

### Windows

**Example path**

```text
%USERPROFILE%\AppData\LocalLow\<CompanyName>\<ProductName>
```

Paste `%USERPROFILE%\AppData\LocalLow` into File Explorer's address bar and press Enter. Then open the folders named after **Company Name** and **Product Name** from Unity's **Edit → Project Settings → Player**.

`%APPDATA%` usually opens `Roaming`, not `LocalLow`. If you can't find your company's folder, make sure you're in `LocalLow`.

### macOS

**Example path**

```text
~/Library/Application Support/unity.<CompanyName>.<ProductName>
```

In Finder, press **Shift + Command + G** and enter `~/Library/Application Support/`. Then open the `unity.<CompanyName>.<ProductName>` folder inside it.

## Checking save files on iOS

**Example path**

```text
/var/mobile/Containers/Data/Application/<GUID>/Documents
```

iOS gives each app its own data area. The `<GUID>` part of the path can change, so don't store full paths in your save data. Build them from `Application.persistentDataPath` on every launch.

If you can connect a development iPhone to your Mac and download the app's data container from Xcode, look here:

- If you used **Download Container** in **Window → Devices and Simulators** and got an `.xcappdata` file, right-click it in Finder, choose **Show Package Contents**, and open `AppData/Documents`.
- If you downloaded a folder named after the bundle ID from [Xcode 27's Device Hub](https://developer.apple.com/documentation/xcode-release-notes/xcode-27-release-notes), look in its `Documents` folder.

## Why Android save locations are confusing

**Example path (app-specific folder on external storage)**

```text
/storage/emulated/0/Android/data/<package name>/files
```

**Example path (app-specific folder on internal storage)**

```text
/data/user/0/<package name>/files
```

Even on a phone with no SD card, your game uses one or the other depending on its settings.

### Why "external storage" when there's no SD card?

On Android, "external storage" also includes part of the device's built-in storage that's presented as external. That's why phones without an SD card still use `/storage/emulated/0/`.

The other thing to know is that external storage also has a folder just for your game.

```text
Android device (user ID 0)
├─ Internal storage
│  └─ App-specific  /data/user/0/com.example.game/files/
└─ External storage (may be built-in storage)
   ├─ App-specific  /storage/emulated/0/Android/data/com.example.game/files/
   └─ Shared        /storage/emulated/0/Download/ and so on
```

| Area | How to get it on Android | When to use it |
| --- | --- | --- |
| Internal app-specific | `getFilesDir()` | Game progress that must be available even when external storage isn't |
| External app-specific | `getExternalFilesDir(null)` | Files only your app uses. May become unavailable if the media is removable |
| Shared | The system file picker, etc. | Export files where the player picks the location |

App-specific files are deleted when the app is uninstalled, on both internal and external storage. A save on external storage isn't a backup that survives a reinstall. [Android: app-specific storage](https://developer.android.com/training/data-storage/app-specific)

### The game can read the save, but a file manager can't see it

Since Android 4.4 (API 19), apps don't need storage permissions to read and write their own app-specific folder on external storage. On Android 11 and later, however, file manager apps are restricted from opening anything under `Android/data/`. [Android: file access restrictions](https://developer.android.com/training/data-storage/shared/documents-files)

So even if a file manager can't open the folder, the game may be saving just fine. Before adding permissions, check these on a development build:

1. Log the full path passed to your saving code in Logcat.
2. Confirm the write succeeded, then restart the game.
3. Check that the path used for loading matches the one used for saving, and that the saved values come back.

For debuggable development builds, Android Studio's [Device Explorer](https://developer.android.com/studio/debug/device-file-explorer) also works. For internal storage, look in `data/data/<package name>/files`. Release builds don't let you browse an app's internal storage freely.

### What do Unity's settings change?

In **Edit → Project Settings → Player**, select Android and open **Other Settings**. Several options look alike, so pick the one that matches what you want to change.

| Setting | What it decides |
| --- | --- |
| Install Location | Where you'd prefer the app itself to be installed |
| Write Permission | Whether to request permission to write to external storage |
| Storage Location (may appear as Data Location) | Whether app data goes on internal or external storage |

Unity 6.0's [persistentDataPath reference](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Application-persistentDataPath.html) lists `getExternalFilesDir` as the usual save location on Android. In [Unity 6.3's Android Player settings](https://docs.unity.com/en-us/engine/6000.3/manual/platform-specific/android/getting-started/class-player-settings), Storage Location offers these options:

- **Prefer External** uses external storage when it's available and falls back to internal storage when it isn't.
- **Force Internal** always uses internal storage. It suits data the game still needs if external storage is removed mid-game.

**Even with Write Permission set to Internal, Prefer External can put saves in the external app-specific folder.** And switching Write Permission to External (SDCard) doesn't move existing save files there.

## What happens if an update changes the save location?

Say a player reached level 35 in version 1.0. During development of 1.1, you switch from Prefer External to Force Internal, and on their device the save location actually changes.

```text
Where 1.0 saved (external)
/storage/emulated/0/Android/data/com.example.game/files/Saven/progress.dat
└─ Level 35

Where 1.1 looks (internal)
/data/user/0/com.example.game/files/Saven/progress.dat
└─ File not found
```

The old file is still there, but a game that only checks the new location sees a first launch. If it then saves level 1, the player ends up with two saves with the same file name and different progress.

### Test with an in-place update before release

1. Install the current release on a test device and save a state that's easy to tell apart from the defaults, such as level 35 and 12,800 coins. Restart and check that the values come back.
2. **Without uninstalling or clearing data**, update to the new build with the same package name and a compatible signature.
3. On the new build's first launch, check where it loads from and what progress it shows before any default values get auto-saved. If the values don't come back, compare the old and new save folder, subfolder names, and file names.
4. Once level 35 is back, add 1 coin and save. Restart and check for 12,801 coins. This also catches bugs where migration overwrites new data with old data on every launch.

If the change was a mistake, revert the setting before release. If you do need to move the save location, your migration must read the old file, save it to the new location, and read it back to verify. If the old file can't be read, don't save default values yet, so the migration can be retried.

## Catching Android setting mistakes with Saven

Saven's **Window → Saven → Settings** has separate checks for the permission and the storage location.

### Detecting an unneeded external write permission

Saven doesn't need Write Permission set to External (SDCard). If nothing else in your game needs it, set it to **Internal**, and set Saven's **Android Write Permission → Build Policy** to **Error**. That way, you'll notice if it ever gets switched back to External.

<details>
<summary>Build Policy options and the default chosen on install</summary>

| Build Policy | When Write Permission is External (SDCard) |
| --- | --- |
| Error | The Android build fails |
| Warning | Logs a warning and continues the build |
| Allow External | Continues the build without a Saven warning |

If the project was already set to External the first time Saven loaded this setting, Saven respects it and picks **Allow External**. Even in projects that already use Saven, check the current value once. Changing Build Policy doesn't change Unity's permission setting.

</details>

### Failing the build when the storage location differs from release

In Unity 6.3 and later, **Android Storage Location → Current setting** shows the current value. Once you've confirmed the settings you release with, switch **Settings Mode** to **Release** for the first time, and Saven records that value as the baseline.

![Saven settings in Release mode with the save folder and Android Build Policy locked](../../assets/images/release-mode.webp)

In Release mode, **Save Folder Name** and **Build Policy** are locked. If Storage Location is changed in Unity, the Android build compares it to the baseline and **fails if the value differs or if no baseline has been recorded.**

If the build fails, first check which value your released version used. **Update Release Baseline…** only updates the value used for comparison. It doesn't move save files on players' devices. If you're changing the location on purpose, run the in-place update test above on a real device before updating the baseline. [Release mode and the baseline](../settings/#release-mode)

## Where are Saven's save files?

Say you register a class like this:

```csharp
SavenManager.Register<PlayerProgress>("progress.dat");
```

By default, Saven uses `Saven/progress.dat` under `Application.persistentDataPath`. If you changed **Save Folder Name**, replace `Saven` with that name.

If writing to the usual location fails and Saven successfully [falls back to another location](../data-safety/#falling-back-to-another-save-location), it uses `Recovery/progress.dat` in the same folder. That fallback stays inside the same save folder, so it can't be used to move saves between Android's internal and external storage.

To inspect values saved in the Editor, exit Play Mode and open **Window → Saven → Save File Viewer**. The [Save File Viewer](../save-file-viewer/) is Editor-only. If you enable text JSON with [Editor Serializer Override](../serializers/#saving-in-a-different-format-only-in-the-editor), the Editor uses a separate file ending in `.editor.json`.

If players can't continue only on Android devices, check the path and save result on the device. If the file is there but won't load, see [Why Save Data Gets Lost or Corrupted](../save-data-loss/).
