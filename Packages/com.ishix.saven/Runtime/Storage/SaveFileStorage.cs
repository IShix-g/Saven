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
        static readonly HashSet<string> s_recoveredBackupPaths = new(PathComparer);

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

        internal bool HasSave() => File.Exists(FilePath) || File.Exists(BackupPath) || _backups.GetCandidates().Length != 0;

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
                s_recoveredBackupPaths.Clear();
            }
        }

        internal void SetRecoveredFromBackup(bool recovered)
        {
            if (recovered)
            {
                SaveVerification.Cancel(FilePath);
                s_recoveredBackupPaths.Add(FilePath);
            }
            else
                s_recoveredBackupPaths.Remove(FilePath);
        }

        internal void Delete()
        {
            try
            {
                SaveVerification.Cancel(FilePath);
                foreach (var candidate in _backups.GetCandidates())
                    File.Delete(candidate);
                File.Delete(TemporaryPath);
                File.Delete(BackupPath);
                File.Delete(FilePath);
            }
            catch (DirectoryNotFoundException)
            {
                // The files share a directory, so there is nothing to delete.
            }
            s_recoveredBackupPaths.Remove(FilePath);
            LoadFailureBlockingSave = null;
        }

        internal void ArchiveAndWrite(byte[] payload)
        {
            SaveVerification.Cancel(FilePath);
            var backups = _backups.GetCandidates().Append(BackupPath).ToArray();
            var archiveDirectory = Path.Combine(_directory, "CorruptSaves", Guid.NewGuid().ToString("N"));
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

            Write(payload, archivedBackups: backups);
        }

        internal void ThrowIfLoadBlocksSave()
        {
            if (LoadFailureBlockingSave != null && HasSave())
                LoadFailureBlockingSave.Throw();
        }

        internal void Write(byte[] payload, string editorBackupPath = null, bool completeFile = false,
            string[] archivedBackups = null, bool validateBeforePublishing = false, bool allowRenameRecovery = false, bool createOnly = false)
        {
            var previousVerification = SaveVerification.Find(FilePath);
            if (previousVerification?.Verified == false)
                previousVerification.Cancel();
            using var hash = _verifyAfterSave || validateBeforePublishing ? SHA256.Create() : null;
            var temporaryCreated = false;
            try
            {
                Directory.CreateDirectory(_directory);
                var stagingMode = createOnly ? FileMode.CreateNew : FileMode.Create;
                using (var stream = new FileStream(TemporaryPath, stagingMode, FileAccess.Write, FileShare.None))
                {
                    temporaryCreated = true;
                    using var hashingStream = hash == null ? null : new CryptoStream(stream, hash, CryptoStreamMode.Write, leaveOpen: true);
                    var destination = hashingStream ?? (Stream)stream;
                    if (completeFile)
                        destination.Write(payload, 0, payload.Length);
                    else
                        Format.Write(destination, payload);
                    hashingStream?.FlushFinalBlock();
                    stream.Flush(flushToDisk: true);
                }

                if (validateBeforePublishing)
                    ValidateStagedFile(payload, completeFile, hash.Hash);

                if (!createOnly && File.Exists(FilePath))
                {
                    var backupPath = editorBackupPath ?? (archivedBackups != null || s_recoveredBackupPaths.Contains(FilePath) ? null
                        : _verifyAfterSave ? _backups.NextCandidatePath(previousVerification?.Verified == true)
                        : BackupPath);
                    try
                    {
                        File.Replace(TemporaryPath, FilePath, backupPath);
                    }
                    catch (Exception error) when (allowRenameRecovery && SaveStore.IsWriteFailure(error) &&
                        (error is not IOException ioError || !SavenStorageFullException.IsDiskFull(ioError)))
                    {
                        if (!validateBeforePublishing)
                            ValidateStagedFile(payload, completeFile, hash?.Hash);

                        // Keep a normal recovery candidate if the process stops before publishing the staged file.
                        var archive = _backups.NextCandidatePath(previousVerification?.Verified == true);
                        File.Move(FilePath, archive);
                        File.Move(TemporaryPath, FilePath);
                    }
                }
                else
                    File.Move(TemporaryPath, FilePath);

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

                s_recoveredBackupPaths.Remove(FilePath);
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
                if (temporaryCreated && File.Exists(TemporaryPath))
                {
                    try
                    {
                        File.Delete(TemporaryPath);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        void ValidateStagedFile(byte[] payload, bool completeFile, byte[] expectedHash)
        {
            if (expectedHash == null)
            {
                using var hash = SHA256.Create();
                using var stream = new CryptoStream(Stream.Null, hash, CryptoStreamMode.Write, leaveOpen: true);
                if (completeFile)
                    stream.Write(payload, 0, payload.Length);
                else
                    Format.Write(stream, payload);
                stream.FlushFinalBlock();
                expectedHash = hash.Hash;
            }

            if (!SavedFileVerifier.MatchesHash(File.OpenRead(TemporaryPath), expectedHash, () => false))
                throw new IOException("The staged save failed verification.");
        }

        internal T ReadWithRecovery<T>(out SavenLoadStatus status, out InvalidDataException primaryError,
            out string recoveryPath, out bool migrated, bool recoverOrphanedTemporary) where T : class
        {
            status = SavenLoadStatus.Loaded;
            primaryError = null;
            recoveryPath = null;
            migrated = false;
            try
            {
                var data = Read<T>(FilePath, out migrated);
                if (data != null)
                    return data;
            }
            catch (InvalidDataException ex)
            {
                primaryError = ex;
            }

            var invalidCandidate = false;
            foreach (var candidate in _backups.GetCandidates())
            {
                try
                {
                    var recovered = Read<T>(candidate, out migrated);
                    if (recovered != null)
                    {
                        status = SavenLoadStatus.RecoveredFromBackup;
                        recoveryPath = candidate;
                        return recovered;
                    }
                }
                catch (InvalidDataException error)
                {
                    invalidCandidate = true;
                    primaryError ??= error;
                }
            }

            try
            {
                var backup = Read<T>(BackupPath, out migrated);
                if (backup != null)
                {
                    status = SavenLoadStatus.RecoveredFromBackup;
                    recoveryPath = BackupPath;
                    return backup;
                }
            }
            catch (InvalidDataException) when (primaryError != null)
            {
                invalidCandidate = true;
            }

            if (primaryError != null && invalidCandidate)
            {
                var temporary = ReadTemporary<T>(out migrated);
                if (temporary != null)
                {
                    if (File.Exists(FilePath))
                        File.Replace(TemporaryPath, FilePath, null);
                    else
                        File.Move(TemporaryPath, FilePath);
                    SaveVerification.Cancel(FilePath);
                    status = SavenLoadStatus.RecoveredFromTemporary;
                    recoveryPath = TemporaryPath;
                    return temporary;
                }
            }

            if (primaryError != null)
                throw primaryError;

            // An interrupted first save can leave only its staged file. Check it before importing older data.
            if (recoverOrphanedTemporary)
            {
                T staged;
                try
                {
                    staged = Read<T>(TemporaryPath, out migrated);
                }
                catch (InvalidDataException error) when (error.InnerException is not
                    (DeviceSaveProtector.MissingKeyException or DeviceSaveProtector.AuthenticationException))
                {
                    var archive = Path.Combine(_directory, "CorruptSaves", Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(archive);
                    File.Move(TemporaryPath, Path.Combine(archive, Path.GetFileName(TemporaryPath)));
                    Debug.LogWarning($"Saven: Archived incomplete temporary save '{Path.GetFileName(TemporaryPath)}'.");
                    staged = null;
                    migrated = false;
                }

                if (staged != null)
                {
                    File.Move(TemporaryPath, FilePath);
                    SaveVerification.Cancel(FilePath);
                    status = SavenLoadStatus.RecoveredFromTemporary;
                    recoveryPath = TemporaryPath;
                    return staged;
                }
            }

            status = SavenLoadStatus.NoSave;
            return null;
        }

        T ReadTemporary<T>(out bool migrated) where T : class
        {
            try
            {
                return Read<T>(TemporaryPath, out migrated);
            }
            catch (InvalidDataException)
            {
                migrated = false;
                return null;
            }
        }

        T Read<T>(string path, out bool migrated) where T : class
        {
            migrated = false;
            FileStream stream;
            try
            {
                stream = File.OpenRead(path);
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (DirectoryNotFoundException)
            {
                return null;
            }

            using (stream)
                return Format.Read<T>(stream, out migrated);
        }
    }
}
