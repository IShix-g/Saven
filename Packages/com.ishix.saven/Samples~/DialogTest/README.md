# Dialog Test

The Canvas test uses the Unity Input System package (`com.unity.inputsystem`).

Open `DialogTest.unity` and enter Play Mode. Select a **Dialog** and **Language**, then open the preview with **Canvas Prefab**, **UI Toolkit Prefab**, **Native Prompt**, or **Use Saven Settings**. **Device language** uses Unity's system language. A specific language overrides only the preview. The line below the selectors shows which translation was used.

Select **Startup storage warning** to check the localized low-storage notice and its single OK button. The preview opens regardless of available storage and the warning threshold in Saven Settings.

For a long title and button label, select **French** and try **Load recovery** and **Continue without saving**. For right-to-left text, select **Arabic** or **Hebrew** and use the **Canvas Prefab** or **UI Toolkit Prefab**. A **Basic demo** is available before you assign **Dialog Texts** in Saven Settings. The sample reports the response and leaves save files untouched.

To test the project's selection, choose a **Dialog Presenter** in **Window → Saven → Settings**, then use **Use Saven Settings**. Assign the corresponding prefab when choosing a prefab presenter.

In a project that imports the sample, enable **Edit → Project Settings → UI Toolkit → Enable Advanced Text Generator** to render Arabic and Hebrew with the Saven UI Toolkit presenter.

The Native Prompt button is available in the Unity Editor and on iOS and Android when `com.ishix.nativeprompt` is installed. The other buttons also work without Native Prompt.
