# Dialog Test

The Canvas test uses the Unity Input System package (`com.unity.inputsystem`).

Open `DialogTest.unity` and enter Play Mode. Select a **Dialog** and **Language**, then open the preview with **Canvas Prefab**, **UI Toolkit Prefab**, **Native Prompt**, or **Use Saven Settings**. **Device language** uses Unity's system language. A specific language overrides only the preview. The line below the selectors shows which translation was used.

Select **Startup storage warning** to check the localized low-storage notice and its single OK button. The preview opens regardless of available storage and the warning threshold in Saven Settings.

For a long title and button label, select **French** and try **Load recovery** and **Continue without saving**. A **Basic demo** is available before you assign **Dialog Texts** in Saven Settings. The sample reports the response and leaves save files untouched.

To preview the project's RTL settings, open **Window → Saven → Settings → Dialogs** and choose a **Dialog Presenter**.

- **Canvas Prefab** supports RTLTMPro 4.0.0 or later. To use it, install the package and select **RTLTMPro** under **RTL Text Shaper** in Saven Settings. With no shaper configured or registered, the preview uses English. [RTLTMPro installation](https://github.com/hk1ll3r/RTLTMPro#installation)
- **UI Toolkit Prefab** uses Unity's text generator. Use **Open UI Toolkit Project Settings** in the Saven Settings warning, or open **Edit → Project Settings → UI Toolkit**. Turn on **Enable Advanced Text Generator**. With it off, the preview uses English.

In Play Mode, select **Arabic** or **Hebrew**, then press **Use Saven Settings**. The separate **Canvas Prefab** preview uses RTLTMPro automatically when installed.

The Native Prompt button is available in the Unity Editor and on iOS and Android when `com.ishix.nativeprompt` is installed. The other buttons also work without Native Prompt.
