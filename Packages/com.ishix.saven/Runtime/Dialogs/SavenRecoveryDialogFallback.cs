using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Saven
{
    // The resource references the package's dialog prefab and translations, independently of game settings.
    internal sealed class SavenRecoveryDialogFallback : ScriptableObject
    {
        [SerializeField] SavenUIToolkitDialogView _prefab;
        [SerializeField] SavenDialogTexts _texts;

        internal static SavenRecoveryDialogFallback Load()
            => Resources.Load<SavenRecoveryDialogFallback>("Saven/RecoveryDialogFallback");

        internal static bool HasActiveInputModule(EventSystem eventSystem)
        {
            foreach (var module in eventSystem.GetComponents<BaseInputModule>())
            {
                if (module.isActiveAndEnabled && module.IsModuleSupported())
                    return true;
            }

            return false;
        }

        internal ISavenDialogPresenter CreatePresenter()
        {
            if (_prefab == null)
                throw new InvalidOperationException("Saven's built-in recovery dialog prefab is missing.");

            return new SavenUIToolkitDialogPresenter(_prefab);
        }

        internal SavenDialogTexts.Translation ResolveTexts(SystemLanguage language, ISavenDialogPresenter presenter)
        {
            if (_texts == null)
                throw new InvalidOperationException("Saven's built-in recovery dialog texts are missing.");

            return _texts.Resolve(language, presenter);
        }
    }
}
