---
title: "Settings and Release Mode"
---

Configure Saven in **Window → Saven → Settings**. Pressing **Create Settings** the first time creates `Assets/Resources/SavenSettings.asset`, which is loaded at runtime.

## What to check first

- **Trying it for the first time** — You can try [saving and loading](../#quick-start) with the defaults. Check saved values with [**Open Save File Viewer**](../save-file-viewer/#viewing) at the top of the window.
- **Saving periodically** — Choose an interval in **Auto Save → Save Interval**. The default is Off.
- **Showing guidance on errors** — When you create settings with **Create Settings**, **Dialogs → Dialog Presenter** is set to **UI Toolkit Prefab**. If it is unset in existing settings, [set up the standard dialog](../dialogs/#enabling-dialogs).
- **Locking settings before release** — Switch to [Release mode](#release-mode).

## Settings window

When you switch **Settings Mode** to **Release**, settings such as the save location and save format are grayed out and can no longer be edited.

<div class="image-grid">
<div>

**Development**

![Screen where the save location and format can be edited in Development](../../assets/images/settings-window.webp)

</div>
<div>

**Release**

![Screen in Release with the save location, encryption, save format, and Android Build Policy locked](../../assets/images/release-mode.webp)

</div>
</div>

Both are examples with **saving every 30 seconds** and **MemoryPack** selected. They differ from the [list of defaults](#settings).

## Settings

The defaults are those of settings newly created with **Create Settings**.

| Setting | Default | Description | Details |
| --- | --- | --- | --- |
| Settings Mode | Development | Release locks important settings | [Below](#release-mode) |
| Save Folder Name | `Saven` | Save folder under `Application.persistentDataPath` | |
| Serializer | JSON | Save format | [Serializers](../serializers/) |
| Editor Serializer Override | None | Save in a different format only in the Editor | [Serializers](../serializers/#saving-in-a-different-format-only-in-the-editor) |
| Encrypt Local Saves | Off | Encrypts saves on iOS and Android | [Encryption](../encryption/) |
| Verify After Save | On | Verifies the file after saving | [How Saven protects saves](../data-safety/) |
| Allow Worker Deserialization | On | Uses a worker thread during async initialization for supported formats | [Basics](../getting-started/#sync-and-async-initialization) |
| Save Interval | Off | Periodic saves during play | [Auto-save](../auto-save/) |
| Save On Pause | On | Saves when the app moves to the background | [Auto-save](../auto-save/) |
| Save On Quit | On | Saves when the app quits or you stop Play Mode in the Editor | [Auto-save](../auto-save/) |
| Pause Time On Save Failure | On | Stops in-game time when saving is not possible | [Dialogs](../dialogs/#settings) |
| Startup Space | 50 MB | Threshold for low-storage guidance at startup | [Dialogs](../dialogs/#settings) |
| Show Startup Storage Warning | On | Shows guidance about low storage at startup | [When it is shown](../save-recovery/#low-storage-guidance-at-startup) |
| Recovery Dialog Mode | Saven Default | Whether Saven shows the screen automatically when a save fails, or your game handles it | [Dialogs](../dialogs/) |
| Dialog Presenter | UI Toolkit Prefab | How dialogs are shown | [Dialogs](../dialogs/) |

To read the settings from code, use `SavenSettings.LoadFromResources()`. It returns `null` if the asset does not exist.

Existing settings assets without **Save On Quit** start with it on.

To use your app's own encryption, turn off **Encrypt Local Saves** and set it with `SavenConfiguration.SetSaveProtectorFactory`. If you enable text JSON saves in the Editor, the Editor-only files are saved in plain text. [Custom encryption](../encryption/#custom-encryption)

## Release mode

[See the locked settings in the screenshot](#settings-window)

Changing the save location or save format after release makes existing saves unreadable. When you set **Settings Mode** to **Release**, the following settings can no longer be changed.

- **Save Folder Name**
- **Serializer** (including its individual options)
- **Encrypt Local Saves**
- **Android Write Permission → Build Policy**

**Editor Serializer Override** and the auto-save settings can still be changed in Release.

- The mode is saved in `ProjectSettings/SavenEditorSettings.asset`, so you can share it with your team through Git.
- A confirmation is shown when switching back to **Development**. Switching modes does not change setting values.

### Release baseline

The first time you switch to **Release**, the following values are recorded as the baseline. They relate to the keys of encrypted saves and the save location.

| Item | When it differs from the baseline |
| --- | --- |
| iOS Signing Team ID | A warning is shown at build time (the build continues). The app may lose access to the key in the Keychain |
| Android Storage Location (Unity 6.3 or later) | The Android build fails. It also fails if no baseline has been recorded |

To change the baseline, use **Settings Mode → Update Release Baseline…**, check the recorded and current values, and approve. If you change it for an app that is already published, confirm on a real device before approving that updating from an older version can still read existing saves.
