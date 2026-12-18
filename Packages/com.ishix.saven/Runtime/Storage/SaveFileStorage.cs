using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using UnityEngine;

namespace Saven
{
    // Operations on a single save location. SaveStore holds SyncRoot across multi-step operations.
    internal sealed class SaveFileStorage
    {
        internal static object SyncRoot { get; } = new();
        internal static StringComparer PathComparer { get; } =
            Path.DirectorySeparatorChar == '\\' ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        static readonly Dictionary<string, (long Count, bool FromBackup, string MetadataPath)> s_knownCounts = new(PathComparer);
        // A prepared protected file must be restamped if another operation changes its predecessor.
        static readonly Dictionary<string, object> s_pendingWrites = new(PathComparer);

        internal object MarkPendingWrite()
        {
            var ticket = new object();
            s_pendingWrites[FilePath] = ticket;
            return ticket;
        }

        internal bool TakePendingWrite(object ticket)
            => s_pendingWrites.TryGetValue(FilePath, out var current) && current == ticket && s_pendingWrites.Remove(FilePath);

        byte[] _publishedHash;
        long _publishedCount;

        readonly string _directory;
        readonly SaveBackupFiles _backups;
        readonly bool _verifyAfterSave;

        internal SaveFileStorage(string directory, string fileName, SaveFileFormat format, bool verifyAfterSave)
        {
            _directory = directory;
            FilePath = Path.Combine(directory, fileName);
            BackupPath = FilePath + ".bak";
            TemporaryPath = FilePath + ".saven.tmp";
            Format = format;
#if !UNITY_WEBGL || UNITY_EDITOR
            _verifyAfterSave = verifyAfterSave;
#endif
            _backups = new SaveBackupFiles(directory, fileName, BackupPath);
        }

        internal string FilePath { get; }
        internal string BackupPath { get; }
        internal string TemporaryPath { get; }
        internal SaveFileFormat Format { get; }
        internal ExceptionDispatchInfo LoadFailureBlockingSave { get; set; }

        internal bool HasSaveFile() => File.Exists(FilePath) || File.Exists(BackupPath) || _backups.GetCandidates().Length != 0;

        internal bool ClaimsRegistrationPath(string path)
            => StringComparer.OrdinalIgnoreCase.Equals(FilePath, path)
                || StringComparer.OrdinalIgnoreCase.Equals(BackupPath, path)
                || StringComparer.OrdinalIgnoreCase.Equals(TemporaryPath, path)
                || _backups.ConflictsWithRegistrationPath(path);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetRecoveryState()
        {
            lock (SyncRoot)
            {
                SaveVerification.Reset();
                s_knownCounts.Clear();
                s_pendingWrites.Clear();
            }
        }

        bool UsingRecoveredCount => s_knownCounts.TryGetValue(FilePath, out var known) && known.FromBackup;

        internal void RememberCount(long? count, bool fromBackup = false, string metadataPath = null)
        {
            if (fromBackup)
                SaveVerification.Cancel(FilePath);
            if (fromBackup || UsingRecoveredCount)
                s_pendingWrites.Remove(FilePath);

            if (count.HasValue)
                s_knownCounts[FilePath] = (count.Value, fromBackup, metadataPath);
            else
                s_knownCounts.Remove(FilePath);
        }

        internal void ClearRecoverySelection()
        {
            if (UsingRecoveredCount)
                RememberCount(null);
        }

        internal long CurrentCount(out ExceptionDispatchInfo readFailure)
        {
            readFailure = null;
            var hasKnownCount = s_knownCounts.TryGetValue(FilePath, out var known);
            if (known.FromBackup)
                return known.Count;

            long? primary;
            try
            {
                primary = ReadCount(FilePath);
            }
            catch (Exception error) when (hasKnownCount && SaveStore.IsWriteFailure(error))
            {
                // Only a confirmed predecessor can be published to Recovery while the primary is inaccessible.
                readFailure = ExceptionDispatchInfo.Capture(error);
                return known.Count;
            }

            RememberCount(primary);
            if (primary.HasValue)
                return primary.Value;

            foreach (var path in _backups.GetCandidates().Append(BackupPath))
            {
                var count = ReadCount(path);
                if (count.HasValue)
                    return count.Value;
            }
            return 0;
        }

        internal bool TryGetSaveMetadata(out long saveCount, out DateTime savedUtc)
        {
            using var stream = OpenCurrentSave();
            if (stream == null)
            {
                saveCount = default;
                savedUtc = default;
                return false;
            }

            (saveCount, savedUtc) = Format.ReadMetadata(stream);
            return true;
        }

