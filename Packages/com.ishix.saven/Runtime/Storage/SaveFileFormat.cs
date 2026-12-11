using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Saven
{
    sealed class SaveFileFormat
    {
        const uint _magic = 0x4E455653;
        const int _formatVersion = 3;
        const int _encryptedFormatVersion = 2;
        const int _hashLength = 32;

        readonly ISavenSerializer _serializer;
        readonly byte[] _serializerId;
        readonly int _schemaVersion;
        readonly ISaveProtector _protector;
        readonly bool _encryptWrites;
        readonly bool _editorJson;
        readonly Dictionary<(Type Model, int Version), Func<byte[], object>> _migrations = new();

        internal SaveFileFormat(ISavenSerializer serializer, int schemaVersion, ISaveProtector protector, bool editorJson, bool encryptWrites)
        {
            _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
            var formatId = serializer.FormatId;
            if (string.IsNullOrWhiteSpace(formatId) || Encoding.UTF8.GetByteCount(formatId) > byte.MaxValue)
                throw new ArgumentException("The serializer must provide a format identifier of 1–255 UTF-8 bytes.", nameof(serializer));

            _serializerId = Encoding.UTF8.GetBytes(formatId);
#if UNITY_EDITOR
            EditorSerializerId = formatId;
#endif
            _schemaVersion = schemaVersion;
            _protector = protector;
            _encryptWrites = encryptWrites;
            _editorJson = editorJson;
        }

        // Application-provided conversions run on the caller's thread.
        internal bool PreferWorkerDeserialization
            => _migrations.Count == 0 &&
               _serializer is ISavenWorkerDeserialization { PreferWorkerThreadForDeserialization: true };

        internal void RegisterMigration<TOld, T>(int fromSchemaVersion, Func<TOld, T> migrate)
            where TOld : class where T : class
        {
            if (fromSchemaVersion < 1 || fromSchemaVersion >= _schemaVersion)
                throw new ArgumentOutOfRangeException(nameof(fromSchemaVersion));
            if (migrate == null)
                throw new ArgumentNullException(nameof(migrate));

            if (!_migrations.TryAdd((typeof(T), fromSchemaVersion), payload =>
            {
                var oldModel = _editorJson
                    ? ReadEditorDocument<TOld>(payload).data
                    : Deserialize<TOld>(payload);
                return migrate(oldModel) ?? throw new InvalidDataException("The migration returned no save data.");
            }))
                throw new InvalidOperationException($"A migration from schema {fromSchemaVersion} is already registered for {typeof(T)}.");
        }

        Func<byte[], object> FindMigration<T>(int savedVersion) where T : class
        {
            if (savedVersion == _schemaVersion)
                return null;
            if (_migrations.TryGetValue((typeof(T), savedVersion), out var migrate))
                return migrate;

            throw new NotSupportedException("The save schema version does not match.");
        }

        T Migrate<T>(int savedVersion, Func<byte[], object> migrate, byte[] payload) where T : class
        {
            try
            {
                return (T)migrate(payload);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                throw new SchemaMigrationException(savedVersion, _schemaVersion, error);
            }
        }

#if UNITY_EDITOR
        internal bool UsesUnityJson => _serializer is JsonSavenSerializer;
        internal string EditorSerializerId { get; }
        internal Type SerializerType => _serializer.GetType();
        internal int SchemaVersion => _schemaVersion;
        internal bool EditorJson => _editorJson;
        internal bool IsProtected => _encryptWrites;
#endif

        internal bool RequiresCallerThread => _protector != null || _editorJson;

        internal byte[] PrepareSnapshot<T>(T data) where T : class
        {
            if (data == null)
                throw new ArgumentNullException(nameof(data));

            var payload = _editorJson
                ? ((ISavenJsonSerializer)_serializer).SerializeIndented(new EditorSaveBody<T> { data = data })
                : _serializer.Serialize(data);
            if (payload == null || payload.Length == 0)
                throw new InvalidDataException("The serializer returned an empty save.");
            return payload;
        }

        internal byte[] Encode(byte[] payload, long count)
        {
            var utcTicks = DateTime.UtcNow.Ticks;
            if (_editorJson)
            {
                // The captured object already contains the data field (including top-level array models).
                // Insert the metadata at publication without invoking the model's serializer again.
                var openingBrace = Array.IndexOf(payload, (byte)'{');
                if (openingBrace < 0 || Array.IndexOf(payload, (byte)'"', openingBrace + 1) < 0)
                    throw new InvalidDataException("The Editor JSON serializer returned no data field.");
                var header = FormattableString.Invariant(
                    $"{{\n    \"schemaVersion\": {_schemaVersion},\n    \"saveCount\": {count},\n    \"savedUtcTicks\": {utcTicks},");
                using var document = new MemoryStream();
                using var writer = new BinaryWriter(document);
                writer.Write(Encoding.UTF8.GetBytes(header));
                writer.Write(payload, openingBrace + 1, payload.Length - openingBrace - 1);
                return document.ToArray();
            }

            var headerLength = sizeof(uint) + 3 * sizeof(int) + 2 * sizeof(long) + sizeof(byte) + _serializerId.Length + _hashLength;
            var plaintext = new byte[checked(headerLength + payload.Length)];
            using (var writer = new BinaryWriter(new MemoryStream(plaintext)))
                WritePlain(writer, payload, count, utcTicks);
            if (!_encryptWrites)
                return plaintext;

            var encrypted = _protector.Encrypt(plaintext);
            if (encrypted == null || encrypted.Length == 0)
                throw new InvalidDataException("The save protector returned no data.");
            using var envelope = new MemoryStream(checked(2 * sizeof(int) + encrypted.Length));
            using var outer = new BinaryWriter(envelope);
            outer.Write(_magic);
            outer.Write(_encryptedFormatVersion);
            outer.Write(encrypted);
            return envelope.GetBuffer();
        }

        internal T Read<T>(Stream stream) where T : class => Read<T>(stream, out _, out _);

        internal T Read<T>(Stream stream, out bool migrated, out long count) where T : class
        {
            try
            {
                using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
                if (_editorJson)
                    return ReadEditorJson<T>(ReadRemaining(reader), out migrated, out count);

                using var plain = OpenPlain(reader);
                count = ReadMetadata(plain).Count;
                return ReadPlain<T>(plain, out migrated);
            }
            catch (EndOfStreamException ex)
            {
                throw new InvalidDataException("The save file is incomplete.", ex);
            }
        }

        internal (long Count, DateTime SavedUtc) ReadMetadata(Stream stream)
        {
            try
            {
                using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
                if (_editorJson)
                    return ValidateMetadata(ReadEditorJsonValue<EditorSaveHeader>(ReadRemaining(reader)));

                using var plain = OpenPlain(reader);
                return ReadMetadata(plain);
            }
            catch (EndOfStreamException ex)
            {
                throw new InvalidDataException("The save file is incomplete.", ex);
            }
        }

        static (long Count, DateTime SavedUtc) ReadMetadata(BinaryReader reader)
            => ValidateMetadata(reader.ReadInt64(), reader.ReadInt64());

        static (long Count, DateTime SavedUtc) ValidateMetadata(long count, long utcTicks)
        {
            if (count < 1 || utcTicks <= 0 || utcTicks > DateTime.MaxValue.Ticks)
                throw new InvalidDataException("The save count or UTC timestamp is invalid.");
            return (count, new DateTime(utcTicks, DateTimeKind.Utc));
        }

        static byte[] ReadRemaining(BinaryReader reader)
        {
            var stream = reader.BaseStream;
            var length = stream.Length - stream.Position;
            if (length <= 0 || length > int.MaxValue)
                throw new InvalidDataException("Invalid save length.");
            var bytes = reader.ReadBytes((int)length);
            if (bytes.Length != length)
                throw new EndOfStreamException();
            return bytes;
        }

        BinaryReader OpenPlain(BinaryReader reader)
        {
            var version = ReadVersion(reader);
            if (version == _formatVersion)
                return reader;
            if (version != _encryptedFormatVersion)
                throw new NotSupportedException("Unsupported save version.");
            if (_protector == null)
                throw new NotSupportedException("This store has no protector for encrypted saves.");

            byte[] plaintext;
            try
            {
                plaintext = _protector.Decrypt(ReadRemaining(reader));
            }
            catch (DeviceSaveProtector.MissingKeyException ex)
            {
                throw new InvalidDataException(ex.Message, ex);
            }
            var plain = new BinaryReader(new MemoryStream(plaintext, writable: false));
            if (ReadVersion(plain) != _formatVersion)
                throw new NotSupportedException("Unsupported encrypted save payload version.");
            return plain;
        }

        T ReadEditorJson<T>(byte[] payload, out bool migrated, out long count) where T : class
        {
            migrated = false;
            if (_migrations.Count != 0)
            {
                var header = ReadEditorJsonValue<EditorSaveHeader>(payload);
                count = ValidateMetadata(header).Count;
                ValidateEditorSchema(header.schemaVersion);
                var migrate = FindMigration<T>(header.schemaVersion);
                if (migrate != null)
                {
                    migrated = true;
                    return Migrate<T>(header.schemaVersion, migrate, payload);
                }
            }

            var document = ReadEditorDocument<T>(payload);
            if (document.schemaVersion != _schemaVersion)
                throw new NotSupportedException("The save schema version does not match.");

            count = document.saveCount;
            return document.data;
        }

        EditorSaveDocument<T> ReadEditorDocument<T>(byte[] payload) where T : class
        {
            var document = ReadEditorJsonValue<EditorSaveDocument<T>>(payload);
            if (document == null || document.data == null)
                throw new InvalidDataException("The Editor JSON save is missing schema version or data.");
            ValidateEditorSchema(document.schemaVersion);
            ValidateMetadata(document);
            return document;
        }

        static void ValidateEditorSchema(int version)
        {
            if (version < 1)
                throw new InvalidDataException("The Editor JSON save is missing schema version or data.");
        }

        T ReadEditorJsonValue<T>(byte[] payload) where T : class
        {
            try
            {
                return _serializer.Deserialize<T>(payload);
            }
            catch (ArgumentException error)
            {
                throw new InvalidDataException("The Editor JSON save is invalid.", error);
            }
#if NEWTONSOFT_JSON_ENABLED
            catch (Newtonsoft.Json.JsonException error)
            {
                throw new InvalidDataException("The Editor JSON save is invalid.", error);
            }
#endif
        }

        static (long Count, DateTime SavedUtc) ValidateMetadata(EditorSaveHeader header)
            => ValidateMetadata(header?.saveCount ?? 0, header?.savedUtcTicks ?? 0);

        // Field names match the Editor JSON keys.
        [Serializable]
        sealed class EditorSaveBody<T> where T : class
        {
            public T data;
        }

        [Serializable]
        class EditorSaveHeader
        {
            public int schemaVersion = 0;
            public long saveCount = 0;
            public long savedUtcTicks = 0;
        }

        [Serializable]
        sealed class EditorSaveDocument<T> : EditorSaveHeader where T : class
        {
            public T data = null;
        }

        void WritePlain(BinaryWriter writer, byte[] payload, long count, long utcTicks)
        {
            writer.Write(_magic);
            writer.Write(_formatVersion);
            writer.Write(count);
            writer.Write(utcTicks);
            writer.Write(_schemaVersion);
            writer.Write((byte)_serializerId.Length);
            writer.Write(_serializerId);
            writer.Write(payload.Length);
            writer.Write(ComputeHash(payload));
            writer.Write(payload);
        }

        static int ReadVersion(BinaryReader reader)
        {
            if (reader.ReadUInt32() != _magic)
                throw new InvalidDataException("Invalid Saven file signature.");
            return reader.ReadInt32();
        }

        T ReadPlain<T>(BinaryReader reader, out bool migrated) where T : class
        {
            var savedVersion = reader.ReadInt32();
            var migrate = FindMigration<T>(savedVersion);
            var serializerIdLength = reader.ReadByte();
            var serializerId = reader.ReadBytes(serializerIdLength);
            if (serializerId.Length != serializerIdLength)
                throw new EndOfStreamException();
            if (!serializerId.SequenceEqual(_serializerId))
            {
                var mismatch = new SerializerMismatchException(serializerId, _serializerId);
                throw new NotSupportedException(mismatch.Message, mismatch);
            }

            var length = reader.ReadInt32();
            var stream = reader.BaseStream;
            if (length <= 0 || stream.Length - stream.Position != _hashLength + (long)length)
                throw new InvalidDataException("Invalid save payload length.");
            var hash = reader.ReadBytes(_hashLength);
            var payload = reader.ReadBytes(length);
            if (payload.Length != length || !ComputeHash(payload).AsSpan().SequenceEqual(hash))
                throw new InvalidDataException("The save payload checksum does not match.");

            migrated = migrate != null;
            return migrate == null ? Deserialize<T>(payload) : Migrate<T>(savedVersion, migrate, payload);
        }

        T Deserialize<T>(byte[] payload) where T : class
            => _serializer.Deserialize<T>(payload)
                ?? throw new InvalidDataException("The serializer returned no save data.");

        internal sealed class SchemaMigrationException : NotSupportedException
        {
            internal SchemaMigrationException(int fromVersion, int toVersion, Exception inner)
                : base($"schema migration from {fromVersion} to {toVersion} failed", inner)
            {
            }
        }

        internal sealed class SerializerMismatchException : Exception
        {
            internal SerializerMismatchException(byte[] savedId, byte[] configuredId)
                : base($"Serializer mismatch. Save uses '{FormatIdForLog(savedId)}', but Saven is configured for '{FormatIdForLog(configuredId)}'.")
            {
            }

            static string FormatIdForLog(byte[] id)
            {
                var display = new StringBuilder();
                foreach (var character in Encoding.UTF8.GetString(id))
                {
                    if (character is '\\' or '\'')
                        display.Append('\\').Append(character);
                    else if (char.IsControl(character) || char.GetUnicodeCategory(character) is
                        UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
                        display.Append("\\u").Append(((int)character).ToString("X4", CultureInfo.InvariantCulture));
                    else
                        display.Append(character);
                }
                return display.ToString();
            }
        }

        internal static byte[] ComputeHash(byte[] payload)
        {
            using var hash = SHA256.Create();
            return hash.ComputeHash(payload);
        }

    }
}
