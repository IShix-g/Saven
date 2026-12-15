using System;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEngine;
using UnityEngine.Networking;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace Saven.Editor
{
    internal sealed class SavenSettingsWindow : EditorWindow
    {
        const string _resourcesFolder = "Assets/Resources";
        const string _settingsPath = _resourcesFolder + "/" + SavenSettings.ResourcePath + ".asset";
        const string _latestReleaseUrl = "https://api.github.com/repos/IShix-g/Saven/releases/latest";
        const string _githubUrl = "https://github.com/IShix-g/Saven";
        const string _packageGitUrl = _githubUrl + ".git?path=/Packages/com.ishix.saven";
        const string _docsUrl = "https://ishix-g.github.io/Saven/";
        const string _docsJapaneseUrl = _docsUrl + "ja/";

        internal const string LogoPath = "Packages/com.ishix.saven/Textures/saven-logo.png";
        const float _logoMaxWidth = 216f;
        const float _sectionSpacing = 12f;

        static readonly GUILayoutOption[] s_actionButtonOptions = { GUILayout.Height(22f) };
        static readonly GUILayoutOption[] s_createSettingsOptions = { GUILayout.Height(24f) };
        static readonly GUILayoutOption[] s_logoOptions = { GUILayout.ExpandWidth(true) };
        static readonly GUILayoutOption[] s_sectionHelpOptions = { GUILayout.Width(20f) };
        static readonly GUIContent s_permissionPolicyLabel = new("Build Policy",
            "When Write Permission is External (SDCard), Error stops Android builds, Warning logs a build warning, and Allow External continues without a Saven build warning.");
        static bool s_isCheckingForUpdates;

        [Serializable]
        sealed class GitHubRelease
        {
            public string tag_name = string.Empty;
        }

        SavenSettings _settings;
        UnityEditor.Editor _settingsEditor;
        bool _settingsPathOccupied;
        Vector2 _scrollPosition;
        GUIStyle _contentStyle;
        GUIStyle _sectionStyle;
        GUIStyle _titleStyle;
        GUIStyle _versionStyle;
        GUIContent _openViewerContent;
        string _packageVersion;
        Texture2D _logo;
        float _logoAspectRatio;

        [MenuItem("Window/Saven/Settings")]
        static void Open() => GetWindow<SavenSettingsWindow>("Saven Settings");

        void OnEnable()
        {
            minSize = new Vector2(360f, 240f);
            _openViewerContent = new GUIContent("Open Save File Viewer",
                EditorGUIUtility.FindTexture("Search Icon"));
            ReloadPackageVersion();
            ReloadLogo();
            ReloadSettings();
        }

        void OnProjectChange()
        {
            ReloadPackageVersion();
            ReloadLogo();
            ReloadSettings();
            Repaint();
        }

        void OnDisable()
        {
            if (_settingsEditor != null)
                DestroyImmediate(_settingsEditor);
            _settingsEditor = null;
        }

        void OnGUI()
        {
            _contentStyle ??= new GUIStyle { padding = new RectOffset(16, 16, 16, 16) };
            _sectionStyle ??= SavenSettingsEditor.CreateSectionStyle();
            using var scroll = new EditorGUILayout.ScrollViewScope(_scrollPosition);
            _scrollPosition = scroll.scrollPosition;
            using var content = new EditorGUILayout.VerticalScope(_contentStyle);

            float previousLabelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = Mathf.Min(180f, position.width * 0.48f);
            try
            {
                using (new EditorGUI.DisabledScope(true))
                {
                    EditorGUILayout.ObjectField("Settings Asset", _settings, typeof(SavenSettings),
                        allowSceneObjects: false);
                }

                GUILayout.Space(_sectionSpacing);

                if (!string.IsNullOrEmpty(_packageVersion))
                {
                    _versionStyle ??= new GUIStyle(EditorStyles.label)
                    {
                        alignment = TextAnchor.MiddleRight
                    };
                    EditorGUILayout.LabelField(_packageVersion, _versionStyle);
                }

                DrawLogo();
                GUILayout.Space(_sectionSpacing);

                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(_openViewerContent, s_actionButtonOptions))
                        SavenSaveFileViewerWindow.Open();

                    using (new EditorGUI.DisabledScope(
                        s_isCheckingForUpdates || EditorApplication.isPlayingOrWillChangePlaymode))
                    {
                        if (GUILayout.Button("Check for Updates", s_actionButtonOptions))
                            CheckForUpdates();
                    }

                    if (GUILayout.Button("Docs", s_actionButtonOptions))
                        Application.OpenURL(GetDocsUrl());
                }

                GUILayout.Space(_sectionSpacing);

                if (_settings == null)
                {
                    using var disabled = new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode);
                    if (_settingsPathOccupied)
                        EditorGUILayout.HelpBox("Another asset occupies the settings path.", MessageType.Error);
                    else if (GUILayout.Button("Create Settings", s_createSettingsOptions))
                        CreateSettings();
                }
                else
                    _settingsEditor.OnInspectorGUI();

                GUILayout.Space(_sectionSpacing);
                DrawAndroidWritePermission();
#if UNITY_6000_3_OR_NEWER
                GUILayout.Space(_sectionSpacing);
                DrawAndroidStorageLocation();
#endif
            }
            finally
            {
                EditorGUIUtility.labelWidth = previousLabelWidth;
            }
        }

        static bool DrawSectionHeadingWithHelp(string title, string tooltip)
        {
            bool showHelp;
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
                var helpIcon = EditorGUIUtility.TrIconContent(EditorGUIUtility.isProSkin ? "d__Help" : "_Help", tooltip);
                showHelp = GUILayout.Button(helpIcon, EditorStyles.iconButton, s_sectionHelpOptions);
            }
            GUILayout.Space(5f);
            return showHelp;
        }

        void DrawAndroidWritePermission()
        {
            using var section = new EditorGUILayout.VerticalScope(_sectionStyle);
            bool showHelp = DrawSectionHeadingWithHelp("Android Write Permission", "Android Write Permission help");

            var settings = SavenAndroidWritePermissionSettings.Load();
            bool isExternal = SavenAndroidWritePermissionSettings.IsExternalWritePermissionEnabled;
            var policy = settings.Policy;
            var isPolicyLocked = SavenAndroidWritePermissionSettings.IsPolicyLocked;
            SavenAndroidWritePermissionPolicy selectedPolicy;
            using (new EditorGUI.DisabledScope(isPolicyLocked))
            {
                selectedPolicy = (SavenAndroidWritePermissionPolicy)EditorGUILayout.EnumPopup(
                    s_permissionPolicyLabel, policy,
                    option => isExternal || (SavenAndroidWritePermissionPolicy)option != SavenAndroidWritePermissionPolicy.AllowExternal,
                    includeObsolete: false);
            }

            if (!isPolicyLocked && selectedPolicy != policy && (selectedPolicy != SavenAndroidWritePermissionPolicy.AllowExternal ||
                EditorUtility.DisplayDialog("Allow External Write Permission?",
                    "Saven does not require this permission. Allow it only if another feature in your project needs it. " +
                    "Android builds will continue without a Saven build warning while this policy is selected.",
                    "Allow External", "Cancel")) && settings.TrySetPolicy(selectedPolicy))
            {
                policy = selectedPolicy;
            }

            if (isPolicyLocked)
                EditorGUILayout.HelpBox("Build Policy is locked in Release mode.", MessageType.Info);

            bool isAllowed = policy == SavenAndroidWritePermissionPolicy.AllowExternal;
            string status = isExternal ? "External (SDCard)" : "Internal";
            if (isExternal && isAllowed)
                status += settings.WasAllowedOnFirstLoad ? " — Allowed on first load" : " — Allowed";

            EditorGUILayout.LabelField(isExternal ? status : "No action needed");
            if (showHelp)
            {
                EditorUtility.DisplayDialog("Android Write Permission",
                    $"Current setting: {status}\n\n{SavenAndroidWritePermissionBuildCheck.Guidance}\n\n" +
                    "To review this setting, open Project Settings > Player, select Android, and find Write Permission under Other Settings.",
                    "Close");
            }

            if (!isExternal)
                return;

            if (isAllowed)
                EditorGUILayout.HelpBox(SavenAndroidWritePermissionBuildCheck.Guidance, MessageType.Warning);
            else
            {
                var messageType = policy == SavenAndroidWritePermissionPolicy.Warning ? MessageType.Warning : MessageType.Error;
                EditorGUILayout.HelpBox(SavenAndroidWritePermissionBuildCheck.Message, messageType);
            }
        }

