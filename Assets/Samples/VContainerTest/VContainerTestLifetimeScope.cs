#if VCONTAINER_ENABLED
using UnityEngine;
using VContainer;
using VContainer.Unity;
using Saven.Integrations.VContainer;

namespace Saven.Samples.VContainerTest
{
    [DefaultExecutionOrder(-5000)]
    [RequireComponent(typeof(VContainerTestController))]
    public sealed class VContainerTestLifetimeScope : LifetimeScope
    {
        protected override void Configure(IContainerBuilder builder)
        {
            var fileName = VContainerTestFileDiagnostics.Register(builder);

            var configuration = new SavenConfiguration();
            configuration.Register(fileName, () => new VContainerTestData());
            SavenManager.Initialize(configuration);
            var saves = SavenManager.GetInitializedService();
            builder.RegisterSaveState<VContainerTestData>(saves);
            builder.RegisterComponent(GetComponent<VContainerTestController>());
        }
    }
}
#endif
