using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;

namespace Saven.Samples
{
    [RequireComponent(typeof(UIDocument))]
    public sealed class DialogTestController : MonoBehaviour
    {
        [SerializeField] SavenCanvasDialogView _canvasPrefab;
        [SerializeField] SavenUIToolkitDialogView _uiToolkitPrefab;

        enum DialogScenario
        {
            Demo,
            Recovery,
            StorageFull,
            SaveFailed,
            Unsaved,
            StorageFullUnsaved,
            StartupStorageWarning
        }

        static readonly (string Label, SystemLanguage? Language)[] s_languages =
        {
            ("Device language", null),
            ("Japanese", SystemLanguage.Japanese),
            ("French", SystemLanguage.French),
            ("Arabic", SystemLanguage.Arabic),
            ("Hebrew", SystemLanguage.Hebrew),
            ("English", SystemLanguage.English)
        };

        static readonly (string Label, DialogScenario Scenario)[] s_scenarios =
        {
            ("Basic demo", DialogScenario.Demo),
            ("Load recovery", DialogScenario.Recovery),
            ("Storage full", DialogScenario.StorageFull),
            ("Save failed", DialogScenario.SaveFailed),
            ("Continue without saving", DialogScenario.Unsaved),
            ("Storage full · continue without saving", DialogScenario.StorageFullUnsaved),
            ("Startup storage warning", DialogScenario.StartupStorageWarning)
        };

        static ISavenDialogPresenter s_nativePrompt;
        SavenCanvasDialogPresenter _canvasPresenter;
        ISavenDialogPresenter _settingsPresenter;
        SavenDialogTexts _dialogTexts;
        CancellationTokenSource _lifetime;
        Button _canvas;
        Button _uiToolkit;
        Button _native;
        Button _settings;
        DropdownField _language;
        DropdownField _scenario;
        Label _availability;
        Label _translationStatus;
        Label _result;
        bool _showing;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetNativePrompt() => s_nativePrompt = null;

        public static void RegisterNativePrompt(ISavenDialogPresenter presenter) => s_nativePrompt = presenter;

        void OnEnable()
        {
            _lifetime = new CancellationTokenSource();
            var root = GetComponent<UIDocument>().rootVisualElement;
            _canvas = root.Q<Button>("canvas");
            _uiToolkit = root.Q<Button>("ui-toolkit");
            _native = root.Q<Button>("native");
            _settings = root.Q<Button>("settings");
            _language = root.Q<DropdownField>("language");
            _scenario = root.Q<DropdownField>("scenario");
            _availability = root.Q<Label>("availability");
            _translationStatus = root.Q<Label>("translation-status");
            _result = root.Q<Label>("result");

            _canvas.clicked += ShowCanvas;
            _uiToolkit.clicked += ShowUIToolkit;
            _native.clicked += ShowNativePrompt;
            _settings.clicked += ShowSettings;

            ISavenRtlTextShaper rtlTextShaper = null;
#if RTL_TMPRO_ENABLED
            rtlTextShaper = new SavenRtlTmProTextShaper();
#endif
            _canvasPresenter = _canvasPrefab != null ? new SavenCanvasDialogPresenter(_canvasPrefab, rtlTextShaper) : null;
            var settings = SavenSettings.LoadFromResources();
            _settingsPresenter = settings != null ? settings.DialogPresenter : null;
            _dialogTexts = settings != null ? settings.DialogTexts : null;
            _language.choices = s_languages.Select(choice => choice.Label).ToList();
            _language.index = 0;
            _scenario.choices = s_scenarios
                .Where(choice => _dialogTexts != null || choice.Scenario == DialogScenario.Demo)
                .Select(choice => choice.Label).ToList();
            _scenario.index = _dialogTexts != null ? 1 : 0;
            _language.RegisterValueChangedCallback(SelectionChanged);
            _scenario.RegisterValueChangedCallback(SelectionChanged);
            RefreshTranslationStatus();
            _availability.text = s_nativePrompt == null
                ? "Native Prompt is unavailable on this platform or is missing from the project."
                : string.Empty;
            _availability.style.display = s_nativePrompt == null ? DisplayStyle.Flex : DisplayStyle.None;
            RefreshButtons();
        }

        void OnDisable()
        {
            _canvas.clicked -= ShowCanvas;
            _uiToolkit.clicked -= ShowUIToolkit;
            _native.clicked -= ShowNativePrompt;
            _settings.clicked -= ShowSettings;
            _language.UnregisterValueChangedCallback(SelectionChanged);
            _scenario.UnregisterValueChangedCallback(SelectionChanged);
            _lifetime.Cancel();
            _lifetime.Dispose();
            _showing = false;
        }