#if UNITY_6000_3_OR_NEWER
        void DrawAndroidStorageLocation()
        {
            using var section = new EditorGUILayout.VerticalScope(_sectionStyle);
            bool showHelp = DrawSectionHeadingWithHelp("Android Storage Location", "Android Storage Location help");

            var current = PlayerSettings.Android.preferredDataLocation;
            string location = ObjectNames.NicifyVariableName(current.ToString());
            EditorGUILayout.LabelField("Current setting", location);

            var settings = SavenEditorProjectSettings.instance;
            var problem = SavenAndroidStorageLocationBuildCheck.GetProblem(settings.SettingsEditMode,
                settings.ReleaseAndroidStorageLocation, current);
            if (problem != null)
                EditorGUILayout.HelpBox(problem, MessageType.Error);

            if (showHelp)
            {
                EditorUtility.DisplayDialog("Android Storage Location",
                    $"Current setting: {location}\n\n" +
                    "Saven blocks Android builds in Release mode if Storage Location differs from the recorded Release baseline. " +
                    "Changing it can move the save location. Before using Update Release Baseline for an existing release, " +
                    "verify on a device that an upgrade can still load existing saves.",
                    "Close");
            }
        }

#endif

        void DrawLogo()
        {
            if (_logo == null)
            {
                _titleStyle ??= new GUIStyle(EditorStyles.boldLabel)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 32
                };
                GUILayout.Label("Saven", _titleStyle, s_logoOptions);
                return;
            }

            float width = Mathf.Clamp(position.width - _contentStyle.padding.horizontal, 0f, _logoMaxWidth);
            Rect row = GUILayoutUtility.GetRect(0f, width / _logoAspectRatio, s_logoOptions);

            if (Event.current.type == EventType.Repaint)
            {
                width = Mathf.Clamp(row.width, 0f, width);
                float height = width / _logoAspectRatio;
                var logoRect = new Rect(row.center.x - width / 2f, row.center.y - height / 2f, width, height);
                GUI.DrawTexture(logoRect, _logo, ScaleMode.ScaleToFit, alphaBlend: true);
            }
        }

        void ReloadPackageVersion()
        {
            string version = PackageInfo.FindForAssembly(typeof(SavenSettingsWindow).Assembly)?.version;
            _packageVersion = string.IsNullOrEmpty(version) ? string.Empty : "v" + version;
        }

        // Unity has no public API for the Editor's UI language, so the OS language picks the docs language.
        static string GetDocsUrl() =>
            Application.systemLanguage == SystemLanguage.Japanese ? _docsJapaneseUrl : _docsUrl;

        async void CheckForUpdates()
        {
            if (s_isCheckingForUpdates)
                return;

            s_isCheckingForUpdates = true;
            try
            {
                var package = PackageInfo.FindForAssembly(typeof(SavenSettingsWindow).Assembly);
                if (package == null || !Version.TryParse(package.version, out var installedVersion))
                    throw new InvalidOperationException("Could not determine the installed Saven version.");

                using var request = UnityWebRequest.Get(_latestReleaseUrl);
                request.SetRequestHeader("Accept", "application/vnd.github+json");
                request.timeout = 15;
                await request.SendWebRequest();
                if (this == null)
                    return;

                if (request.responseCode == 404)
                    throw new InvalidOperationException("No public Saven release is available on GitHub.");
                if (request.result != UnityWebRequest.Result.Success)
                    throw new InvalidOperationException($"Could not check GitHub Releases. {request.error}");

                var release = JsonUtility.FromJson<GitHubRelease>(request.downloadHandler.text);
                string tag = release?.tag_name;
                if (!Version.TryParse(tag, out var latestVersion) || latestVersion.Build < 0 ||
                    latestVersion.Revision >= 0 || tag != latestVersion.ToString())
                    throw new InvalidOperationException("The latest Saven release does not have a valid X.Y.Z tag.");

                if (latestVersion <= installedVersion)
                {
                    EditorUtility.DisplayDialog("Saven Updates",
                        $"Saven v{package.version} is up to date. Latest release: v{tag}.", "Close");
                    return;
                }

                if (package.source != PackageSource.Git)
                {
                    EditorUtility.DisplayDialog("Saven Updates",
                        $"Saven v{tag} is available. In-editor updates require a Git installation of Saven.", "Close");
                    return;
                }

                if (EditorApplication.isPlayingOrWillChangePlaymode ||
                    !EditorUtility.DisplayDialog("Saven Update",
                        $"Update Saven from v{package.version} to v{tag}?", "Update", "Cancel"))
                    return;

                var update = Client.Add(_packageGitUrl + "#" + tag);
                while (!update.IsCompleted)
                    await Task.Delay(100);

                if (update.Status != StatusCode.Success)
                    throw new InvalidOperationException(update.Error?.message ?? "Unity Package Manager could not update Saven.");

                if (this != null)
                    ReloadPackageVersion();
            }
            catch (Exception exception)
            {
                if (this != null)
                    EditorUtility.DisplayDialog("Saven Updates", exception.Message, "Close");
                else
                    Debug.LogWarning(exception.Message);
            }
            finally
            {
                s_isCheckingForUpdates = false;
                if (this != null)
                    Repaint();
            }
        }

        void ReloadLogo()
        {
            _logo = AssetDatabase.LoadAssetAtPath<Texture2D>(LogoPath);
            _logoAspectRatio = _logo != null ? (float)_logo.width / _logo.height : 1f;
        }

        void ReloadSettings()
        {
            _settings = AssetDatabase.LoadAssetAtPath<SavenSettings>(_settingsPath);
            _settingsPathOccupied = _settings == null && AssetDatabase.LoadMainAssetAtPath(_settingsPath) != null;
            if (_settings != null)
                UnityEditor.Editor.CreateCachedEditor(_settings, typeof(SavenSettingsEditor), ref _settingsEditor);
            else if (_settingsEditor != null)
            {
                DestroyImmediate(_settingsEditor);
                _settingsEditor = null;
            }
        }

        void CreateSettings()
        {
            ReloadSettings();
            if (_settings != null || _settingsPathOccupied)
                return;

            if (!AssetDatabase.IsValidFolder(_resourcesFolder))
                AssetDatabase.CreateFolder("Assets", "Resources");

            if (!AssetDatabase.IsValidFolder(_resourcesFolder))
            {
                Debug.LogError($"Saven could not create {_resourcesFolder}.");
                return;
            }

            var asset = CreateInstance<SavenSettings>();
            SavenSettingsEditor.InitializeDialogs(asset);
            AssetDatabase.CreateAsset(asset, _settingsPath);
            AssetDatabase.SaveAssetIfDirty(asset);
            ReloadSettings();
        }
    }
}
