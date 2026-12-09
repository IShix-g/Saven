#if REFLEX_ENABLED
using System;
using global::Reflex.Core;

namespace Saven.Integrations.Reflex
{
    /// <summary>Registers existing save states from an initialized service.</summary>
    public static class SavenReflexContainerBuilderExtensions
    {
        /// <summary>Registers the existing state of the specified save model.</summary>
        public static ContainerBuilder RegisterSaveState<T>(this ContainerBuilder builder, SavenService service)
            where T : class
        {
            if (service == null)
                throw new ArgumentNullException(nameof(service));

            return builder.RegisterValue(service.GetState<T>());
        }

        /// <summary>Registers all states from the service by their closed SaveState types.</summary>
        public static ContainerBuilder RegisterAllSaveStates(this ContainerBuilder builder, SavenService service)
        {
            if (service == null)
                throw new ArgumentNullException(nameof(service));

            foreach (var state in service.GetStates())
                builder.RegisterValue(state);

            return builder;
        }
    }
}
#endif
