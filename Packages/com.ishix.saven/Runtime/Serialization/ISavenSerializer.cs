namespace Saven
{
    public interface ISavenSerializer
    {
        string FormatId { get; }

        byte[] Serialize<T>(T value);

        T Deserialize<T>(byte[] data);
    }

    /// <summary>Opt in when deserialization and any callbacks it invokes can run on a worker thread.</summary>
    public interface ISavenWorkerDeserialization
    {
        bool PreferWorkerThreadForDeserialization { get; }
    }
}
