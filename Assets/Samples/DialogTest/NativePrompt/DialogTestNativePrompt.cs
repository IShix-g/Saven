#if UNITY_EDITOR || UNITY_IOS || UNITY_ANDROID
using UnityEngine;

namespace Saven.Samples
{
    static class DialogTestNativePrompt
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register() => DialogTestController.RegisterNativePrompt(new SavenNativePromptDialogPresenter());
    }
}
#endif
