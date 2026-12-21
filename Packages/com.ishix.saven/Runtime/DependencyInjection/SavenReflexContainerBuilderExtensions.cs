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

        /// <summary>Registers a handle to a child model of the registered parent state.</summary>
        /// <remarks>Multiple registrations with the same child type cannot be distinguished by the injection type alone.</remarks>
        /// <param name="selector">Selects a child reference from the current parent model on every read.</param>
        /// <exception cref="ArgumentNullException"><paramref name="service"/> or <paramref name="selector"/> is null.</exception>
        public static ContainerBuilder RegisterSaveStatePart<TParent, TPart>(
            this ContainerBuilder builder, SavenService service, Func<TParent, TPart> selector)
            where TParent : class
            where TPart : class
        {
            if (service == null)
                throw new ArgumentNullException(nameof(service));

            return builder.RegisterValue(service.GetStatePart(selector));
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
