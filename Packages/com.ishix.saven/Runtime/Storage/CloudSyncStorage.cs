using System;
using System.IO;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Saven
{
    // A single sidecar follows the logical save even when its data moves to Recovery.
    internal sealed class CloudSyncStorage
    {
        const string _directoryName = ".saven-cloud-sync";
        const uint _magic = 0x434E5953; // SYNC
        const int _version = 1;

        readonly string _namespacePath;
        readonly string _directory;
        readonly string _statePath;
        readonly string _restorePendingPath;
        readonly ConditionalWeakTable<byte[], Export> _exports = new();

        internal CloudSyncStorage(string savePath)
        {
            _namespacePath = Path.Combine(Path.GetDirectoryName(savePath), _directoryName);
            _directory = Path.Combine(_namespacePath, Path.GetFileName(savePath));
            _statePath = Path.Combine(_directory, "state");
            _restorePendingPath = Path.Combine(_directory, "restore-pending");
        }

        internal readonly struct State
        {
            internal readonly Guid ResetGeneration;
            internal readonly (long Count, long SavedUtcTicks)? Base;
            internal readonly bool StartedOver;

            internal State(Guid resetGeneration, (long, long)? syncedSave, bool startedOver = false)
            {
                ResetGeneration = resetGeneration;
                Base = syncedSave;
                StartedOver = startedOver;
            }

            internal bool WasReset => !StartedOver && ResetGeneration != Guid.Empty && !Base.HasValue;
            internal bool Exists => Base.HasValue || ResetGeneration != Guid.Empty;
        }

        sealed class Export
        {
            internal readonly Guid Generation;
            internal readonly (long Count, long SavedUtcTicks) Identity;

            internal Export(Guid generation, (long, long) identity)
            {
                Generation = generation;
                Identity = identity;
            }
        }

        internal bool ClaimsRegistrationPath(string path)
            => string.Equals(path, _namespacePath, StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(_namespacePath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

        internal State Read() => Read(forReset: false, out _);

        State Read(bool forReset, out bool exists)
        {
            exists = false;
            if (Directory.Exists(_statePath))
                throw new IOException("A directory occupies the Saven cloud sync record path.");

            FileStream stream;
            try
            {
                stream = new FileStream(_statePath, FileMode.Open, forReset ? FileAccess.ReadWrite : FileAccess.Read, FileShare.Read);
            }
            catch (FileNotFoundException)
            {
                return default;
            }
            catch (DirectoryNotFoundException)
            {
                return default;
            }

            exists = true;
            using var reader = new BinaryReader(stream);
            if (stream.Length < 2 * sizeof(int) || reader.ReadUInt32() != _magic)
                throw new InvalidDataException("Invalid Saven cloud sync record.");
            if (reader.ReadInt32() != _version)
                throw new NotSupportedException("Unsupported Saven cloud sync record version.");

            if (stream.Length == 2 * sizeof(int) + 16 + 2 * sizeof(long))
            {
                var generation = new Guid(reader.ReadBytes(16));
                var count = reader.ReadInt64();
                var ticks = reader.ReadInt64();
                if (count > 0 && ticks > 0 && ticks <= DateTime.MaxValue.Ticks)
                    return new State(generation, (count, ticks));
                if (count == 0 && ticks == -1 && generation != Guid.Empty)
                    return new State(generation, null, startedOver: true);
                if (count == 0 && ticks == 0 && generation != Guid.Empty)
                    return new State(generation, null);
            }

            if (forReset)
                return default; // Keep the existing record available for rollback even if its payload is invalid.
            throw new InvalidDataException("Invalid payload in the Saven cloud sync record.");
        }

        internal void RememberExport(byte[] binary, (long, long) identity)
        {
            try
            {
                var generation = Read().ResetGeneration;
                if (generation != Guid.Empty)
                    _exports.Add(binary, new Export(generation, identity));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
            {
                // Export still works when sync metadata is unavailable. Confirmation reads it separately.
            }
        }

        internal bool CanConfirm(State state, byte[] binary, (long, long) identity)
            => state.ResetGeneration == Guid.Empty || (_exports.TryGetValue(binary, out var export)
                && export.Generation == state.ResetGeneration && export.Identity == identity);

        internal bool IsRestorePending()
        {
            try
            {
                File.GetAttributes(_restorePendingPath);
                return true;
            }
            catch (IOException error) when (error is FileNotFoundException or DirectoryNotFoundException)
            {
                return false;
            }
        }

        internal void ConfirmUpload(State previous, (long, long) identity)
        {
            var pending = IsRestorePending();
            if (identity == previous.Base)
            {
                if (pending)
                    File.Delete(_restorePendingPath);
                return;
            }

            Write(previous.Exists, new State(previous.ResetGeneration, identity), resolvePending: pending);
        }

        internal void Restore(State previous, State next, Action publishSave)
            => Write(previous.Exists, next, publishSave, restoring: true);

        internal void InvalidateForStartOver()
        {
            // Rotate the generation before publishing defaults so late upload confirmations cannot restore the old base.
            State previous;
            try
            {
                previous = Read();
            }
            catch (Exception error) when (error is InvalidDataException or NotSupportedException)
            {
                // Cloud comparisons already reject this record. Leave it intact and allow offline play.
                return;
            }
            // Even the first upload can still be in flight before a baseline exists.
            Write(previous.Exists, new State(Guid.NewGuid(), null, startedOver: !previous.WasReset));
        }

        internal void Reset(Action removeSave)
        {
            Read(forReset: true, out var exists);
            Write(exists, new State(Guid.NewGuid(), null), removeSave);
        }

        void Write(bool replace, State next, Action publishSave = null, bool restoring = false, bool resolvePending = false)
        {
            Directory.CreateDirectory(_directory);
            var stagingPath = Path.Combine(_directory, Guid.NewGuid().ToString("N") + ".tmp");
            var rollbackPath = replace && (publishSave != null || resolvePending) ? stagingPath + ".rollback" : null;
            var created = false;
            var clearPending = false;
            try
            {
                using (var stream = new FileStream(stagingPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new BinaryWriter(stream))
                {
                    created = true;
                    writer.Write(_magic);
                    writer.Write(_version);
                    writer.Write(next.ResetGeneration.ToByteArray());
                    writer.Write(next.Base?.Count ?? 0);
                    // With no baseline, zero denotes an explicit reset and -1 an automatic start-over.
                    writer.Write(next.StartedOver ? -1L : next.Base?.SavedUtcTicks ?? 0);
                    writer.Flush();
                    stream.Flush(flushToDisk: true);
                }

                // Keep the pending marker across both publications so a restart cannot mistake an older save for new progress.
                if (restoring && !IsRestorePending())
                {
                    using var marker = new FileStream(_restorePendingPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    clearPending = true;
                    marker.Flush(flushToDisk: true);
                }

                if (replace)
                    File.Replace(stagingPath, _statePath, rollbackPath);
                else
                    File.Move(stagingPath, _statePath);

                // Publish the sidecar first. If completing the operation fails, restore the previous record.
                try
                {
                    publishSave?.Invoke();
                    if (resolvePending)
                        File.Delete(_restorePendingPath);
                    if (publishSave != null)
                        clearPending = true;
                }
                catch (Exception publishError)
                {
                    try
                    {
                        if (rollbackPath == null)
                            File.Delete(_statePath);
                        else
                            File.Replace(rollbackPath, _statePath, null);
                    }
                    catch (Exception rollbackError) when (SaveStore.IsWriteFailure(rollbackError))
                    {
                        rollbackPath = null; // Retain the original record for recovery.
                        clearPending = false;
                        throw new IOException("Could not roll back the Saven cloud sync record.",
                            new AggregateException(publishError, rollbackError));
                    }
                    throw;
                }
            }
            finally
            {
                if (created)
                    DeleteStagedFile(stagingPath);
                if (rollbackPath != null)
                    DeleteStagedFile(rollbackPath);
                if (clearPending)
                    DeleteStagedFile(_restorePendingPath);
            }
        }

        static void DeleteStagedFile(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception error) when (SaveStore.IsWriteFailure(error))
            {
                Debug.LogWarning($"Saven: Could not remove temporary cloud sync data ({error.GetType().Name}).");
            }
        }
    }
}
