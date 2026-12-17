#if REFLEX_ENABLED
using System;
using System.IO;
using UnityEngine;
using UnityEngine.UIElements;
using Reflex.Attributes;

namespace Saven.Samples.ReflexTest
{
    [RequireComponent(typeof(UIDocument))]
    [SourceGeneratorInjectable]
    public sealed partial class ReflexTestController : MonoBehaviour
    {
        SaveState<ReflexTestData> _state;
        SaveStore _diagnosticStore;
        bool _bound;

        TextField _valueField;
        Toggle _autoSaveToggle;
        Label _result;
        Label _saveNotifications;
        Button _saveButton;
        Button _loadButton;
        Button _corruptButton;
        Button _resetButton;

        [Inject]
        void Construct(SaveState<ReflexTestData> state, SaveStore diagnosticStore)
        {
            _state = state;
            _diagnosticStore = diagnosticStore;
        }

        void OnEnable()
        {
            var root = GetComponent<UIDocument>().rootVisualElement;
            _valueField = root.Q<TextField>("save-value");
            _valueField.RegisterValueChangedCallback(OnValueChanged);
            _autoSaveToggle = root.Q<Toggle>("auto-save");
            _autoSaveToggle.SetValueWithoutNotify(_state != null && SavenManager.SaveOnPause);
            _autoSaveToggle.RegisterValueChangedCallback(OnSaveOnPauseChanged);
            _autoSaveToggle.SetEnabled(false);
            _result = root.Q<Label>("result");
            _saveNotifications = root.Q<Label>("save-notifications");
            _saveNotifications.text = "None yet.";
            _saveButton = root.Q<Button>("save-button");
            _loadButton = root.Q<Button>("load-button");
            _corruptButton = root.Q<Button>("corrupt-button");
            _resetButton = root.Q<Button>("reset-button");

            _saveButton.clicked += Save;
            _loadButton.clicked += Load;
            _corruptButton.clicked += CorruptPrimary;
            _resetButton.clicked += ResetSave;

            _saveButton.SetEnabled(false);
            Run("Startup load", () =>
            {
                if (_state == null)
                    throw new InvalidOperationException("Reflex could not initialize the test. Check the Console for details.");

                BindSaveState();
            });

            _loadButton.SetEnabled(_bound);
            _corruptButton.SetEnabled(_bound);
            _resetButton.SetEnabled(_bound);
        }

        void OnDisable()
        {
            _valueField?.UnregisterValueChangedCallback(OnValueChanged);
            _autoSaveToggle?.UnregisterValueChangedCallback(OnSaveOnPauseChanged);
            if (_saveButton != null)
                _saveButton.clicked -= Save;
            if (_loadButton != null)
                _loadButton.clicked -= Load;
            if (_corruptButton != null)
                _corruptButton.clicked -= CorruptPrimary;
            if (_resetButton != null)
                _resetButton.clicked -= ResetSave;

            if (_bound)
            {
                _state.BeforeSave -= OnBeforeSave;
                _state.SaveCompleted -= OnSaveCompleted;
                _state.ResetCompleted -= OnResetCompleted;
                _state.Reloaded -= OnReloaded;
                _bound = false;
            }
        }

        void OnValueChanged(ChangeEvent<string> change)
        {
            if (_bound)
                _state.Model.value = change.newValue;
        }

        void OnSaveOnPauseChanged(ChangeEvent<bool> change)
        {
            if (_bound)
                SavenManager.SaveOnPause = change.newValue;
        }

        void BindSaveState()
        {
            _bound = true;
            _state.BeforeSave += OnBeforeSave;
            _state.SaveCompleted += OnSaveCompleted;
            _state.ResetCompleted += OnResetCompleted;
            _state.Reloaded += OnReloaded;
            var message = _state.LoadStatus switch
            {
                SavenLoadStatus.Loaded => "Loaded from primary save.",
                SavenLoadStatus.DefaultedAfterInvalidData => "Could not load the save. Started over with default data.",
                SavenLoadStatus.RecoveredFromBackup => "Recovered from backup.",
                SavenLoadStatus.RecoveredFromTemporary => "Recovered from temporary save.",
                _ => "No test save found."
            };
            ShowValue("Startup", _state.Model.value, message);
            _autoSaveToggle.SetEnabled(true);
            _saveButton.SetEnabled(_state.PendingLoadError == null);
        }

        void ShowValue(string reason, string value, string message)
        {
            _state.Model.value = value;
            _valueField.SetValueWithoutNotify(value ?? string.Empty);
            var fileName = Path.GetFileName(_diagnosticStore.FilePath);
            var storage = "Plain";
            if (fileName.EndsWith(".editor.json", StringComparison.Ordinal))
                storage = "Editor JSON";
            else if (fileName.StartsWith("reflex-test-encrypted", StringComparison.Ordinal))
                storage = "AES-GCM";
            _result.text = $"{reason}: {message} ({storage})";
        }

        async void Save()
        {
            try
            {
                await SavenManager.SaveAsync<ReflexTestData>();
                if (_bound)
                    _result.text = "Saved. Restart the app to verify automatic loading.";
            }
            catch (Exception error)
            {
                if (_bound)
                    _result.text = $"Save failed. {error.Message}";
                Debug.LogException(error, this);
            }
        }

        void OnBeforeSave()
        {
            _saveNotifications.text = "1. BeforeSave";
        }

        void OnSaveCompleted(bool saved)
        {
            _saveNotifications.text += saved ? "\n2. SaveCompleted: success" : "\n2. SaveCompleted: failed";
        }

        void Load()
        {
            Run("Load", () => ReadTestFile("Manual load"));
        }

        void ReadTestFile(string reason)
        {
            // This diagnostic reads the file independently of the manager's initial load.
            var found = _diagnosticStore.TryLoad<ReflexTestData>(out var data, out var recoveredFromBackup);
            var message = found
                ? recoveredFromBackup ? "Recovered from backup." : "Loaded test save."
                : "No test save found.";
            ShowValue(reason, data?.value, message);
        }

        void CorruptPrimary()
        {
            Run("Corrupt test save", () =>
            {
                if (!File.Exists(_diagnosticStore.FilePath) || !File.Exists(_diagnosticStore.BackupFilePath))
                {
                    _result.text = "Save two different values first to create a primary and backup.";
                    return;
                }

                File.WriteAllBytes(_diagnosticStore.FilePath, new byte[] { 0 });
                ReadTestFile("Corrupt primary");
            });
        }

        async void ResetSave()
        {
            try
            {
                await SavenManager.ResetAsync<ReflexTestData>();
            }
            catch (Exception error)
            {
                if (_bound)
                    _result.text = $"Reset failed. {error.Message}";
                Debug.LogException(error, this);
            }
        }

        void OnReloaded()
        {
            ShowValue("Recovery", _state.Model.value, "Save reloaded.");
            _saveButton.SetEnabled(true);
        }

        void OnResetCompleted()
        {
            ShowValue("After reset", _state.Model.value, "Test save reset.");
        }

        void Run(string operation, Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                _result.text = $"{operation} failed. {ex.Message}";
                Debug.LogException(ex, this);
            }
        }
    }

    [Serializable]
#if MEMORY_PACK_ENABLED
    [MemoryPack.MemoryPackable]
#endif
    internal sealed partial class ReflexTestData
    {
        public string value;
    }
}
#endif
