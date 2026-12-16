namespace Saven
{
    /// <summary>Converts save models to and from bytes.</summary>
    public interface ISavenSerializer
    {
        /// <summary>Identifier recorded in each save to detect a serializer change.</summary>
        /// <remarks>Must be 1–255 UTF-8 bytes. Loading a save written with a different identifier fails with <see cref="System.NotSupportedException"/>.</remarks>
        string FormatId { get; }

        /// <summary>Serializes the value to bytes.</summary>
        byte[] Serialize<T>(T value);

        /// <summary>Deserializes a value from bytes produced by <see cref="Serialize{T}"/>.</summary>
        T Deserialize<T>(byte[] data);
    }

    /// <summary>Opt in when deserialization and any callbacks it invokes can run on a worker thread.</summary>
    public interface ISavenWorkerDeserialization
    {
        /// <summary>Whether <see cref="ISavenSerializer.Deserialize{T}"/> may run on a worker thread during asynchronous initialization.</summary>
        /// <remarks>Saves read through a save protector and saves with registered migrations still load on the game thread.</remarks>
        bool PreferWorkerThreadForDeserialization { get; }
    }
}
