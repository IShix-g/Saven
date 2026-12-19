using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using UnityEngine;

namespace Saven.Editor
{
    internal static class SavenSkillInstaller
    {
        internal const string MenuPath = "Window/Saven/Copy AI Skill";
        internal const string SkillSource = "AIAssistantSkills/saven";
        const string SkillFile = "SKILL.md";
        const string VersionPrefix = "<!-- Saven package version: ";
        const string VersionSuffix = " -->";
        static readonly string[] AgentFolders = { ".claude", ".agents" };
        static string ProjectRoot => Directory.GetParent(Application.dataPath).FullName;

        [Serializable]
        sealed class CopyRoots
        {
            public List<string> paths = new();
        }

        [MenuItem(MenuPath)]
        static void CopyFromMenu()
        {
            RunCopyMenu(ProjectRoot, EditorUtility.DisplayDialogComplex, EditorUtility.OpenFolderPanel);
        }

        internal static void RunCopyMenu(string projectRoot,
            Func<string, string, string, string, string, int> choosePickerRoot,
            Func<string, string, string, string> chooseFolder)
        {
            try
            {
                string startFolder = InitialFolder(projectRoot);
                string gitRoot = FindGitRootAbove(projectRoot);
                if (gitRoot != null && gitRoot != startFolder)
                {
                    int choice = choosePickerRoot("Copy Saven AI Skill",
                        $"Choose where to open the folder picker.\n\nDefault: {startFolder}\nGit root: {gitRoot}",
                        "Open Default", "Cancel", "Open Git Root");
                    if (choice == 1)
                        return;
                    if (choice == 2)
                        startFolder = gitRoot;
                }

                string root = chooseFolder("Choose the Saven AI Skill destination",
                    startFolder, string.Empty);
                if (string.IsNullOrEmpty(root))
                    return;

                var package = PackageInfo.FindForAssembly(typeof(SavenSkillInstaller).Assembly);
                if (package == null)
                    throw new InvalidOperationException("Could not locate the installed Saven package.");

                string source = Path.Combine(package.resolvedPath, SkillSource);
                CopyToRoot(projectRoot, root, source, package.version);
            }
            catch (Exception exception) when (IsFileError(exception) || exception is InvalidOperationException)
            {
                Debug.LogError($"[Saven] Could not finish copying the AI skill. {exception.Message}");
            }
        }

        static void CopyToRoot(string projectRoot, string root, string source, string version)
        {
            RememberCopyRoot(projectRoot, root);
            foreach (string destination in SkillDirectories(root))
            {
                ReplaceSkill(source, destination, version);
                Debug.Log($"[Saven] Copied AI skill ({version}) to {destination}.");
            }
        }

        [InitializeOnLoadMethod]
        static void ScheduleStartupCheck()
        {
            EditorApplication.delayCall += CreateStartupCheck(ProjectRoot);
        }

        internal static EditorApplication.CallbackFunction CreateStartupCheck(string projectRoot)
        {
            return () => CheckOnStartup(projectRoot);
        }

        internal static string StartupCheckKey(string projectRoot) =>
            "IShix.Saven.SkillInstaller.StartupCheck:" + projectRoot;

        static void CheckOnStartup(string projectRoot)
        {
            string key = StartupCheckKey(projectRoot);
            if (SessionState.GetBool(key, false))
                return;

            var package = PackageInfo.FindForAssembly(typeof(SavenSkillInstaller).Assembly);
            if (package == null)
                return;

            SessionState.SetBool(key, true);
            WarnAboutOldCopies(projectRoot, package.version);
        }

        static void WarnAboutOldCopies(string projectRoot, string installedVersion)
        {
            string gitRoot = FindGitRootAbove(projectRoot);
            var roots = ReadCopyRoots(projectRoot).paths;
            roots.Add(projectRoot);
            if (gitRoot != null)
                roots.Add(gitRoot);

            foreach (string root in roots.Distinct())
                WarnAboutOldCopiesAtRoot(root, installedVersion);
        }

        static void WarnAboutOldCopiesAtRoot(string root, string installedVersion)
        {
            foreach (string directory in SkillDirectories(root))
            {
                try
                {
                    string skillFile = Path.Combine(directory, SkillFile);
                    if (!File.Exists(skillFile))
                        continue;

                    string copiedVersion = ReadVersion(skillFile);
                    if (IsOlder(copiedVersion, installedVersion))
                    {
                        Debug.LogWarning($"[Saven] The AI skill at {directory} is from Saven {copiedVersion}. " +
                                         $"Run {MenuPath} to update it to {installedVersion}.");
                    }
                }
                catch (Exception exception) when (IsFileError(exception))
                {
                    Debug.LogWarning($"[Saven] Could not check the AI skill version. {exception.Message}");
                }
            }
        }

        internal static IEnumerable<string> SkillDirectories(string root)
        {
            foreach (string agentFolder in AgentFolders)
                yield return Path.Combine(root, agentFolder, "skills", "saven");
        }

        internal static string FindGitRootAbove(string projectRoot)
        {
            for (var parent = Directory.GetParent(projectRoot); parent != null; parent = parent.Parent)
            {
                string git = Path.Combine(parent.FullName, ".git");
                if (Directory.Exists(git) || File.Exists(git))
                    return parent.FullName;
            }

            return null;
        }

        internal static string InitialFolder(string projectRoot)
        {
            string last = ReadCopyRoots(projectRoot).paths.FirstOrDefault();
            return Directory.Exists(last) ? last : projectRoot;
        }

