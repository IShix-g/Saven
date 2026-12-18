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
        const uint _cloudMagic = 0x4C435653; // SVCL
        const int _cloudVersion = 1;
        const int _formatVersion = 3;
        const int _encryptedFormatVersion = 5;
        const int _saveIdLength = 16;
        const int _encryptedHeaderPlainLength = 2 * sizeof(long) + _saveIdLength;
        const int _maxEncryptedHeaderLength = 4096;
        const int _hashLength = 32;

        internal const uint MinimumCustomEncryptionId = 0x10000;

        readonly ISavenSerializer _serializer;
        readonly byte[] _serializerId;
        readonly ISavenSerializer _cloudSerializer;
        readonly byte[] _cloudSerializerId;
        readonly int _schemaVersion;
        readonly ISaveProtector _protector;
        readonly uint? _encryptionId;
        readonly bool _encryptWrites;
        readonly bool _editorJson;
        bool _protectorValidated;
        readonly Dictionary<(Type Model, int Version), (
            Func<byte[], ISavenSerializer, bool, object> Migrate, Func<byte[], byte[]> Export)> _migrations = new();

        internal SaveFileFormat(ISavenSerializer serializer, int schemaVersion, ISaveProtector protector, bool editorJson,
            bool encryptWrites, ISavenSerializer cloudSerializer = null)
        {
            _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
            _serializerId = GetSerializerId(serializer);
            _cloudSerializer = cloudSerializer ?? serializer;
            _cloudSerializerId = cloudSerializer == null ? _serializerId : GetSerializerId(cloudSerializer);
#if UNITY_EDITOR
            EditorSerializerId = serializer.FormatId;
#endif
            _schemaVersion = schemaVersion;
            _protector = protector;
            _encryptionId = protector?.EncryptionId;
            _encryptWrites = encryptWrites;
            _editorJson = editorJson;
        }

        static byte[] GetSerializerId(ISavenSerializer serializer)
        {
            var formatId = serializer.FormatId;
            if (string.IsNullOrWhiteSpace(formatId) || Encoding.UTF8.GetByteCount(formatId) > byte.MaxValue)
                throw new ArgumentException("The serializer must provide a format identifier of 1–255 UTF-8 bytes.", nameof(serializer));
            return Encoding.UTF8.GetBytes(formatId);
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

            if (!_migrations.TryAdd((typeof(T), fromSchemaVersion), (MigrateOld, ExportOld)))
                throw new InvalidOperationException($"A migration from schema {fromSchemaVersion} is already registered for {typeof(T)}.");

            object MigrateOld(byte[] payload, ISavenSerializer serializer, bool editorJson)
                => migrate(editorJson ? ReadEditorDocument<TOld>(payload).data : Deserialize<TOld>(serializer, payload))
                    ?? throw new InvalidDataException("The migration returned no save data.");

            byte[] ExportOld(byte[] payload) => ExportPayload<TOld>(payload);
        }

        (Func<byte[], ISavenSerializer, bool, object> Migrate, Func<byte[], byte[]> Export) FindMigration<T>(
            int savedVersion) where T : class
        {
            if (savedVersion == _schemaVersion)
                return default;
            if (_migrations.TryGetValue((typeof(T), savedVersion), out var conversion))
                return conversion;

            throw new NotSupportedException("The save schema version does not match.");
        }

        T DeserializePayload<T>(int savedVersion, byte[] payload, ISavenSerializer serializer, bool editorJson,
            out bool migrated) where T : class
        {
            var (migrate, _) = FindMigration<T>(savedVersion);
            migrated = migrate != null;
            if (!migrated)
                return editorJson ? ReadEditorDocument<T>(payload).data : Deserialize<T>(serializer, payload);

            try
            {
                return (T)migrate(payload, serializer, editorJson);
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

        bool UsesCustomProtector => _encryptionId >= MinimumCustomEncryptionId;

        int EncryptedHeaderPlainLength => _encryptedHeaderPlainLength + (UsesCustomProtector ? _hashLength : 0);

        internal void ValidateProtector()
        {
            if (!UsesCustomProtector || _protectorValidated)
                return;

            try
            {
                var probe = new byte[EncryptedHeaderPlainLength];
                using var random = RandomNumberGenerator.Create();
                random.GetBytes(probe);
                // Keep the expected bytes separate even if the protector transforms its input in place.
                var restored = Decrypt(Encrypt((byte[])probe.Clone()));
                if (!probe.AsSpan().SequenceEqual(restored))
                    throw new InvalidOperationException("The decrypted test data did not match the original.");
                _protectorValidated = true;
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                throw new SaveProtectorValidationException(error);
            }
        }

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

        internal byte[] Encode(byte[] payload, long count) => Encode(payload, count, DateTime.UtcNow);

        internal byte[] Encode(byte[] payload, long count, DateTime savedUtc)
        {
            var utcTicks = savedUtc.Ticks;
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

            var payloadHeaderLength = 2 * sizeof(int) + sizeof(byte) + _serializerId.Length + _hashLength;
            if (!_encryptWrites)
            {
                var prefixLength = sizeof(uint) + sizeof(int) + 2 * sizeof(long);
                var plaintext = new byte[checked(prefixLength + payloadHeaderLength + payload.Length)];
                using var writer = new BinaryWriter(new MemoryStream(plaintext));
                writer.Write(_magic);
                writer.Write(_formatVersion);
                writer.Write(count);
                writer.Write(utcTicks);
                WritePayload(writer, payload);
                return plaintext;
            }

            ValidateProtector();
            // Both records carry the same ID so a full load can reject a swapped record.
            var saveId = Guid.NewGuid().ToByteArray();
            var headerPlaintext = new byte[EncryptedHeaderPlainLength];
            using (var writer = new BinaryWriter(new MemoryStream(headerPlaintext)))
            {
                writer.Write(count);
                writer.Write(utcTicks);
                writer.Write(saveId);
            }
            if (UsesCustomProtector)
                ComputeHeaderHash(headerPlaintext).CopyTo(headerPlaintext, _encryptedHeaderPlainLength);

            var encryptedHeader = Encrypt(headerPlaintext);
            if (encryptedHeader.Length > _maxEncryptedHeaderLength)
                throw new InvalidDataException("The encrypted save header is too large.");
            // A custom protector can reuse its output buffer for the next record.
            if (UsesCustomProtector)
                encryptedHeader = (byte[])encryptedHeader.Clone();

            var body = new byte[checked(_saveIdLength + payloadHeaderLength + payload.Length)];
            using (var writer = new BinaryWriter(new MemoryStream(body)))
            {
                writer.Write(saveId);
                WritePayload(writer, payload);
            }
            var encryptedBody = Encrypt(body);
            var envelopeLength = checked(2 * sizeof(uint) + 2 * sizeof(int) + encryptedHeader.Length + encryptedBody.Length);
            using var envelope = new MemoryStream(envelopeLength);
            using var outer = new BinaryWriter(envelope);
            outer.Write(_magic);
            outer.Write(_encryptedFormatVersion);
            outer.Write(_encryptionId.Value);
            outer.Write(encryptedHeader.Length);
            outer.Write(encryptedHeader);
            outer.Write(encryptedBody);
            return envelope.GetBuffer();
        }

        byte[] Encrypt(byte[] plaintext)
        {
            var encrypted = _protector.Encrypt(plaintext);
            if (encrypted == null || encrypted.Length == 0)
                throw new InvalidDataException("The save protector returned no data.");
            return encrypted;
        }

        internal T Read<T>(Stream stream) where T : class => Read<T>(stream, out _, out _);

        internal T Read<T>(Stream stream, out bool migrated, out long count) where T : class
        {
            var readingBinaryEnvelope = false;
            try
            {
                using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
                if (_editorJson)
                    return ReadEditorJson<T>(ReadRemaining(reader), out migrated, out count);

                readingBinaryEnvelope = true;
                var (metadata, schema, payload) = ReadBinaryFile<T>(reader, requireSupportedSchema: true);
                readingBinaryEnvelope = false;
                count = metadata.Count;
                return DeserializePayload<T>(schema, payload, _serializer, editorJson: false, out migrated);
            }
            catch (EndOfStreamException error) when (readingBinaryEnvelope)
            {
                throw new InvalidDataException("The save file is incomplete.", new IncompleteEnvelopeException(error));
            }
            catch (EndOfStreamException error)
            {
                // Preserve fallback to committed backups when the serializer rejects the model.
                throw new InvalidDataException("The save data could not be read to the end.", error);
            }
        }

        ((long Count, DateTime SavedUtc) Metadata, int Schema, byte[] Payload) ReadBinaryFile<T>(
            BinaryReader reader, bool requireSupportedSchema) where T : class
        {
            var version = ReadVersion(reader);
            if (version == _formatVersion)
            {
                var metadata = ReadMetadata(reader);
                return ReadBody(reader, metadata);
            }

            var (encryptedMetadata, saveId) = ReadEncryptedHeader(reader, version);
            using var body = new BinaryReader(new MemoryStream(Decrypt(ReadRemaining(reader)), writable: false));
            if (ReadSaveId(body) != saveId)
                throw new InvalidDataException("The encrypted save header and body have different save IDs.");
            return ReadBody(body, encryptedMetadata);

            ((long Count, DateTime SavedUtc), int, byte[]) ReadBody(BinaryReader source,
                (long Count, DateTime SavedUtc) metadata)
            {
                var schema = source.ReadInt32();
                if (requireSupportedSchema)
                    FindMigration<T>(schema);
                return (metadata, schema, ReadPayload(source, _serializerId));
            }
        }

        internal byte[] ExportCloudBinary<T>(Stream stream, out (long Count, DateTime SavedUtc) metadata)
            where T : class
        {
            try
            {
                using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
                if (_editorJson)
                {
                    var document = ReadRemaining(reader);
                    var header = ReadEditorJsonValue<EditorSaveHeader>(document);
                    metadata = ValidateMetadata(header);
                    ValidateEditorSchema(header.schemaVersion);
                    return EncodeCloudBinary<T>(metadata, header.schemaVersion, Transcode<T>(header.schemaVersion, document));
                }

                var (binaryMetadata, schema, payload) = ReadBinaryFile<T>(reader, requireSupportedSchema: false);
                metadata = binaryMetadata;
                if (!_serializerId.AsSpan().SequenceEqual(_cloudSerializerId))
                    payload = Transcode<T>(schema, payload);
                return EncodeCloudBinary<T>(binaryMetadata, schema, payload);
            }
            catch (EndOfStreamException error)
            {
                throw new InvalidDataException("The save file is incomplete.", error);
            }
        }

        byte[] Transcode<T>(int schema, byte[] payload) where T : class
        {
            var (_, export) = FindMigration<T>(schema);
            return export == null ? ExportPayload<T>(payload) : export(payload);
        }

        byte[] ExportPayload<T>(byte[] payload) where T : class
        {
            var model = _editorJson ? ReadEditorDocument<T>(payload).data : Deserialize<T>(_serializer, payload);
            return _cloudSerializer.Serialize(model);
        }

        byte[] EncodeCloudBinary<T>((long Count, DateTime SavedUtc) metadata, int schema, byte[] payload) where T : class
        {
            if (schema < 1 || payload == null || payload.Length == 0)
                throw new InvalidDataException("The save has an invalid schema or an empty payload.");

            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(_cloudMagic);
            writer.Write(_cloudVersion);
            writer.Write(metadata.Count);
            writer.Write(metadata.SavedUtc.Ticks);
            writer.Write(CloudModel<T>.Id);
            WritePayload(writer, schema, _cloudSerializerId, payload);
            using var sha = SHA256.Create();
            writer.Write(sha.ComputeHash(stream.GetBuffer(), 0, (int)stream.Length));
            return stream.ToArray();
        }

        internal static bool TryReadCloudMetadata(byte[] binary, out long count, out DateTime savedUtc)
        {
            count = default;
            savedUtc = default;
            if (binary == null || binary.Length < sizeof(uint))
                return false;

            using var reader = new BinaryReader(new MemoryStream(binary, writable: false));
            if (reader.ReadUInt32() != _cloudMagic)
                return false;

            (count, savedUtc) = ReadCloudHeader(reader, binary);
            return true;
        }

        internal (T Model, long Count, DateTime SavedUtc) ReadCloudBinary<T>(byte[] binary) where T : class
        {
            var (count, savedUtc, schema, payload) = ReadCloudEnvelope<T>(binary);
            var model = DeserializePayload<T>(schema, payload, _cloudSerializer, editorJson: false, out _);
            return (model, count, savedUtc);
        }

        internal (long Count, long SavedUtcTicks) ReadCloudIdentity<T>(byte[] binary) where T : class
        {
            var (count, savedUtc, schema, _) = ReadCloudEnvelope<T>(binary);
            FindMigration<T>(schema);
            return (count, savedUtc.Ticks);
        }

        (long Count, DateTime SavedUtc, int Schema, byte[] Payload) ReadCloudEnvelope<T>(byte[] binary) where T : class
        {
            try
            {
                using var reader = new BinaryReader(new MemoryStream(binary, 0,
                    Math.Max(0, binary.Length - _hashLength), writable: false));
                if (reader.ReadUInt32() != _cloudMagic)
                    throw new InvalidDataException("Invalid Saven cloud binary signature.");

                var (count, savedUtc) = ReadCloudHeader(reader, binary);
                if (!reader.ReadBytes(_hashLength).AsSpan().SequenceEqual(CloudModel<T>.Id))
                    throw new NotSupportedException("The save model type does not match.");

                var schema = reader.ReadInt32();
                var payload = ReadPayload(reader, _cloudSerializerId);
                return (count, savedUtc, schema, payload);
            }
            catch (EndOfStreamException error)
            {
                throw new InvalidDataException("The Saven cloud binary is incomplete.", error);
            }
        }

        static (long Count, DateTime SavedUtc) ReadCloudHeader(BinaryReader reader, byte[] binary)
        {
            const int minimumLength = 4 * sizeof(int) + 2 * sizeof(long) + 3 * _hashLength + 3;
            if (binary.Length < 2 * sizeof(int))
                throw new InvalidDataException("The Saven cloud binary is incomplete.");
            if (reader.ReadInt32() != _cloudVersion)
                throw new NotSupportedException("Unsupported Saven cloud binary version.");
            if (binary.Length < minimumLength)
                throw new InvalidDataException("The Saven cloud binary is incomplete.");

            var bodyLength = binary.Length - _hashLength;
            using var sha = SHA256.Create();
            if (!sha.ComputeHash(binary, 0, bodyLength).AsSpan().SequenceEqual(binary.AsSpan(bodyLength)))
                throw new InvalidDataException("The Saven cloud binary checksum does not match.");

            return ReadMetadata(reader);
        }

        static class CloudModel<T>
        {
            internal static readonly byte[] Id = ComputeHash(Encoding.UTF8.GetBytes(CloudTypeName(typeof(T))));
        }

        // Assembly versions can change when an app updates its schema. Closed generic arguments
        // and array elements need the same version-independent identity as the root model.
        static string CloudTypeName(Type type)
        {
            if (type.IsArray)
                return CloudTypeName(type.GetElementType()) + type.Name.Substring(type.Name.LastIndexOf('['));
            if (type.IsGenericType)
                return type.Assembly.GetName().Name + ":" + type.GetGenericTypeDefinition().FullName +
                    "<" + string.Join(",", type.GetGenericArguments().Select(CloudTypeName)) + ">";
            return type.Assembly.GetName().Name + ":" + type.FullName;
        }

        // Validates the encrypted header only. Loading also validates and pairs the body.
        internal (long Count, DateTime SavedUtc) ReadMetadata(Stream stream)
        {
            try
            {
                using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
                if (_editorJson)
                    return ValidateMetadata(ReadEditorJsonValue<EditorSaveHeader>(ReadRemaining(reader)));

                var version = ReadVersion(reader);
                if (version == _formatVersion)
                    return ReadMetadata(reader);

                return ReadEncryptedHeader(reader, version).Metadata;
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

        ((long Count, DateTime SavedUtc) Metadata, Guid SaveId) ReadEncryptedHeader(BinaryReader reader, int version)
        {
            if (version != _encryptedFormatVersion)
                throw new NotSupportedException("Unsupported save version.");

            var encryptionId = reader.ReadUInt32();
            if (encryptionId != _encryptionId)
                throw new SavenEncryptionMismatchException(encryptionId, _encryptionId);

            var length = reader.ReadInt32();
            if (length <= 0 || length > _maxEncryptedHeaderLength)
                throw new InvalidDataException("Invalid encrypted save header length.");

            var ciphertext = reader.ReadBytes(length);
            if (ciphertext.Length != length)
                throw new EndOfStreamException();

            ValidateProtector();
            var plaintext = Decrypt(ciphertext);
            if (plaintext.Length != EncryptedHeaderPlainLength)
                throw new InvalidDataException("Invalid encrypted save header.");
            if (UsesCustomProtector && !plaintext.AsSpan(_encryptedHeaderPlainLength).SequenceEqual(ComputeHeaderHash(plaintext)))
                throw new InvalidDataException("The encrypted save header checksum does not match.");

            using var header = new BinaryReader(new MemoryStream(plaintext, writable: false));
            return (ReadMetadata(header), ReadSaveId(header));
        }

        static byte[] ComputeHeaderHash(byte[] plaintext)
        {
            using var sha = SHA256.Create();
            return sha.ComputeHash(plaintext, 0, _encryptedHeaderPlainLength);
        }

        static Guid ReadSaveId(BinaryReader reader)
        {
            var bytes = reader.ReadBytes(_saveIdLength);
            if (bytes.Length != _saveIdLength)
                throw new EndOfStreamException();
            return new Guid(bytes);
        }

        byte[] Decrypt(byte[] ciphertext)
        {
            try
            {
                var plaintext = _protector.Decrypt(ciphertext);
                if (plaintext is { Length: > 0 })
                    return plaintext;
                if (UsesCustomProtector)
                    throw new InvalidOperationException("The save protector returned no data.");
                throw new InvalidDataException("The save protector returned no data.");
            }
            catch (DeviceSaveProtector.MissingKeyException ex) when (!UsesCustomProtector)
            {
                throw new InvalidDataException(ex.Message, ex);
            }
            catch (Exception error) when (UsesCustomProtector && error is not (InvalidDataException or OutOfMemoryException))
            {
                // Keep protector failures separate from format and file I/O exceptions, including EndOfStreamException.
                throw new SaveProtectorReadException(error);
            }
        }

        T ReadEditorJson<T>(byte[] payload, out bool migrated, out long count) where T : class
        {
            migrated = false;
            if (_migrations.Count != 0)
            {
                var header = ReadEditorJsonValue<EditorSaveHeader>(payload);
                count = ValidateMetadata(header).Count;
                ValidateEditorSchema(header.schemaVersion);
                if (header.schemaVersion != _schemaVersion)
                    return DeserializePayload<T>(header.schemaVersion, payload, _serializer, editorJson: true, out migrated);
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

        void WritePayload(BinaryWriter writer, byte[] payload)
            => WritePayload(writer, _schemaVersion, _serializerId, payload);

        static void WritePayload(BinaryWriter writer, int schemaVersion, byte[] formatId, byte[] payload)
        {
            writer.Write(schemaVersion);
            writer.Write((byte)formatId.Length);
            writer.Write(formatId);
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

        static byte[] ReadPayload(BinaryReader reader, byte[] expectedSerializerId)
        {
            var serializerIdLength = reader.ReadByte();
            var serializerId = reader.ReadBytes(serializerIdLength);
            if (serializerId.Length != serializerIdLength)
                throw new EndOfStreamException();
            if (!serializerId.AsSpan().SequenceEqual(expectedSerializerId))
            {
                var mismatch = new SerializerMismatchException(serializerId, expectedSerializerId);
                throw new NotSupportedException(mismatch.Message, mismatch);
            }

            var length = reader.ReadInt32();
            var stream = reader.BaseStream;
            var remaining = stream.Length - stream.Position;
            var expectedLength = _hashLength + (long)length;
            if (length <= 0 || remaining > expectedLength)
                throw new InvalidDataException("Invalid save payload length.");
            if (remaining < expectedLength)
                throw new EndOfStreamException();
            var hash = reader.ReadBytes(_hashLength);
            var payload = reader.ReadBytes(length);
            if (payload.Length != length || !ComputeHash(payload).AsSpan().SequenceEqual(hash))
                throw new InvalidDataException("The save payload checksum does not match.");

            return payload;
        }

        static T Deserialize<T>(ISavenSerializer serializer, byte[] payload) where T : class
            => serializer.Deserialize<T>(payload)
                ?? throw new InvalidDataException("The serializer returned no save data.");

        internal sealed class IncompleteEnvelopeException : EndOfStreamException
        {
            internal IncompleteEnvelopeException(EndOfStreamException inner) : base(inner.Message, inner) { }
        }

        internal sealed class SaveProtectorValidationException : InvalidOperationException
        {
            internal SaveProtectorValidationException(Exception inner)
                : base("The custom save protector failed its first-use round-trip check.", inner) { }
        }

        internal sealed class SaveProtectorReadException : InvalidOperationException
        {
            internal SaveProtectorReadException(Exception inner)
                : base("The custom save protector could not decrypt the save.", inner) { }
        }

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
