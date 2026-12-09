using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Saven.Editor
{
    sealed partial class SavenSaveFileViewerWindow
    {
        Button _snapshotsButton;
        VisualElement _snapshotsPanel;
        Vector2 _snapshotPanelSize;
        Button _openSnapshotForm;
        VisualElement _snapshotForm;
        TextField _snapshotTitleInput;
        Button _createSnapshot;
        bool _creatingSnapshot;
        ScrollView _snapshotList;
        List<NamedSaveSnapshots.Entry> _pendingSnapshotRows;
        bool _firstSnapshotRowStriped;
        VisualElement _snapshotActions;
        Label _expandedSnapshotChevron;
        Label _snapshotActionHint;
        Button _restoreSnapshot;
        Button _deleteSnapshot;
        NamedSaveSnapshots.Entry? _selectedSnapshot;
        byte[] _snapshotBytes;
        string _snapshotPreviewProblem;

        VisualElement MakeSnapshotsPanel(VisualElement filePickerHeader)
        {
            CancelSnapshotListUpdate();
            _selectedSnapshot = null;
            _expandedSnapshotChevron = null;
            _snapshotBytes = null;
            _snapshotPreviewProblem = null;
            var panel = new VisualElement();
            _snapshotsPanel = panel;
            var style = panel.style;
            style.display = DisplayStyle.None;
            style.position = Position.Absolute;
            style.right = 6;
            style.width = 250;
            style.maxWidth = Length.Percent(96);
            style.paddingLeft = style.paddingRight = 12;
            style.paddingTop = 12;
            style.paddingBottom = 18;
            var dark = EditorGUIUtility.isProSkin;
            style.backgroundColor = dark ? new Color(.23f, .23f, .23f) : new Color(.85f, .85f, .85f);
            var border = dark ? new Color(.13f, .13f, .13f) : new Color(.58f, .58f, .58f);
            style.borderTopColor = style.borderRightColor = style.borderBottomColor = style.borderLeftColor = border;
            style.borderTopWidth = style.borderRightWidth = style.borderBottomWidth = style.borderLeftWidth = 1;
            style.borderTopLeftRadius = style.borderTopRightRadius = style.borderBottomLeftRadius = style.borderBottomRightRadius = 5;

            var host = rootVisualElement;
            void FitPanel()
            {
                var top = filePickerHeader.layout.yMax + 4;
                var height = host.layout.height;
                if (float.IsNaN(top) || float.IsNaN(height))
                    return;

                style.top = top;
                style.maxHeight = Mathf.Max(0, height - top - 6);
            }
            EventCallback<GeometryChangedEvent> fitHost = _ => FitPanel();
            host.RegisterCallback(fitHost);
            filePickerHeader.RegisterCallback(fitHost);
            panel.RegisterCallback<DetachFromPanelEvent>(_ => host.UnregisterCallback(fitHost));

            _openSnapshotForm = new Button(OpenSnapshotForm) { text = "Create Snapshot…" };
            _openSnapshotForm.style.minHeight = 26;
            _openSnapshotForm.style.backgroundColor = dark ? new Color(.24f, .38f, .55f) : new Color(.18f, .34f, .55f);
            _openSnapshotForm.style.color = Color.white;
            panel.Add(_openSnapshotForm);
            panel.Add(MakeSnapshotForm());

            var savedHeading = MakeSnapshotSection(border);
            savedHeading.Add(MakeSnapshotHeading("Saved Snapshots"));
            panel.Add(savedHeading);

            _snapshotList = new ScrollView(ScrollViewMode.Vertical)
            {
                verticalScrollerVisibility = ScrollerVisibility.Auto,
                horizontalScrollerVisibility = ScrollerVisibility.Hidden
            };
            _snapshotList.style.maxHeight = 184;
            _snapshotList.style.minHeight = 0;
            _snapshotList.style.flexShrink = 1;
            _snapshotList.style.marginTop = 6;
            panel.Add(_snapshotList);
            panel.Add(MakeSnapshotResizeGrip(host, panel, dark));
            ApplySnapshotPanelSize(panel);
            MakeSnapshotActions(border);
            return panel;
        }

        VisualElement MakeSnapshotResizeGrip(VisualElement host, VisualElement panel, bool dark)
        {
            var grip = new VisualElement { tooltip = "Drag to resize Snapshots" };
            grip.style.position = Position.Absolute;
            grip.style.left = grip.style.bottom = 2;
            grip.style.width = grip.style.height = 16;
            grip.generateVisualContent += context =>
            {
                var painter = context.painter2D;
                painter.strokeColor = dark ? new Color(.61f, .61f, .61f) : new Color(.39f, .39f, .39f);
                painter.lineWidth = 1;
                painter.BeginPath();
                painter.MoveTo(new Vector2(3, 12));
                painter.LineTo(new Vector2(12, 3));
                painter.MoveTo(new Vector2(8, 13));
                painter.LineTo(new Vector2(13, 8));
                painter.Stroke();
            };

            var origin = Vector2.zero;
            var initialSize = Vector2.zero;
            grip.RegisterCallback<PointerDownEvent>(evt =>
            {
                if (evt.button != 0 || !evt.isPrimary)
                    return;

                origin = evt.position;
                initialSize = panel.layout.size;
                grip.CapturePointer(evt.pointerId);
                evt.StopPropagation();
            });
            grip.RegisterCallback<PointerMoveEvent>(evt =>
            {
                if (!grip.HasPointerCapture(evt.pointerId))
                    return;

                var delta = (Vector2)evt.position - origin;
                var maxWidth = host.layout.width * .96f;
                var maxHeight = Mathf.Max(0, host.layout.height - panel.layout.y - 6);
                var minHeight = Mathf.Min(145, initialSize.y, maxHeight);
                _snapshotPanelSize = new Vector2(
                    Mathf.Clamp(initialSize.x - delta.x, Mathf.Min(220, maxWidth), maxWidth),
                    Mathf.Clamp(initialSize.y + delta.y, minHeight, maxHeight));
                ApplySnapshotPanelSize(panel);
                evt.StopPropagation();
            });
            grip.RegisterCallback<PointerUpEvent>(evt =>
            {
                if (evt.button == 0 && grip.HasPointerCapture(evt.pointerId))
                {
                    grip.ReleasePointer(evt.pointerId);
                    evt.StopPropagation();
                }
            });
            grip.RegisterCallback<PointerCancelEvent>(evt =>
            {
                if (grip.HasPointerCapture(evt.pointerId))
                    grip.ReleasePointer(evt.pointerId);
            });
            return grip;
        }

        void ApplySnapshotPanelSize(VisualElement panel)
        {
            if (_snapshotPanelSize.x <= 0 || _snapshotPanelSize.y <= 0)
                return;

            panel.style.width = _snapshotPanelSize.x;
            panel.style.height = _snapshotPanelSize.y;
            _snapshotList.style.maxHeight = StyleKeyword.None;
            _snapshotList.style.flexGrow = 1;
        }

        VisualElement MakeSnapshotForm()
        {
            _snapshotForm = new VisualElement();
            _snapshotForm.style.display = DisplayStyle.None;
            _snapshotForm.Add(MakeSnapshotHeading("Create Snapshot"));

            _snapshotTitleInput = new TextField("Title") { maxLength = NamedSaveSnapshots.MaxNameLength };
            _snapshotTitleInput.style.marginTop = 8;
            _snapshotTitleInput.labelElement.style.minWidth = 0;
            _snapshotTitleInput.labelElement.style.width = 42;
            _snapshotTitleInput.labelElement.style.flexShrink = 0;
            _snapshotTitleInput.RegisterValueChangedCallback(_ => UpdateSnapshotActions());
            _snapshotForm.Add(_snapshotTitleInput);

            var buttons = MakeSnapshotButtonRow();
            buttons.style.justifyContent = Justify.FlexEnd;
            buttons.Add(new Button(CloseSnapshotForm) { text = "Cancel" });
            _createSnapshot = new Button(CreateSnapshot) { text = "Create" };
            buttons.Add(_createSnapshot);
            _snapshotForm.Add(buttons);
            return _snapshotForm;
        }

        void MakeSnapshotActions(Color border)
        {
            _snapshotActions = new VisualElement();
            _snapshotActions.style.borderBottomWidth = 1;
            _snapshotActions.style.borderBottomColor = border;
            _snapshotActions.style.paddingLeft = _snapshotActions.style.paddingRight = 8;
            _snapshotActions.style.paddingBottom = 8;
            _snapshotActions.RegisterCallback<GeometryChangedEvent>(_ =>
            {
                if (_snapshotActions.parent is { } row)
                    ScheduleSnapshotScroll(row);
            });

            _snapshotActionHint = new Label();
            _snapshotActionHint.style.whiteSpace = WhiteSpace.Normal;
            _snapshotActionHint.style.marginBottom = 3;
            _snapshotActions.Add(_snapshotActionHint);

            var buttons = MakeSnapshotButtonRow();
            buttons.style.justifyContent = Justify.FlexEnd;
            buttons.style.marginTop = 0;
            _deleteSnapshot = new Button(DeleteSnapshot) { text = "Delete…" };
            buttons.Add(_deleteSnapshot);
            _restoreSnapshot = new Button(RestoreSnapshot) { text = "Restore…" };
            buttons.Add(_restoreSnapshot);
            _snapshotActions.Add(buttons);
        }

        static VisualElement MakeSnapshotSection(Color border)
        {
            var section = new VisualElement();
            section.style.borderTopWidth = 1;
            section.style.borderTopColor = border;
            section.style.marginTop = 12;
            section.style.paddingTop = 10;
            return section;
        }

        static Label MakeSnapshotHeading(string text)
        {
            var heading = new Label(text) { enableRichText = false };
            heading.style.unityFontStyleAndWeight = FontStyle.Bold;
            return heading;
        }

        static VisualElement MakeSnapshotButtonRow()
        {
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.flexWrap = Wrap.Wrap;
            row.style.marginTop = 8;
            return row;
        }

        bool CanManageSnapshots() => !_preview && !EditorApplication.isPlayingOrWillChangePlaymode &&
            _loadedIndex >= 0 && _document != null;

        bool CanViewSnapshots() => _preview
            ? EditorApplication.isPlaying && _playModePreview.SelectedStore != null
            : CanManageSnapshots();

        string SnapshotFilePath => _preview ? _playModePreview.SelectedStore.FilePath : _targets[_loadedIndex].FilePath;

        bool CanCreateSnapshot() => CanViewSnapshots() && !_creatingSnapshot;

        bool CanDeleteSnapshot() => !_locked && CanViewSnapshots() && _selectedSnapshot != null;

        bool CanRestoreSnapshot() => !_locked && CanManageSnapshots() && _snapshotBytes != null && !HasEdits();

        void ToggleSnapshotsPanel()
        {
            if (!CanViewSnapshots())
                return;

            if (_snapshotsPanel.style.display == DisplayStyle.Flex)
            {
                CloseSnapshotActions();
                CloseSnapshotsPanel();
                return;
            }

            _snapshotsPanel.style.display = DisplayStyle.Flex;
            _snapshotsButton.text = "Snapshots ▴";
            ReloadSnapshots();
        }

        void CloseSnapshotsPanel()
        {
            _snapshotBytes = null;
            _selectedSnapshot = null;
            _snapshotPreviewProblem = null;
            if (_snapshotsPanel == null)
                return;

            _snapshotsPanel.style.display = DisplayStyle.None;
            CancelSnapshotListUpdate();
            CollapseSnapshotRow();
            _snapshotList.Clear();
            _snapshotList.scrollOffset = Vector2.zero;
            CloseSnapshotForm();
            if (_snapshotsButton != null)
                _snapshotsButton.text = "Snapshots ▾";
        }

        void OpenSnapshotForm()
        {
            if (!CanCreateSnapshot())
                return;

            CloseSnapshotActions();
            _openSnapshotForm.style.display = DisplayStyle.None;
            _snapshotForm.style.display = DisplayStyle.Flex;
            UpdateSnapshotActions();
            _snapshotTitleInput.schedule.Execute(() => _snapshotTitleInput.Focus());
        }

        void CloseSnapshotForm()
        {
            _snapshotTitleInput.SetValueWithoutNotify(string.Empty);
            _snapshotForm.style.display = DisplayStyle.None;
            _openSnapshotForm.style.display = DisplayStyle.Flex;
            UpdateSnapshotActions();
        }

        void UpdateSnapshotActions()
        {
            if (_snapshotsButton == null)
                return;

            var canView = CanViewSnapshots();
            _snapshotsButton.SetEnabled(canView);
            var canCreate = CanCreateSnapshot();
            _openSnapshotForm.SetEnabled(canCreate);
            _snapshotTitleInput.SetEnabled(canCreate);
            _createSnapshot.SetEnabled(canCreate && !string.IsNullOrWhiteSpace(_snapshotTitleInput.value));
            _deleteSnapshot.SetEnabled(CanDeleteSnapshot());
            _restoreSnapshot.SetEnabled(CanRestoreSnapshot());
            var hint = _snapshotPreviewProblem ?? (_preview ? "Stop Play to restore this snapshot." : null);
            _snapshotActionHint.text = hint;
            _snapshotActionHint.style.display = hint == null ? DisplayStyle.None : DisplayStyle.Flex;
        }

        void ReloadSnapshots()
        {
            CancelSnapshotListUpdate();
            _firstSnapshotRowStriped = false;
            _snapshotList.Clear();
            try
            {
                var snapshots = new NamedSaveSnapshots(SnapshotFilePath).List();
                if (snapshots.Length == 0)
                {
                    _snapshotList.Add(new Label("No saved snapshots yet."));
                    return;
                }

                using var formatter = new SnapshotDateFormatter();
                for (var index = 0; index < snapshots.Length; index++)
                {
                    var snapshot = snapshots[index];
                    _snapshotList.Add(MakeSnapshotRow(snapshot, formatter.Format(snapshot.CreatedUtc), alternate: index % 2 != 0));
                }
            }
            catch (Exception error)
            {
                _snapshotList.Add(new HelpBox(error.Message, HelpBoxMessageType.Error));
            }
        }

        void OnSnapshotCreated(string savePath, NamedSaveSnapshots.Entry snapshot)
        {
            if (!HasOpenPlaySnapshotList() || !SavenSaveCatalog.PathComparer.Equals(SnapshotFilePath, savePath))
                return;

            _pendingSnapshotRows ??= new List<NamedSaveSnapshots.Entry>();
            // Schedule only after a creation, so the Viewer updates outside the save lock.
            if (_pendingSnapshotRows.Count == 0)
                EditorApplication.update += AddPendingSnapshotRows;
            _pendingSnapshotRows.Add(snapshot);
        }

        bool HasOpenPlaySnapshotList()
            => _preview && _snapshotsPanel != null && _snapshotsPanel.style.display == DisplayStyle.Flex && CanViewSnapshots();

        void CancelSnapshotListUpdate()
        {
            if (_pendingSnapshotRows is not { Count: > 0 })
                return;

            EditorApplication.update -= AddPendingSnapshotRows;
            _pendingSnapshotRows.Clear();
        }

        void AddPendingSnapshotRows()
        {
            EditorApplication.update -= AddPendingSnapshotRows;
            try
            {
                if (!HasOpenPlaySnapshotList())
                    return;

                using var formatter = new SnapshotDateFormatter();
                foreach (var snapshot in _pendingSnapshotRows)
                    InsertSnapshotRow(snapshot, formatter);
            }
            finally
            {
                _pendingSnapshotRows.Clear();
            }
        }

        void InsertSnapshotRow(NamedSaveSnapshots.Entry snapshot, SnapshotDateFormatter formatter)
        {
            var rows = _snapshotList.contentContainer;
            var hasRows = rows.childCount != 0 && rows[0].userData is NamedSaveSnapshots.Entry;
            if (!hasRows)
                _snapshotList.Clear();

            var index = 0;
            while (index < rows.childCount && rows[index].userData is NamedSaveSnapshots.Entry other &&
                other.CreatedUtc > snapshot.CreatedUtc)
                index++;

            if (index == 0)
                _firstSnapshotRowStriped = hasRows && !_firstSnapshotRowStriped;

            _snapshotList.Insert(index, MakeSnapshotRow(snapshot, formatter.Format(snapshot.CreatedUtc),
                alternate: _firstSnapshotRowStriped ^ (index % 2 != 0)));

            // Only needed when the new timestamp sorts behind an existing row.
            if (index > 0)
                for (var next = index + 1; next < rows.childCount; next++)
                    SetSnapshotRowStripe(rows[next], _firstSnapshotRowStriped ^ (next % 2 != 0));
        }

        static void SetSnapshotRowStripe(VisualElement row, bool alternate)
        {
            row.style.backgroundColor = alternate
                ? new StyleColor(EditorGUIUtility.isProSkin ? new Color(1f, 1f, 1f, .06f) : new Color(0f, 0f, 0f, .06f))
                : new StyleColor(StyleKeyword.Null);
        }

        VisualElement MakeSnapshotRow(NamedSaveSnapshots.Entry snapshot, string localDate, bool alternate)
        {
            var row = new VisualElement { userData = snapshot };
            SetSnapshotRowStripe(row, alternate);

            var chevron = new Label("›") { pickingMode = PickingMode.Ignore };
            chevron.style.flexShrink = 0;
            chevron.style.width = 18;
            chevron.style.marginLeft = 6;
            chevron.style.unityTextAlign = TextAnchor.MiddleCenter;
            chevron.style.scale = new Scale(new Vector3(1.5f, 1.5f, 1f));

            var header = new Button(() => ToggleSnapshotRow(snapshot, row, chevron)) { tooltip = snapshot.Name };
            header.style.flexDirection = FlexDirection.Row;
            header.style.alignItems = Align.Center;
            header.style.unityTextAlign = TextAnchor.MiddleLeft;
            header.style.marginLeft = header.style.marginRight = header.style.marginTop = header.style.marginBottom = 0;
            header.style.paddingLeft = header.style.paddingRight = 6;
            header.style.paddingTop = header.style.paddingBottom = 5;
            header.style.backgroundColor = Color.clear;
            header.style.borderTopWidth = header.style.borderRightWidth = header.style.borderBottomWidth = header.style.borderLeftWidth = 0;
            row.Add(header);

            var details = new VisualElement { pickingMode = PickingMode.Ignore };
            details.style.flexGrow = 1;
            details.style.minWidth = 0;
            var title = new Label(snapshot.Name) { enableRichText = false, pickingMode = PickingMode.Ignore };
            title.style.overflow = Overflow.Hidden;
            title.style.textOverflow = TextOverflow.Ellipsis;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            details.Add(title);

            var time = new Label(localDate) { pickingMode = PickingMode.Ignore };
            time.style.whiteSpace = WhiteSpace.Normal;
            time.style.fontSize = 11;
            time.style.marginTop = 2;
            details.Add(time);
            header.Add(details);
            header.Add(chevron);
            return row;
        }

        void ScheduleSnapshotScroll(VisualElement row)
        {
            row.schedule.Execute(() =>
            {
                if (_snapshotActions.parent != row)
                    return;

                var viewportHeight = _snapshotList.contentViewport.layout.height;
                if (viewportHeight > 0)
                    _snapshotList.ScrollTo(row.layout.height <= viewportHeight ? row : _snapshotActions);
            });
        }

        void CollapseSnapshotRow()
        {
            if (_snapshotActions.parent != null)
                _snapshotActions.RemoveFromHierarchy();
            if (_expandedSnapshotChevron != null)
                _expandedSnapshotChevron.style.rotate = StyleKeyword.Null;
            _expandedSnapshotChevron = null;
        }

        async void CreateSnapshot()
        {
            if (!CanCreateSnapshot() || _snapshotForm.style.display != DisplayStyle.Flex)
                return;

            var form = _snapshotForm;
            var playStore = _playModePreview.SelectedStore;
            var title = _snapshotTitleInput.value;
            _creatingSnapshot = true;
            UpdateSnapshotActions();

            try
            {
                if (_preview)
                    await _playModePreview.SaveSelectedSnapshotAsync(title);
                else
                    _document.CreateSnapshot(title);

                if (!IsCurrentSnapshotForm(form, playStore))
                    return;

                CloseSnapshotForm();
                ReloadSnapshots();
                _snapshotList.scrollOffset = Vector2.zero;
                var message = !_preview && HasEdits()
                    ? "Snapshot created from the saved file. Pending edits are kept."
                    : "Snapshot created.";
                ShowStatus(message, HelpBoxMessageType.Info);
            }
            catch (Exception error)
            {
                if (IsCurrentSnapshotForm(form, playStore))
                    ShowStatus(SavenSaveFileViewerDocument.Unwrap(error).Message, HelpBoxMessageType.Error);
            }
            finally
            {
                _creatingSnapshot = false;
                UpdateSnapshotActions();
            }
        }

        bool IsCurrentSnapshotForm(VisualElement form, SaveStore playStore)
            => _snapshotForm == form && form.style.display == DisplayStyle.Flex &&
                _playModePreview.SelectedStore == playStore && CanViewSnapshots();

        void ToggleSnapshotRow(NamedSaveSnapshots.Entry snapshot, VisualElement row, Label chevron)
        {
            if (!CanViewSnapshots())
                return;

            var wasOpen = _snapshotActions.parent == row;
            CloseSnapshotActions();
            if (wasOpen)
                return;

            CloseSnapshotForm();
            _selectedSnapshot = snapshot;
            _expandedSnapshotChevron = chevron;
            chevron.style.rotate = new Rotate(new Angle(90f));
            row.Add(_snapshotActions);

            if (!_preview && HasEdits())
                _snapshotPreviewProblem = "Save or discard pending edits to preview or restore.";
            else
            {
                try
                {
                    var bytes = NamedSaveSnapshots.Read(snapshot);
                    var root = _preview
                        ? SavenSaveFileViewerDocument.ReadSnapshot(_playModePreview.SelectedModelType, _playModePreview.SelectedStore, bytes)
                        : _document.CreateSnapshotRoot(bytes);
                    _snapshotBytes = bytes;
                    _table.ClearDocument();
                    _table.SetRoot(root);
                    ShowModeStatus();
                }
                catch (Exception error)
                {
                    _snapshotPreviewProblem = SavenSaveFileViewerDocument.Unwrap(error).Message;
                }
            }

            UpdateSaveButton();
            _table.RebuildVisibleRows();
            ScheduleSnapshotScroll(row);
        }

        void CloseSnapshotActions()
        {
            var wasPreviewing = _snapshotBytes != null;
            _selectedSnapshot = null;
            _snapshotBytes = null;
            _snapshotPreviewProblem = null;
            CollapseSnapshotRow();
            if (wasPreviewing)
            {
                _table.ClearDocument();
                if (_preview)
                    _playModePreview.RefreshPreviewValues();
                else
                {
                    _table.SetRoot(_document.CreateRoot());
                    ShowModeStatus();
                    _table.RebuildVisibleRows();
                }
            }
            UpdateSaveButton();
        }

        void DeleteSnapshot()
        {
            if (!CanDeleteSnapshot() || _selectedSnapshot is not { } snapshot)
                return;

            var archive = new NamedSaveSnapshots(SnapshotFilePath);
            if (!EditorUtility.DisplayDialog("Delete snapshot?",
                    $"Permanently delete “{snapshot.Name}” from Saved Snapshots?", "Delete", "Cancel"))
                return;

            try
            {
                archive.Delete(snapshot);
                CloseSnapshotActions();
                ReloadSnapshots();
                ShowStatus("Snapshot deleted.", HelpBoxMessageType.Info);
            }
            catch (Exception error)
            {
                ShowStatus(SavenSaveFileViewerDocument.Unwrap(error).Message, HelpBoxMessageType.Error);
            }
        }

        void RestoreSnapshot()
        {
            if (!CanRestoreSnapshot() || _selectedSnapshot is not { } snapshot)
                return;

            var fileName = _targets[_loadedIndex].DisplayName;
            if (!EditorUtility.DisplayDialog("Restore snapshot?",
                    $"Restoring “{snapshot.Name}” will overwrite the current save file, “{fileName}”.\n\nA backup will be saved before replacing it.",
                    "Overwrite Save", "Cancel"))
                return;

            try
            {
                _document.RestoreSnapshot(_snapshotBytes);
                Load(_loadedIndex);
                if (_document != null)
                    ShowStatus("Snapshot restored. The previous file is available as .before-restore.bak.", HelpBoxMessageType.Info);
            }
            catch (Exception error)
            {
                ShowStatus(SavenSaveFileViewerDocument.Unwrap(error).Message, HelpBoxMessageType.Error);
            }
        }
    }
}
