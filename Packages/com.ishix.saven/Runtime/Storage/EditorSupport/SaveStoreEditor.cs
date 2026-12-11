#if UNITY_EDITOR
using System;
using System.IO;

namespace Saven
{
    internal static class SaveStoreEditor
    {
        internal readonly struct EditorSaveObservation
        {
            public EditorSaveObservation(string path, Type modelType, SaveFileFormat format, bool written)
            {
                Path = path;
                ModelType = modelType;
                SerializerType = format.SerializerType;
                SerializerId = format.EditorSerializerId;
                SchemaVersion = format.SchemaVersion;
                TextJson = format.EditorJson;
                Protected = format.IsProtected;
                Written = written;
            }

            public string Path { get; }
            public Type ModelType { get; }
            public Type SerializerType { get; }
            public string SerializerId { get; }
            public int SchemaVersion { get; }
            public bool TextJson { get; }
            public bool Protected { get; }
            public bool Written { get; }
        }

        // This notification can run on a worker thread. Editor subscribers only enqueue metadata.
        internal static event Action<EditorSaveObservation> EditorSaveObserved;

        internal static void ObserveSave<T>(SaveFileStorage file, bool written) where T : class
            => EditorSaveObserved?.Invoke(new EditorSaveObservation(file.FilePath, typeof(T), file.Format, written));

        // Existing activity files use the numeric values of SavenLoadStatus.
        internal enum EditorLoadOutcome
        {
            RecoveredFromBackup = 2,
            RecoveredFromTemporary = 3,
            LegacyFallback = 4,
            MissingDeviceKey = 5,
            StartedWithDefaults = 6
        }

        internal readonly struct EditorSaveActivity
        {
            public EditorSaveActivity(string path, SavenSaveTrigger? trigger = null,
                EditorLoadOutcome? loadOutcome = null, string recoveryPath = null)
            {
                Path = path;
                UtcTicks = DateTime.UtcNow.Ticks;
                Trigger = trigger;
                LoadOutcome = loadOutcome;
                RecoveryFile = System.IO.Path.GetFileName(recoveryPath);
            }

            public string Path { get; }
            public long UtcTicks { get; }
            public SavenSaveTrigger? Trigger { get; }
            public EditorLoadOutcome? LoadOutcome { get; }
            public string RecoveryFile { get; }
        }

        internal static event Action<EditorSaveActivity> EditorActivityObserved;

        internal static void ObserveWrite<T>(SaveFileStorage file, SavenSaveTrigger trigger) where T : class
        {
            ObserveSave<T>(file, written: true);
            EditorActivityObserved?.Invoke(new EditorSaveActivity(file.FilePath, trigger: trigger));
        }

        internal static void ObserveLoadOutcome(SaveFileStorage file, EditorLoadOutcome outcome, string recoveryPath = null)
            => EditorActivityObserved?.Invoke(new EditorSaveActivity(file.FilePath, loadOutcome: outcome, recoveryPath: recoveryPath));

        internal static (T Model, byte[] Fingerprint) Read<T>(SaveFileStorage file) where T : class
        {
            var bytes = File.ReadAllBytes(file.FilePath);
            return (ReadSnapshot<T>(file, bytes), SaveFileFormat.ComputeHash(bytes));
        }

        internal static T ReadSnapshot<T>(SaveFileStorage file, byte[] bytes) where T : class
        {
            using var stream = new MemoryStream(bytes, writable: false);
            return file.Format.Read<T>(stream);
        }

        internal static void CreateSnapshot(SaveFileStorage file, string name, byte[] fingerprint)
            => new NamedSaveSnapshots(file.FilePath).Create(name, ReadUnchangedFile(file, fingerprint));

        internal static void RestoreSnapshot<T>(SaveFileStorage file, byte[] bytes, byte[] fingerprint) where T : class
        {
            using var current = new MemoryStream(ReadUnchangedFile(file, fingerprint), writable: false);
            using var snapshot = new MemoryStream(bytes, writable: false);
            var model = file.Format.Read<T>(snapshot, out _, out var snapshotCount);
            var count = checked(Math.Max(file.Format.ReadMetadata(current).Count, snapshotCount) + 1);
            var restored = file.Format.Encode(file.Format.PrepareSnapshot(model), count);
            file.Write(restored, count, file.FilePath + ".before-restore.bak");
            ObserveWrite<T>(file, SavenSaveTrigger.SnapshotRestore);
        }

        internal static void Save<T>(SaveFileStorage file, T model, byte[] fingerprint, Action<T> validate) where T : class
        {
            using var current = new MemoryStream(ReadUnchangedFile(file, fingerprint), writable: false);
            var count = checked(file.Format.ReadMetadata(current).Count + 1);
            var bytes = file.Format.Encode(file.Format.PrepareSnapshot(model), count);
            validate(ReadSnapshot<T>(file, bytes));
            file.Write(bytes, count, file.FilePath + ".before-edit.bak");
            ObserveWrite<T>(file, SavenSaveTrigger.ViewerEdit);
        }

        static byte[] ReadUnchangedFile(SaveFileStorage file, byte[] fingerprint)
        {
            var bytes = File.ReadAllBytes(file.FilePath);
            if (!SaveFileFormat.ComputeHash(bytes).AsSpan().SequenceEqual(fingerprint))
                throw new InvalidOperationException("The file changed on disk. Click Refresh and try again.");
            return bytes;
        }
    }
}
#endif
