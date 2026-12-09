using System;
using System.Text;
using UnityEngine;

namespace Saven
{
    [Serializable]
    public sealed class JsonSavenSerializer : ISavenJsonSerializer, ISavenWorkerDeserialization
    {
        [SerializeField]
        bool _minify = false;

        [SerializeField]
        [Tooltip("Applies when this serializer is selected as the Editor Serializer Override.")]
        bool _editorTextSaves = true;

        public bool PreferWorkerThreadForDeserialization => true;

        public bool Minify => _minify;

        public bool EditorJsonSaves => _editorTextSaves;

        public string FormatId => "json";

        public byte[] Serialize<T>(T value)
            => Encoding.UTF8.GetBytes(JsonUtility.ToJson(value, prettyPrint: !Minify));

        public byte[] SerializeIndented<T>(T value)
            => Encoding.UTF8.GetBytes(JsonUtility.ToJson(value, prettyPrint: true));

        public T Deserialize<T>(byte[] data)
            => JsonUtility.FromJson<T>(Encoding.UTF8.GetString(data));
    }
}
