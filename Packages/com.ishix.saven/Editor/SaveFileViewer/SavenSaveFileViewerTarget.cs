using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;

namespace Saven.Editor
{
    internal sealed class SavenSaveFileViewerTarget
    {
        const string _loadToRegisterMessage = "Load this save once in Play Mode";

        public SavenSaveFileViewerTarget(string filePath, Type modelType = null, SaveStore store = null,
            bool missing = false, string registrationError = null)
        {
            FilePath = filePath;
            ModelType = modelType;
            Store = store;
            Missing = missing;
            RegistrationError = registrationError ?? _loadToRegisterMessage;
        }

        public string FilePath { get; }
        public Type ModelType { get; }
        public SaveStore Store { get; }
        public bool Missing { get; }
        public string RegistrationError { get; }
        public string DisplayName => Missing ? $"{Path.GetFileName(FilePath)} (missing)" : Path.GetFileName(FilePath);

        public static List<SavenSaveFileViewerTarget> FindAll(out string message)
        {
            var settings = SavenSettings.LoadFromResources();
            if (settings == null)
            {
                message = "Create Saven Settings before opening save data.";
                return new List<SavenSaveFileViewerTarget>();
            }

            var directory = settings.SaveDirectory;
            message = $"No save files found in {directory}. Click Refresh after creating a save.";
            var files = GetSaveFiles(directory);
            SavenSaveCatalogUpdater.Flush();
            var registrations = BuildRegistrations(settings);
            return files.Select(path => registrations.TryGetValue(path, out var target)
                ? target : new SavenSaveFileViewerTarget(path)).ToList();
        }

        static string[] GetSaveFiles(string directory)
        {
            var recoveryDirectory = Path.Combine(directory, SaveStore.RecoveryDirectoryName);
            return EnumerateFiles(directory).Concat(EnumerateFiles(recoveryDirectory))
                .Where(path =>
                {
                    var name = Path.GetFileName(path);
                    return !name.StartsWith(".", StringComparison.Ordinal) &&
                        !name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) &&
                        !name.EndsWith(".saven.tmp", StringComparison.OrdinalIgnoreCase) &&
                        name.IndexOf(".saven.backup.", StringComparison.OrdinalIgnoreCase) < 0;
                })
                .GroupBy(path => Path.GetFileName(path), SavenSaveCatalog.PathComparer)
                .Select(group => group.Last())
                .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
                .ThenBy(path => path, StringComparer.Ordinal)
                .ToArray();
        }

        static IEnumerable<string> EnumerateFiles(string directory)
            => Directory.Exists(directory) ? Directory.EnumerateFiles(directory) : Array.Empty<string>();

        static Dictionary<string, SavenSaveFileViewerTarget> BuildRegistrations(SavenSettings settings)
        {
            var registrations = new Dictionary<string, SavenSaveFileViewerTarget>(SavenSaveCatalog.PathComparer);
            var catalog = AssetDatabase.LoadAssetAtPath<SavenSaveCatalog>(SavenSaveCatalog.AssetPath);
            if (catalog != null)
            {
                var directory = Path.GetFullPath(settings.SaveDirectory);
                foreach (var entry in catalog.Entries)
                {
                    if (entry == null || !SaveStore.IsPathSegment(entry.FileId))
                        continue;

                    var path = Path.Combine(directory, entry.FileId);
                    registrations[path] = CreateCatalogTarget(settings, entry, path);
                    var recoveryPath = Path.Combine(directory, SaveStore.RecoveryDirectoryName, entry.FileId);
                    if (File.Exists(recoveryPath))
                        registrations[recoveryPath] = CreateCatalogTarget(settings, entry, recoveryPath);
                }
            }

            return registrations;
        }

        static SavenSaveFileViewerTarget CreateCatalogTarget(SavenSettings settings, SavenSaveCatalog.Entry entry, string path)
        {
            try
            {
                var type = entry.ResolveModelType();
                if (type == null)
                    return new SavenSaveFileViewerTarget(path);

                if (entry.Protected)
                    return new SavenSaveFileViewerTarget(path, registrationError: "The catalog marks this file as protected.");

                var store = settings.CreateCatalogSaveStore(Path.GetFileName(path), entry.SchemaVersion,
                    entry.SerializerId, entry.SerializerType, entry.TextJson);
                return store == null
                    ? new SavenSaveFileViewerTarget(path)
                    : new SavenSaveFileViewerTarget(path, type, store);
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or NotSupportedException
                or TypeLoadException or FileLoadException)
            {
                return new SavenSaveFileViewerTarget(path);
            }
        }
    }
}
