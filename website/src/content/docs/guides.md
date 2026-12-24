---
title: "Guides by Goal"
description: Find the page to read from what you want to do or the problem you have.
---

Find the page to read from what you want to do or the problem you have.

## Saving and debugging

| Goal | Read |
| --- | --- |
| Choose a save approach for your game | [Comparing PlayerPrefs, JSON, binary, and SQLite](../save-methods/) |
| Find where save files are stored | [Save locations by OS and Android settings](../save-data-location/) |
| Save progress and settings separately | [Register multiple models](../getting-started/) · [Save all and completion callbacks](../getting-started/#saving-everything-at-once) |
| Wait for initialization on a loading screen | [Sync or async](../getting-started/#sync-and-async-initialization) · [Wait from another script](../getting-started/#waiting-for-initialization-to-finish) |
| Choose a startup setup for corrupted saves | [Compare the three setups](../save-protection/) · [Which progress can be recovered](../save-protection/#which-progress-can-be-recovered) |
| Use the recovery dialog | [Single-scene games](../getting-started/#using-the-recovery-dialog-in-a-single-scene-game) · [With a startup scene](../getting-started/#waiting-for-recovery-in-a-startup-scene) · [Testing in the Editor](../getting-started/#playing-directly-from-a-game-scene-in-the-editor) |
| Save at intervals or when the app pauses | [Auto-save settings and the before-save event](../auto-save/) · [Why saving only on quit is risky](../save-on-quit/) |
| Show the save count or time, or start over | [Save count and UTC time](../getting-started/#getting-the-save-count-and-save-time-in-utc) · [Reset](../getting-started/#checking-the-load-result-and-resetting) |
| Inspect values in the Editor, or keep states for testing | [Play Mode Preview](../save-file-viewer/#play-mode-preview) · [Snapshots](../save-file-viewer/#snapshots) |

## When saving fails or values don't come back

| Symptom or question | Where to look |
| --- | --- |
| Saves disappeared, or progress rolled back | [Narrow down the cause from the symptom](../save-data-loss/) |
| Only some values don't come back | [Common JsonUtility pitfalls and fixes](../jsonutility/) · [Values that can be saved](../serializers/#values-that-can-be-saved) |
| The game starts with initial values and can't save | Models waiting for recovery are not overwritten. [Checking load errors](../getting-started/#when-a-save-is-corrupted) |
| Tell players about low storage or load failures | [Standard dialog settings](../dialogs/) · [Messages in 32 languages](../dialogs/#text-and-supported-languages) · [Your own game screens](../dialogs/#showing-your-own-game-screens) |
| What happens if the app crashes while saving? | [Load and save flow diagrams](../save-recovery/) · [How verification and backups work](../data-safety/) |
| Can lost or corrupted saves be recovered? | [Comparison by setup](../save-protection/#which-progress-can-be-recovered) · [What the cloud adds](../save-protection/#what-the-cloud-adds) |

## Setup, migration, and release details

| Goal | Read |
| --- | --- |
| Choose a save format | [Comparing JsonUtility, Newtonsoft.Json, MemoryPack, and MessagePack v3](../serializers/) · [Custom formats](../serializers/#custom-serializers) |
| Compare the load on real devices | [Frame time during auto-save](../autosave-performance/) · [Load time](../deserialization-performance/) |
| Carry over data from PlayerPrefs or a custom format | [Import old saves only the first time](../importer/) |
| Change Saven's saved fields in an update | [Carrying over and testing old saves](../save-migration/) · [Schema migration](../schema-migration/) |
| Carry progress over to another device | [Compare, send, and restore with your cloud SDK](../cloud-save/) |
| Encrypt files on the device | [Key management and phone upgrades](../save-encryption/) · [iOS / Android device keys and AES-256-GCM](../encryption/) · [Custom encryption](../encryption/#custom-encryption) |
| Receive saves through DI | [VContainer](../di/#vcontainer) · [Reflex](../di/#reflex) |
| Pass only part of the save data to a class | [Without DI](../save-state-part/#using-it-without-di) · [With VContainer or Reflex](../save-state-part/#registering-the-part-with-vcontainer-or-reflex) |
| Manage file reads, writes, and recovery yourself | [Low-level API](../advanced-api/) |
| Lock the save location and format before release | [Settings list](../settings/) · [Release mode](../settings/#release-mode) |
