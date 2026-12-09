namespace Saven
{
    /// <summary>Optional initialization for models managed by Saven.</summary>
    public interface ISavenInitialize
    {
        /// <summary>Called after loading or creating a model, before Saven exposes it.</summary>
        void OnSavenInitialize();
    }
}
