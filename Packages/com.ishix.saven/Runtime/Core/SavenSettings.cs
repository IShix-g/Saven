using System;
using System.IO;
using UnityEngine;

namespace Saven
{
    /// <summary>How often Saven saves during play.</summary>
    /// <remarks><see cref="SavenManager"/> saves all registered models each time this much unscaled time passes.
    /// <see cref="SaveSession{T}"/> saves once this much time passes in <see cref="SaveSession{T}.TickAutoSave"/> after a change.</remarks>
    public enum SavenAutoSaveInterval
    {
        /// <summary>No interval saves.</summary>
        Off = 0,
        /// <summary>30 seconds.</summary>
        [InspectorName("30 sec")] ThirtySeconds = 30,
        /// <summary>1 minute.</summary>
        [InspectorName("1 min")] OneMinute = 60,
        /// <summary>2 minutes.</summary>
        [InspectorName("2 min")] TwoMinutes = 120
    }

    /// <summary>Who shows recovery options when a save cannot be written.</summary>
    public enum SavenRecoveryDialogMode
    {
        /// <summary>Saven shows its recovery dialog with the Dialog Presenter from Saven Settings.</summary>
        [InspectorName("Saven Default")] SavenDefault = 0,
        /// <summary>The game shows its own recovery UI with members such as <see cref="SavenManager.RetryPendingStorageSavesAsync"/>
        /// and <see cref="SavenManager.TryContinueWithoutSaving"/>. Required by <see cref="SavenManager.InitializeAsyncWithRecovery"/>.</summary>
        [InspectorName("Game Managed")] GameManaged = 1
    }

    /// <summary>Project settings for Saven, stored in an asset loaded from Resources.</summary>
    /// <remarks>In the Unity Editor, create it from Window &gt; Saven &gt; Settings.</remarks>
    public sealed class SavenSettings : ScriptableObject
    {
        /// <summary>The Resources path of the settings asset.</summary>
        public const string ResourcePath = "SavenSettings";

        [SerializeField]
        [Tooltip("Folder name for local saves under Application.persistentDataPath.")]
        string _saveFolderName = "Saven";

        [SerializeField]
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
        [Tooltip("Save registered data when the application quits, including when Play Mode stops in the Editor.")]
        bool _saveOnQuit = true;

        [SerializeField]
        [Tooltip("Verify the latest save in the background before pruning older backup candidates.")]
        bool _verifyAfterSave = true;

        [SerializeField]
        [Tooltip("Allow asynchronous initialization to load supported saves on a worker thread.")]
        bool _allowWorkerDeserialization = true;

        [SerializeField]
        [Tooltip("Set Time.timeScale to zero while Saven waits for recovery after a write failure.")]
        bool _pauseTimeOnSaveFailure = true;

        [SerializeField, Min(0)]
        [Tooltip("Warn once on startup when free space is below this value or the estimated space for rewriting existing saves. Set to zero to disable.")]
        int _startupStorageWarningMegabytes = 50;

        [SerializeReference]
        ISavenSerializer _serializer = new JsonSavenSerializer();

        [SerializeReference]
        ISavenDialogPresenter _dialogPresenter;

        [SerializeField]
        [Tooltip("Choose who displays and handles recovery options when a save cannot be written.")]
        SavenRecoveryDialogMode _recoveryDialogMode = SavenRecoveryDialogMode.SavenDefault;

        [SerializeField]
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

        /// <summary>The folder for local saves under <see cref="Application.persistentDataPath"/>,
        /// or under <see cref="SavenConfiguration.SaveDirectoryRoot"/> when one is set.</summary>
        public string SaveFolderName => _saveFolderName;

        /// <summary>Whether new saves are encrypted with AES-256-GCM in iOS and Android Players.</summary>
        /// <remarks>Keys are stored in the iOS Keychain or Android Keystore. On other platforms, creating a save store with this
        /// enabled throws <see cref="PlatformNotSupportedException"/>, unless an Editor text JSON override applies.</remarks>
        public bool EncryptLocalSaves => _encryptLocalSaves;

        /// <summary>How often <see cref="SavenManager"/> saves all registered models during play. Independent of <see cref="SaveOnPause"/>.</summary>
        public SavenAutoSaveInterval AutoSaveInterval => _autoSaveInterval;

        /// <summary>Whether <see cref="SavenManager"/> saves registered models when the application moves to the background.</summary>
        /// <remarks><see cref="SavenManager.SaveOnPause"/> can override this at runtime.</remarks>
        public bool SaveOnPause => _saveOnPause;

        /// <summary>Whether <see cref="SavenManager"/> saves registered models when the application quits.</summary>
        /// <remarks>On by default. <see cref="SavenManager.SaveOnQuit"/> can override this at runtime.</remarks>
        public bool SaveOnQuit => _saveOnQuit;

        /// <summary>Whether asynchronous initialization may deserialize supported saves on a worker thread.</summary>
        /// <remarks>Applies to serializers that opt in through <see cref="ISavenWorkerDeserialization"/>. Saves read through a
        /// save protector, which iOS and Android Players always use, and saves with registered migrations load on the game thread.</remarks>
        public bool AllowWorkerDeserialization => _allowWorkerDeserialization;

        /// <summary>Whether Saven pauses Unity game time after a storage write failure.</summary>
        public bool PauseTimeOnSaveFailure => _pauseTimeOnSaveFailure;

        /// <summary>The configured presenter, or null when no presenter is selected.</summary>
        public ISavenDialogPresenter DialogPresenter => _dialogPresenter;

        /// <summary>Who shows recovery options when a save cannot be written.</summary>
        public SavenRecoveryDialogMode RecoveryDialogMode => _recoveryDialogMode;

        internal bool UsesGameManagedRecovery => _recoveryDialogMode == SavenRecoveryDialogMode.GameManaged;

        /// <summary>Whether to warn once at startup when free space is low.</summary>
        /// <remarks>Has no effect when <see cref="StartupStorageWarningMegabytes"/> is zero.</remarks>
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

        /// <summary>Returns the serializer for new save stores.</summary>
        /// <remarks>In the Unity Editor, returns the Editor Serializer Override when one is set.
        /// Falls back to <see cref="JsonSavenSerializer"/> when no serializer is selected.</remarks>
        public ISavenSerializer ResolveSerializer()
        {
#if UNITY_EDITOR
            if (_editorSerializerOverride != null)
                return _editorSerializerOverride;
#endif
            return _serializer ?? new JsonSavenSerializer();
        }

        /// <summary>Creates a store for <c>save.dat</c> in the save folder, using these settings.</summary>
        /// <param name="schemaVersion">The current schema version, 1 or greater.</param>
        public SaveStore CreateSaveStore(int schemaVersion = 1) => CreateSaveStore("save.dat", schemaVersion);

        /// <summary>Creates a store for a file in the save folder, using the serializer, encryption, and save options from these settings.</summary>
        /// <param name="fileName">A plain file name without directory separators.</param>
        /// <param name="schemaVersion">The current schema version, 1 or greater.</param>
        /// <remarks>The store is not registered. When an Editor Serializer Override is set, the Editor uses a separate file
        /// whose name includes <c>.editor</c>.</remarks>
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

        /// <summary>Loads the settings asset from Resources, or returns null if it does not exist.</summary>
        public static SavenSettings LoadFromResources() => Resources.Load<SavenSettings>(ResourcePath);
    }
}
