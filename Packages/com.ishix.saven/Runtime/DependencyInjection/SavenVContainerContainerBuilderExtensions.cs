#if VCONTAINER_ENABLED
using System;
using global::VContainer;

namespace Saven.Integrations.VContainer
{
    /// <summary>Registers existing save states from an initialized service.</summary>
    public static class SavenVContainerContainerBuilderExtensions
    {
        /// <summary>Registers the existing state of the specified save model.</summary>
        public static RegistrationBuilder RegisterSaveState<T>(this IContainerBuilder builder, SavenService service)
            where T : class
        {
            if (service == null)
                throw new ArgumentNullException(nameof(service));

            return builder.RegisterInstance(service.GetState<T>());
        }

        /// <summary>Registers a handle to a child model of the registered parent state.</summary>
        /// <remarks>Multiple registrations with the same child type cannot be distinguished by the injection type alone.</remarks>
        /// <param name="selector">Selects a child reference from the current parent model on every read.</param>
        /// <exception cref="ArgumentNullException"><paramref name="service"/> or <paramref name="selector"/> is null.</exception>
        public static RegistrationBuilder RegisterSaveStatePart<TParent, TPart>(
            this IContainerBuilder builder, SavenService service, Func<TParent, TPart> selector)
            where TParent : class
            where TPart : class
        {
            if (service == null)
                throw new ArgumentNullException(nameof(service));

            return builder.RegisterInstance(service.GetStatePart(selector));
        }

        /// <summary>Registers all states from the service by their closed SaveState types.</summary>
        public static void RegisterAllSaveStates(this IContainerBuilder builder, SavenService service)
        {
            if (service == null)
                throw new ArgumentNullException(nameof(service));

            foreach (var state in service.GetStates())
                builder.RegisterInstance(state, state.GetType());
        }
    }
}
#endif
