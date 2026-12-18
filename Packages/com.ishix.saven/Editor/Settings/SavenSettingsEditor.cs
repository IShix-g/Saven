using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace Saven.Editor
{
    [CustomEditor(typeof(SavenSettings))]
    internal sealed class SavenSettingsEditor : UnityEditor.Editor
    {
        const float _sectionSpacing = 12f;
        const string _saveFolderNamePath = "_saveFolderName";
        const string _encryptLocalSavesPath = "_encryptLocalSaves";
        const string _serializerPath = "_serializer";
        const string _uiToolkitSettingsPath = "Project/UI Toolkit";
        const string _dialogDirectory = "Packages/com.ishix.saven/Dialogs/";
        const string _dialogPrefabDirectory = _dialogDirectory + "Prefabs/";
        const string _defaultDialogTextsPath = _dialogDirectory + "DefaultDialogTexts.asset";
        const string _uiToolkitDialogPrefab = "SavenUIToolkitDialog.prefab";
        const string _canvasDialogPrefab = "SavenCanvasDialog.prefab";
        const string _jsonSizeGuidance = "Keep JSON save files to about 20 KB each. If your saves may grow beyond that, use a binary serializer such as MessagePack or MemoryPack.";

        static readonly GUIContent s_serializerLabel = new("Serializer");
        static readonly GUIContent s_editorOverrideLabel = new("Editor Serializer Override");
        static readonly GUIContent s_defaultSerializerLabel = new("JsonUtility");
        static readonly GUIContent s_defaultEditorOverrideLabel = new("Use Serializer");
        static readonly GUIContent s_dialogPresenterLabel = new("Dialog Presenter");
        static readonly GUIContent s_rtlTextShaperLabel = new("RTL Text Shaper",
            "Shapes Arabic and Hebrew text for Canvas dialogs. Select RTLTMPro after installing it, "
            + "or choose a custom shaper. Without a shaper, these dialogs use English.");
        static readonly GUIContent s_noDialogPresenterLabel = new("None");
        static readonly GUIContent s_megabytesLabel = new("MB");
        static readonly Dictionary<Type, GUIContent> s_serializerLabels = new();
        static readonly Dictionary<Type, MonoScript> s_scripts = new();
        static readonly Dictionary<Type, MonoScript> s_fallbackScripts = new();
        static string[] s_scriptGuids;
        static int s_nextScriptIndex;
        static (Type Type, bool IsPlayerType)[] s_serializerOptions;
        static BuildTarget s_serializerOptionsBuildTarget;

        SerializedProperty _verifyAfterSave;
        SerializedProperty _allowWorkerDeserialization;
        SerializedProperty _saveFolderName;
        SerializedProperty _encryptLocalSaves;
        SerializedProperty _autoSaveInterval;
        SerializedProperty _saveOnPause;
        SerializedProperty _saveOnQuit;
        SerializedProperty _pauseTimeOnSaveFailure;
        SerializedProperty _serializer;
        SerializedProperty _editorSerializerOverride;
        SerializedProperty _dialogPresenter;
        SerializedProperty _dialogTexts;
        SerializedProperty _recoveryDialogMode;
        SerializedProperty _showStartupStorageWarning;
        SerializedProperty _startupStorageWarningMegabytes;
        GUIContent _saveIntervalLabel;
        GUIContent _startupStorageLabel;
        GUIStyle _sectionStyle;
        bool _showSupportedSerializers;
        bool _showSupportedDialog;

        static SavenSettingsEditor() => EditorApplication.projectChanged += ClearAssetCaches;

        static void ClearAssetCaches()
        {
            s_scripts.Clear();
            s_fallbackScripts.Clear();
            s_scriptGuids = null;
            s_nextScriptIndex = 0;
            s_serializerOptions = null;
        }

        void OnEnable()
        {
            var settings = serializedObject;
            _verifyAfterSave = settings.FindProperty("_verifyAfterSave");
            _allowWorkerDeserialization = settings.FindProperty("_allowWorkerDeserialization");
            _saveFolderName = settings.FindProperty(_saveFolderNamePath);
            _encryptLocalSaves = settings.FindProperty(_encryptLocalSavesPath);
            _autoSaveInterval = settings.FindProperty("_autoSaveInterval");
            _saveOnPause = settings.FindProperty("_saveOnPause");
            _saveOnQuit = settings.FindProperty("_saveOnQuit");
            _pauseTimeOnSaveFailure = settings.FindProperty("_pauseTimeOnSaveFailure");
            _serializer = settings.FindProperty(_serializerPath);
            _editorSerializerOverride = settings.FindProperty("_editorSerializerOverride");
            _dialogPresenter = settings.FindProperty("_dialogPresenter");
            _dialogTexts = settings.FindProperty("_dialogTexts");
            _recoveryDialogMode = settings.FindProperty("_recoveryDialogMode");
            _showStartupStorageWarning = settings.FindProperty("_showStartupStorageWarning");
            _startupStorageWarningMegabytes = settings.FindProperty("_startupStorageWarningMegabytes");
            _saveIntervalLabel = new GUIContent("Save Interval", _autoSaveInterval.tooltip);
            _startupStorageLabel = new GUIContent("Startup Space", _startupStorageWarningMegabytes.tooltip);
        }

        void OnDisable()
        {
            _verifyAfterSave?.Dispose();
            _allowWorkerDeserialization?.Dispose();
            _saveFolderName?.Dispose();
            _encryptLocalSaves?.Dispose();
            _autoSaveInterval?.Dispose();
            _saveOnPause?.Dispose();
            _saveOnQuit?.Dispose();
            _pauseTimeOnSaveFailure?.Dispose();
            _serializer?.Dispose();
            _editorSerializerOverride?.Dispose();
            _dialogPresenter?.Dispose();
            _dialogTexts?.Dispose();
            _recoveryDialogMode?.Dispose();
            _showStartupStorageWarning?.Dispose();
            _startupStorageWarningMegabytes?.Dispose();
        }

        public override void OnInspectorGUI()
        {
            _sectionStyle ??= CreateSectionStyle();

            using var disabled = new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode);
            serializedObject.UpdateIfRequiredOrScript();
            var editMode = SavenEditorProjectSettings.instance.SettingsEditMode;
            using (new EditorGUILayout.VerticalScope(_sectionStyle))
            {
                DrawSettingsEditMode();
                if (GUILayout.Button("Update Release Baseline…"))
                    ConfirmReleaseBaselineUpdate();

                if (editMode == SavenSettingsEditMode.Release)
                {
                    EditorGUILayout.HelpBox(
                        "Release mode locks Save Folder Name, Serializer, Encrypt Local Saves, and the Android Write Permission build policy.",
                        MessageType.Info);
                }
            }
            GUILayout.Space(_sectionSpacing);

            using (new EditorGUILayout.VerticalScope(_sectionStyle))
            {
                DrawSectionHeading("Save Settings");
                EditorGUILayout.PropertyField(_verifyAfterSave);
                EditorGUILayout.PropertyField(_allowWorkerDeserialization);
                DrawProtectedProperty(_saveFolderName, editMode);
                DrawProtectedProperty(_encryptLocalSaves, editMode);
                EditorGUILayout.PropertyField(_pauseTimeOnSaveFailure);
                DrawStartupStorageThreshold();
            }

            GUILayout.Space(_sectionSpacing);
            using (new EditorGUILayout.VerticalScope(_sectionStyle))
            {
                DrawSectionHeading("Auto Save");
                EditorGUILayout.PropertyField(_autoSaveInterval, _saveIntervalLabel);
                EditorGUILayout.PropertyField(_saveOnPause);
                EditorGUILayout.PropertyField(_saveOnQuit);
            }

            GUILayout.Space(_sectionSpacing);
            using (new EditorGUILayout.VerticalScope(_sectionStyle))
            {
                DrawSectionHeading("Serialization");
                DrawSupportedSerializers();
                GUILayout.Space(8f);
                var serializer = _serializer.managedReferenceValue;
                var editorOverride = _editorSerializerOverride.managedReferenceValue;
                using (new EditorGUI.DisabledScope(IsPropertyLocked(_serializerPath, editMode)))
                    DrawSerializerPicker(_serializer, serializer, s_serializerLabel, s_defaultSerializerLabel, typeof(JsonSavenSerializer));
                GUILayout.Space(8f);
                DrawSerializerPicker(_editorSerializerOverride, editorOverride, s_editorOverrideLabel, s_defaultEditorOverrideLabel, defaultType: null);

                if (serializer == null || serializer is ISavenJsonSerializer || editorOverride is ISavenJsonSerializer)
                    EditorGUILayout.HelpBox(_jsonSizeGuidance, MessageType.Info);
            }

            GUILayout.Space(_sectionSpacing);
            using (new EditorGUILayout.VerticalScope(_sectionStyle))
            {
                DrawSectionHeading("Dialogs");
                EditorGUILayout.PropertyField(_showStartupStorageWarning);
                EditorGUILayout.PropertyField(_recoveryDialogMode);
                string recoveryDialogGuidance = _recoveryDialogMode.intValue == (int)SavenRecoveryDialogMode.GameManaged
                    ? "Game Managed requires your game to show the recovery options and handle the player's choice."
                    : "Saven Default uses the configured Dialog Presenter to show recovery options after a load or save failure.";
                EditorGUILayout.HelpBox(recoveryDialogGuidance, MessageType.Info);
                GUILayout.Space(8f);
                DrawSupportedDialog();
                GUILayout.Space(8f);
                DrawDialogPresenter();
                if (!EditorApplication.isPlayingOrWillChangePlaymode)
                    AssignMissingDialogTexts(_dialogPresenter, _dialogTexts);
                EditorGUILayout.PropertyField(_dialogTexts);
            }

            if (serializedObject.ApplyModifiedProperties())
                AssetDatabase.SaveAssetIfDirty(target);
        }

        static void DrawSettingsEditMode()
        {
            var settings = SavenEditorProjectSettings.instance;
            var current = settings.SettingsEditMode;
            var selected = (SavenSettingsEditMode)EditorGUILayout.EnumPopup("Settings Mode", current);
            if (selected == current)
                return;

            if (selected == SavenSettingsEditMode.Development && !EditorUtility.DisplayDialog(
                    "Switch to Development Mode?",
                    "This unlocks Save Folder Name, Serializer, Encrypt Local Saves, and the Android Write Permission build policy. " +
                    "The project's Release baseline is kept.",
                    "Switch to Development", "Cancel"))
                return;

            settings.SetSettingsEditMode(selected);
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
            GUIUtility.ExitGUI();
        }

        static void ConfirmReleaseBaselineUpdate()
        {
            var settings = SavenEditorProjectSettings.instance;
            var currentTeamId = SavenEditorProjectSettings.CurrentIosSigningTeamId;
#if UNITY_6000_3_OR_NEWER
            var recordedStorage = settings.ReleaseAndroidStorageLocation;
            var currentStorage = PlayerSettings.Android.preferredDataLocation;
            var recordedStorageLabel = recordedStorage.HasValue
                ? ObjectNames.NicifyVariableName(recordedStorage.Value.ToString())
                : "Not recorded";
            var currentStorageLabel = ObjectNames.NicifyVariableName(currentStorage.ToString());
#endif

            var message = "Changing these settings in an update to a released app can make existing saves unreadable " +
                          "and cause players to lose their progress.\n\n" +
#if UNITY_6000_3_OR_NEWER
                          "Android Storage Location\n" +
                          $"  Recorded: {recordedStorageLabel}\n" +
                          $"  Current: {currentStorageLabel}\n\n" +
#endif
                          "iOS Signing Team ID\n" +
                          $"  Recorded: {SigningTeamLabel(settings.ReleaseIosSigningTeamId)}\n" +
                          $"  Current: {SigningTeamLabel(currentTeamId)}\n\n" +
                          "Before updating the Release baseline, test an in-place upgrade from the published version " +
                          "and confirm that existing saves still load.";

            if (!EditorUtility.DisplayDialog("Update Release Baseline?", message, "Update Baseline", "Cancel"))
                return;

            settings.UpdateReleaseBaseline(currentTeamId);
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
            GUIUtility.ExitGUI();
        }

        static string SigningTeamLabel(string teamId)
        {
            if (teamId == null)
                return "Not recorded";

            return teamId.Length == 0 ? "Not configured" : teamId;
        }

        static void DrawProtectedProperty(SerializedProperty property, SavenSettingsEditMode editMode)
        {
            using var disabled = new EditorGUI.DisabledScope(IsPropertyLocked(property.propertyPath, editMode));
            EditorGUILayout.PropertyField(property);
        }

        internal static bool IsPropertyLocked(string propertyPath, SavenSettingsEditMode editMode)
            => editMode == SavenSettingsEditMode.Release &&
               (propertyPath is _saveFolderNamePath or _encryptLocalSavesPath or _serializerPath ||
                propertyPath.StartsWith(_serializerPath + ".", StringComparison.Ordinal));

        internal static GUIStyle CreateSectionStyle() => new GUIStyle(EditorStyles.helpBox)
        {
            padding = new RectOffset(12, 12, 10, 10)
        };

        static void DrawSectionHeading(string title)
        {
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
            GUILayout.Space(5f);
        }

        void DrawStartupStorageThreshold()
        {
            var fieldRect = EditorGUILayout.GetControlRect();
            var unitStyle = EditorStyles.miniLabel;
            var unitWidth = Mathf.Ceil(unitStyle.CalcSize(s_megabytesLabel).x);
            var unitRect = new Rect(fieldRect.xMax - unitWidth, fieldRect.y, unitWidth, fieldRect.height);
            fieldRect.xMax = unitRect.xMin - 4f;

            EditorGUI.PropertyField(fieldRect, _startupStorageWarningMegabytes, _startupStorageLabel);
            EditorGUI.LabelField(unitRect, s_megabytesLabel, unitStyle);
        }

        void DrawDialogPresenter()
        {
            var selectedType = _dialogPresenter.managedReferenceValue?.GetType();
            if (!EditorApplication.isPlayingOrWillChangePlaymode)
                AssignMissingDialogPrefab(_dialogPresenter);

            var rect = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), s_dialogPresenterLabel);
            bool openMenu = EditorGUI.DropdownButton(rect, GetDialogPresenterLabel(selectedType), FocusType.Keyboard);
            DrawScriptReference(selectedType);

            if (selectedType != null)
                DrawManagedReferenceProperties(_dialogPresenter);
            if (selectedType == typeof(SavenCanvasDialogPresenter))
            {
                using var shaper = _dialogPresenter.FindPropertyRelative("_rtlTextShaper");
                DrawRtlTextShaper(shaper);
            }

            if (selectedType?.FullName == "Saven.SavenNativePromptDialogPresenter")
                EditorGUILayout.HelpBox("Native Prompt supports iOS, Android, and Play Mode in the Unity Editor.", MessageType.Info);

            if (ShouldShowAdvancedTextNotice(selectedType))
            {
                EditorGUILayout.HelpBox(
                    "Enable Advanced Text Generator in UI Toolkit Project Settings to display Arabic and Hebrew. "
                    + "These dialogs use English while the setting is disabled.",
                    MessageType.Warning);
                if (GUILayout.Button("Open UI Toolkit Project Settings"))
                    SettingsService.OpenProjectSettings(_uiToolkitSettingsPath);
            }

            if (!openMenu)
                return;

            var menu = new GenericMenu();
            AddPresenterOption(null);
            foreach (var type in GetPlayerManagedReferenceTypes<ISavenDialogPresenter>())
            {
                AddPresenterOption(type);
            }
            menu.DropDown(rect);

            void AddPresenterOption(Type type)
            {
                menu.AddItem(GetDialogPresenterLabel(type), selectedType == type, () =>
                {
                    if (this == null || target == null || EditorApplication.isPlayingOrWillChangePlaymode ||
                        _dialogPresenter.managedReferenceValue?.GetType() == type)
                        return;

                    ApplyManagedReferenceSelection(_dialogPresenter.propertyPath, type);
                });
            }
        }

        void DrawRtlTextShaper(SerializedProperty property)
        {
            var selectedType = property.managedReferenceValue?.GetType();
            var rect = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), s_rtlTextShaperLabel);
            var openMenu = EditorGUI.DropdownButton(rect, GetRtlTextShaperLabel(selectedType), FocusType.Keyboard);
            if (selectedType != null)
            {
                DrawScriptReference(selectedType);
                DrawManagedReferenceProperties(property);
            }

            if (!openMenu)
                return;

            var menu = new GenericMenu();
            var propertyPath = property.propertyPath;
            AddOption(null);
            foreach (var type in GetPlayerManagedReferenceTypes<ISavenRtlTextShaper>())
            {
                AddOption(type);
            }
            menu.DropDown(rect);

            void AddOption(Type type)
                => menu.AddItem(GetRtlTextShaperLabel(type), selectedType == type, () =>
                {
                    if (selectedType != type)
                        ApplyManagedReferenceSelection(propertyPath, type);
                });
        }

        static GUIContent GetRtlTextShaperLabel(Type type) => type?.FullName switch
        {
            null => s_noDialogPresenterLabel,
            "Saven.SavenRtlTmProTextShaper" => new GUIContent("RTLTMPro"),
            _ => new GUIContent(ObjectNames.NicifyVariableName(type.Name), type.FullName)
        };

        internal static bool ShouldShowAdvancedTextNotice(Type presenterType)
            => presenterType == typeof(SavenUIToolkitDialogPresenter) && SavenUIToolkitRtlBuildSettings.GetAdvancedTextEnabled() == false;

        internal static void InitializeDialogs(SavenSettings settings)
        {
            using var serialized = new SerializedObject(settings);
            using var presenter = serialized.FindProperty("_dialogPresenter");
            presenter.managedReferenceValue = CreateManagedReference(typeof(SavenUIToolkitDialogPresenter));
            using var texts = serialized.FindProperty("_dialogTexts");
            AssignMissingDialogTexts(presenter, texts);
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        static void AssignMissingDialogTexts(SerializedProperty presenter, SerializedProperty texts)
        {
            if (presenter.managedReferenceValue != null && texts.objectReferenceValue == null)
                texts.objectReferenceValue = AssetDatabase.LoadAssetAtPath<SavenDialogTexts>(_defaultDialogTextsPath);
        }

        static void AssignMissingDialogPrefab(SerializedProperty presenter)
        {
            var value = presenter.managedReferenceValue;
            if (value is not (SavenUIToolkitDialogPresenter or SavenCanvasDialogPresenter))
                return;

            using var prefab = presenter.FindPropertyRelative("_prefab");
            if (prefab.objectReferenceValue == null)
                prefab.objectReferenceValue = value is SavenUIToolkitDialogPresenter
                    ? LoadDialogPrefab<SavenUIToolkitDialogView>(_uiToolkitDialogPrefab)
                    : LoadDialogPrefab<SavenCanvasDialogView>(_canvasDialogPrefab);
        }

        static object CreateManagedReference(Type type)
        {
            if (type == typeof(SavenUIToolkitDialogPresenter))
                return new SavenUIToolkitDialogPresenter(LoadDialogPrefab<SavenUIToolkitDialogView>(_uiToolkitDialogPrefab));

            if (type == typeof(SavenCanvasDialogPresenter))
                return new SavenCanvasDialogPresenter(LoadDialogPrefab<SavenCanvasDialogView>(_canvasDialogPrefab));

            return type == null ? null : Activator.CreateInstance(type);
        }

        static T LoadDialogPrefab<T>(string name) where T : Component
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(_dialogPrefabDirectory + name);
            return asset != null ? asset.GetComponent<T>() : null;
        }

        static GUIContent GetDialogPresenterLabel(Type type) => type?.FullName switch
        {
            null => s_noDialogPresenterLabel,
            "Saven.SavenCanvasDialogPresenter" => new GUIContent("Canvas Prefab"),
            "Saven.SavenUIToolkitDialogPresenter" => new GUIContent("UI Toolkit Prefab"),
            "Saven.SavenNativePromptDialogPresenter" => new GUIContent("Native Prompt"),
            _ => new GUIContent(ObjectNames.NicifyVariableName(type.Name), type.FullName)
        };

        void DrawSupportedDialog()
        {
            _showSupportedDialog = EditorGUILayout.Foldout(_showSupportedDialog, "Supported Dialog", toggleOnLabelClick: true);
            if (!_showSupportedDialog)
                return;

            using var indent = new EditorGUI.IndentLevelScope();
            EditorGUILayout.HelpBox("Select a Dialog Presenter below. For a prefab presenter, assign a prefab in the Prefab field.", MessageType.Info);
            EditorGUILayout.LabelField("Canvas Prefab (uGUI)");
            EditorGUILayout.LabelField("UI Toolkit Prefab");
            DrawInstallationLink("Native Prompt (optional)", "https://github.com/IShix-g/NativePrompt#installation");
            EditorGUILayout.LabelField("iOS, Android, and Editor Play Mode");
        }

        void DrawSupportedSerializers()
        {
            _showSupportedSerializers = EditorGUILayout.Foldout(_showSupportedSerializers, "Supported Serializers", toggleOnLabelClick: true);
            if (!_showSupportedSerializers)
                return;

            using var indent = new EditorGUI.IndentLevelScope();
            EditorGUILayout.HelpBox("After installing a serializer, select it from the Serializer dropdown below.", MessageType.Info);
            EditorGUILayout.LabelField("JsonUtility (built in)");
            DrawInstallationLink("Newtonsoft.Json (JSON)", "https://docs.unity3d.com/Packages/com.unity.nuget.newtonsoft-json@3.2/manual/index.html");
            DrawInstallationLink("MessagePack (binary)", "https://github.com/MessagePack-CSharp/MessagePack-CSharp#unity-support");
            DrawInstallationLink("MemoryPack (binary)", "https://github.com/Cysharp/MemoryPack#unity");
        }

        static void DrawInstallationLink(string label, string url)
        {
            using var row = new EditorGUILayout.HorizontalScope();
            // LinkButton does not apply EditorGUI.indentLevel.
            GUILayout.Space(EditorGUI.IndentedRect(Rect.zero).x);
            if (EditorGUILayout.LinkButton(label))
                Application.OpenURL(url);
        }

        void DrawSerializerPicker(SerializedProperty property, object serializer, GUIContent label, GUIContent defaultLabel, Type defaultType)
        {
            var selectedType = serializer?.GetType();
            var selectionLabel = selectedType == null || selectedType == defaultType
                ? defaultLabel
                : GetSerializerLabel(selectedType);
            var rect = EditorGUILayout.GetControlRect();
            rect = EditorGUI.PrefixLabel(rect, label);
            var openMenu = EditorGUI.DropdownButton(rect, selectionLabel, FocusType.Keyboard);
            DrawScriptReference(selectedType ?? defaultType);

            if (serializer != null)
                DrawManagedReferenceProperties(property);

            bool allowEditorTypes = defaultType == null;
            if (allowEditorTypes && serializer is ISavenJsonSerializer { EditorJsonSaves: true })
                EditorGUILayout.HelpBox("Editor Text Saves writes readable JSON to separate .editor.json files.", MessageType.Info);

            if (!openMenu)
                return;

            var menu = new GenericMenu();
            var propertyPath = property.propertyPath;
            AddSerializerOption(menu, propertyPath, defaultLabel, defaultType, selectedType ?? defaultType);
            foreach (var option in GetSerializerOptions())
            {
                if (option.Type != defaultType && (allowEditorTypes || option.IsPlayerType))
                    AddSerializerOption(menu, propertyPath, GetSerializerLabel(option.Type), option.Type, selectedType);
            }

            menu.ShowAsContext();
        }

        static (Type Type, bool IsPlayerType)[] GetSerializerOptions()
        {
            var buildTarget = EditorUserBuildSettings.activeBuildTarget;
            if (s_serializerOptions != null && s_serializerOptionsBuildTarget == buildTarget)
                return s_serializerOptions;

            var playerAssemblies = CompilationPipeline.GetAssemblies(AssembliesType.Player)
                .Select(assembly => assembly.name).ToHashSet();
            s_serializerOptions = TypeCache.GetTypesDerivedFrom<ISavenSerializer>()
                .Where(CanCreateManagedReference)
                .OrderBy(type => type.FullName, StringComparer.Ordinal)
                .Select(type => (type, playerAssemblies.Contains(type.Assembly.GetName().Name)))
                .ToArray();
            s_serializerOptionsBuildTarget = buildTarget;
            return s_serializerOptions;
        }

        static IEnumerable<Type> GetPlayerManagedReferenceTypes<T>()
        {
            var playerAssemblies = CompilationPipeline.GetAssemblies(AssembliesType.Player)
                .Select(assembly => assembly.name).ToHashSet();
            return TypeCache.GetTypesDerivedFrom<T>()
                .Where(type => CanCreateManagedReference(type) && playerAssemblies.Contains(type.Assembly.GetName().Name))
                .OrderBy(type => type.FullName, StringComparer.Ordinal);
        }

        static bool CanCreateManagedReference(Type type)
            => type.IsClass && !type.IsAbstract && !type.ContainsGenericParameters
                && !typeof(UnityEngine.Object).IsAssignableFrom(type)
                && type.IsDefined(typeof(SerializableAttribute), inherit: false)
                && type.GetConstructor(Type.EmptyTypes) != null;

        static void DrawManagedReferenceProperties(SerializedProperty property)
        {
            using var child = property.Copy();
            int parentDepth = property.depth;
            var visible = child.NextVisible(enterChildren: true);
            while (visible && child.depth > parentDepth)
            {
                EditorGUILayout.PropertyField(child, includeChildren: true);
                visible = child.NextVisible(enterChildren: false);
            }
        }

        static GUIContent GetSerializerLabel(Type type)
        {
            if (s_serializerLabels.TryGetValue(type, out var label))
                return label;

            label = new GUIContent(type.FullName switch
            {
                "Saven.JsonSavenSerializer" => s_defaultSerializerLabel.text,
                "Saven.MessagePackSavenSerializer" => "MessagePack",
                "Saven.MemoryPackSavenSerializer" => "MemoryPack",
                "Saven.NewtonsoftJsonSavenSerializer" => "Newtonsoft.Json",
                _ => type.FullName
            });
            s_serializerLabels.Add(type, label);
            return label;
        }

        static void DrawScriptReference(Type type)
        {
            using var disabled = new EditorGUI.DisabledScope(true);
            EditorGUILayout.ObjectField("Script", FindScript(type), typeof(MonoScript), allowSceneObjects: false);
        }

        static MonoScript FindScript(Type type)
        {
            if (type == null)
                return null;

            if (s_scripts.TryGetValue(type, out var script))
                return script;

            script = FindScriptInAssets(AssetDatabase.FindAssets($"{type.Name} t:MonoScript"), type);
            if (script == null)
                script = FindScriptByClass(type);

            s_scripts[type] = script;
            return script;
        }

        static MonoScript FindScriptByClass(Type type)
        {
            if (s_fallbackScripts.TryGetValue(type, out var cachedScript))
                return cachedScript;

            // Resume the project-wide search where the previous lookup stopped.
            s_scriptGuids ??= AssetDatabase.FindAssets("t:MonoScript");
            while (s_nextScriptIndex < s_scriptGuids.Length)
            {
                var script = LoadScript(s_scriptGuids[s_nextScriptIndex++]);
                var scriptType = script != null ? script.GetClass() : null;
                if (scriptType == null || !(typeof(ISavenSerializer).IsAssignableFrom(scriptType) ||
                    typeof(ISavenDialogPresenter).IsAssignableFrom(scriptType) ||
                    typeof(ISavenRtlTextShaper).IsAssignableFrom(scriptType)))
                    continue;

                s_fallbackScripts.TryAdd(scriptType, script);
                if (scriptType == type)
                    return script;
            }

            return null;
        }

        static MonoScript FindScriptInAssets(string[] guids, Type type)
        {
            foreach (var guid in guids)
            {
                var script = LoadScript(guid);
                if (script != null && script.GetClass() == type)
                    return script;
            }

            return null;
        }

        static MonoScript LoadScript(string guid)
            => AssetDatabase.LoadAssetAtPath<MonoScript>(AssetDatabase.GUIDToAssetPath(guid));

        void AddSerializerOption(GenericMenu menu, string propertyPath, GUIContent label, Type type, Type selectedType)
        {
            menu.AddItem(label, selectedType == type, () =>
            {
                if (!CanChangeManagedReference(propertyPath))
                    return;

                if (propertyPath == _serializerPath)
                {
                    if (type == selectedType || !EditorUtility.DisplayDialog(
                        "Change Serializer?",
                        $"If save data already exists, switching to {label.text} may prevent it from loading. Players could lose their saved progress.\n\nIf your game or app has already been released, do not change the serializer.",
                        "Change Serializer", "Cancel"))
                        return;
                }

                ApplyManagedReferenceSelection(propertyPath, type);
            });
        }

        bool CanChangeManagedReference(string propertyPath)
            => this != null && target != null && !EditorApplication.isPlayingOrWillChangePlaymode &&
               !IsPropertyLocked(propertyPath, SavenEditorProjectSettings.instance.SettingsEditMode);

        void ApplyManagedReferenceSelection(string propertyPath, Type type)
        {
            if (!CanChangeManagedReference(propertyPath))
                return;

            serializedObject.Update();
            using var property = serializedObject.FindProperty(propertyPath);
            property.managedReferenceValue = CreateManagedReference(type);
            if (serializedObject.ApplyModifiedProperties())
                AssetDatabase.SaveAssetIfDirty(target);
        }
    }
}
