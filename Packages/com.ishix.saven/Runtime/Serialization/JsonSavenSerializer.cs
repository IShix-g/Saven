using System;
using System.Text;
using UnityEngine;

namespace Saven
{
    /// <summary>Serializes models as UTF-8 JSON with Unity's <see cref="JsonUtility"/>. This is the default serializer.</summary>
    /// <remarks>Fields are serialized by the same rules as <see cref="JsonUtility"/>.</remarks>
    [Serializable]
    public sealed class JsonSavenSerializer : ISavenJsonSerializer, ISavenWorkerDeserialization
    {
        [SerializeField]
        bool _minify = false;

        [SerializeField]
        [Tooltip("Applies when this serializer is selected as the Editor Serializer Override.")]
        bool _editorTextSaves = true;

        /// <summary>Always true, so supported saves can load on a worker thread.</summary>
        public bool PreferWorkerThreadForDeserialization => true;

        public bool Minify => _minify;

        public bool EditorJsonSaves => _editorTextSaves;

        /// <summary>Returns <c>"json"</c>.</summary>
        public string FormatId => "json";

        /// <summary>Serializes the value with <see cref="JsonUtility"/>, indented unless <see cref="Minify"/> is true.</summary>
        public byte[] Serialize<T>(T value)
            => Encoding.UTF8.GetBytes(JsonUtility.ToJson(value, prettyPrint: !Minify));

        public byte[] SerializeIndented<T>(T value)
            => Encoding.UTF8.GetBytes(JsonUtility.ToJson(value, prettyPrint: true));

        /// <summary>Deserializes UTF-8 JSON with <see cref="JsonUtility"/>.</summary>
        public T Deserialize<T>(byte[] data)
            => JsonUtility.FromJson<T>(Encoding.UTF8.GetString(data));
    }
}
