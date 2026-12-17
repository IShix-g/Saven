namespace Saven
{
    /// <summary>Optional initialization for models managed by Saven.</summary>
    public interface ISavenInitialize
    {
        /// <summary>Called before a registered model becomes the current model in <see cref="SavenService"/>.</summary>
        /// <remarks>Reading a cloud save for comparison or loading directly through <see cref="SaveStore"/>
        /// does not invoke this method.</remarks>
        void OnSavenInitialize();
    }
}
