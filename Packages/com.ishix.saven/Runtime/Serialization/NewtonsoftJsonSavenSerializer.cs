#if NEWTONSOFT_JSON_ENABLED
using System;
using System.Text;
using Newtonsoft.Json;
using UnityEngine;

namespace Saven
{
    /// <summary>Serializes models as UTF-8 JSON with Newtonsoft Json.NET.</summary>
    /// <remarks>Available when the <c>com.unity.nuget.newtonsoft-json</c> package is installed. Type name handling is turned off.</remarks>
    [Serializable]
    public sealed class NewtonsoftJsonSavenSerializer : ISavenJsonSerializer, ISavenWorkerDeserialization
    {
        static readonly JsonSerializerSettings s_settings = new()
        {
            TypeNameHandling = TypeNameHandling.None
        };

        [SerializeField]
        bool _minify = true;

        [SerializeField]
        [Tooltip("Applies when this serializer is selected as the Editor Serializer Override.")]
        bool _editorTextSaves = true;

        /// <summary>Always true, so supported saves can load on a worker thread.</summary>
        public bool PreferWorkerThreadForDeserialization => true;

        public bool Minify => _minify;

        public bool EditorJsonSaves => _editorTextSaves;

        /// <summary>Returns <c>"newtonsoft-json"</c>.</summary>
        public string FormatId => "newtonsoft-json";

        /// <summary>Serializes the value as compact JSON, or as indented JSON when <see cref="Minify"/> is false.</summary>
        public byte[] Serialize<T>(T value) => Serialize(value, Minify ? Formatting.None : Formatting.Indented);

        public byte[] SerializeIndented<T>(T value) => Serialize(value, Formatting.Indented);

        static byte[] Serialize<T>(T value, Formatting formatting)
            => Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(value, typeof(T), formatting, s_settings));

        /// <summary>Deserializes UTF-8 JSON with Json.NET.</summary>
        public T Deserialize<T>(byte[] data)
            => JsonConvert.DeserializeObject<T>(Encoding.UTF8.GetString(data), s_settings);
    }
}
#endif
