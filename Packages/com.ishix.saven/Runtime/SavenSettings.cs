using System;
using System.IO;
using UnityEngine;

namespace Saven
{
    public enum SavenAutoSaveInterval
    {
        Off = 0,
        [InspectorName("30 sec")] ThirtySeconds = 30,
        [InspectorName("1 min")] OneMinute = 60,
        [InspectorName("2 min")] TwoMinutes = 120
    }

    public enum SavenRecoveryDialogMode
    {
        [InspectorName("Saven Default")] SavenDefault = 0,
        [InspectorName("Game Managed")] GameManaged = 1
    }

    public sealed class SavenSettings : ScriptableObject
    {
        public const string ResourcePath = "SavenSettings";

        [SerializeField]
        [Tooltip("Folder name for local saves under Application.persistentDataPath.")]
        string _saveFolderName = "Saven";

        [SerializeField]
        [InspectorName("Encrypt Saves")]
        [Tooltip("Encrypts new saves with AES-256-GCM in iOS and Android Player builds.\n" +
            "Keys are stored in iOS Keychain or Android Keystore.\n" +
            "Editor test saves are unencrypted. Use Editor Serializer Override.")]
        bool _encryptLocalSaves = false;

        [SerializeField]
        [Tooltip("Time before saving pending changes during play. Independent of save on pause.")]
        SavenAutoSaveInterval _autoSaveInterval = SavenAutoSaveInterval.Off;

        [SerializeField]
        [Tooltip("Save registered data when the application moves to the background.")]
        bool _saveOnPause = true;

        [SerializeField]
        [Tooltip("Verify the latest save in the background before pruning older backup candidates.")]
        bool _verifyAfterSave = true;

        [SerializeField]
        [Tooltip("Allow asynchronous initialization to load supported saves on a worker thread.")]
        bool _allowWorkerDeserialization = true;

        [SerializeField]
        [InspectorName("Pause on Save Error")]
        [Tooltip("Set Time.timeScale to zero while Saven waits for recovery after a write failure.")]
        bool _pauseTimeOnSaveFailure = true;

        [SerializeField, Min(0)]
        [InspectorName("Startup Space (MB)")]
        [Tooltip("Warn once on startup when free space is below this value or the estimated space for rewriting existing saves. Set to zero to disable.")]
        int _startupStorageWarningMegabytes = 50;

        [SerializeReference]
        ISavenSerializer _serializer = new JsonSavenSerializer();

        [SerializeReference]
        ISavenDialogPresenter _dialogPresenter;

        [SerializeField]
        [Tooltip("Choose who displays and handles recovery options when a save cannot be loaded or written.")]
        SavenRecoveryDialogMode _recoveryDialogMode = SavenRecoveryDialogMode.SavenDefault;

        [SerializeField]
        [InspectorName("Startup Space Warning")]
        [Tooltip("Show a low-space warning once at startup when the threshold is enabled.")]
        bool _showStartupStorageWarning = true;

        [SerializeField]
        [Tooltip("Localized text used by the save dialogs.")]
        SavenDialogTexts _dialogTexts;

        [SerializeField, HideInInspector] bool _uiToolkitAdvancedTextEnabled = true;

#if UNITY_EDITOR
        [SerializeReference]
        ISavenSerializer _editorSerializerOverride = null;
#endif

        public string SaveFolderName => _saveFolderName;

        public bool EncryptLocalSaves => _encryptLocalSaves;

        public SavenAutoSaveInterval AutoSaveInterval => _autoSaveInterval;

        public bool SaveOnPause => _saveOnPause;

        public bool AllowWorkerDeserialization => _allowWorkerDeserialization;

        /// <summary>Whether Saven pauses Unity game time after a storage write failure.</summary>
        public bool PauseTimeOnSaveFailure => _pauseTimeOnSaveFailure;

        /// <summary>The configured presenter, or null when no presenter is selected.</summary>
        public ISavenDialogPresenter DialogPresenter => _dialogPresenter;

        public SavenRecoveryDialogMode RecoveryDialogMode => _recoveryDialogMode;

        internal bool UsesGameManagedRecovery => _recoveryDialogMode == SavenRecoveryDialogMode.GameManaged;

        public bool ShowStartupStorageWarning => _showStartupStorageWarning;

        /// <summary>The dialog text asset referenced by these settings.</summary>
        public SavenDialogTexts DialogTexts => _dialogTexts;

        internal bool UIToolkitAdvancedTextEnabled => _uiToolkitAdvancedTextEnabled;

        internal SavenDialogTexts.Translation ResolveDialogTexts(SystemLanguage language)
        {
            if (_dialogTexts == null)
                throw new InvalidOperationException("Assign a Dialog Texts asset in Saven Settings before using recovery dialogs.");

            return _dialogTexts.Resolve(language, DialogPresenter);
        }

        /// <summary>Minimum free space in decimal megabytes before showing a startup warning. Zero disables the check.</summary>
        public int StartupStorageWarningMegabytes => Math.Max(0, _startupStorageWarningMegabytes);

        public ISavenSerializer ResolveSerializer()
        {
#if UNITY_EDITOR
            if (_editorSerializerOverride != null)
                return _editorSerializerOverride;
#endif
            return _serializer ?? new JsonSavenSerializer();
        }

        public SaveStore CreateSaveStore(int schemaVersion = 1) => CreateSaveStore("save.dat", schemaVersion);

        public SaveStore CreateSaveStore(string fileName, int schemaVersion = 1)
            => CreateSaveStore(fileName, schemaVersion, editorText: null);

