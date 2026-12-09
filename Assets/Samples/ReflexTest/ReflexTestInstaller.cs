#if REFLEX_ENABLED
using Reflex.Core;
using UnityEngine;
using Saven.Integrations.Reflex;

namespace Saven.Samples.ReflexTest
{
    [RequireComponent(typeof(ContainerScope))]
    public sealed class ReflexTestInstaller : MonoBehaviour, IInstaller
    {
        public void InstallBindings(ContainerBuilder builder)
        {
            var fileName = ReflexTestFileDiagnostics.Register(builder);

            var configuration = new SavenConfiguration();
            configuration.Register(fileName, () => new ReflexTestData());
            SavenManager.Initialize(configuration);
            var saves = SavenManager.GetInitializedService();
            builder.RegisterSaveState<ReflexTestData>(saves);
        }
    }
}
#endif
