#if REFLEX_ENABLED
using System;
using System.IO;
using System.Threading.Tasks;
using NUnit.Framework;
using Saven.Integrations.Reflex;
using Reflex.Core;

namespace Saven.Tests
{
    public sealed class SavenReflexContainerBuilderExtensionsTests
    {
        string _directory;

        [SetUp]
        public void SetUp() => _directory = Path.Combine(Path.GetTempPath(), $"saven-di-{Guid.NewGuid():N}");

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, recursive: true);
        }

        [Test]
        public async Task RegistersSelectedStateAsExistingInstance()
        {
            var service = await SavenInitializer.InitializeAsync(CreateConfiguration());

            var builder = new ContainerBuilder();
            builder.RegisterSaveState<PlayerData>(service);
            using var container = builder.Build();

            var state = container.Resolve<SaveState<PlayerData>>();
            Assert.That(state, Is.SameAs(service.GetState<PlayerData>()));
            Assert.That(state.Model, Is.SameAs(service.Get<PlayerData>()));
            Assert.That(container.TryGetResolver<PlayerData>(out _), Is.False);
            Assert.That(container.TryGetResolver<SaveState<SettingsData>>(out _), Is.False);
        }

        [Test]
        public void RegistersAllStatesByTheirClosedTypesAcrossContainers()
        {
            var service = SavenInitializer.Initialize(CreateConfiguration());

            var firstBuilder = new ContainerBuilder();
            firstBuilder.RegisterAllSaveStates(service);
            var secondBuilder = new ContainerBuilder();
            secondBuilder.RegisterAllSaveStates(service);
            using var first = firstBuilder.Build();
            using var second = secondBuilder.Build();

            Assert.That(first.Resolve<SaveState<PlayerData>>(), Is.SameAs(service.GetState<PlayerData>()));
            Assert.That(first.Resolve<SaveState<SettingsData>>(), Is.SameAs(service.GetState<SettingsData>()));
            Assert.That(second.Resolve<SaveState<PlayerData>>(), Is.SameAs(first.Resolve<SaveState<PlayerData>>()));
            Assert.That(second.TryGetResolver<PlayerData>(out _), Is.False);
        }

        [Test]
        public void RejectsRegistrationBeforeInitialization()
        {
            var builder = new ContainerBuilder();
            var service = new SavenService();

            Assert.Throws<InvalidOperationException>(() => builder.RegisterSaveState<PlayerData>(service));
            Assert.Throws<InvalidOperationException>(() => builder.RegisterAllSaveStates(service));
        }

        [Test]
        public void RegistersIndependentStatesWhenServicesUseSeparateDirectories()
        {
            var configuration = CreateConfiguration();
            var firstService = SavenInitializer.Initialize(configuration);
            firstService.Get<PlayerData>().Level = 42;
            firstService.SaveAsync<PlayerData>().GetAwaiter().GetResult();
            var verification = firstService.GetState<PlayerData>().LatestVerification;
            if (verification != null)
                Assert.That(verification.GetAwaiter().GetResult(), Is.True);
            var secondService = SavenInitializer.Initialize(CreateConfiguration("second"));

            var firstBuilder = new ContainerBuilder();
            firstBuilder.RegisterSaveState<PlayerData>(firstService);
            var secondBuilder = new ContainerBuilder();
            secondBuilder.RegisterSaveState<PlayerData>(secondService);
            using var first = firstBuilder.Build();
            using var second = secondBuilder.Build();

            var firstState = first.Resolve<SaveState<PlayerData>>();
            var secondState = second.Resolve<SaveState<PlayerData>>();
            Assert.That(firstState.Model.Level, Is.EqualTo(42));
            Assert.That(secondState, Is.SameAs(secondService.GetState<PlayerData>()));
            Assert.That(secondState.Model.Level, Is.Zero);
        }

        SavenConfiguration CreateConfiguration(string folder = "first")
        {
            var configuration = new SavenConfiguration(saveDirectoryRoot: Path.Combine(_directory, folder));
            configuration.Register("player.dat", () => new PlayerData());
            configuration.Register("settings.dat", () => new SettingsData());
            return configuration;
        }

        [Serializable]
        sealed class PlayerData
        {
            public int Level;
        }

        [Serializable]
        sealed class SettingsData { }
    }
}
#endif
