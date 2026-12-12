using System;
using System.IO;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Saven
{
    /// <summary>How the committed local and downloaded cloud saves relate to their last shared save.</summary>
    public enum SavenCloudSyncStatus
    {
        NoData,
        InSync,
        LocalAhead,
        CloudAhead,
        Conflict,
        CloudOnly,
        LocalOnly,
        Reset
    }

    // A single sidecar follows the logical save even when its data moves to Recovery.
    internal sealed class CloudSyncStorage
    {
        const string _directoryName = ".saven-cloud-sync";
        const uint _magic = 0x434E5953; // SYNC
        const int _version = 1;

        readonly string _namespacePath;
        readonly string _directory;
        readonly string _statePath;
        readonly ConditionalWeakTable<byte[], Export> _exports = new();

        internal CloudSyncStorage(string savePath)
        {
            _namespacePath = Path.Combine(Path.GetDirectoryName(savePath), _directoryName);
            _directory = Path.Combine(_namespacePath, Path.GetFileName(savePath));
            _statePath = Path.Combine(_directory, "state");
        }

        internal readonly struct State
        {
            internal readonly Guid ResetGeneration;
            internal readonly (long Count, long SavedUtcTicks)? Base;

            internal State(Guid resetGeneration, (long, long)? syncedSave)
            {
                ResetGeneration = resetGeneration;
                Base = syncedSave;
            }

            internal bool WasReset => ResetGeneration != Guid.Empty && !Base.HasValue;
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

        internal State Read()
        {
            if (Directory.Exists(_statePath))
                throw new IOException("A directory occupies the Saven cloud sync record path.");

            FileStream stream;
            try
            {
                stream = File.OpenRead(_statePath);
            }
            catch (FileNotFoundException)
            {
                return default;
            }
            catch (DirectoryNotFoundException)
            {
                return default;
            }

            using var reader = new BinaryReader(stream);
            if (stream.Length != 2 * sizeof(int) + 16 + 2 * sizeof(long) || reader.ReadUInt32() != _magic)
                throw new InvalidDataException("Invalid Saven cloud sync record.");
            if (reader.ReadInt32() != _version)
                throw new NotSupportedException("Unsupported Saven cloud sync record version.");

            var generation = new Guid(reader.ReadBytes(16));
            var count = reader.ReadInt64();
            var ticks = reader.ReadInt64();
            if (count > 0 && ticks > 0 && ticks <= DateTime.MaxValue.Ticks)
                return new State(generation, (count, ticks));
            if (count == 0 && ticks == 0 && generation != Guid.Empty)
                return new State(generation, null);

            throw new InvalidDataException("Invalid save identity in the Saven cloud sync record.");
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

        internal void Write(State previous, State next, Action publishSave = null)
        {
            Directory.CreateDirectory(_directory);
            var stagingPath = Path.Combine(_directory, Guid.NewGuid().ToString("N") + ".tmp");
            var rollbackPath = previous.Exists && publishSave != null ? stagingPath + ".rollback" : null;
            var created = false;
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
                    writer.Write(next.Base?.SavedUtcTicks ?? 0);
                    writer.Flush();
                    stream.Flush(flushToDisk: true);
                }

                if (previous.Exists)
                    File.Replace(stagingPath, _statePath, rollbackPath);
                else
                    File.Move(stagingPath, _statePath);

                // Publish the sidecar first, while the existing save is still untouched.
                // A save failure restores the previous record before leaving the storage lock.
                try
                {
                    publishSave?.Invoke();
                }
                catch (Exception saveError)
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
                        throw new IOException("Could not roll back the Saven cloud sync record.",
                            new AggregateException(saveError, rollbackError));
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