        internal SaveStore CreateSaveStore(string fileName, int schemaVersion, string saveDirectoryRoot,
            Func<string, ISaveProtector> createSaveProtector = null)
            => CreateSaveStore(fileName, schemaVersion, editorText: null, saveDirectoryRoot: saveDirectoryRoot,
                createSaveProtector: createSaveProtector);

#if UNITY_EDITOR
        internal string SaveDirectory => ResolveSaveDirectory();

        internal bool HasEditorSerializerOverride => _editorSerializerOverride != null;

        internal SaveStore CreateBaseSaveStore(string fileName, int schemaVersion)
            => CreateSaveStore(fileName, schemaVersion, false, useEditorOverride: false);

        internal SaveStore CreateCatalogSaveStore(string fileName, int schemaVersion, string serializerId,
            string serializerType, bool textJson)
        {
            var serializer = FindCatalogSerializer(serializerId, serializerType, textJson);
            return serializer == null ? null : new SaveStore(SaveDirectory, serializer, schemaVersion, fileName, null,
                editorJson: textJson, verifyAfterSave: _verifyAfterSave, allowWorkerDeserialization: _allowWorkerDeserialization);
        }

        internal ISavenSerializer FindCatalogSerializer(string serializerId, string serializerType, bool textJson)
        {
            if (Matches(_editorSerializerOverride))
                return _editorSerializerOverride;

            var primary = _serializer ?? new JsonSavenSerializer();
            return Matches(primary) ? primary : null;

            bool Matches(ISavenSerializer candidate) => candidate != null && (!textJson || candidate is ISavenJsonSerializer) &&
                candidate.FormatId == serializerId && candidate.GetType().AssemblyQualifiedName == serializerType;
        }

        internal bool SupportsEditorTextSaves => _editorSerializerOverride is ISavenJsonSerializer;

        internal SaveStore CreateEditorSaveStore(string fileName, int schemaVersion, bool text)
        {
            if (text && !SupportsEditorTextSaves)
                throw new InvalidOperationException("Editor text saves require a JSON override.");
            return CreateSaveStore(fileName, schemaVersion, text);
        }
#endif

        SaveStore CreateSaveStore(string fileName, int schemaVersion, bool? editorText, bool useEditorOverride = true,
            string saveDirectoryRoot = null, Func<string, ISaveProtector> createSaveProtector = null)
        {
            if (!SaveStore.IsPathSegment(fileName))
                throw new ArgumentException("A plain save file name is required.", nameof(fileName));

            var directory = ResolveSaveDirectory(saveDirectoryRoot);
            var primary = _serializer ?? new JsonSavenSerializer();
            ISaveProtector customProtector = null;
            if (createSaveProtector != null)
            {
                customProtector = createSaveProtector(fileName)
                    ?? throw new InvalidOperationException("The custom save protector factory returned no protector.");
                if (customProtector.EncryptionId < SaveFileFormat.MinimumCustomEncryptionId)
                    throw new InvalidOperationException("A custom save protector must use an EncryptionId of 65536 or greater.");
            }
#if UNITY_EDITOR
            if (useEditorOverride && _editorSerializerOverride is ISavenJsonSerializer jsonSerializer &&
                (editorText ?? jsonSerializer.EditorJsonSaves))
            {
                fileName = Path.GetFileNameWithoutExtension(fileName) + ".editor.json";
                return new SaveStore(directory, jsonSerializer, schemaVersion, fileName, null, editorJson: true, verifyAfterSave: _verifyAfterSave,
                    allowWorkerDeserialization: _allowWorkerDeserialization, cloudSerializer: primary);
            }

            if (useEditorOverride && _editorSerializerOverride != null)
                fileName = Path.GetFileNameWithoutExtension(fileName) + ".editor" + Path.GetExtension(fileName);
#endif
            var serializer = primary;
#if UNITY_EDITOR
            if (useEditorOverride && _editorSerializerOverride != null)
                serializer = _editorSerializerOverride;
#endif
            return new SaveStore(directory, serializer, schemaVersion, fileName, customProtector ?? CreateProtector(fileName),
                editorJson: false, verifyAfterSave: _verifyAfterSave,
                allowWorkerDeserialization: _allowWorkerDeserialization, encryptWrites: customProtector != null || _encryptLocalSaves,
                cloudSerializer: serializer == primary ? null : primary);
        }

        string ResolveSaveDirectory(string saveDirectoryRoot = null)
        {
            if (!SaveStore.IsPathSegment(_saveFolderName))
                throw new InvalidOperationException("Save Folder Name must be a single folder name.");

            var root = saveDirectoryRoot ?? Application.persistentDataPath;
            if (string.IsNullOrEmpty(root))
                throw new InvalidOperationException("This platform does not provide a persistent data path.");

            return Path.Combine(root, _saveFolderName);
        }

        ISaveProtector CreateProtector(string fileName)
        {
#if (UNITY_IOS || UNITY_ANDROID) && !UNITY_EDITOR
            using var hash = System.Security.Cryptography.SHA256.Create();
            var slot = System.Text.Encoding.UTF8.GetBytes(_saveFolderName + "/" + fileName);
            var id = BitConverter.ToString(hash.ComputeHash(slot)).Replace("-", "");
            return new DeviceSaveProtector("com.ishix.saven.v2." + id);
#else
            if (!_encryptLocalSaves)
                return null;

            throw new PlatformNotSupportedException("Device save encryption requires an iOS or Android Player.");
#endif
        }

        public static SavenSettings LoadFromResources() => Resources.Load<SavenSettings>(ResourcePath);
    }
}
