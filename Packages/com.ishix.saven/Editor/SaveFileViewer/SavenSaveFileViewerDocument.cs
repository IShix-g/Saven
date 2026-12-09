using System;
using System.Linq;
using System.Reflection;

namespace Saven.Editor
{
    internal abstract class SavenSaveFileViewerDocument
    {
        public abstract byte[] Fingerprint { get; }
        public abstract SavenSaveDataRow CreateRoot();
        public abstract void Save(SavenSaveDataRow[] edits);
        public abstract SavenSaveDataRow CreateSnapshotRoot(byte[] bytes);
        public abstract void CreateSnapshot(string name);
        public abstract void RestoreSnapshot(byte[] bytes);

        public static SavenSaveFileViewerDocument Open(Type modelType, SaveStore store)
        {
            var type = typeof(Document<>).MakeGenericType(modelType);
            return (SavenSaveFileViewerDocument)Activator.CreateInstance(type, store);
        }

        public static SavenSaveDataRow ReadSnapshot(Type modelType, SaveStore store, byte[] bytes)
        {
            var read = typeof(SavenSaveFileViewerDocument).GetMethod(nameof(ReadSnapshotRoot),
                BindingFlags.Static | BindingFlags.NonPublic).MakeGenericMethod(modelType);
            return (SavenSaveDataRow)read.Invoke(null, new object[] { store, bytes });
        }

        static SavenSaveDataRow ReadSnapshotRoot<T>(SaveStore store, byte[] bytes) where T : class
            => SavenSaveDataRow.CreateRoot(typeof(T), store.ReadSnapshotForEditor<T>(bytes), store.UsesUnityJson);

        public static Exception Unwrap(Exception error)
            => error is TargetInvocationException { InnerException: { } inner } ? inner : error;

        sealed class Document<T> : SavenSaveFileViewerDocument where T : class
        {
            readonly SaveStore _store;
            readonly T _model;
            readonly byte[] _fingerprint;

            public Document(SaveStore store)
            {
                _store = store;
                (_model, _fingerprint) = store.ReadForEditor<T>();
            }

            public override byte[] Fingerprint => _fingerprint;

            public override SavenSaveDataRow CreateRoot() => SavenSaveDataRow.CreateRoot(typeof(T), _model, _store.UsesUnityJson);

            public override SavenSaveDataRow CreateSnapshotRoot(byte[] bytes)
                => ReadSnapshotRoot<T>(_store, bytes);

            public override void CreateSnapshot(string name) => _store.CreateSnapshotForEditor(name, _fingerprint);

            public override void RestoreSnapshot(byte[] bytes) => _store.RestoreSnapshotForEditor<T>(bytes, _fingerprint);

            public override void Save(SavenSaveDataRow[] edits)
            {
                var (model, fingerprint) = _store.ReadForEditor<T>();
                if (!fingerprint.AsSpan().SequenceEqual(_fingerprint))
                    throw new InvalidOperationException("The file changed on disk. Refresh before saving.");

                var values = edits.Select(row => row.Parse()).ToArray();
                for (var index = 0; index < edits.Length; index++)
                    edits[index].SetValue(model, values[index]);

                _store.SaveFromEditor(model, _fingerprint, roundTrip =>
                {
                    for (var index = 0; index < edits.Length; index++)
                    {
                        var row = edits[index];
                        if (!Equals(row.GetValue(roundTrip), values[index]))
                            throw new InvalidOperationException($"{row.Path} could not be stored by this serializer.");
                    }
                });
            }
        }
    }
}
