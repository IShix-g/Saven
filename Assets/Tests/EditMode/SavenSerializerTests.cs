using System;
#if NEWTONSOFT_JSON_ENABLED
using System.Collections.Generic;
#endif
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Saven.Tests
{
    public sealed class SavenSerializerTests
    {
        [Test]
        public void SettingsUseJsonByDefault()
        {
            var settings = ScriptableObject.CreateInstance<SavenSettings>();
            try
            {
                Assert.That(settings.ResolveSerializer(), Is.TypeOf<JsonSavenSerializer>());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

        [Test]
        public void EditorOverrideUsesJsonAndRoundTripsFields()
        {
            var settings = ScriptableObject.CreateInstance<SavenSettings>();
            try
            {
                var baseline = settings.ResolveSerializer();
                using (var serialized = new SerializedObject(settings))
                {
                    serialized.FindProperty("_editorSerializerOverride").managedReferenceValue = new JsonSavenSerializer();
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                }

                var serializer = settings.ResolveSerializer();
                Assert.That(serializer, Is.Not.SameAs(baseline));
                Assert.That(serializer.FormatId, Is.EqualTo("json"));
                var data = serializer.Serialize(new SampleData { value = 42 });
                Assert.That(serializer.Deserialize<SampleData>(data).value, Is.EqualTo(42));

                using (var serialized = new SerializedObject(settings))
                {
                    serialized.FindProperty("_editorSerializerOverride").managedReferenceValue = null;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                }

                Assert.That(settings.ResolveSerializer(), Is.SameAs(baseline));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

        [Test]
        public void JsonSaveRoundTripsThroughPersistentFile()
        {
            var directory = Path.Combine(Path.GetTempPath(), "saven-json-tests-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new SaveStore(directory, new JsonSavenSerializer());
                store.Save(new SampleData { value = 42 });

                var reopened = new SaveStore(directory, new JsonSavenSerializer());
                Assert.That(reopened.TryLoad<SampleData>(out var data, out var recovered), Is.True);
                Assert.That(recovered, Is.False);
                Assert.That(data.value, Is.EqualTo(42));
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
            }
        }

        [TestCase(typeof(JsonSavenSerializer))]
#if NEWTONSOFT_JSON_ENABLED
        [TestCase(typeof(NewtonsoftJsonSavenSerializer))]
#endif
        public void MinifyControlsJsonFormatting(Type serializerType)
        {
            var settings = ScriptableObject.CreateInstance<SavenSettings>();
            try
            {
                using var serialized = new SerializedObject(settings);
                var property = serialized.FindProperty("_serializer");
                property.managedReferenceValue = Activator.CreateInstance(serializerType);
                serialized.ApplyModifiedPropertiesWithoutUndo();

                foreach (var minify in new[] { true, false })
                {
                    serialized.Update();
                    serialized.FindProperty("_serializer").FindPropertyRelative("_minify").boolValue = minify;
                    serialized.ApplyModifiedPropertiesWithoutUndo();

                    var serializer = settings.ResolveSerializer();
                    var data = serializer.Serialize(new SampleData { value = 42 });
                    var json = Encoding.UTF8.GetString(data);
                    Assert.That(json.Contains('\n'), Is.EqualTo(!minify));
                    Assert.That(serializer.Deserialize<SampleData>(data).value, Is.EqualTo(42));
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

#if MESSAGE_PACK_ENABLED
        [Test]
        public void MessagePackUsesIntegerArrayWireFormat()
        {
            var serializer = new MessagePackSavenSerializer();
            var bytes = serializer.Serialize(new[] { 42, 7 });
            Assert.That(serializer.FormatId, Is.EqualTo("messagepack"));
            Assert.That(bytes, Is.EqualTo(new byte[] { 0x92, 42, 7 }));
            Assert.That(serializer.Deserialize<int[]>(bytes), Is.EqualTo(new[] { 42, 7 }));
        }
#endif

#if MEMORY_PACK_ENABLED
        [Test]
        public void MemoryPackRoundTrips()
        {
            var serializer = new MemoryPackSavenSerializer();
            Assert.That(serializer.Deserialize<int>(serializer.Serialize(42)), Is.EqualTo(42));
        }
#endif

#if NEWTONSOFT_JSON_ENABLED
        [Test]
        public void NewtonsoftJsonRoundTripsPropertiesAndDictionaries()
        {
            var serializer = new NewtonsoftJsonSavenSerializer();
            var original = new NewtonsoftSampleData
            {
                Level = 42,
                Items = new Dictionary<string, int> { ["Potion"] = 3 }
            };
            var restored = serializer.Deserialize<NewtonsoftSampleData>(serializer.Serialize(original));

            Assert.That(serializer.FormatId, Is.EqualTo("newtonsoft-json"));
            Assert.That(restored.Level, Is.EqualTo(42));
            Assert.That(restored.Items["Potion"], Is.EqualTo(3));
        }

        sealed class NewtonsoftSampleData
        {
            public int Level { get; set; }
            public Dictionary<string, int> Items { get; set; }
        }
#endif

        [Serializable]
        sealed class SampleData
        {
            public int value;
        }
    }
}
