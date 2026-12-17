using System;
using System.Collections.Generic;
using System.IO;

namespace Saven
{
    /// <summary>Collects save registrations to apply during initialization.</summary>
    public sealed class SavenConfiguration
    {
        readonly Dictionary<Type, Registration> _registrationsByType = new();
        readonly List<Registration> _registrations = new();
        bool _applied;
        Func<string, ISaveProtector> _createSaveProtector;

        internal bool RequiresAsyncInitialization { get; private set; }

        /// <summary>Optional root directory under which Saven Settings' save folder is created.</summary>
        public string SaveDirectoryRoot { get; }

        /// <summary>Creates a configuration that saves under <c>Application.persistentDataPath</c>.</summary>
        public SavenConfiguration() { }

        /// <summary>Uses a separate save root with the folder name and serializer from Saven Settings.</summary>
        public SavenConfiguration(string saveDirectoryRoot)
        {
            if (string.IsNullOrWhiteSpace(saveDirectoryRoot))
                throw new ArgumentException("A save directory root is required.", nameof(saveDirectoryRoot));

            SaveDirectoryRoot = Path.GetFullPath(saveDirectoryRoot);
        }

        /// <summary>Sets the local save protector factory for the saves registered with this configuration.</summary>
        /// <remarks>Set before initialization. The factory runs on the game thread with each registered file name.
        /// Turn off Encrypt Local Saves in Saven Settings. An Editor text JSON override takes priority.</remarks>
        public void SetSaveProtectorFactory(Func<string, ISaveProtector> createSaveProtector)
        {
            if (createSaveProtector == null)
                throw new ArgumentNullException(nameof(createSaveProtector));
            if (_applied)
                throw new InvalidOperationException("Set the save protector factory before initializing Saven.");

            _createSaveProtector = createSaveProtector;
        }

        internal Func<string, int, SaveStore> CreateSettingsStoreFactory(Func<SavenSettings> getSettings)
        {
            var createProtector = _createSaveProtector;
            if (createProtector != null && getSettings().EncryptLocalSaves)
                throw new InvalidOperationException("Turn off Encrypt Local Saves in Saven Settings before configuring a custom save protector.");

            return (fileName, schemaVersion) =>
                getSettings().CreateSaveStore(fileName, schemaVersion, SaveDirectoryRoot, createProtector);
        }

        internal void ValidateExplicitStoreFactory()
        {
            if (_createSaveProtector != null)
                throw new InvalidOperationException("Use Saven Settings to create stores when configuring a custom save protector factory.");
        }

        /// <summary>Registers a save for <typeparamref name="T"/> that starts from <c>new T()</c> when no save exists.</summary>
        /// <param name="fileName">A plain file name without directory separators.</param>
        /// <param name="schemaVersion">The current schema version, 1 or greater.</param>
        /// <returns>The registration, for setting an importer.</returns>
        public SaveRegistration<T> Register<T>(string fileName, int schemaVersion = 1) where T : class, new()
            => Register(fileName, () => new T(), schemaVersion);

        /// <summary>Registers a save for <typeparamref name="T"/> with a factory for the default model.</summary>
        /// <param name="fileName">A plain file name without directory separators.</param>
        /// <param name="createDefault">Creates the model when there is no save, after a reset, and while the save awaits load recovery. Must not return null.</param>
        /// <param name="schemaVersion">The current schema version, 1 or greater.</param>
        /// <returns>The registration, for setting an importer.</returns>
        public SaveRegistration<T> Register<T>(string fileName, Func<T> createDefault, int schemaVersion = 1) where T : class
        {
            if (createDefault == null)
                throw new ArgumentNullException(nameof(createDefault));

            if (schemaVersion < 1)
                throw new ArgumentOutOfRangeException(nameof(schemaVersion));

            var saveRegistration = new SaveRegistration<T>(this);
            var registration = new Registration(fileName, schemaVersion,
                (service, store) => service.Register(store, createDefault, saveRegistration.AsyncImporter, saveRegistration.Importer));
            if (!_registrationsByType.TryAdd(typeof(T), registration))
                throw new InvalidOperationException($"A save for {typeof(T)} is already registered.");

            _registrations.Add(registration);
            return saveRegistration;
        }