        internal FileStream OpenCurrentSave()
        {
            s_knownCounts.TryGetValue(FilePath, out var known);
            try
            {
                return new FileStream(known.MetadataPath ?? FilePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                    bufferSize: 1);
            }
            catch (IOException error) when (error is FileNotFoundException or DirectoryNotFoundException)
            {
                return null;
            }
        }

        long? ReadCount(string path)
        {
            // A directory has no save header. Let the write handle the destination conflict.
            if (Directory.Exists(path))
                return null;

            try
            {
                using var stream = File.OpenRead(path);
                // Repeated protected writes need no key access to read back our own unchanged file.
                if (Format.RequiresCallerThread && _publishedHash != null)
                {
                    using var hash = SHA256.Create();
                    if (hash.ComputeHash(stream).AsSpan().SequenceEqual(_publishedHash))
                        return _publishedCount;
                    stream.Position = 0;
                }
                return Format.ReadMetadata(stream).Count;
            }
            catch (Exception error) when (error is not SavenEncryptionMismatchException &&
                error is (FileNotFoundException or DirectoryNotFoundException or InvalidDataException or NotSupportedException))
            {
                // Explicit saves may replace corrupt or incompatible files, keeping the previous bytes as backup.
                return null;
            }
        }

        internal void Delete()
        {
            try
            {
                SaveVerification.Cancel(FilePath);
                foreach (var path in GetDeletePaths())
                    File.Delete(path);
            }
            catch (DirectoryNotFoundException)
            {
                // The files share a directory, so there is nothing to delete.
            }
            ClearAfterDelete();
        }

        internal IEnumerable<string> GetDeletePaths()
            => _backups.GetCandidates().Append(TemporaryPath).Append(BackupPath).Append(FilePath);

        internal void ClearAfterDelete()
        {
            SaveVerification.Cancel(FilePath);
            s_knownCounts.Remove(FilePath);
            s_pendingWrites.Remove(FilePath);
            LoadFailureBlockingSave = null;
        }

        internal void ArchiveAndWrite(byte[] bytes, long count, bool preserveOnFailure = false)
        {
            if (!preserveOnFailure)
                SaveVerification.Cancel(FilePath);
            var backups = _backups.GetCandidates().Append(BackupPath).ToArray();
            var archiveDirectory = Path.Combine(_directory, "CorruptSaves", Guid.NewGuid().ToString("N"));
            try
            {
                ArchiveFiles(backups, archiveDirectory);
                Write(bytes, count, archivedBackups: backups, validateBeforePublishing: preserveOnFailure,
                    preserveOnFailure: preserveOnFailure);
            }
            catch when (preserveOnFailure)
            {
                try
                {
                    if (Directory.Exists(archiveDirectory))
                        Directory.Delete(archiveDirectory, recursive: true);
                }
                catch (Exception error) when (SaveStore.IsWriteFailure(error))
                {
                    Debug.LogWarning($"Saven: Could not remove the incomplete save archive ({error.GetType().Name}).");
                }
                throw;
            }
        }

