using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Saven.Editor
{
    [FilePath("Library/SavenSaveActivity.asset", FilePathAttribute.Location.ProjectFolder)]
    sealed class SavenEditorSaveActivity : ScriptableSingleton<SavenEditorSaveActivity>
    {
        [Serializable]
        internal sealed class Entry
        {
            public string Path;
            public long LastSaveUtcTicks;
            public SavenSaveTrigger LastSaveTrigger;
            public long LastRecoveryUtcTicks;
            public SaveStoreEditor.EditorLoadOutcome LastRecovery;
            public string RecoveryFile;
        }

        static readonly ConcurrentQueue<SaveStoreEditor.EditorSaveActivity> s_pending = new();

        [SerializeField] List<Entry> _entries = new();
        Dictionary<string, Entry> _byPath;

        internal static event Action<string> Changed;

        internal static void Enqueue(SaveStoreEditor.EditorSaveActivity activity) => s_pending.Enqueue(activity);

        internal static Entry Find(string path)
            => instance.EntriesByPath.TryGetValue(path, out var entry) ? entry : null;

        Dictionary<string, Entry> EntriesByPath
        {
            get
            {
                if (_byPath != null)
                    return _byPath;

                _byPath = new Dictionary<string, Entry>(SavenSaveCatalog.PathComparer);
                foreach (var entry in _entries)
                    if (!string.IsNullOrEmpty(entry?.Path))
                        _byPath[entry.Path] = entry;
                return _byPath;
            }
        }

        internal static void Flush()
        {
            if (!s_pending.TryDequeue(out var activity))
                return;

            try
            {
                var settings = SavenSettings.LoadFromResources();
                var directory = settings == null ? null : Path.GetFullPath(settings.SaveDirectory);
                var paths = new HashSet<string>(SavenSaveCatalog.PathComparer);
                do
                {
                    if (SavenSaveCatalog.IsInSaveDirectory(activity.Path, directory))
                    {
                        instance.Record(activity);
                        paths.Add(activity.Path);
                    }
                } while (s_pending.TryDequeue(out activity));

                if (paths.Count == 0)
                    return;

                instance.Save(saveAsText: true);
                foreach (var path in paths)
                    Changed?.Invoke(path);
            }
            catch (Exception error)
            {
                Debug.LogWarning($"Saven could not update the local save activity: {error.Message}");
            }
        }

        void Record(SaveStoreEditor.EditorSaveActivity activity)
        {
            if (!EntriesByPath.TryGetValue(activity.Path, out var entry))
            {
                entry = new Entry { Path = activity.Path };
                _entries.Add(entry);
                _byPath.Add(activity.Path, entry);
            }

            if (activity.Trigger is { } trigger)
            {
                entry.LastSaveUtcTicks = activity.UtcTicks;
                entry.LastSaveTrigger = trigger;
            }

            if (activity.LoadOutcome is { } outcome)
            {
                entry.LastRecoveryUtcTicks = activity.UtcTicks;
                entry.LastRecovery = outcome;
                entry.RecoveryFile = activity.RecoveryFile;
            }
        }
    }
}
