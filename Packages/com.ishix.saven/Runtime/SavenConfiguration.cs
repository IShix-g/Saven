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

        internal bool RequiresAsyncInitialization { get; private set; }

        /// <summary>Optional root directory under which Saven Settings' save folder is created.</summary>
        public string SaveDirectoryRoot { get; }

        public SavenConfiguration() { }

        /// <summary>Uses a separate save root with the folder name and serializer from Saven Settings.</summary>
        public SavenConfiguration(string saveDirectoryRoot)
        {
            if (string.IsNullOrWhiteSpace(saveDirectoryRoot))
                throw new ArgumentException("A save directory root is required.", nameof(saveDirectoryRoot));

            SaveDirectoryRoot = Path.GetFullPath(saveDirectoryRoot);
        }

        public SaveRegistration<T> Register<T>(string fileName, int schemaVersion = 1) where T : class, new()
            => Register(fileName, () => new T(), schemaVersion);

        public SaveRegistration<T> Register<T>(string fileName, Func<T> createDefault, int schemaVersion = 1) where T : class
        {
            if (createDefault == null)
                throw new ArgumentNullException(nameof(createDefault));

            if (schemaVersion < 1)
                throw new ArgumentOutOfRangeException(nameof(schemaVersion));

            var saveRegistration = new SaveRegistration<T>(this);
            var registration = new Registration(fileName, schemaVersion,
                (service, store) => service.Register(store, createDefault, saveRegistration.Importer, saveRegistration.SyncImporter));
            if (!_registrationsByType.TryAdd(typeof(T), registration))
                throw new InvalidOperationException($"A save for {typeof(T)} is already registered.");

            _registrations.Add(registration);
            return saveRegistration;
        }

        /// <summary>
        /// Adds a conversion to the save already registered for <typeparamref name="T"/>.
        /// By default, the conversion starts at the version immediately before the registered schema.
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

        /// <summary>Registers a save and a conversion from an older schema to the current model.</summary>
        public void RegisterWithMigration<TOld, T>(string fileName, int schemaVersion, int fromSchemaVersion,
            Func<TOld, T> migrate) where TOld : class where T : class, new()
            => RegisterWithMigration(fileName, schemaVersion, fromSchemaVersion, migrate, () => new T());

        /// <summary>Registers a save with an older model, its conversion, and a factory for new saves.</summary>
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

            internal ISavenImporter<T> Importer { get; private set; }

            internal ISavenSyncImporter<T> SyncImporter { get; private set; }

            internal SaveRegistration(SavenConfiguration configuration) => _configuration = configuration;

            /// <summary>Sets the asynchronous source to import when there is no Saven save. Requires InitializeAsync().</summary>
            public SaveRegistration<T> WithImporter(ISavenImporter<T> importer)
            {
                ValidateImporter(importer);
                Importer = importer;
                _configuration.RequiresAsyncInitialization = true;
                return this;
            }

            /// <summary>Sets a synchronous importer for both initialization paths.</summary>
            public SaveRegistration<T> WithImporter(ISavenSyncImporter<T> importer)
            {
                ValidateImporter(importer);
                SyncImporter = importer;
                return this;
            }

            void ValidateImporter(object importer)
            {
                if (importer == null)
                    throw new ArgumentNullException(nameof(importer));
                if (_configuration._applied)
                    throw new InvalidOperationException("Set the importer before initializing Saven.");
                if (Importer != null || SyncImporter != null)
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
