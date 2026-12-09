#if MESSAGE_PACK_ENABLED
using System;

namespace Saven
{
    [Serializable]
    public sealed class MessagePackSavenSerializer : ISavenSerializer
    {
        public string FormatId => "messagepack";

        public static bool IsAvailable => true;

        public byte[] Serialize<T>(T value) => MessagePack.MessagePackSerializer.Serialize(value);

        public T Deserialize<T>(byte[] data) => MessagePack.MessagePackSerializer.Deserialize<T>(data);
    }
}
#endif
