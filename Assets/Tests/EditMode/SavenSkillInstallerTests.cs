using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Saven.Editor;
using UnityEditor;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using UnityEngine;
using UnityEngine.TestTools;

namespace Saven.Tests
{
    public class SavenSkillInstallerTests
    {
        string _root;
        string _projectRoot;

        [DllImport("libc", EntryPoint = "symlink", SetLastError = true)]
        static extern int CreateSymbolicLink(string target, string link);

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "SavenSkillTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _projectRoot = Directory.CreateDirectory(Path.Combine(_root, "project")).FullName;
        }

        [TearDown]
        public void TearDown()
        {
            EditorPrefs.DeleteKey("IShix.Saven.SkillInstaller.CopyRoots:" + _projectRoot);
            SessionState.EraseBool(SavenSkillInstaller.StartupCheckKey(_projectRoot));
            Directory.Delete(_root, true);
        }

        [Test]
        public void MenuAndStartupHookAreRegistered()
        {
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
            var installer = typeof(SavenSkillInstaller);
            var menu = installer.GetMethod("CopyFromMenu", flags).GetCustomAttribute<MenuItem>();
            Assert.That(menu.menuItem, Is.EqualTo(SavenSkillInstaller.MenuPath));
            Assert.That(installer.GetMethod("ScheduleStartupCheck", flags)
                .GetCustomAttribute<InitializeOnLoadMethodAttribute>(), Is.Not.Null);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FindsNearestGitAncestorForRegularRepositoriesAndWorktrees(bool worktree)
        {
            string closestRepository = Directory.CreateDirectory(Path.Combine(_root, "git")).FullName;
            string project = Directory.CreateDirectory(Path.Combine(closestRepository, "sub", "unity")).FullName;
            Directory.CreateDirectory(Path.Combine(_root, ".git"));
            string marker = Path.Combine(closestRepository, ".git");
            if (worktree)
                File.WriteAllText(marker, "gitdir: ignored");
            else
                Directory.CreateDirectory(marker);

            Assert.That(SavenSkillInstaller.FindGitRootAbove(project), Is.EqualTo(closestRepository));
        }

        [Test]
        public void DefaultsToProjectAndRemembersCustomFolders()
        {
            Assert.That(SavenSkillInstaller.InitialFolder(_projectRoot), Is.EqualTo(_projectRoot));

            string custom = Directory.CreateDirectory(Path.Combine(_root, "custom")).FullName;
            SavenSkillInstaller.RememberCopyRoot(_projectRoot, custom);
            Assert.That(SavenSkillInstaller.InitialFolder(_projectRoot), Is.EqualTo(custom));

            Directory.Delete(custom);
            Assert.That(SavenSkillInstaller.InitialFolder(_projectRoot), Is.EqualTo(_projectRoot));
        }

        [Test]
        public void CopyMenuOffersGitRootAndCopiesInstalledSkillToChosenFolder()
        {
            var package = PackageInfo.FindForAssembly(typeof(SavenSkillInstaller).Assembly);
            Assert.That(package, Is.Not.Null);
            string source = Path.Combine(package.resolvedPath, SavenSkillInstaller.SkillSource);
            string original = File.ReadAllText(Path.Combine(source, "SKILL.md"));
            Assert.That(original, Does.StartWith("---\nname: saven\n"));
            string custom = Directory.CreateDirectory(Path.Combine(_root, "custom")).FullName;

            Directory.CreateDirectory(Path.Combine(_root, ".git"));
            foreach (string agent in new[] { ".claude", ".agents" })
            {
                string destination = Path.Combine(custom, agent, "skills", "saven");
                LogAssert.Expect(LogType.Log, $"[Saven] Copied AI skill ({package.version}) to {destination}.");
            }

            SavenSkillInstaller.RunCopyMenu(_projectRoot,
                (_, message, defaultButton, cancelButton, gitButton) =>
                {
                    Assert.That(message, Does.Contain($"Default: {_projectRoot}").And.Contain($"Git root: {_root}"));
                    Assert.That(defaultButton, Is.EqualTo("Open Default"));
                    Assert.That(cancelButton, Is.EqualTo("Cancel"));
                    Assert.That(gitButton, Is.EqualTo("Open Git Root"));
                    return 2;
                },
                (_, startFolder, _) =>
                {
                    Assert.That(startFolder, Is.EqualTo(_root));
                    return custom;
                });

            SavenSkillInstaller.RunCopyMenu(_projectRoot,
                (_, message, _, _, _) =>
                {
                    Assert.That(message, Does.Contain($"Default: {custom}"));
                    return 0;
                },
                (_, startFolder, _) =>
                {
                    Assert.That(startFolder, Is.EqualTo(custom));
                    return string.Empty;
                });

            Assert.That(SavenSkillInstaller.InitialFolder(_projectRoot), Is.EqualTo(custom));
            foreach (string agent in new[] { ".claude", ".agents" })
            {
                string skill = Path.Combine(custom, agent, "skills", "saven", "SKILL.md");
                Assert.That(File.ReadAllText(skill), Does.StartWith(original));
                Assert.That(SavenSkillInstaller.ReadVersion(skill), Is.EqualTo(package.version));
            }

            Assert.That(File.ReadAllText(Path.Combine(source, "SKILL.md")), Is.EqualTo(original));
        }

        [Test]
        public void ReplacesOnlySavenTreeAndCopiesNestedFiles()
        {
            string source = Directory.CreateDirectory(Path.Combine(_root, "source")).FullName;
            File.WriteAllText(Path.Combine(source, "SKILL.md"), "Current");
            string references = Directory.CreateDirectory(Path.Combine(source, "references")).FullName;
            File.WriteAllText(Path.Combine(references, "usage.md"), "Reference");
            File.WriteAllText(Path.Combine(references, "usage.md.meta"), "Unity metadata");

            foreach (string destination in SavenSkillInstaller.SkillDirectories(_root))
            {
                string oldFolder = Directory.CreateDirectory(Path.Combine(destination, "old")).FullName;
                File.WriteAllText(Path.Combine(oldFolder, "stale.md"), "Stale");
                string otherSkill = Directory.CreateDirectory(Path.Combine(
                    Directory.GetParent(destination).FullName, "other")).FullName;
                string otherFile = Path.Combine(otherSkill, "SKILL.md");
                File.WriteAllText(otherFile, "Custom");

                SavenSkillInstaller.ReplaceSkill(source, destination, "1.6.0");

                Assert.That(Directory.Exists(oldFolder), Is.False);
                Assert.That(File.ReadAllText(otherFile), Is.EqualTo("Custom"));
                Assert.That(File.ReadAllText(Path.Combine(destination, "references", "usage.md")),
                    Is.EqualTo("Reference"));
                Assert.That(File.Exists(Path.Combine(destination, "references", "usage.md.meta")), Is.False);
            }
        }

        [Test]
        public void FailedReplacementPreservesExistingSkill()
        {
            string source = Directory.CreateDirectory(Path.Combine(_root, "incomplete")).FullName;
            string destination = Path.Combine(_root, ".claude", "skills", "saven");
            Directory.CreateDirectory(destination);
            string existing = Path.Combine(destination, "SKILL.md");
            File.WriteAllText(existing, "Existing");
            Assert.Throws<FileNotFoundException>(() => SavenSkillInstaller.ReplaceSkill(source, destination, "1.6.0"));
            Assert.That(File.ReadAllText(existing), Is.EqualTo("Existing"));
        }

        [TestCase(".claude")]
        [TestCase(".claude/skills")]
        [TestCase(".claude/skills/saven")]
        [UnityPlatform(RuntimePlatform.OSXEditor, RuntimePlatform.LinuxEditor)]
        public void RejectsLinkedDestinationComponents(string relativeLink)
        {
            string source = Directory.CreateDirectory(Path.Combine(_root, "source")).FullName;
            File.WriteAllText(Path.Combine(source, "SKILL.md"), "Packaged");
            string target = Directory.CreateDirectory(Path.Combine(_root, "link-target")).FullName;
            string sentinel = Path.Combine(target, "keep.md");
            File.WriteAllText(sentinel, "Keep");
            string link = Path.Combine(_projectRoot, relativeLink);
            Directory.CreateDirectory(Directory.GetParent(link).FullName);
            int result = CreateSymbolicLink(target, link);
            Assert.That(result, Is.Zero, $"symlink failed with errno {Marshal.GetLastWin32Error()}");

            string destination = Path.Combine(_projectRoot, ".claude", "skills", "saven");
            var error = Assert.Throws<IOException>(() => SavenSkillInstaller.ReplaceSkill(source, destination, "1.6.0"));

            Assert.That(error.Message, Does.Contain("symbolic link").And.Contain(link));
            Assert.That(Directory.GetFileSystemEntries(target), Is.EqualTo(new[] { sentinel }));
            Assert.That(File.ReadAllText(sentinel), Is.EqualTo("Keep"));
        }

        [Test]
        public void StartupCallbackWarnsOnceAboutOldCopyWithoutModifyingIt()
        {
            var package = PackageInfo.FindForAssembly(typeof(SavenSkillInstaller).Assembly);
            Assert.That(package, Is.Not.Null);
            string source = Directory.CreateDirectory(Path.Combine(_root, "source")).FullName;
            File.WriteAllText(Path.Combine(source, "SKILL.md"), "Packaged");
            string earlierDestination = Directory.CreateDirectory(Path.Combine(_root, "custom")).FullName;
            SavenSkillInstaller.RememberCopyRoot(_projectRoot, earlierDestination);
            SavenSkillInstaller.RememberCopyRoot(_projectRoot, _projectRoot);
            string old = Path.Combine(earlierDestination, ".claude", "skills", "saven");
            string current = Path.Combine(_projectRoot, ".agents", "skills", "saven");
            const string oldVersion = "0.0.0";
            SavenSkillInstaller.ReplaceSkill(source, old, oldVersion);
            SavenSkillInstaller.ReplaceSkill(source, current, package.version);
            string file = Path.Combine(old, "SKILL.md");
            string before = File.ReadAllText(file);
            string warning = $"[Saven] The AI skill at {old} is from Saven {oldVersion}. " +
                             $"Run {SavenSkillInstaller.MenuPath} to update it to {package.version}.";
            LogAssert.Expect(LogType.Warning, warning);

            SavenSkillInstaller.CreateStartupCheck(_projectRoot).Invoke();
            SavenSkillInstaller.CreateStartupCheck(_projectRoot).Invoke();

            LogAssert.NoUnexpectedReceived();
            Assert.That(File.ReadAllText(file), Is.EqualTo(before));
        }

        [TestCase("1.5.9", "1.6.0", true)]
        [TestCase("1.6.0", "1.6.0+build", false)]
        [TestCase("1.7.0", "1.6.0", false)]
        [TestCase("1.6.0-pre.9", "1.6.0-pre.10", true)]
        [TestCase("1.6.0-pre.10", "1.6.0", true)]
        [TestCase("1.6.0", "1.6.0-pre.10", false)]
        [TestCase(null, "1.6.0", false)]
        public void ComparesInstalledAndCopiedVersions(string copied, string installed, bool expected)
        {
            Assert.That(SavenSkillInstaller.IsOlder(copied, installed), Is.EqualTo(expected));
        }
    }
}
