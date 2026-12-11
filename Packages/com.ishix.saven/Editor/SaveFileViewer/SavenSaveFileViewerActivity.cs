using System;
using UnityEngine.UIElements;

namespace Saven.Editor
{
    sealed partial class SavenSaveFileViewerWindow
    {
        VisualElement _activityPanel;
        Label _lastSaveLabel;
        Label _lastRecoveryLabel;
        string _activityPath;

        VisualElement MakeSaveActivityPanel()
        {
            _activityPath = null;
            _activityPanel = new VisualElement { name = "save-activity" };
            _activityPanel.style.display = DisplayStyle.None;
            _activityPanel.style.marginLeft = 8;
            _activityPanel.style.marginRight = 8;
            _activityPanel.style.marginTop = 2;
            _activityPanel.style.marginBottom = 4;

            _lastSaveLabel = MakeActivityLabel("last-save");
            _lastRecoveryLabel = MakeActivityLabel("last-recovery");
            _activityPanel.Add(_lastSaveLabel);
            _activityPanel.Add(_lastRecoveryLabel);
            return _activityPanel;
        }

        static Label MakeActivityLabel(string name)
        {
            var label = new Label { name = name, enableRichText = false };
            label.style.whiteSpace = WhiteSpace.Normal;
            return label;
        }

        void OnPreviewSelectionChanged()
        {
            CloseSnapshotsPanel();
            SetActivityPath(_playModePreview.SelectedStore?.FilePath);
        }

        void SetActivityPath(string path)
        {
            _activityPath = path;
            if (_activityPanel == null)
                return;

            _activityPanel.style.display = path == null ? DisplayStyle.None : DisplayStyle.Flex;
            if (path != null)
                UpdateActivityLabels();
        }

        void OnSaveActivityChanged(string path)
        {
            if (_activityPath != null && SavenSaveCatalog.PathComparer.Equals(_activityPath, path))
                UpdateActivityLabels();
        }

        void UpdateActivityLabels()
        {
            var activity = SavenEditorSaveActivity.Find(_activityPath);
            using var formatter = new SnapshotDateFormatter();
            _lastSaveLabel.text = activity is { LastSaveUtcTicks: > 0 }
                ? $"Last save: {formatter.Format(new DateTime(activity.LastSaveUtcTicks, DateTimeKind.Utc))}  ·  {SaveTriggerLabel(activity.LastSaveTrigger)}"
                : "Last save: No save recorded in this Editor";

            if (activity is not { LastRecoveryUtcTicks: > 0 })
            {
                _lastRecoveryLabel.style.display = DisplayStyle.None;
                return;
            }

            var time = formatter.Format(new DateTime(activity.LastRecoveryUtcTicks, DateTimeKind.Utc));
            var outcome = activity.LastRecovery switch
            {
                SaveStoreEditor.EditorLoadOutcome.RecoveredFromBackup => $"Backup: {activity.RecoveryFile}",
                SaveStoreEditor.EditorLoadOutcome.RecoveredFromTemporary => $"Temporary file: {activity.RecoveryFile}",
                SaveStoreEditor.EditorLoadOutcome.MissingDeviceKey => "Device save key was missing",
                SaveStoreEditor.EditorLoadOutcome.StartedWithDefaults => "Started with default data",
                SaveStoreEditor.EditorLoadOutcome.LegacyFallback => "Fallback reported by an earlier version",
                _ => "Load outcome unavailable"
            };
            var label = activity.LastRecovery == SaveStoreEditor.EditorLoadOutcome.MissingDeviceKey
                ? "Last load failure"
                : "Last recovery";
            _lastRecoveryLabel.text = $"{label}: {time}  ·  {outcome}";
            _lastRecoveryLabel.style.display = DisplayStyle.Flex;
        }

        static string SaveTriggerLabel(SavenSaveTrigger trigger) => trigger switch
        {
            SavenSaveTrigger.AutoSave => "Auto-save",
            SavenSaveTrigger.Pause => "Application paused",
            SavenSaveTrigger.Quit => "Application quit",
            SavenSaveTrigger.NamedSnapshot => "Snapshot save",
            SavenSaveTrigger.ViewerEdit => "Saved from Viewer",
            SavenSaveTrigger.CloudRestore => "Cloud save restored",
            SavenSaveTrigger.SnapshotRestore => "Snapshot restored",
            _ => "Manual save"
        };
    }
}
