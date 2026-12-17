using System.Threading.Tasks;

namespace Saven
{
    /// <summary>Reads a legacy model on the calling thread. Return null when the source does not exist.</summary>
    public interface ISavenImporter<T> where T : class
    {
        /// <summary>Returns the converted model, or null when the legacy save does not exist.</summary>
        /// <remarks>Throw on read or conversion failures. Do not modify or delete the source. Saven persists the returned model.</remarks>
        T TryImport();
    }

    /// <summary>Reads legacy data and converts it into the current save model.</summary>
    public interface ISavenAsyncImporter<T> where T : class
    {
        /// <summary>
        /// Returns the converted model, or null only when the legacy save does not exist.
        /// Propagate read or conversion failures. The save then awaits load recovery.
        /// Use <see cref="SavenService.RecoverLoadAsync{T}"/> with <see cref="SavenLoadRecoveryAction.Retry"/> to retry.
        /// </summary>
        /// <remarks>
        /// Do not modify or delete the source. Saven saves the returned model if the destination is still empty.
        /// Do not wait for the destination Saven service to initialize from inside the importer.
        /// </remarks>
        Task<T> TryImportAsync();
    }
}
