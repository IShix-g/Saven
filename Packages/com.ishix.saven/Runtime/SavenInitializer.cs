using System;
using System.Threading.Tasks;

namespace Saven
{
    /// <summary>Creates an independent save service for editor tooling and tests.</summary>
    public sealed class SavenInitializer
    {
        readonly Func<bool, Task<SavenService>> _initialize;

        /// <summary>Creates an independent initializer that uses the project Saven Settings for its stores.</summary>
        public SavenInitializer(SavenConfiguration configuration)
            : this(configuration, (fileName, schemaVersion) =>
                CreateConfiguredStore(fileName, schemaVersion, configuration.SaveDirectoryRoot)) { }

        /// <summary>Creates an initializer with its own save service. The supplied factory determines the store and its directory.</summary>
        public SavenInitializer(SavenConfiguration configuration, Func<string, int, SaveStore> createStore)
        {
            if (configuration == null)
                throw new ArgumentNullException(nameof(configuration));
            if (createStore == null)
                throw new ArgumentNullException(nameof(createStore));

            var service = new SavenService();
            _initialize = async useAsync =>
            {
                service.ApplyConfiguration(configuration, createStore, synchronous: !useAsync);
                if (useAsync)
                    await service.InitializeAsync();
                else
                    service.Initialize();

                return service;
            };
        }

        /// <summary>Loads saves into an independent service using the project Saven Settings.</summary>
        public static SavenService Initialize(SavenConfiguration configuration)
            => new SavenInitializer(configuration).Initialize();

        /// <summary>Loads saves into an independent service using the supplied store factory.</summary>
        public static SavenService Initialize(SavenConfiguration configuration, Func<string, int, SaveStore> createStore)
            => new SavenInitializer(configuration, createStore).Initialize();

        /// <summary>Asynchronously loads saves into an independent service using the project Saven Settings.</summary>
        public static Task<SavenService> InitializeAsync(SavenConfiguration configuration)
            => new SavenInitializer(configuration).InitializeAsync();

        /// <summary>Asynchronously loads saves into an independent service using the supplied store factory.</summary>
        public static Task<SavenService> InitializeAsync(SavenConfiguration configuration, Func<string, int, SaveStore> createStore)
            => new SavenInitializer(configuration, createStore).InitializeAsync();

        /// <summary>Loads saves from the initializer's configuration.</summary>
        public SavenService Initialize() => InitializeCoreAsync(useAsync: false).GetAwaiter().GetResult();

        /// <summary>Loads saves asynchronously from the initializer's configuration. Call from the Unity main thread.</summary>
        public Task<SavenService> InitializeAsync() => InitializeCoreAsync(useAsync: true);

        Task<SavenService> InitializeCoreAsync(bool useAsync)
        {
            if (UnityEngine.Application.isPlaying)
                return Task.FromException<SavenService>(
                    new InvalidOperationException("SavenInitializer initializes saves in Edit Mode. Use SavenManager in Play Mode or a Player."));

            return _initialize(useAsync);
        }

        static SaveStore CreateConfiguredStore(string fileName, int schemaVersion, string saveDirectoryRoot)
        {
            var settings = SavenSettings.LoadFromResources();
            if (settings == null)
                throw new InvalidOperationException("Create Saven Settings or provide a save store factory.");

            return settings.CreateSaveStore(fileName, schemaVersion, saveDirectoryRoot);
        }
    }
}
