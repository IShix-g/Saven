#if MESSAGE_PACK_ENABLED
using System;

namespace Saven
{
    /// <summary>Serializes models in binary with MessagePack.</summary>
    /// <remarks>Available when the <c>com.github.messagepack-csharp</c> package is installed. Models must be serializable by MessagePack.</remarks>
    [Serializable]
    public sealed class MessagePackSavenSerializer : ISavenSerializer
    {
        /// <summary>Returns <c>"messagepack"</c>.</summary>
        public string FormatId => "messagepack";

        /// <summary>Always true. This type is compiled only when MessagePack is installed.</summary>
        public static bool IsAvailable => true;

        /// <summary>Serializes the value with <c>MessagePack.MessagePackSerializer</c>.</summary>
        public byte[] Serialize<T>(T value) => MessagePack.MessagePackSerializer.Serialize(value);

        /// <summary>Deserializes the value with <c>MessagePack.MessagePackSerializer</c>.</summary>
        public T Deserialize<T>(byte[] data) => MessagePack.MessagePackSerializer.Deserialize<T>(data);
    }
}
#endif