        /// <summary>
        /// Adds a conversion to the save already registered for <typeparamref name="T"/>.
        /// By default, the conversion starts at the version immediately before the registered schema.
        /// Register a direct conversion to the current model for each supported older version.
        /// For example, version 3 needs separate conversions from versions 1 and 2 to support both.
        /// </summary>
        public void RegisterMigration<TOld, T>(Func<TOld, T> migrate, int? fromSchemaVersion = null)
            where TOld : class where T : class
        {
            if (migrate == null)
                throw new ArgumentNullException(nameof(migrate));
            if (!_registrationsByType.TryGetValue(typeof(T), out var registration))
                throw new InvalidOperationException($"Register a save for {typeof(T)} before adding a migration.");

            var fromVersion = fromSchemaVersion ?? registration.SchemaVersion - 1;
            ValidateMigrationVersion(registration.SchemaVersion, fromVersion);

            if (!registration.Migrations.TryAdd(fromVersion, store => store.RegisterMigration(fromVersion, migrate)))
                throw new InvalidOperationException($"A migration from schema {fromVersion} is already registered for {typeof(T)}.");
        }

        /// <summary>Registers a save and a direct conversion from one older schema to the current model.</summary>
        public void RegisterWithMigration<TOld, T>(string fileName, int schemaVersion, int fromSchemaVersion,
            Func<TOld, T> migrate) where TOld : class where T : class, new()
            => RegisterWithMigration(fileName, schemaVersion, fromSchemaVersion, migrate, () => new T());

        /// <summary>Registers a save with a direct conversion from one older schema and a factory for new saves.</summary>
        public void RegisterWithMigration<TOld, T>(string fileName, int schemaVersion, int fromSchemaVersion,
            Func<TOld, T> migrate, Func<T> createDefault) where TOld : class where T : class
        {
            if (migrate == null)
                throw new ArgumentNullException(nameof(migrate));
            if (createDefault == null)
                throw new ArgumentNullException(nameof(createDefault));
            if (schemaVersion < 1)
                throw new ArgumentOutOfRangeException(nameof(schemaVersion));
            ValidateMigrationVersion(schemaVersion, fromSchemaVersion);

            Register(fileName, createDefault, schemaVersion);
            RegisterMigration(migrate, fromSchemaVersion);
        }

        static void ValidateMigrationVersion(int schemaVersion, int fromSchemaVersion)
        {
            if (fromSchemaVersion < 1 || fromSchemaVersion >= schemaVersion)
                throw new ArgumentOutOfRangeException(nameof(fromSchemaVersion));
        }

        internal void Apply(SavenService service, Func<string, int, SaveStore> createStore)
        {
            foreach (var registration in _registrations)
            {
                var store = createStore(registration.FileName, registration.SchemaVersion);
                foreach (var migrate in registration.Migrations.Values)
                    migrate(store);
                registration.Register(service, store);
            }

            _applied = true;
        }

        /// <summary>Configures an individual save before Saven is initialized.</summary>
        public sealed class SaveRegistration<T> where T : class
        {
            readonly SavenConfiguration _configuration;

            internal ISavenAsyncImporter<T> AsyncImporter { get; private set; }

            internal ISavenImporter<T> Importer { get; private set; }

            internal SaveRegistration(SavenConfiguration configuration) => _configuration = configuration;

            /// <summary>Sets the asynchronous source to import when there is no Saven save. Requires InitializeAsync().</summary>
            public SaveRegistration<T> WithImporter(ISavenAsyncImporter<T> importer)
            {
                ValidateImporter(importer);
                AsyncImporter = importer;
                _configuration.RequiresAsyncInitialization = true;
                return this;
            }

            /// <summary>Sets a synchronous importer for both initialization paths.</summary>
            public SaveRegistration<T> WithImporter(ISavenImporter<T> importer)
            {
                ValidateImporter(importer);
                Importer = importer;
                return this;
            }

            void ValidateImporter(object importer)
            {
                if (importer == null)
                    throw new ArgumentNullException(nameof(importer));
                if (_configuration._applied)
                    throw new InvalidOperationException("Set the importer before initializing Saven.");
                if (AsyncImporter != null || Importer != null)
                    throw new InvalidOperationException("An importer is already registered for this save.");
            }
        }

        sealed class Registration
        {
            public string FileName { get; }
            public int SchemaVersion { get; }
            public Action<SavenService, SaveStore> Register { get; }
            public Dictionary<int, Action<SaveStore>> Migrations { get; } = new();

            public Registration(string fileName, int schemaVersion, Action<SavenService, SaveStore> register)
            {
                FileName = fileName;
                SchemaVersion = schemaVersion;
                Register = register;
            }
        }
    }
}
