using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Saven.Editor
{
    sealed class SavenSaveFileViewerPreview
    {
        const int _previewRefreshIntervalMs = 1000;
        static readonly MethodInfo s_saveSnapshot = typeof(SavenManager).GetMethod(nameof(SavenManager.SaveSnapshotAsyncOnEditor));

        Type _previewType;
        IVisualElementScheduledItem _previewRefresh;
        SavenSaveFileViewerTable _table;
        VisualElement _pickerHost;
        Action<string, HelpBoxMessageType> _showStatus;
        Action _selectionChanged;
        Func<bool> _previewingSnapshot;

        public Type SelectedModelType => _previewType;
        public SaveStore SelectedStore { get; private set; }

        public Task SaveSelectedSnapshotAsync(string title)
            => (Task)s_saveSnapshot.MakeGenericMethod(_previewType).Invoke(null, new object[] { title });

        static string _autoRefreshPreferenceKey => "IShix.Saven.SaveFileViewer.AutoRefresh:" + Application.dataPath;

        public static bool AutoRefreshEnabled
        {
            get => EditorPrefs.GetBool(_autoRefreshPreferenceKey, false);
            set => EditorPrefs.SetBool(_autoRefreshPreferenceKey, value);
        }

        public void Attach(SavenSaveFileViewerTable table, VisualElement pickerHost,
            Action<string, HelpBoxMessageType> showStatus, Action selectionChanged, Func<bool> previewingSnapshot)
        {
            _table = table;
            _pickerHost = pickerHost;
            _showStatus = showStatus;
            _selectionChanged = selectionChanged;
            _previewingSnapshot = previewingSnapshot;
        }

        public void Pause()
        {
            EditorApplication.update -= WaitForPreviewModels;
            SetAutoRefresh(false);
        }

        public void Detach()
        {
            Pause();
            _table = null;
            _pickerHost = null;
            _showStatus = null;
            _selectionChanged = null;
            _previewingSnapshot = null;
            SelectedStore = null;
        }

        public void Stop()
        {
            Detach();
            _previewType = null;
        }

        public void SetAutoRefresh(bool enabled)
        {
            _previewRefresh?.Pause();
            _previewRefresh = null;
            if (enabled && _table != null)
            {
                _previewRefresh = _table.View.schedule.Execute(() => RefreshPreviewValues(refreshSearch: false))
                    .StartingIn(_previewRefreshIntervalMs)
                    .Every(_previewRefreshIntervalMs);
            }
        }

        public void RefreshPreviewValues(bool refreshSearch = true)
        {
            if (EditorApplication.isPlaying && _previewType != null && SavenManager.IsInitialized &&
                _previewingSnapshot?.Invoke() != true)
                LoadPreview(_previewType, refreshSearch);
        }

        public void Reload()
        {
            if (_table == null)
                return;

            SelectedStore = null;
            _table.SetRoot(null, refreshSearch: false);
            _pickerHost.Clear();
            if (!SavenManager.IsInitialized)
            {
                _showStatus("Play Mode Preview — Waiting for Saven to initialize.", HelpBoxMessageType.Info);
                EditorApplication.update -= WaitForPreviewModels;
                EditorApplication.update += WaitForPreviewModels;
                _selectionChanged();
                _table.RebuildVisibleRows();
                return;
            }

            var types = SavenManager.GetStates().Select(state => state.GetType().GetGenericArguments()[0])
                .OrderBy(type => type.FullName, StringComparer.Ordinal).ToList();
            if (types.Count == 0)
            {
                _showStatus("Play Mode Preview — No registered save models.", HelpBoxMessageType.Info);
                _selectionChanged();
                _table.RebuildVisibleRows();
                return;
            }

            var index = types.IndexOf(_previewType);
            if (index < 0)
            {
                _table.ClearExpansion();
                index = 0;
            }
            var picker = new PopupField<string>(types.Select(type => type.FullName).ToList(), index)
            {
                tooltip = "Select a preview model"
            };
            picker.style.flexGrow = 1;
            picker.style.minWidth = 0;
            picker.RegisterValueChangedCallback(change =>
            {
                var nextIndex = picker.choices.IndexOf(change.newValue);
                if (ReferenceEquals(change.target, picker) && nextIndex >= 0 && types[nextIndex] != _previewType)
                    SelectPreview(types[nextIndex]);
            });
            _pickerHost.Add(picker);
            SelectPreview(types[index]);
        }

        void SelectPreview(Type modelType)
        {
            SelectedStore = SavenManager.GetEditorSaveStore(modelType);
            LoadPreview(modelType);
            _selectionChanged();
        }

        void WaitForPreviewModels()
        {
            if (!EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorApplication.update -= WaitForPreviewModels;
                return;
            }
            if (!SavenManager.IsInitialized)
                return;

            EditorApplication.update -= WaitForPreviewModels;
            Reload();
        }

        void LoadPreview(Type modelType, bool refreshSearch = true)
        {
            if (_table == null)
                return;

            var scrollView = modelType == _previewType ? _table.View.Q<ScrollView>() : null;
            var scrollOffset = scrollView?.scrollOffset ?? Vector2.zero;
            if (modelType != _previewType)
                _table.ClearExpansion();

            _previewType = modelType;
            SavenSaveDataRow root = null;
            try
            {
                var state = SavenManager.GetStates().First(item => item.GetType().GetGenericArguments()[0] == modelType);
                var model = state.GetType().GetProperty(nameof(SaveState<object>.Model)).GetValue(state);
                if (model != null)
                    root = SavenSaveDataRow.CreateRoot(modelType, model, usesUnityJson: false);

                _showStatus(model == null ? "Play Mode Preview — this model has no value yet."
                    : "Play Mode Preview — Read-only. Click Refresh to read the current values.", HelpBoxMessageType.Info);
            }
            catch (Exception error)
            {
                _showStatus(SavenSaveFileViewerDocument.Unwrap(error).Message, HelpBoxMessageType.Warning);
            }
            _table.SetRoot(root, refreshSearch);
            _table.RebuildVisibleRows();
            if (scrollView != null)
                scrollView.scrollOffset = scrollOffset;
        }
    }
}
