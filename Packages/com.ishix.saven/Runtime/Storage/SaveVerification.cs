using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using UnityEngine;

namespace Saven
{
    internal sealed class SaveVerification
    {
        static readonly Dictionary<string, SaveVerification> s_verifications = new(SaveFileStorage.PathComparer);

        readonly string _path;
        readonly byte[] _expectedHash;
        readonly SaveBackupFiles _backups;
        readonly TaskCompletionSource<bool> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        volatile bool _cancelled;
        Task _work;

        SaveVerification(string path, byte[] expectedHash, SaveBackupFiles backups)
        {
            _path = path;
            _expectedHash = expectedHash;
            _backups = backups;
        }

        internal bool Verified { get; private set; }
        internal Task<bool> Result => _completion.Task;

        // Registry access and publication use the same lock as file replacement and backup rotation.
        internal static SaveVerification Find(string path)
            => s_verifications.TryGetValue(path, out var verification) ? verification : null;

        internal static void Start(string path, byte[] expectedHash, SaveBackupFiles backups, SaveVerification previous)
        {
            var verification = new SaveVerification(path, expectedHash, backups);
            s_verifications.Add(path, verification);
            verification._work = verification.RunAsync(previous?._work);
        }

        internal static void Cancel(string path)
        {
            if (s_verifications.TryGetValue(path, out var previous))
            {
                previous.Cancel();
                s_verifications.Remove(path);
            }
        }

        internal static void Reset()
        {
            foreach (var verification in s_verifications.Values)
                verification.Cancel();
            s_verifications.Clear();
        }

        internal void Cancel()
        {
            _cancelled = true;
            _completion.TrySetCanceled();
        }

        async Task RunAsync(Task previous)
        {
            try
            {
                if (previous != null)
                    await previous.ConfigureAwait(false);

                if (_cancelled)
                    return;
                var verified = await Task.Run(VerifyFile).ConfigureAwait(false);
                lock (SaveFileStorage.SyncRoot)
                {
                    if (IsCurrent())
                    {
                        Verified = verified;
                        if (verified)
                            _backups.TrimCandidates();
                        else
                            Debug.LogWarning($"Saven: Post-save verification failed for '{Path.GetFileName(_path)}'. The saved file did not match the expected checksum.");
                        _completion.TrySetResult(verified);
                    }
                }
            }
            catch (Exception error)
            {
                lock (SaveFileStorage.SyncRoot)
                {
                    if (!IsCurrent())
                        return;

                    Debug.LogWarning($"Saven: Post-save verification failed for '{Path.GetFileName(_path)}' ({error.GetType().Name}).");
                    if (error is IOException or UnauthorizedAccessException or CryptographicException)
                        _completion.TrySetResult(false);
                    else
                        _completion.TrySetException(error);
                }
            }
        }

        bool IsCurrent()
            => Find(_path) == this && !_cancelled;

        bool VerifyFile()
        {
            FileStream stream;
            lock (SaveFileStorage.SyncRoot)
            {
                if (!IsCurrent())
                    return false;
                stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            }

            return SavedFileVerifier.MatchesHash(stream, _expectedHash, () => _cancelled);
        }
    }
}
