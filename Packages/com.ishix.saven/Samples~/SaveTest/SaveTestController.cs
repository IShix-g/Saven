using System;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;

namespace Saven.Samples.SaveTest
{
    [RequireComponent(typeof(UIDocument))]
    public sealed class SaveTestController : MonoBehaviour
    {
        const string _fileName = "save-test.dat";
        const string _encryptedFileName = "save-test-encrypted.dat";

        static bool s_registered;
        static Task s_initialization;

        SaveStore _store;
        SaveState<SaveTestData> _state;
        int _enableVersion;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetRegistration()
        {
            s_registered = false;
            s_initialization = null;
        }

        TextField _valueField;
        Toggle _autoSaveToggle;
        Label _result;
        Label _saveNotifications;
        Button _saveButton;
        Button _loadButton;
        Button _corruptButton;
        Button _deleteButton;

        void OnEnable()
        {
            var root = GetComponent<UIDocument>().rootVisualElement;
            _valueField = root.Q<TextField>("save-value");
            _valueField.RegisterValueChangedCallback(OnValueChanged);
            _autoSaveToggle = root.Q<Toggle>("auto-save");
            _autoSaveToggle.SetValueWithoutNotify(s_registered && SavenManager.SaveOnPause);
            _autoSaveToggle.RegisterValueChangedCallback(OnSaveOnPauseChanged);
            _result = root.Q<Label>("result");
            _saveNotifications = root.Q<Label>("save-notifications");
            _saveNotifications.text = "None yet.";
            _saveButton = root.Q<Button>("save-button");
            _loadButton = root.Q<Button>("load-button");
            _corruptButton = root.Q<Button>("corrupt-button");
            _deleteButton = root.Q<Button>("delete-button");

            _saveButton.clicked += Save;
            _loadButton.clicked += Load;
            _corruptButton.clicked += CorruptPrimary;
            _deleteButton.clicked += DeleteSave;

            SetControlsEnabled(initialized: false, canDelete: false);
            Run("Startup load", () =>
            {
                var settings = SavenSettings.LoadFromResources();
                if (settings == null)
                    throw new InvalidOperationException("Create the settings asset in Window > Saven > Settings.");

                var fileName = settings.EncryptLocalSaves ? _encryptedFileName : _fileName;
                _store = settings.CreateSaveStore(fileName);
                root.Q<Label>("serializer").text = $"Serializer · {settings.ResolveSerializer().FormatId}";
                if (!s_registered)
                {
                    SavenManager.Register<SaveTestData>(fileName);
                    SavenManager.SaveOnPause = false;
                    s_registered = true;
                }

                _ = InitializeManagerAsync("Startup", "Startup load");
            });
        }

        void OnDisable()
        {
            _enableVersion++;
            _valueField?.UnregisterValueChangedCallback(OnValueChanged);
            _autoSaveToggle?.UnregisterValueChangedCallback(OnSaveOnPauseChanged);
            if (_saveButton != null)
                _saveButton.clicked -= Save;
            if (_loadButton != null)
                _loadButton.clicked -= Load;
            if (_corruptButton != null)
                _corruptButton.clicked -= CorruptPrimary;
            if (_deleteButton != null)
                _deleteButton.clicked -= DeleteSave;

            if (_state != null)
            {
                _state.BeforeSave -= OnBeforeSave;
                _state.SaveCompleted -= OnSaveCompleted;
                _state = null;
            }
            _store = null;
        }

        void OnValueChanged(ChangeEvent<string> change)
        {
            if (_state != null)
                _state.Model.value = change.newValue;
        }

        void OnSaveOnPauseChanged(ChangeEvent<bool> change)
        {
            SavenManager.SaveOnPause = change.newValue;
        }

        async Task InitializeManagerAsync(string reason, string operation)
        {
            var enableVersion = _enableVersion;
            SetControlsEnabled(initialized: false, canDelete: false);
            _result.text = $"{reason}: Loading save…";
            try
            {
                if (s_initialization == null || s_initialization.IsFaulted || s_initialization.IsCanceled)
                    s_initialization = SavenManager.InitializeAsync();
                await s_initialization;
                if (enableVersion != _enableVersion)
                    return;

                _state = SavenManager.GetState<SaveTestData>();
                var message = _state.LoadStatus switch
                {
                    SavenLoadStatus.Loaded => "Loaded from primary save.",
                    SavenLoadStatus.RecoveredFromBackup => "Recovered from backup.",
                    SavenLoadStatus.RecoveredFromTemporary => "Recovered from temporary save.",
                    _ => "No test save found."
                };
                ShowValue(reason, _state.Model.value, message);
                _state.BeforeSave += OnBeforeSave;
                _state.SaveCompleted += OnSaveCompleted;
                SetControlsEnabled(initialized: true, canDelete: true);
            }
            catch (Exception error)
            {
                if (enableVersion != _enableVersion)
                    return;

                _result.text = $"{operation} failed. {error.Message}";
                Debug.LogException(error, this);
                SetControlsEnabled(initialized: false, canDelete: true);
            }
        }

        void SetControlsEnabled(bool initialized, bool canDelete)
        {
            _valueField.SetEnabled(initialized);
            _autoSaveToggle.SetEnabled(initialized);
            _saveButton.SetEnabled(initialized);
            _loadButton.SetEnabled(initialized);
            _corruptButton.SetEnabled(initialized);
            _deleteButton.SetEnabled(canDelete);
        }

        void ShowValue(string reason, string value, string message)
        {
            _state.Model.value = value;
            _valueField.SetValueWithoutNotify(value ?? string.Empty);
            var fileName = Path.GetFileName(_store.FilePath);
            var storage = "Plain";
            if (fileName.EndsWith(".editor.json", StringComparison.Ordinal))
                storage = "Editor JSON";
            else if (fileName.StartsWith("save-test-encrypted", StringComparison.Ordinal))
                storage = "AES-GCM";
            _result.text = $"{reason}: {message} ({storage})";
        }

        async void Save()
        {
            try
            {
                await SavenManager.SaveAsync<SaveTestData>();
                _result.text = "Saved. Restart the app to verify automatic loading.";
            }
            catch (Exception error)
            {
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
            // This diagnostic reads the file independently of the Manager's initial load.
            var found = _store.TryLoad<SaveTestData>(out var data, out var recoveredFromBackup);
            var message = found
                ? recoveredFromBackup ? "Recovered from backup." : "Loaded test save."
                : "No test save found.";
            ShowValue(reason, data?.value, message);
        }

        void CorruptPrimary()
        {
            Run("Corrupt test save", () =>
            {
                if (!File.Exists(_store.FilePath) || !File.Exists(_store.BackupFilePath))
                {
                    _result.text = "Save two different values first to create a primary and backup.";
                    return;
                }

                File.WriteAllBytes(_store.FilePath, new byte[] { 0 });
                ReadTestFile("Corrupt primary");
            });
        }

        void DeleteSave()
        {
            Run("Delete test saves", () =>
            {
                File.Delete(_store.BackupFilePath);
                File.Delete(_store.FilePath);
                if (_state == null)
                    _ = InitializeManagerAsync("After deletion", "Delete test saves");
                else
                    ShowValue("After deletion", null, "No test save found.");
            });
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
    internal sealed partial class SaveTestData
    {
        public string value;
    }
}
