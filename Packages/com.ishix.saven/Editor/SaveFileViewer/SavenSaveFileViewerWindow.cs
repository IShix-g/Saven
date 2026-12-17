using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Saven.Editor
{
    sealed partial class SavenSaveFileViewerWindow : EditorWindow
    {
        [SerializeField] SavenSaveFileViewerDraft _retainedDraft;
        [SerializeField] string _playModeSavePath;
        [SerializeField] bool _playModeSnapshotsOpen;

        VisualElement _filePickerRow;
        HelpBox _status;
        Button _save;
        UnityEditor.UIElements.ToolbarToggle _editMode;
        readonly SavenSaveFileViewerPreview _playModePreview = new();
        SavenSaveFileViewerTable _table;
        bool _preview;
        bool _locked;
        List<SavenSaveFileViewerTarget> _targets;
        SavenSaveFileViewerDocument _document;
        [NonSerialized] int _loadedIndex = -1;
        VisualElement _draftActions;

        static string _selectedFilePreferenceKey => "IShix.Saven.SaveFileViewer.SelectedFile:" + Application.dataPath;
        static string _lockedPreferenceKey => "IShix.Saven.SaveFileViewer.Locked:" + Application.dataPath;
        static string _initialWidthPreferenceKey => "IShix.Saven.SaveFileViewer.InitialWidthApplied:" + Application.dataPath;

        [MenuItem("Window/Saven/Save File Viewer")]
        internal static void Open()
        {
            var window = GetWindow<SavenSaveFileViewerWindow>();
            if (window.docked || EditorPrefs.GetBool(_initialWidthPreferenceKey, false))
                return;

            var rect = window.position;
            if (rect.width < 900f)
            {
                rect.width = 900f;
                window.position = rect;
            }
            EditorPrefs.SetBool(_initialWidthPreferenceKey, true);
        }

        void OnEnable()
        {
            titleContent = new GUIContent("Save File Viewer");
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            NamedSaveSnapshots.Created += OnSnapshotCreated;
            SavenEditorSaveActivity.Changed += OnSaveActivityChanged;
        }
        void OnDisable()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            NamedSaveSnapshots.Created -= OnSnapshotCreated;
            SavenEditorSaveActivity.Changed -= OnSaveActivityChanged;
            CancelSnapshotListUpdate();
            _playModePreview.Pause();
        }

        void OnPlayModeChanged(PlayModeStateChange change)
        {
            switch (change)
            {
                case PlayModeStateChange.ExitingEditMode:
                    CaptureDiskDraft();
                    ReleaseRows();
                    break;
                case PlayModeStateChange.ExitingPlayMode:
                    _playModeSavePath = _playModePreview.SelectedStore?.FilePath;
                    _playModeSnapshotsOpen = _snapshotsPanel?.style.display == DisplayStyle.Flex;
                    _playModePreview.Stop();
                    ReleaseRows();
                    break;
                case PlayModeStateChange.EnteredPlayMode:
                case PlayModeStateChange.EnteredEditMode:
                    CreateGUI();
                    break;
            }
        }

        public void CreateGUI()
        {
            var preview = EditorApplication.isPlayingOrWillChangePlaymode;
            // Unity can call CreateGUI during a domain reload before delivering the mode event.
            if (_table?.View.parent == rootVisualElement && preview == _preview)
                return;

            _playModePreview.Detach();
            if (_table != null)
                _table.EditsChanged -= OnTableEditsChanged;
            _preview = preview;
            _locked = EditorPrefs.GetBool(_lockedPreferenceKey, false);
            rootVisualElement.Clear();
            _document = null;
            _loadedIndex = -1;
            _targets = null;

            var toolbar = new UnityEditor.UIElements.Toolbar();
            var refresh = new UnityEditor.UIElements.ToolbarButton(Refresh) { text = "Refresh" };
            _save = new UnityEditor.UIElements.ToolbarButton(Save) { text = "Save" };
            _editMode = new UnityEditor.UIElements.ToolbarToggle
            {
                text = "Edit Mode",
                tooltip = "Enable editing of save file values"
            };
            _editMode.RegisterValueChangedCallback(_ =>
            {
                _table.SetEditMode(_editMode.value);
                UpdateSaveButton();
                if (_document != null)
                    ShowModeStatus();
            });
            toolbar.Add(refresh);
            var autoRefreshEnabled = _preview && SavenSaveFileViewerPreview.AutoRefreshEnabled;
            if (_preview)
            {
                var autoRefresh = new UnityEditor.UIElements.ToolbarToggle
                {
                    text = "Auto Refresh",
                    tooltip = "Refresh the selected preview model every second."
                };
                autoRefresh.SetValueWithoutNotify(autoRefreshEnabled);
                autoRefresh.style.backgroundColor = ToolbarHighlight(autoRefreshEnabled);
                autoRefresh.RegisterValueChangedCallback(change =>
                {
                    autoRefresh.style.backgroundColor = ToolbarHighlight(change.newValue);
                    SavenSaveFileViewerPreview.AutoRefreshEnabled = change.newValue;
                    _playModePreview.SetAutoRefresh(change.newValue);
                });
                toolbar.Add(autoRefresh);
            }
            toolbar.Add(_editMode);
            toolbar.Add(_save);
            toolbar.Add(new VisualElement { style = { flexGrow = 1 } });
            toolbar.Add(MakeHelpButton());
            toolbar.Add(MakeLockButton());
            rootVisualElement.Add(toolbar);

            var filePickerHeader = MakeFilePickerHeader();
            _status = new HelpBox();
            if (_status.Q<Label>() is Label statusLabel)
                statusLabel.style.fontSize = 13;
            _draftActions = new VisualElement();
            _draftActions.style.flexDirection = FlexDirection.Row;
            _draftActions.style.display = DisplayStyle.None;
            _draftActions.Add(new Button(CopyRetainedDraft) { text = "Copy Pending Edits" });
            _draftActions.Add(new Button(DiscardRetainedDraft) { text = "Discard Draft" });
            _table = new SavenSaveFileViewerTable(rootVisualElement);
            _table.EditsChanged += OnTableEditsChanged;
            rootVisualElement.Add(filePickerHeader);
            rootVisualElement.Add(_status);
            rootVisualElement.Add(MakeSaveActivityPanel());
            rootVisualElement.Add(_draftActions);
            rootVisualElement.Add(_table.SearchBar);
            rootVisualElement.Add(_table.View);
            rootVisualElement.Add(_table.HoverPencil);
            rootVisualElement.Add(MakeSnapshotsPanel(filePickerHeader));

            if (_preview)
            {
                _playModePreview.Attach(_table, _filePickerRow, ShowStatus, OnPreviewSelectionChanged,
                    () => _snapshotBytes != null);
                _playModePreview.Reload();
                UpdateSaveButton();
                _playModePreview.SetAutoRefresh(autoRefreshEnabled);
            }
            else
            {
                var playModeSavePath = _playModeSavePath;
                var reopenSnapshots = _playModeSnapshotsOpen;
                _playModeSavePath = null;
                _playModeSnapshotsOpen = false;
                ReloadFiles(_retainedDraft, playModeSavePath);
                if (reopenSnapshots && CanViewSnapshots() && SavenSaveCatalog.PathComparer.Equals(SnapshotFilePath, playModeSavePath))
                    ToggleSnapshotsPanel();
            }
        }

        VisualElement MakeFilePickerHeader()
        {
            var header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.alignItems = Align.Center;
            header.style.paddingLeft = 8;
            header.style.paddingRight = 4;
            header.style.paddingTop = 4;
            header.style.paddingBottom = 4;

            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(SavenSettingsWindow.LogoPath);
            if (texture != null)
            {
                var logo = new Image { image = texture, scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
                logo.style.width = 79.2f;
                logo.style.height = 26.4f;
                logo.style.marginRight = 10;
                logo.style.flexShrink = 0;
                header.Add(logo);
            }

            var content = new VisualElement();
            content.style.flexGrow = 1;
            content.style.minWidth = 0;
            var title = new Label(_preview ? "Preview Model" : "Save File");
            title.style.marginLeft = 0;
            title.style.marginRight = 0;
            title.style.marginTop = 0;
            title.style.marginBottom = 0;
            title.style.paddingLeft = 3;
            title.style.unityTextAlign = TextAnchor.MiddleLeft;
            content.Add(title);

            _filePickerRow = new VisualElement();
            _filePickerRow.style.flexDirection = FlexDirection.Row;
            _filePickerRow.style.alignItems = Align.Center;
            _filePickerRow.style.flexGrow = 1;
            _filePickerRow.style.minWidth = 0;
            var pickerLine = new VisualElement();
            pickerLine.style.flexDirection = FlexDirection.Row;
            pickerLine.style.alignItems = Align.Center;
            pickerLine.Add(_filePickerRow);

            _snapshotsButton = new Button(ToggleSnapshotsPanel)
            {
                text = "Snapshots ▾",
                tooltip = "Named snapshots of the selected save file"
            };
            _snapshotsButton.style.flexShrink = 0;
            _snapshotsButton.style.height = 20;
            _snapshotsButton.SetEnabled(false);
            pickerLine.Add(_snapshotsButton);
            content.Add(pickerLine);
            header.Add(content);
            return header;
        }

        static Button MakeHelpButton()
        {
            var button = new UnityEditor.UIElements.ToolbarButton(SavenSaveFileViewerHelpWindow.Open)
            {
                tooltip = "Save File Viewer Help"
            };
            var icon = new Image
            {
                image = EditorGUIUtility.IconContent("_Help").image,
                pickingMode = PickingMode.Ignore
            };
            icon.style.width = icon.style.height = 16;
            button.style.alignItems = Align.Center;
            button.style.justifyContent = Justify.Center;
            button.Add(icon);
            return button;
        }

        Button MakeLockButton()
        {
            var button = new UnityEditor.UIElements.ToolbarButton { name = "save-viewer-lock" };
            button.style.alignItems = Align.Center;
            button.style.justifyContent = Justify.Center;
            button.style.flexShrink = 0;
            var icon = new IMGUIContainer(DrawLockIcon) { pickingMode = PickingMode.Ignore, focusable = false };
            icon.style.width = icon.style.height = 16;
            button.Add(icon);
            button.clicked += () =>
            {
                _locked = !_locked;
                EditorPrefs.SetBool(_lockedPreferenceKey, _locked);
                UpdateAppearance();
                UpdateSaveButton();
                if (_document != null && _retainedDraft is not { HasEdits: true })
                    ShowModeStatus();
            };
            UpdateAppearance();
            return button;

            void UpdateAppearance()
            {
                button.tooltip = _locked ? "Unlock Save File Viewer" : "Lock Save File Viewer";
                icon.MarkDirtyRepaint();
            }
        }

        void DrawLockIcon()
        {
            if (Event.current.type != EventType.Repaint)
                return;

            var rect = new Rect(0, 0, 16, 16);
            // Resolve the style in the active Editor skin so Unity picks the theme and DPI variant.
            var lockStyle = GUI.skin.FindStyle("IN LockButton");
            if (lockStyle != null)
                lockStyle.Draw(rect, GUIContent.none, false, false, _locked, false);
            else
                GUI.Label(rect, _locked ? "●" : "○", EditorStyles.centeredGreyMiniLabel);
        }

        void Refresh()
        {
            if (_preview)
            {
                var snapshotsOpen = _snapshotsPanel.style.display == DisplayStyle.Flex;
                _playModePreview.Reload();
                if (snapshotsOpen && CanViewSnapshots())
                    ToggleSnapshotsPanel();
            }
            else if (_retainedDraft is { HasEdits: true })
                ReloadFiles(_retainedDraft);
            else if (ConfirmDiscard())
                ReloadFiles();
        }

        void UpdateSaveButton()
        {
            var canEdit = CanEditSave();
            _editMode.SetEnabled(canEdit);
            _table.SetEditingAllowed(canEdit && _snapshotBytes == null);
            var canSave = CanSave();
            UpdateSnapshotActions();
            _save.SetEnabled(canSave);
            _save.style.backgroundColor = ToolbarHighlight(canSave);
        }

        bool CanEditSave() => !_locked && !_preview && !EditorApplication.isPlayingOrWillChangePlaymode &&
            _document != null && _retainedDraft is not { HasEdits: true };

        bool CanSave() => CanEditSave() && _snapshotBytes == null && _table.HasEdits &&
            (_editMode.value || _table.HasInlineEdits);

        static StyleColor ToolbarHighlight(bool active) => active
            ? new StyleColor(EditorGUIUtility.isProSkin
                ? new Color(0.24f, 0.32f, 0.41f) : new Color(0.77f, 0.84f, 0.91f))
            : new StyleColor(StyleKeyword.Null);

        void ShowModeStatus()
        {
            if (_snapshotBytes != null)
            {
                ShowStatus($"Previewing: {_selectedSnapshot?.Name}", HelpBoxMessageType.Info);
                return;
            }

            var message = _locked ? (HasEdits()
                    ? "Viewer locked. Unsaved changes are kept."
                    : "Viewer locked. Click the lock to enable editing.")
                : _editMode.value || _table.HasInlineEdits ? "Edit a value and click Save."
                : HasEdits() ? "Unsaved changes are kept. Turn on Edit Mode to save them."
                : "Click a value to edit it, or turn on Edit Mode to edit multiple values.";
            ShowStatus(message, HelpBoxMessageType.Info);
        }

        void ShowStatus(string text, HelpBoxMessageType type)
        {
            _status.text = text;
            _status.messageType = type;
        }

        void ReleaseRows()
        {
            CloseSnapshotsPanel();
            SetActivityPath(null);
            _document = null;
            _table?.ClearDocument();
            _table?.RebuildVisibleRows();
        }

        void OnTableEditsChanged()
        {
            if (!_editMode.value)
                ShowModeStatus();
            UpdateSaveButton();
        }

        void CaptureDiskDraft()
        {
            if (_preview || _retainedDraft is { HasEdits: true })
                return;

            // Play mode can change before CreateGUI rebuilds the table after a script reload.
            if (_table == null || _targets == null || _loadedIndex < 0 || _loadedIndex >= _targets.Count)
                return;

            _retainedDraft = _table.CaptureDraft(_targets[_loadedIndex].FilePath, _document?.Fingerprint);
        }

        void ReloadFiles(SavenSaveFileViewerDraft draft = null, string playModeSavePath = null)
        {
            var selectedPath = draft?.FilePath ?? (_loadedIndex >= 0 ? _targets[_loadedIndex].FilePath : null);
            _filePickerRow.Clear();

            try
            {
                _targets = SavenSaveFileViewerTarget.FindAll(out var message);
                if (draft is { HasEdits: true } && !_targets.Any(target => target.FilePath == draft.FilePath))
                    _targets.Add(new SavenSaveFileViewerTarget(draft.FilePath, missing: true));

                if (_targets.Count == 0)
                {
                    ClearSelection(message, HelpBoxMessageType.Info);
                    return;
                }
            }
            catch (Exception error)
            {
                ClearSelection(SavenSaveFileViewerDocument.Unwrap(error).Message, HelpBoxMessageType.Error);
                return;
            }

            var index = -1;
            if (playModeSavePath != null && draft is not { HasEdits: true })
                index = _targets.FindIndex(target => SavenSaveCatalog.PathComparer.Equals(target.FilePath, playModeSavePath));
            if (index < 0)
                index = _targets.FindIndex(target => target.FilePath == selectedPath);

            if (index < 0)
            {
                _table.ClearExpansion();
                var rememberedFile = EditorPrefs.GetString(_selectedFilePreferenceKey, string.Empty);
                index = _targets.FindIndex(target => !target.Missing &&
                    SavenSaveCatalog.PathComparer.Equals(Path.GetFileName(target.FilePath), rememberedFile));
                if (index < 0)
                    index = 0;
            }

            var picker = new PopupField<string>(_targets.Select(target => target.DisplayName).ToList(), index)
            {
                tooltip = "Select a save file"
            };
            picker.RegisterValueChangedCallback(change =>
            {
                if (!ReferenceEquals(change.target, picker))
                    return;

                var nextIndex = picker.choices.IndexOf(change.newValue);
                if (nextIndex < 0 || nextIndex == _loadedIndex)
                    return;

                if (ConfirmDiscard())
                {
                    _retainedDraft = null;
                    EditorPrefs.SetString(_selectedFilePreferenceKey, Path.GetFileName(_targets[nextIndex].FilePath));
                    if (_targets[_loadedIndex].Missing)
                    {
                        _loadedIndex = nextIndex;
                        _table.ClearExpansion();
                        ReloadFiles();
                    }
                    else
                        Load(nextIndex);
                }
                else
                    picker.SetValueWithoutNotify(picker.choices[_loadedIndex]);
            });
            picker.style.flexGrow = 1;
            picker.style.minWidth = 0;
            _filePickerRow.Add(picker);

            var revealIcon = new Image
            {
                image = EditorGUIUtility.IconContent("FolderOpened Icon").image,
                pickingMode = PickingMode.Ignore,
                scaleMode = ScaleMode.ScaleToFit
            };
            revealIcon.style.width = 16;
            revealIcon.style.height = 16;
            var reveal = new Button(RevealSelectedFile) { tooltip = "Reveal selected save file" };
            reveal.style.width = 25;
            reveal.style.height = 20;
            reveal.style.flexShrink = 0;
            reveal.style.paddingLeft = 0;
            reveal.style.paddingRight = 0;
            reveal.style.alignItems = Align.Center;
            reveal.style.justifyContent = Justify.Center;
            reveal.Add(revealIcon);
            _filePickerRow.Add(reveal);
            _loadedIndex = index;
            Load(index, draft);
        }

        void CopyRetainedDraft()
        {
            if (_retainedDraft is { HasEdits: true })
                EditorGUIUtility.systemCopyBuffer = string.Join("\n", _retainedDraft.Edits.Select(edit => $"{edit.Path} = {edit.Value}"));
        }

        void DiscardRetainedDraft()
        {
            if (!ConfirmDiscard())
                return;

            _retainedDraft = null;
            ReloadFiles();
        }

        void RevealSelectedFile()
        {
            if (_loadedIndex < 0)
                return;

            var path = _targets[_loadedIndex].FilePath;
            if (File.Exists(path))
                EditorUtility.RevealInFinder(path);
            else
                ShowStatus("This file is no longer in the save directory. Click Refresh to update the list.",
                    HelpBoxMessageType.Warning);
        }

        void ClearSelection(string message, HelpBoxMessageType type)
        {
            CloseSnapshotsPanel();
            SetActivityPath(null);
            _table.ClearDocument();
            _loadedIndex = -1;
            _document = null;
            _table.ClearExpansion();
            if (_retainedDraft is { HasEdits: true })
                ShowBlockedDraft("Could not reopen the original file.");
            else
            {
                _draftActions.style.display = DisplayStyle.None;
                ShowStatus(message, type);
            }
            _table.RebuildVisibleRows();
            UpdateSaveButton();
        }

        bool HasEdits() => _table.HasEdits || _retainedDraft is { HasEdits: true };

        bool ConfirmDiscard() => !HasEdits() || EditorUtility.DisplayDialog(
            "Discard edits?", "Reloading will discard the changes in the table.", "Discard", "Cancel");

        void Load(int index, SavenSaveFileViewerDraft draft = null)
        {
            if (_preview || EditorApplication.isPlayingOrWillChangePlaymode || index < 0)
                return;

            CloseSnapshotsPanel();
            if (index != _loadedIndex)
                _table.ClearExpansion();
            _table.ClearDocument();
            _loadedIndex = index;
            _document = null;
            _draftActions.style.display = DisplayStyle.None;
            var target = _targets[index];
            SetActivityPath(target.FilePath);
            var restoring = draft != null && target.FilePath == draft.FilePath;
            if (restoring)
                _table.RestoreExpansion(draft);
            if (draft is not { HasEdits: true })
                _retainedDraft = null;

            try
            {
                if (target.Missing)
                    ShowBlockedDraft("The original save file was deleted or moved.");
                else if (target.ModelType == null)
                {
                    var message = target.RegistrationError;
                    if (_retainedDraft is { HasEdits: true })
                        ShowBlockedDraft(message);
                    else
                        ShowStatus(message, HelpBoxMessageType.Warning);
                }
                else
                {
                    _document = SavenSaveFileViewerDocument.Open(target.ModelType, target.Store);
                    _table.SetRoot(_document.CreateRoot());
                    if (restoring && !_table.TryRestoreEdits(draft, _document.Fingerprint))
                        ShowBlockedDraft("The original save changed on disk or no longer matches the pending edits.");
                    else
                    {
                        _retainedDraft = null;
                        ShowModeStatus();
                    }
                }
            }
            catch (Exception error)
            {
                _document = null;
                var message = SavenSaveFileViewerDocument.Unwrap(error) is FileNotFoundException or DirectoryNotFoundException
                    ? "This file is no longer in the save directory. Click Refresh to update the list."
                    : SavenSaveFileViewerDocument.Unwrap(error).Message;
                if (_retainedDraft is { HasEdits: true })
                    ShowBlockedDraft(message);
                else
                    ShowStatus(message, HelpBoxMessageType.Warning);
            }
            UpdateSaveButton();
            _table.RebuildVisibleRows();
        }

        void ShowBlockedDraft(string message)
        {
            ShowStatus($"{message} Pending edits for {Path.GetFileName(_retainedDraft.FilePath)} are kept.",
                HelpBoxMessageType.Warning);
            _draftActions.style.display = DisplayStyle.Flex;
        }

        void Save()
        {
            if (!CanSave())
                return;

            try
            {
                _document.Save(_table.GetEdits());
                Load(_loadedIndex);
                if (_document != null)
                    ShowStatus("Saved. The previous file is available as .before-edit.bak.", HelpBoxMessageType.Info);
            }
            catch (Exception error)
            {
                ShowStatus(SavenSaveFileViewerDocument.Unwrap(error).Message, HelpBoxMessageType.Error);
            }
        }
    }
}
