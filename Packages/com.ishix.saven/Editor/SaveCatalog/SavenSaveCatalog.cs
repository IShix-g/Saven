using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Saven.Editor
{
    public sealed class SavenSaveCatalog : ScriptableObject
    {
        internal const string AssetPath = "Assets/Editor/SavenSaveCatalog.asset";

        [Serializable]
        internal sealed class Entry
        {
            [SerializeField, HideInInspector] string _fileId;

            public string FileId => HasFileId ? _fileId : RelativePath;
            public bool HasFileId => !string.IsNullOrEmpty(_fileId);

            public string RelativePath;
            public string ModelType;
            public string SerializerType;
            public string SerializerId;
            public int SchemaVersion;
            public bool TextJson;
            public bool Protected;

            public bool EnsureFileId(string fileId)
            {
                if (HasFileId)
                    return false;

                _fileId = fileId;
                return true;
            }

            public Type ResolveModelType()
            {
                try
                {
                    var type = string.IsNullOrEmpty(ModelType) ? null : Type.GetType(ModelType, throwOnError: false);
                    return type is { IsClass: true, IsAbstract: false, ContainsGenericParameters: false } ? type : null;
                }
                catch (Exception error) when (error is ArgumentException or TypeLoadException or FileLoadException)
                {
                    return null;
                }
            }

            public bool Matches(Entry other)
                => RelativePath == other.RelativePath && ModelType == other.ModelType &&
                SerializerType == other.SerializerType && SerializerId == other.SerializerId &&
                SchemaVersion == other.SchemaVersion && TextJson == other.TextJson && Protected == other.Protected;
        }

        [SerializeField] List<Entry> _entries = new();

        internal IReadOnlyList<Entry> Entries => _entries;

        internal static StringComparer PathComparer
            => Path.DirectorySeparatorChar == '\\' ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

        internal static bool IsInSaveDirectory(string path, string saveDirectory)
        {
            if (saveDirectory == null)
                return false;

            var directory = Path.GetDirectoryName(path);
            return PathComparer.Equals(directory, saveDirectory)
                || PathComparer.Equals(directory, Path.Combine(saveDirectory, SaveStore.RecoveryDirectoryName));
        }

        internal bool Record(SaveStoreEditor.EditorSaveObservation observation, SavenSettings settings = null)
        {
            var relativePath = Path.GetFileName(observation.Path);
            // Prefer an assigned identity over a legacy entry with the same displayed path.
            var index = _entries.FindIndex(entry => entry is { HasFileId: true } &&
                PathComparer.Equals(entry.FileId, relativePath));
            if (index < 0)
                index = _entries.FindIndex(entry => entry != null && PathComparer.Equals(entry.FileId, relativePath));
            var entry = new Entry
            {
                RelativePath = relativePath,
                ModelType = observation.ModelType.AssemblyQualifiedName,
                SerializerType = observation.SerializerType.AssemblyQualifiedName,
                SerializerId = observation.SerializerId,
                SchemaVersion = observation.SchemaVersion,
                TextJson = observation.TextJson,
                Protected = observation.Protected
            };

            if (index < 0)
            {
                entry.EnsureFileId(relativePath);
                _entries.Add(entry);
                _entries.Sort((left, right) => PathComparer.Compare(left?.FileId, right?.FileId));
                return true;
            }

            var previous = _entries[index];
            var changed = previous.EnsureFileId(relativePath);
            if (!previous.Matches(entry) && (observation.Written || previous.RelativePath != relativePath ||
                settings != null && !CanKeepRegistration(previous, entry, settings)))
            {
                entry.EnsureFileId(previous.FileId);
                _entries[index] = entry;
                previous = entry;
                changed = true;
            }

            var removed = _entries.RemoveAll(candidate => candidate != null && !ReferenceEquals(candidate, previous) &&
                PathComparer.Equals(candidate.FileId, previous.FileId));
            return changed || removed != 0;
        }

        // A text JSON load can succeed with a different compatible serializer.
        // Keep a usable registration unless the file has actually been written.
        static bool CanKeepRegistration(Entry previous, Entry observed, SavenSettings settings)
            => previous.SchemaVersion == observed.SchemaVersion && previous.Protected == observed.Protected &&
            previous.TextJson == observed.TextJson && previous.ResolveModelType() != null &&
            settings.FindCatalogSerializer(previous.SerializerId, previous.SerializerType, previous.TextJson) != null;
    }
}