        void ShowCanvas() => _ = ShowAsync(_canvasPresenter, "Canvas Prefab");

        void ShowUIToolkit() => _ = ShowAsync(new SavenUIToolkitDialogPresenter(_uiToolkitPrefab), "UI Toolkit Prefab");

        void ShowNativePrompt() => _ = ShowAsync(s_nativePrompt, "Native Prompt");

        void ShowSettings() => _ = ShowAsync(_settingsPresenter, "Saven Settings");

        async Task ShowAsync(ISavenDialogPresenter presenter, string name)
        {
            if (_showing || presenter == null)
                return;

            _showing = true;
            RefreshButtons();
            var cancellationToken = _lifetime.Token;
            try
            {
                bool confirmed = await ConfirmAsync(presenter, cancellationToken);
                if (!cancellationToken.IsCancellationRequested)
                    _result.text = confirmed ? $"{name} · Confirmed" : $"{name} · Cancelled";
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                if (!cancellationToken.IsCancellationRequested)
                    _result.text = $"{name} · {exception.Message}";
                Debug.LogException(exception, this);
            }
            finally
            {
                if (!cancellationToken.IsCancellationRequested)
                {
                    _showing = false;
                    RefreshButtons();
                }
            }
        }

        DialogScenario Scenario => s_scenarios[_scenario.index].Scenario;
        SystemLanguage Language => s_languages[_language.index].Language ?? Application.systemLanguage;

        void SelectionChanged(ChangeEvent<string> _)
        {
            RefreshTranslationStatus();
            RefreshButtons();
        }

        void RefreshTranslationStatus()
        {
            if (_dialogTexts == null)
            {
                _translationStatus.text = "Assign Dialog Texts in Saven Settings to preview translations.";
                return;
            }

            if (Scenario == DialogScenario.Demo)
            {
                _translationStatus.text = string.Empty;
                return;
            }

            var requested = Language;
            try
            {
                var previewsStartupWarning = Scenario == DialogScenario.StartupStorageWarning;
                var texts = previewsStartupWarning
                    ? _dialogTexts.ResolveStartupStorageWarning(requested)
                    : _dialogTexts.Resolve(requested);
                if (texts == null)
                {
                    _translationStatus.text = "Add startup storage warning text to the selected Dialog Texts asset.";
                    return;
                }

                var resolved = texts.Language;
                _translationStatus.text = resolved == requested ? $"Translation: {resolved}" :
                    $"Translation: {resolved} (requested {requested})";
            }
            catch (InvalidOperationException exception)
            {
                _translationStatus.text = exception.Message;
            }
        }

        Task<bool> ConfirmAsync(ISavenDialogPresenter presenter, CancellationToken cancellationToken)
        {
            var scenario = Scenario;
            if (scenario == DialogScenario.Demo)
                return presenter.ConfirmAsync("Start over?", "This preview does not modify your save data.",
                    "Start over", "Back", cancellationToken);

            if (scenario == DialogScenario.StartupStorageWarning)
                return _dialogTexts.ResolveStartupStorageWarning(Language, presenter)
                    .ShowStartupStorageWarningAsync(presenter, cancellationToken);

            var texts = _dialogTexts.Resolve(Language, presenter);
            if (scenario == DialogScenario.Recovery)
                return texts.ConfirmRecoveryAsync(presenter, cancellationToken);

            return texts.ConfirmSaveFailureAsync(presenter,
                needsFreeSpace: scenario is DialogScenario.StorageFull or DialogScenario.StorageFullUnsaved,
                offerContinuation: scenario is DialogScenario.Unsaved or DialogScenario.StorageFullUnsaved,
                cancellationToken);
        }

        void RefreshButtons()
        {
            _language.SetEnabled(!_showing && Scenario != DialogScenario.Demo);
            _scenario.SetEnabled(!_showing && _dialogTexts != null);
            _canvas.SetEnabled(_canvasPresenter != null && CanPreview(_canvasPresenter));
            _uiToolkit.SetEnabled(_uiToolkitPrefab != null && CanPreview(null));
            _native.SetEnabled(s_nativePrompt != null && CanPreview(s_nativePrompt));
            _settings.SetEnabled(_settingsPresenter != null && CanPreview(_settingsPresenter));

            bool CanPreview(ISavenDialogPresenter presenter) => !_showing &&
                (Scenario != DialogScenario.StartupStorageWarning ||
                    _dialogTexts.ResolveStartupStorageWarning(Language, presenter) != null);
        }
    }
}
