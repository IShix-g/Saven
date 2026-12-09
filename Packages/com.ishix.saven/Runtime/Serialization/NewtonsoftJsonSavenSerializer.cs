#if NEWTONSOFT_JSON_ENABLED
using System;
using System.Text;
using Newtonsoft.Json;
using UnityEngine;

namespace Saven
{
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

        public bool PreferWorkerThreadForDeserialization => true;

        public bool Minify => _minify;

        public bool EditorJsonSaves => _editorTextSaves;

        public string FormatId => "newtonsoft-json";

        public byte[] Serialize<T>(T value) => Serialize(value, Minify ? Formatting.None : Formatting.Indented);

        public byte[] SerializeIndented<T>(T value) => Serialize(value, Formatting.Indented);

        static byte[] Serialize<T>(T value, Formatting formatting)
            => Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(value, typeof(T), formatting, s_settings));

        public T Deserialize<T>(byte[] data)
            => JsonConvert.DeserializeObject<T>(Encoding.UTF8.GetString(data), s_settings);
    }
}
#endif
