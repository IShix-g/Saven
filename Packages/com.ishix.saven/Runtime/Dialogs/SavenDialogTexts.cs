using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace Saven
{
    [CreateAssetMenu(menuName = "Saven/Dialog Texts", fileName = "SavenDialogTexts")]
    public sealed class SavenDialogTexts : ScriptableObject
    {
        [SerializeField]
        [Tooltip("Fill in every field for each supported language. Provide English for languages without a translation.")]
        Translation[] _translations = Array.Empty<Translation>();

        [Serializable]
        internal sealed class Translation
        {
            [SerializeField] SystemLanguage _language;
            [Header("Load Recovery")]
            [SerializeField] string _recoveryTitle;
            [SerializeField, TextArea] string _recoveryMessage;
            [Header("Save Recovery")]
            [SerializeField] string _storageFullTitle;
            [SerializeField, TextArea] string _storageFullMessage;
            [SerializeField] string _saveFailedTitle;
            [SerializeField, TextArea] string _saveFailedMessage;
            [SerializeField, TextArea] string _unsavedWarning;
            [Header("Startup Storage Warning")]
            [SerializeField] string _startupStorageTitle;
            [SerializeField, TextArea] string _startupStorageMessage;
            [SerializeField] string _acknowledgeStartupStorage;
            [Header("Buttons")]
            [SerializeField] string _startOver;
            [SerializeField] string _retry;
            [SerializeField, Tooltip("Optional label for retrying a load. Uses Retry when blank.")] string _retryLoad;
            [SerializeField] string _continueWithoutSaving;

            internal SystemLanguage Language => _language;
            internal string RecoveryTitle => _recoveryTitle;
            internal string RecoveryMessage => _recoveryMessage;
            internal string StorageFullTitle => _storageFullTitle;
            internal string StorageFullMessage => _storageFullMessage;
            internal string SaveFailedTitle => _saveFailedTitle;
            internal string SaveFailedMessage => _saveFailedMessage;
            internal string UnsavedWarning => _unsavedWarning;
            internal string StartOver => _startOver;
            internal string Retry => _retry;
            internal string ContinueWithoutSaving => _continueWithoutSaving;

            internal bool HasStartupStorageWarning => !string.IsNullOrWhiteSpace(_startupStorageTitle) &&
                !string.IsNullOrWhiteSpace(_startupStorageMessage) && !string.IsNullOrWhiteSpace(_acknowledgeStartupStorage);

            internal Task<bool> ShowStartupStorageWarningAsync(ISavenDialogPresenter presenter, CancellationToken cancellationToken)
                => ConfirmAsync(presenter, _startupStorageTitle, _startupStorageMessage, _acknowledgeStartupStorage, null,
                    cancellationToken);

            internal Task<bool> ConfirmRecoveryAsync(ISavenDialogPresenter presenter, CancellationToken cancellationToken = default)
                => ConfirmAsync(presenter, RecoveryTitle, RecoveryMessage, StartOver,
                    string.IsNullOrWhiteSpace(_retryLoad) ? Retry : _retryLoad, cancellationToken);

            internal Task<bool> ConfirmSaveFailureAsync(ISavenDialogPresenter presenter, bool needsFreeSpace,
                bool offerContinuation, CancellationToken cancellationToken = default)
            {
                var title = needsFreeSpace ? StorageFullTitle : SaveFailedTitle;
                var message = offerContinuation ? UnsavedWarning : needsFreeSpace ? StorageFullMessage : SaveFailedMessage;
                return ConfirmAsync(presenter, title, message, offerContinuation ? ContinueWithoutSaving : Retry,
                    offerContinuation ? Retry : null, cancellationToken);
            }

            Task<bool> ConfirmAsync(ISavenDialogPresenter presenter, string title, string message, string confirm,
                string cancel, CancellationToken cancellationToken)
            {
                if (_language is SystemLanguage.Arabic or SystemLanguage.Hebrew)
                {
                    if (presenter is SavenUIToolkitDialogPresenter uiToolkit)
                        return uiToolkit.ConfirmAsync(title, message, confirm, cancel, rightToLeft: true, cancellationToken);
                    if (presenter is SavenCanvasDialogPresenter canvas)
                        return canvas.ConfirmAsync(title, message, confirm, cancel, rightToLeft: true, cancellationToken);
                }

                return presenter.ConfirmAsync(title, message, confirm, cancel, cancellationToken);
            }
        }

        internal Translation Resolve(SystemLanguage language)
        {
            return Find(NormalizeLanguage(language)) ?? Find(SystemLanguage.English)
                ?? throw new InvalidOperationException("Saven Dialog Texts need a complete translation for the current language or English.");
        }

        internal Translation ResolveStartupStorageWarning(SystemLanguage language)
            => Find(NormalizeLanguage(language), requireStartupWarning: true)
                ?? Find(SystemLanguage.English, requireStartupWarning: true);

        static SystemLanguage NormalizeLanguage(SystemLanguage language)
            => language == SystemLanguage.Chinese ? SystemLanguage.ChineseSimplified : language;

        Translation Find(SystemLanguage language, bool requireStartupWarning = false)
        {
            foreach (var translation in _translations)
            {
                if (translation != null && translation.Language == language &&
                    (requireStartupWarning ? translation.HasStartupStorageWarning : IsComplete(translation)))
                    return translation;
            }

            return null;
        }

        static bool IsComplete(Translation texts) =>
            !string.IsNullOrWhiteSpace(texts.RecoveryTitle) && !string.IsNullOrWhiteSpace(texts.RecoveryMessage) &&
            !string.IsNullOrWhiteSpace(texts.StorageFullTitle) && !string.IsNullOrWhiteSpace(texts.StorageFullMessage) &&
            !string.IsNullOrWhiteSpace(texts.SaveFailedTitle) && !string.IsNullOrWhiteSpace(texts.SaveFailedMessage) &&
            !string.IsNullOrWhiteSpace(texts.UnsavedWarning) && !string.IsNullOrWhiteSpace(texts.StartOver) &&
            !string.IsNullOrWhiteSpace(texts.Retry) && !string.IsNullOrWhiteSpace(texts.ContinueWithoutSaving);
    }
}