        static string CopyRootsKey(string projectRoot) => "IShix.Saven.SkillInstaller.CopyRoots:" + projectRoot;

        static CopyRoots ReadCopyRoots(string projectRoot)
        {
            string json = EditorPrefs.GetString(CopyRootsKey(projectRoot));
            return string.IsNullOrEmpty(json) ? new CopyRoots() : JsonUtility.FromJson<CopyRoots>(json);
        }

        internal static void RememberCopyRoot(string projectRoot, string root)
        {
            var roots = ReadCopyRoots(projectRoot);
            roots.paths.Remove(root);
            roots.paths.Insert(0, root);
            EditorPrefs.SetString(CopyRootsKey(projectRoot), JsonUtility.ToJson(roots));
        }

        internal static void ReplaceSkill(string source, string destination, string version)
        {
            string sourceFullPath = Path.GetFullPath(source).TrimEnd(Path.DirectorySeparatorChar);
            string destinationFullPath = Path.GetFullPath(destination);
            if (destinationFullPath.Equals(sourceFullPath, StringComparison.OrdinalIgnoreCase) ||
                destinationFullPath.StartsWith(sourceFullPath + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException("Choose a destination outside the packaged AI skill.");
            }

            var skillsFolder = Directory.GetParent(destinationFullPath);
            RejectLink(skillsFolder.Parent.FullName);
            RejectLink(skillsFolder.FullName);
            RejectLink(destinationFullPath);
            Directory.CreateDirectory(skillsFolder.FullName);

            string staging = Path.Combine(skillsFolder.FullName, ".saven-copy-" + Guid.NewGuid().ToString("N"));
            string backup = staging + "-backup";
            try
            {
                CopyDirectory(sourceFullPath, staging);
                string skillFile = Path.Combine(staging, SkillFile);
                if (!File.Exists(skillFile))
                    throw new FileNotFoundException("The packaged AI skill is missing SKILL.md.");
                File.AppendAllText(skillFile, $"\n{VersionPrefix}{version}{VersionSuffix}\n");

                if (Directory.Exists(destinationFullPath))
                    Directory.Move(destinationFullPath, backup);
                try
                {
                    Directory.Move(staging, destinationFullPath);
                }
                catch
                {
                    if (Directory.Exists(backup))
                        Directory.Move(backup, destinationFullPath);
                    throw;
                }

                if (Directory.Exists(backup))
                    Directory.Delete(backup, true);
            }
            finally
            {
                if (Directory.Exists(staging))
                    Directory.Delete(staging, true);
            }
        }

        static void RejectLink(string path)
        {
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException($"The AI skill destination contains a symbolic link: {path}");
            }
            catch (FileNotFoundException)
            {
            }
            catch (DirectoryNotFoundException)
            {
            }
        }

        static void CopyDirectory(string source, string destination)
        {
            Directory.CreateDirectory(destination);
            foreach (string file in Directory.EnumerateFiles(source))
            {
                if (!file.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
                    File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
            }

            foreach (string directory in Directory.EnumerateDirectories(source))
                CopyDirectory(directory, Path.Combine(destination, Path.GetFileName(directory)));
        }

        internal static string ReadVersion(string skillFile)
        {
            foreach (string line in File.ReadLines(skillFile))
            {
                if (line.StartsWith(VersionPrefix, StringComparison.Ordinal) &&
                    line.EndsWith(VersionSuffix, StringComparison.Ordinal))
                {
                    return line.Substring(VersionPrefix.Length,
                        line.Length - VersionPrefix.Length - VersionSuffix.Length);
                }
            }

            return null;
        }

        internal static bool IsOlder(string copiedVersion, string installedVersion)
        {
            if (string.IsNullOrEmpty(copiedVersion) || string.IsNullOrEmpty(installedVersion))
                return false;

            string[] copied = copiedVersion.Split('+')[0].Split(new[] { '-' }, 2);
            string[] installed = installedVersion.Split('+')[0].Split(new[] { '-' }, 2);
            if (!Version.TryParse(copied[0], out var copiedRelease) ||
                !Version.TryParse(installed[0], out var installedRelease))
                return false;

            int releaseOrder = copiedRelease.CompareTo(installedRelease);
            if (releaseOrder != 0)
                return releaseOrder < 0;
            if (copied.Length != installed.Length)
                return copied.Length > installed.Length;
            if (copied.Length == 1)
                return false;

            string[] copiedPrerelease = copied[1].Split('.');
            string[] installedPrerelease = installed[1].Split('.');
            for (int i = 0; i < Math.Min(copiedPrerelease.Length, installedPrerelease.Length); i++)
            {
                string left = copiedPrerelease[i];
                string right = installedPrerelease[i];
                bool leftNumeric = IsNumericIdentifier(left);
                bool rightNumeric = IsNumericIdentifier(right);
                if (leftNumeric != rightNumeric)
                    return leftNumeric;
                if (leftNumeric && left.Length != right.Length)
                    return left.Length < right.Length;

                int order = string.CompareOrdinal(left, right);
                if (order != 0)
                    return order < 0;
            }

            return copiedPrerelease.Length < installedPrerelease.Length;
        }

        static bool IsNumericIdentifier(string value)
        {
            return value.Length > 0 && value.All(character => character >= '0' && character <= '9');
        }

        static bool IsFileError(Exception exception) =>
            exception is IOException || exception is UnauthorizedAccessException;
    }
}
