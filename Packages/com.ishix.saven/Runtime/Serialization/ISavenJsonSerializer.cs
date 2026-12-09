namespace Saven
{
    /// <summary>A serializer that can write human-readable JSON for Editor saves.</summary>
    public interface ISavenJsonSerializer : ISavenSerializer
    {
        /// <summary>Whether regular serialization uses compact JSON.</summary>
        bool Minify { get; }

        /// <summary>Whether this serializer writes text files when selected as the Editor override.</summary>
        bool EditorJsonSaves { get; }

        /// <summary>Serializes the value as indented UTF-8 JSON.</summary>
        byte[] SerializeIndented<T>(T value);
    }
}
