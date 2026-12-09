#if MEMORY_PACK_ENABLED
using System;

namespace Saven
{
    [Serializable]
    public sealed class MemoryPackSavenSerializer : ISavenSerializer
    {
        public string FormatId => "memorypack";

        public static bool IsAvailable => true;

        public byte[] Serialize<T>(T value) => MemoryPack.MemoryPackSerializer.Serialize(value);

        public T Deserialize<T>(byte[] data) => MemoryPack.MemoryPackSerializer.Deserialize<T>(data);
    }
}
#endif