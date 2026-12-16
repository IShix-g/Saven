#if MEMORY_PACK_ENABLED
using System;

namespace Saven
{
    /// <summary>Serializes models in binary with MemoryPack.</summary>
    /// <remarks>Available when the <c>com.cysharp.memorypack</c> package is installed. Models must be serializable by MemoryPack.</remarks>
    [Serializable]
    public sealed class MemoryPackSavenSerializer : ISavenSerializer
    {
        /// <summary>Returns <c>"memorypack"</c>.</summary>
        public string FormatId => "memorypack";

        /// <summary>Always true. This type is compiled only when MemoryPack is installed.</summary>
        public static bool IsAvailable => true;

        /// <summary>Serializes the value with <c>MemoryPack.MemoryPackSerializer</c>.</summary>
        public byte[] Serialize<T>(T value) => MemoryPack.MemoryPackSerializer.Serialize(value);

        /// <summary>Deserializes the value with <c>MemoryPack.MemoryPackSerializer</c>.</summary>
        public T Deserialize<T>(byte[] data) => MemoryPack.MemoryPackSerializer.Deserialize<T>(data);
    }
}
#endif