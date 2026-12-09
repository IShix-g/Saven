using System;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

namespace Saven.Editor
{
    internal sealed class SavenUnityReleaseWindow : EditorWindow
    {
        const string _manifestPath = "Packages/com.ishix.saven/package.json";
        const string _testAssembly = "Saven.Tests.EditMode";
        static readonly Regex s_versionFormat = new Regex(
            @"\A(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\z");
        static readonly Regex s_versionField = new Regex(
            @"(?m)^[ \t]*""version""\s*:\s*""(?<value>[^""]+)""");

        string _currentVersion = "";
        string _nextVersion = "";
        string _status = "";
        MessageType _statusType;

        [MenuItem("Window/Saven/Release")]
        static void Open()
        {
            GetWindow<SavenUnityReleaseWindow>("Saven Release");
        }

        void OnEnable()
        {
            CheckRelease(refresh: true);
        }

        void OnGUI()
        {
            EditorGUILayout.LabelField("Current version", _currentVersion);
            _nextVersion = EditorGUILayout.TextField("Next version", _nextVersion);

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Refresh"))
                    CheckRelease(refresh: true);
                if (GUILayout.Button("Dry Run"))
                    CheckRelease();
            }

            if (GUILayout.Button("Sync Samples to Package"))
                EditorApplication.delayCall += SyncSamples;

            if (GUILayout.Button("Run Edit Mode Tests"))
                EditorApplication.delayCall += ShowTestResult;

            if (GUILayout.Button("Prepare Release"))
                EditorApplication.delayCall += PrepareRelease;

            if (!string.IsNullOrEmpty(_status))
                EditorGUILayout.HelpBox(_status, _statusType);
        }

        void OnDisable()
        {
            EditorApplication.delayCall -= SyncSamples;
            EditorApplication.delayCall -= ShowTestResult;
            EditorApplication.delayCall -= PrepareRelease;
        }

        void SyncSamples()
        {
            try
            {
                var source = SavenSampleSync.DevelopmentRoot;
                var destination = SavenSampleSync.DistributionRoot;
                var changes = SavenSampleSync.CompareDevelopmentSamples();
                _statusType = MessageType.Info;

                if (changes.Copy.Count == 0 && changes.Remove.Count == 0)
                    _status = "Package samples are up to date.";
                else if (EditorUtility.DisplayDialog("Sync Saven Samples",
                             $"Copy or update {changes.Copy.Count} files from Assets/Samples and remove "
                             + $"{changes.Remove.Count} files found only in the package Samples~ directory?",
                             "Sync Samples", "Cancel"))
                {
                    SavenSampleSync.CopyToPackage(source, destination, changes);
                    _status = $"Samples synced. Copied {changes.Copy.Count} files and removed {changes.Remove.Count}.";
                }
            }
            catch (Exception ex)
            {
                _status = ex.Message;
                _statusType = MessageType.Error;
            }

            Repaint();
        }

        void ShowTestResult()
        {
            try
            {
                _status = RunEditModeTests();
                _statusType = MessageType.Info;
            }
            catch (Exception ex)
            {
                _status = ex.Message;
                _statusType = MessageType.Error;
            }

            Repaint();
        }

        void PrepareRelease()
        {
            CheckRelease(apply: true);
            Repaint();
        }

        void CheckRelease(bool refresh = false, bool apply = false)
        {
            try
            {
                var path = Path.Combine(Application.dataPath, "..", _manifestPath);
                var json = File.ReadAllText(path);
                var fields = s_versionField.Matches(json);
                if (fields.Count != 1)
                    throw new InvalidOperationException("Expected one version field in package.json.");

                var value = fields[0].Groups["value"];
                _currentVersion = value.Value;
                var current = ParseVersion(_currentVersion);
                if (refresh)
                {
                    _nextVersion = current.Build < int.MaxValue
                        ? new Version(current.Major, current.Minor, current.Build + 1).ToString()
                        : "";
                    _status = "";
                    return;
                }

                var candidate = _nextVersion.Trim();
                if (ParseVersion(candidate) <= current)
                    throw new InvalidOperationException("Next version must be greater than the current version.");

                _statusType = MessageType.Info;
                if (!apply)
                {
                    _status = $"Dry run passed. Version would change from {_currentVersion} to {candidate}.";
                    return;
                }

                if (!EditorUtility.DisplayDialog("Prepare Saven Release",
                        $"Run Edit Mode tests, then update package.json from {_currentVersion} to {candidate} if they pass?",
                        "Run Tests", "Cancel"))
                    return;

                var testSummary = RunEditModeTests();
                if (File.ReadAllText(path) != json)
                    throw new InvalidOperationException("package.json changed. Refresh and try again.");

                var updated = json.Remove(value.Index, value.Length).Insert(value.Index, candidate);
                var temporary = path + ".release-tmp~";
                using (var stream = new FileStream(temporary, FileMode.CreateNew))
                {
                    using (var writer = new StreamWriter(stream))
                        writer.Write(updated);
                }

                try
                {
                    File.Replace(temporary, path, null);
                }
                finally
                {
                    File.Delete(temporary);
                }

                _currentVersion = candidate;
                _status = $"{testSummary} Commit the release changes, then run scripts/release-unity-tag {candidate}.";
                AssetDatabase.Refresh();
            }
            catch (Exception ex)
            {
                _status = ex.Message;
                _statusType = MessageType.Error;
            }
        }

        static string RunEditModeTests()
        {
            var runner = CreateInstance<TestRunnerApi>();
            var callbacks = new ReleaseTestCallbacks();
            TestRunnerApi.RegisterTestCallback(callbacks);

            try
            {
                runner.Execute(new ExecutionSettings(new Filter
                {
                    testMode = TestMode.EditMode,
                    assemblyNames = new[] { _testAssembly }
                }) { runSynchronously = true });

                var result = callbacks.Result;
                if (callbacks.Error != null)
                    throw new InvalidOperationException(callbacks.Error);
                if (result == null)
                    throw new InvalidOperationException("Edit Mode test results were unavailable.");
                if (result.PassCount == 0 || result.FailCount > 0 || result.SkipCount > 0
                    || result.InconclusiveCount > 0 || result.ResultState != "Passed")
                {
                    throw new InvalidOperationException(
                        $"Edit Mode tests {result.ResultState}. Passed: {result.PassCount}, failed: {result.FailCount}, "
                        + $"skipped: {result.SkipCount}, inconclusive: {result.InconclusiveCount}.");
                }

                return $"Edit Mode tests passed ({result.PassCount}).";
            }
            finally
            {
                TestRunnerApi.UnregisterTestCallback(callbacks);
                DestroyImmediate(runner);
            }
        }

        sealed class ReleaseTestCallbacks : IErrorCallbacks
        {
            public ITestResultAdaptor Result { get; set; }
            public string Error { get; set; }

            public void RunStarted(ITestAdaptor testsToRun) { }
            public void TestStarted(ITestAdaptor test) { }
            public void TestFinished(ITestResultAdaptor result) { }
            public void RunFinished(ITestResultAdaptor result) => Result = result;
            public void OnError(string message) => Error = message;
        }

        static Version ParseVersion(string value)
        {
            if (!s_versionFormat.IsMatch(value) || !Version.TryParse(value, out var version))
                throw new InvalidOperationException($"Invalid version '{value}'. Enter X.Y.Z.");

            return version;
        }
    }
}
