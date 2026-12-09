#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;

namespace Saven
{
    internal sealed class NamedSaveSnapshots
    {
        const int _version = 1;
        internal const int MaxNameLength = 80;
        readonly string _savePath;
        readonly string _directory;

        internal static event Action<string, Entry> Created;

        public NamedSaveSnapshots(string savePath)
        {
            _savePath = savePath;
            _directory = Path.Combine(Path.GetDirectoryName(savePath), ".saven-snapshots", Path.GetFileName(savePath));
        }

        internal readonly struct Entry
        {
            internal Entry(string path, string name, DateTime createdUtc)
            {
                Path = path;
                Name = name;
                CreatedUtc = createdUtc;
            }

            internal string Path { get; }
            public string Name { get; }
            public DateTime CreatedUtc { get; }
        }

        public Entry[] List()
        {
            return Directory.Exists(_directory)
                ? Directory.EnumerateFiles(_directory, "*.snapshot").Select(ReadEntry)
                    .OrderByDescending(entry => entry.CreatedUtc).ToArray()
                : Array.Empty<Entry>();
        }

        internal static string NormalizeTitle(string title)
        {
            title = title?.Trim() ?? string.Empty;
            if (title.Length == 0 || title.Length > MaxNameLength || title.Any(char.IsControl))
                throw new ArgumentException($"Use a snapshot title from 1 to {MaxNameLength} characters.", nameof(title));
            return title;
        }

        public void Create(string title, byte[] bytes)
        {
            using var source = new MemoryStream(bytes, writable: false);
            Create(title, source);
        }

        public void Create(string title, Stream source)
        {
            title = NormalizeTitle(title);
            Directory.CreateDirectory(_directory);
            var path = Path.Combine(_directory, Guid.NewGuid().ToString("N") + ".snapshot");
            var temporaryPath = path + ".tmp";
            var createdUtc = DateTime.UtcNow;
            try
            {
                using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write))
                using (var writer = new BinaryWriter(stream))
                {
                    writer.Write(_version);
                    writer.Write(title);
                    writer.Write(createdUtc.Ticks);
                    writer.Flush();
                    source.CopyTo(stream);
                    stream.Flush(flushToDisk: true);
                }

                File.Move(temporaryPath, path);
            }
            finally
            {
                File.Delete(temporaryPath);
            }

            Created?.Invoke(_savePath, new Entry(path, title, createdUtc));
        }

        public static byte[] Read(Entry entry)
        {
            using var reader = Open(entry.Path);
            EnsureUnchanged(entry, ReadHeader(reader, entry.Path));
            var stream = reader.BaseStream;
            var length = checked((int)(stream.Length - stream.Position));
            var bytes = reader.ReadBytes(length);
            if (bytes.Length != length)
                throw new EndOfStreamException("This snapshot could not be read in full.");
            return bytes;
        }

        public void Delete(Entry entry)
        {
            if (Path.GetDirectoryName(entry.Path) != _directory)
                throw new InvalidOperationException("This snapshot belongs to a different save file.");

            EnsureUnchanged(entry, ReadEntry(entry.Path));
            File.Delete(entry.Path);
        }

        static void EnsureUnchanged(Entry expected, Entry current)
        {
            if (current.Name != expected.Name || current.CreatedUtc != expected.CreatedUtc)
                throw new InvalidDataException("This snapshot changed on disk. Close and reopen Snapshots.");
        }

        static Entry ReadEntry(string path)
        {
            using var reader = Open(path);
            return ReadHeader(reader, path);
        }

        static BinaryReader Open(string path) => new(File.OpenRead(path));

        static Entry ReadHeader(BinaryReader reader, string path)
        {
            if (reader.ReadInt32() != _version)
                throw new NotSupportedException("This snapshot uses an unsupported version.");

            var name = reader.ReadString();
            var createdUtc = new DateTime(reader.ReadInt64(), DateTimeKind.Utc);
            return new Entry(path, name, createdUtc);
        }
    }
}
#endif