        void ArchiveFiles(string[] backups, string archiveDirectory)
        {
            foreach (var path in backups.Append(FilePath).Append(TemporaryPath))
            {
                FileStream source;
                try
                {
                    source = File.OpenRead(path);
                }
                catch (FileNotFoundException)
                {
                    continue;
                }
                catch (DirectoryNotFoundException)
                {
                    continue;
                }

                using (source)
                {
                    Directory.CreateDirectory(archiveDirectory);
                    using var destination = new FileStream(Path.Combine(archiveDirectory, Path.GetFileName(path)),
                        FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    source.CopyTo(destination);
                    destination.Flush(flushToDisk: true);
                }
            }

        }

        internal void ThrowIfLoadBlocksSave()
        {
            if (LoadFailureBlockingSave != null && (HasSaveFile() ||
                LoadFailureBlockingSave.SourceException is SavenEncryptionMismatchException && File.Exists(TemporaryPath)))
                LoadFailureBlockingSave.Throw();
        }

        internal void Write(byte[] bytes, long count, string editorBackupPath = null,
            string[] archivedBackups = null, bool validateBeforePublishing = false, bool allowRenameRecovery = false,
            bool createOnly = false, bool preserveOnFailure = false)
        {
            var previousVerification = SaveVerification.Find(FilePath);
            if (!preserveOnFailure && previousVerification?.Verified == false)
                previousVerification.Cancel();
            // A failed cloud restore must also leave any pre-existing staged file alone.
            var stagingPath = preserveOnFailure ? TemporaryPath + "." + Guid.NewGuid().ToString("N") : TemporaryPath;
            using var hash = _verifyAfterSave || validateBeforePublishing ? SHA256.Create() : null;
            var temporaryCreated = false;
            try
            {
                Directory.CreateDirectory(_directory);
                var stagingMode = createOnly || preserveOnFailure ? FileMode.CreateNew : FileMode.Create;
                using (var stream = new FileStream(stagingPath, stagingMode, FileAccess.Write, FileShare.None))
                {
                    temporaryCreated = true;
                    using var hashingStream = hash == null ? null : new CryptoStream(stream, hash, CryptoStreamMode.Write, leaveOpen: true);
                    var destination = hashingStream ?? (Stream)stream;
                    destination.Write(bytes, 0, bytes.Length);
                    hashingStream?.FlushFinalBlock();
                    stream.Flush(flushToDisk: true);
                }

                if (validateBeforePublishing)
                    ValidateStagedFile(stagingPath, bytes, hash.Hash);

                if (!createOnly && File.Exists(FilePath))
                {
                    var backupPath = editorBackupPath ?? (archivedBackups != null || UsingRecoveredCount ? null
                        : _verifyAfterSave ? _backups.NextCandidatePath(previousVerification?.Verified == true,
                            trim: !preserveOnFailure)
                        : BackupPath);
                    try
                    {
                        if (preserveOnFailure && backupPath != null)
                            ReplaceWithStagedBackup(stagingPath, backupPath);
                        else
                            File.Replace(stagingPath, FilePath, backupPath);
                    }
                    catch (Exception error) when (allowRenameRecovery && SaveStore.IsWriteFailure(error) &&
                        (error is not IOException ioError || !SavenStorageFullException.IsDiskFull(ioError)))
                    {
                        if (!validateBeforePublishing)
                            ValidateStagedFile(stagingPath, bytes, hash?.Hash);

                        // Keep a normal recovery candidate if the process stops before publishing the staged file.
                        var archive = _backups.NextCandidatePath(previousVerification?.Verified == true);
                        File.Move(FilePath, archive);
                        File.Move(stagingPath, FilePath);
                    }
                }
                else
                    File.Move(stagingPath, FilePath);

                // Keep the previous recovery candidates available until the new primary has been written.
                if (archivedBackups != null)
                {
                    foreach (var path in archivedBackups)
                    {
                        try
                        {
                            File.Delete(path);
                        }
                        catch (Exception error) when (SaveStore.IsWriteFailure(error))
                        {
                            // The new primary is already committed and the original was archived.
                            Debug.LogWarning($"Saven: Could not remove archived backup '{Path.GetFileName(path)}' ({error.GetType().Name}).");
                        }
                    }
                }

                if (preserveOnFailure && File.Exists(TemporaryPath))
                {
                    try { File.Delete(TemporaryPath); }
                    catch (Exception error) when (SaveStore.IsWriteFailure(error))
                    {
                        Debug.LogWarning($"Saven: Could not remove the superseded temporary save ({error.GetType().Name}).");
                    }
                }

                s_pendingWrites.Remove(FilePath);
                if (Format.RequiresCallerThread)
                {
                    _publishedHash = hash?.Hash ?? SaveFileFormat.ComputeHash(bytes);
                    _publishedCount = count;
                }
                RememberCount(count);
                LoadFailureBlockingSave = null;
                SaveVerification.Cancel(FilePath);
                if (_verifyAfterSave)
                    SaveVerification.Start(FilePath, hash.Hash, _backups, previousVerification);
            }
            catch (IOException error) when (SavenStorageFullException.IsDiskFull(error))
            {
                throw new SavenStorageFullException(error);
            }
            finally
            {
                if (temporaryCreated && File.Exists(stagingPath))
                {
                    try
                    {
                        File.Delete(stagingPath);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        void ReplaceWithStagedBackup(string stagingPath, string backupPath)
        {
            if (Directory.Exists(backupPath))
                throw new IOException("A directory occupies the save backup path.");

            // Some platforms create the backup before the replacement. Keep the previous
            // backup untouched until the replacement succeeds.
            var unpublishedBackup = stagingPath + ".bak";
            try
            {
                File.Replace(stagingPath, FilePath, unpublishedBackup);
            }
            catch
            {
                try { File.Delete(unpublishedBackup); }
                catch (Exception error) when (SaveStore.IsWriteFailure(error)) { }
                throw;
            }

            try
            {
                if (File.Exists(backupPath))
                    File.Replace(unpublishedBackup, backupPath, null);
                else
                    File.Move(unpublishedBackup, backupPath);
            }
            catch (Exception error) when (SaveStore.IsWriteFailure(error))
            {
                Debug.LogWarning($"Saven: Previous save retained as '{Path.GetFileName(unpublishedBackup)}' ({error.GetType().Name}).");
            }
        }

        static void ValidateStagedFile(string stagingPath, byte[] bytes, byte[] expectedHash)
        {
            expectedHash ??= SaveFileFormat.ComputeHash(bytes);
            if (!SavedFileVerifier.MatchesHash(File.OpenRead(stagingPath), expectedHash, () => false))
                throw new IOException("The staged save failed verification.");
        }

        internal T ReadWithRecovery<T>(out SavenLoadStatus status, out InvalidDataException primaryError,
            out string recoveryPath, out bool migrated, out long count, bool recoverOrphanedTemporary) where T : class
        {
            status = SavenLoadStatus.Loaded;
            primaryError = null;
            recoveryPath = null;
            migrated = false;
            byte[] invalidPrimaryHash = null;
            using (var primary = OpenReadIfPresent(FilePath))
            {
                if (primary != null)
                {
                    try
                    {
                        var data = Format.Read<T>(primary, out migrated, out count);
                        if (data != null)
                            return data;
                    }
                    catch (InvalidDataException ex)
                    {
                        primaryError = ex;
                        if (File.Exists(TemporaryPath))
                        {
                            // Fingerprint the file we actually read, not a later occupant of its path.
                            primary.Position = 0;
                            using var hash = SHA256.Create();
                            invalidPrimaryHash = hash.ComputeHash(primary);
                        }
                    }
                }
            }

            foreach (var candidate in _backups.GetCandidates())
            {
                try
                {
                    var recovered = Read<T>(candidate, out migrated, out count);
                    if (recovered != null)
                    {
                        status = SavenLoadStatus.RecoveredFromBackup;
                        recoveryPath = candidate;
                        return recovered;
                    }
                }
                catch (InvalidDataException error)
                {
                    primaryError ??= error;
                }
            }

            try
            {
                var backup = Read<T>(BackupPath, out migrated, out count);
                if (backup != null)
                {
                    status = SavenLoadStatus.RecoveredFromBackup;
                    recoveryPath = BackupPath;
                    return backup;
                }
            }
            catch (InvalidDataException error)
            {
                primaryError ??= error;
            }

            if (primaryError != null || recoverOrphanedTemporary)
            {
                var staged = ReadTemporary<T>(primaryError == null, out migrated, out count);
                if (staged != null)
                {
                    if (invalidPrimaryHash != null)
                        PromoteOverCorruptPrimary(invalidPrimaryHash);
                    else
                        File.Move(TemporaryPath, FilePath);
                    s_pendingWrites.Remove(FilePath);
                    SaveVerification.Cancel(FilePath);
                    status = SavenLoadStatus.RecoveredFromTemporary;
                    recoveryPath = TemporaryPath;
                    return staged;
                }
            }

            if (primaryError != null)
                throw primaryError;

            status = SavenLoadStatus.NoSave;
            count = 0;
            return null;
        }

        void PromoteOverCorruptPrimary(byte[] expectedHash)
        {
            void EnsureUnchanged(string path)
            {
                if (!SavedFileVerifier.MatchesHash(File.OpenRead(path), expectedHash, () => false))
                    throw new IOException("The primary save changed during temporary recovery.");
            }

            EnsureUnchanged(FilePath);
            var directory = Path.Combine(_directory, "CorruptSaves", Guid.NewGuid().ToString("N"));
            var archived = Path.Combine(directory, Path.GetFileName(FilePath));
            Directory.CreateDirectory(directory);
            File.Move(FilePath, archived);
            try
            {
                // A writer may have replaced the primary between the check and the move.
                EnsureUnchanged(archived);
                File.Move(TemporaryPath, FilePath);
            }
            catch
            {
                // Never overwrite a save that appeared during promotion or rollback.
                if (!File.Exists(FilePath))
                    File.Move(archived, FilePath);
                throw;
            }
        }

        T ReadTemporary<T>(bool orphaned, out bool migrated, out long count) where T : class
        {
            try
            {
                return Read<T>(TemporaryPath, out migrated, out count);
            }
            catch (InvalidDataException error) when (!orphaned || error.InnerException is SaveFileFormat.IncompleteEnvelopeException)
            {
                if (orphaned)
                {
                    var archive = Path.Combine(_directory, "CorruptSaves", Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(archive);
                    File.Move(TemporaryPath, Path.Combine(archive, Path.GetFileName(TemporaryPath)));
                    Debug.LogWarning($"Saven: Archived incomplete temporary save '{Path.GetFileName(TemporaryPath)}'.");
                }

                migrated = false;
                count = 0;
                return null;
            }
        }

        T Read<T>(string path, out bool migrated, out long count) where T : class
        {
            migrated = false;
            count = 0;
            using var stream = OpenReadIfPresent(path);
            return stream == null ? null : Format.Read<T>(stream, out migrated, out count);
        }

        static FileStream OpenReadIfPresent(string path)
        {
            try
            {
                return File.OpenRead(path);
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (DirectoryNotFoundException)
            {
                return null;
            }
        }
    }
}
