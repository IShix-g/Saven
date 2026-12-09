using System;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;

namespace Saven.Tests
{
    [RequireComponent(typeof(UIDocument))]
    [DefaultExecutionOrder(100)]
    public sealed class ViewerPreviewFixture : MonoBehaviour
    {
        public const string FileName = "viewer-play-preview-test.dat";

        static Model s_model;
        static bool s_registered;
        static Task s_initialization;
        SaveStore _store;
        IntegerField _turns;
        TextField _playerName;
        FloatField _stamina;
        Toggle _ready;
        EnumField _weather;
        Button _save;
        Button _snapshot;
        Button _delete;
        Label _status;
        bool _saving;
        int _enableVersion;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetModel()
        {
            s_model = null;
            s_registered = false;
            s_initialization = null;
        }

        void OnEnable()
        {
            var root = GetComponent<UIDocument>().rootVisualElement;
            _turns = root.Q<IntegerField>("turns");
            _playerName = root.Q<TextField>("player-name");
            _stamina = root.Q<FloatField>("stamina");
            _ready = root.Q<Toggle>("ready");
            _weather = root.Q<EnumField>("weather");
            _save = root.Q<Button>("save");
            _snapshot = root.Q<Button>("snapshot");
            _delete = root.Q<Button>("delete");
            _status = root.Q<Label>("status");

            root.SetEnabled(false);
            _status.text = "Loading save…";
            _ = InitializeAsync(root, _enableVersion);
        }

        async Task InitializeAsync(VisualElement root, int enableVersion)
        {
            try
            {
                _store = CreateStore();
                if (!s_registered)
                {
                    SavenManager.Register(FileName, () => new Model());
                    SavenManager.SaveOnPause = false;
                    s_registered = true;
                }

                if (s_initialization == null || s_initialization.IsFaulted || s_initialization.IsCanceled)
                    s_initialization = SavenManager.InitializeAsync();
                await s_initialization;
                if (enableVersion != _enableVersion)
                    return;

                s_model = SavenManager.Get<Model>();
                _turns.SetValueWithoutNotify(s_model.turns);
                _playerName.SetValueWithoutNotify(s_model.playerName);
                _stamina.SetValueWithoutNotify(s_model.stamina);
                _ready.SetValueWithoutNotify(s_model.ready);
                _weather.Init(s_model.weather);
                _turns.RegisterValueChangedCallback(OnTurnsChanged);
                _playerName.RegisterValueChangedCallback(OnNameChanged);
                _stamina.RegisterValueChangedCallback(OnStaminaChanged);
                _ready.RegisterValueChangedCallback(OnReadyChanged);
                _weather.RegisterValueChangedCallback(OnWeatherChanged);
                _save.clicked += SaveRuntimeValue;
                if (Application.isEditor)
                    _snapshot.clicked += SaveRuntimeSnapshot;
                else
                    _snapshot.style.display = DisplayStyle.None;
                _delete.clicked += DeleteTestFile;
                _status.text = "Change a value, then click Refresh in Save File Viewer.";
                root.SetEnabled(true);
            }
            catch (Exception error)
            {
                if (enableVersion == _enableVersion)
                    _status.text = error.Message;
            }
        }

        void OnDisable()
        {
            _enableVersion++;
            _turns?.UnregisterValueChangedCallback(OnTurnsChanged);
            _playerName?.UnregisterValueChangedCallback(OnNameChanged);
            _stamina?.UnregisterValueChangedCallback(OnStaminaChanged);
            _ready?.UnregisterValueChangedCallback(OnReadyChanged);
            _weather?.UnregisterValueChangedCallback(OnWeatherChanged);
            if (_save != null)
                _save.clicked -= SaveRuntimeValue;
            if (_snapshot != null)
                _snapshot.clicked -= SaveRuntimeSnapshot;
            if (_delete != null)
                _delete.clicked -= DeleteTestFile;
        }

        void OnTurnsChanged(ChangeEvent<int> change) => s_model.turns = change.newValue;
        void OnNameChanged(ChangeEvent<string> change) => s_model.playerName = change.newValue;
        void OnStaminaChanged(ChangeEvent<float> change) => s_model.stamina = change.newValue;
        void OnReadyChanged(ChangeEvent<bool> change) => s_model.ready = change.newValue;
        void OnWeatherChanged(ChangeEvent<Enum> change) => s_model.weather = (Weather)change.newValue;

        void SaveRuntimeValue() => _ = SaveCurrentValuesAsync();

        void SaveRuntimeSnapshot() => _ = SaveCurrentValuesAsync($"Play Snapshot · Turns {s_model.turns}");

        async Task SaveCurrentValuesAsync(string snapshotTitle = null)
        {
            if (_saving)
                return;

            _saving = true;
            SetFileActionsEnabled(false);
            try
            {
                if (snapshotTitle == null)
                {
                    await SavenManager.SaveAsync<Model>();
                    _status.text = "Saved the current values to the test file.";
                }
                else
                {
                    await SavenManager.SaveSnapshotAsyncOnEditor<Model>(snapshotTitle);
                    _status.text = $"Created “{snapshotTitle}”. Stop Play and open Snapshots in Save File Viewer.";
                }
            }
            catch (Exception error)
            {
                _status.text = error.Message;
            }
            finally
            {
                _saving = false;
                SetFileActionsEnabled(true);
            }
        }

        void SetFileActionsEnabled(bool enabled)
        {
            _save.SetEnabled(enabled);
            _snapshot.SetEnabled(enabled);
            _delete.SetEnabled(enabled);
        }

        void DeleteTestFile()
        {
            try
            {
                File.Delete(_store.FilePath);
                _status.text = "Deleted the test file. The values above are still in memory.";
            }
            catch (Exception error)
            {
                _status.text = error.Message;
            }
        }

        public static SaveStore CreateStore()
        {
            var settings = SavenSettings.LoadFromResources();
            if (settings == null)
                throw new InvalidOperationException("Create Saven Settings to run the viewer test.");
            return settings.CreateSaveStore(FileName);
        }

        public enum Weather
        {
            Sunny,
            Rain,
            Snow
        }

        [Serializable]
        public sealed class Model
        {
            public int turns = 3;
            public string playerName = "Preview Player";
            public float stamina = 12.5f;
            public bool ready = true;
            public Weather weather = Weather.Sunny;
        }
    }
}
