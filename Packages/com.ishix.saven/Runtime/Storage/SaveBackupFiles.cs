using System;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Saven
{
    internal sealed class SaveBackupFiles
    {
        const int _maxBackupCandidates = 3;

        readonly string _directory;
        readonly string _backupPath;
        readonly string _candidatePrefix;
        readonly string _candidateSearchPattern;

        internal SaveBackupFiles(string directory, string fileName, string backupPath)
        {
            _directory = directory;
            _backupPath = backupPath;
            _candidatePrefix = fileName + ".saven.backup.";
            // Keep the explicit case-insensitive match on Windows, even in case-sensitive directories.
            _candidateSearchPattern = Path.DirectorySeparatorChar == '\\' || fileName.IndexOf('*') >= 0 || fileName.IndexOf('?') >= 0
                ? "*"
                : _candidatePrefix + "*";
        }

        internal string[] GetCandidates()
        {
            if (!Directory.Exists(_directory))
                return Array.Empty<string>();

            return Directory.EnumerateFiles(_directory, _candidateSearchPattern)
                .Where(path => TryGetCandidateGeneration(path, out _))
                .OrderByDescending(path => path, StringComparer.Ordinal)
                .ToArray();
        }

        internal bool ConflictsWithRegistrationPath(string path)
            => StringComparer.OrdinalIgnoreCase.Equals(Path.GetDirectoryName(_backupPath), Path.GetDirectoryName(path))
                && TryGetCandidateGeneration(path, out _, forRegistration: true);

        bool TryGetCandidateGeneration(string path, out long generation, bool forRegistration = false)
        {
            generation = 0;
            var name = Path.GetFileName(path);
            if (!name.StartsWith(_candidatePrefix, forRegistration || Path.DirectorySeparatorChar == '\\'
                ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                return false;

            var suffix = name.AsSpan(_candidatePrefix.Length);
            var comparison = forRegistration ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            return (suffix.Length == 19 || (suffix.Length == 28 && name.EndsWith(".verified", comparison)))
                && long.TryParse(suffix.Slice(0, 19), NumberStyles.None, CultureInfo.InvariantCulture, out generation);
        }

        internal string NextCandidatePath(bool verified, bool trim = true)
        {
            var candidates = GetCandidates();
            var generation = candidates.Length == 0 ? 0 : GetGeneration(candidates[0]);
            if (trim && candidates.Length >= _maxBackupCandidates)
            {
                var confirmed = candidates.FirstOrDefault(IsVerifiedCandidate);
                var newestPending = candidates.FirstOrDefault(path => path != confirmed);
                foreach (var candidate in candidates)
                {
                    if (candidate == confirmed || candidate == newestPending)
                        continue;

                    try
                    {
                        File.Delete(candidate);
                    }
                    catch (IOException)
                    {
                        // A later verification can retry cleanup.
                    }
                    catch (UnauthorizedAccessException)
                    {
                        // A later verification can retry cleanup.
                    }
                }
            }
            return Path.Combine(_directory, _candidatePrefix +
                checked(generation + 1).ToString("D19", CultureInfo.InvariantCulture) + (verified ? ".verified" : ""));
        }

        static bool IsVerifiedCandidate(string path) => path.EndsWith(".verified", StringComparison.Ordinal);

        long GetGeneration(string path)
        {
            TryGetCandidateGeneration(path, out var generation);
            return generation;
        }

        internal void TrimCandidates()
        {
            var candidates = GetCandidates();
            var keep = candidates.FirstOrDefault(IsVerifiedCandidate);
            if (keep == null)
                keep = File.Exists(_backupPath) ? _backupPath : candidates.FirstOrDefault();

            foreach (var candidate in candidates)
                if (candidate != keep)
                    File.Delete(candidate);

            if (keep != null && keep != _backupPath)
                File.Delete(_backupPath);
        }
    }
}
