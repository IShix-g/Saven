using System;
using System.Collections.Generic;
using System.Linq;

namespace Saven.Editor
{
    [Serializable]
    sealed class SavenSaveFileViewerDraft
    {
        [Serializable]
        public struct Edit
        {
            public string Path;
            public string Value;
            public string TypeName;
        }

        public string FilePath;
        public byte[] Fingerprint;
        public List<string> ExpandedPaths;
        public List<Edit> Edits;

        public bool HasEdits => Edits is { Count: > 0 };

        public static SavenSaveFileViewerDraft Capture(string filePath, byte[] fingerprint,
            IEnumerable<string> expandedPaths, IEnumerable<SavenSaveDataRow> edits)
        {
            return new SavenSaveFileViewerDraft
            {
                FilePath = filePath,
                Fingerprint = fingerprint,
                ExpandedPaths = expandedPaths.ToList(),
                Edits = edits.Select(row => new Edit { Path = row.Path, Value = row.Text, TypeName = row.TypeName }).ToList()
            };
        }

        public bool TryRestore(byte[] fingerprint, SavenSaveDataRow root, HashSet<SavenSaveDataRow> edits)
        {
            if (!HasEdits)
                return true;

            if (Fingerprint == null || fingerprint == null || !Fingerprint.AsSpan().SequenceEqual(fingerprint))
                return false;

            // Resolve every path first so a schema or serializer change cannot leave a partial draft.
            var rows = Edits.Select(edit => FindRow(root, edit.Path)).ToArray();
            for (var index = 0; index < rows.Length; index++)
            {
                if (rows[index] is not { Editable: true } row || row.TypeName != Edits[index].TypeName)
                    return false;
            }

            for (var index = 0; index < rows.Length; index++)
            {
                var row = rows[index];
                row.Text = Edits[index].Value;
                if (row.Changed)
                    edits.Add(row);
            }
            return true;
        }

        static SavenSaveDataRow FindRow(SavenSaveDataRow parent, string path)
        {
            foreach (var child in parent.GetChildren())
            {
                if (child.Path == path)
                    return child;
                if (child.CanExpand && path.Length > child.Path.Length &&
                    path.StartsWith(child.Path, StringComparison.Ordinal) && path[child.Path.Length] is '.' or '[')
                    return FindRow(child, path);
            }

            return null;
        }
    }
}
