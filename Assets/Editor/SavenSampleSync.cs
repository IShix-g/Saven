using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Saven.Editor
{
    public static class SavenSampleSync
    {
        const string _urpCameraClass =
            "Unity.RenderPipelines.Universal.Runtime::UnityEngine.Rendering.Universal.UniversalAdditionalCameraData";

        public static string DevelopmentRoot => Path.Combine(Application.dataPath, "Samples");

        public static string PackageRoot => Path.GetFullPath(
            Path.Combine(Application.dataPath, "..", "Packages", "com.ishix.saven"));

        public static string DistributionRoot => Path.Combine(PackageRoot, "Samples~");

        public static string[] GetDevelopmentSampleNames() => Directory.GetDirectories(DevelopmentRoot)
            .Where(path => Directory.EnumerateFiles(path, "Saven.*.asmdef").Any())
            .Select(Path.GetFileName)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        public static SampleChanges CompareDevelopmentSamples()
        {
            // Package Manager imports other packages' samples into Assets/Samples too.
            var sourceFiles = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var name in GetDevelopmentSampleNames())
            {
                var sample = Path.Combine(DevelopmentRoot, name);
                sourceFiles.UnionWith(FindFiles(sample).Select(path => Path.Combine(name, path)));
                if (File.Exists(sample + ".meta"))
                    sourceFiles.Add(name + ".meta");
            }
            return Compare(DevelopmentRoot, DistributionRoot, sourceFiles);
        }

        public static SampleChanges Compare(string sourceRoot, string destinationRoot)
            => Compare(sourceRoot, destinationRoot, FindFiles(sourceRoot));

        static SampleChanges Compare(string sourceRoot, string destinationRoot, SortedSet<string> sourceFiles)
        {
            if (sourceFiles.Count == 0)
                throw new InvalidOperationException($"No sample files found in {sourceRoot}.");

            var destinationFiles = Directory.Exists(destinationRoot)
                ? FindFiles(destinationRoot)
                : new SortedSet<string>(StringComparer.Ordinal);
            var copies = new List<string>();
            foreach (var path in sourceFiles)
            {
                if (!destinationFiles.Contains(path)
                    || !ReadForDistribution(sourceRoot, path)
                        .SequenceEqual(File.ReadAllBytes(Path.Combine(destinationRoot, path))))
                    copies.Add(path);
            }

            return new SampleChanges(copies, destinationFiles.Except(sourceFiles).ToArray());
        }

        public static void CopyToPackage(string sourceRoot, string destinationRoot, SampleChanges changes)
        {
            foreach (var path in changes.Remove)
            {
                var destination = Path.Combine(destinationRoot, path);
                File.Delete(destination);

                var parent = Path.GetDirectoryName(destination);
                while (parent != destinationRoot && !Directory.EnumerateFileSystemEntries(parent).Any())
                {
                    Directory.Delete(parent);
                    parent = Path.GetDirectoryName(parent);
                }
            }

            foreach (var path in changes.Copy)
            {
                var destination = Path.Combine(destinationRoot, path);
                var bytes = ReadForDistribution(sourceRoot, path);
                Directory.CreateDirectory(Path.GetDirectoryName(destination));

                // Write beside the destination so an interrupted copy cannot truncate an existing asset.
                var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp~";
                try
                {
                    File.WriteAllBytes(temporary, bytes);
                    if (File.Exists(destination))
                        File.Replace(temporary, destination, null);
                    else
                        File.Move(temporary, destination);
                }
                finally
                {
                    File.Delete(temporary);
                }
            }
        }

        static SortedSet<string> FindFiles(string root)
        {
            return new SortedSet<string>(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                .Where(path => Path.GetFileName(path) != ".DS_Store")
                .Select(path => Path.GetRelativePath(root, path)), StringComparer.Ordinal);
        }

        static byte[] ReadForDistribution(string root, string relativePath)
        {
            var path = Path.Combine(root, relativePath);
            if (relativePath != Path.Combine("SaveTest", "SaveTest.unity"))
                return File.ReadAllBytes(path);

            // The development SaveTest camera has a URP component. The distributed scene is pipeline-independent.
            var scene = File.ReadAllText(path);
            const string componentPattern = @"(?ms)^--- !u!114 &(?<id>\d+)\r?\n.*?(?=^--- |\z)";
            foreach (Match component in Regex.Matches(scene, componentPattern))
            {
                if (!Regex.IsMatch(component.Value,
                        @"(?m)^  m_EditorClassIdentifier: " + Regex.Escape(_urpCameraClass) + @"\r?$"))
                    continue;

                scene = scene.Replace(component.Value, string.Empty);
                scene = Regex.Replace(scene,
                    @"(?m)^  - component: \{fileID: " + component.Groups["id"].Value + @"\}\r?\n", string.Empty);
            }
            return Encoding.UTF8.GetBytes(scene);
        }

        public sealed class SampleChanges
        {
            internal SampleChanges(IReadOnlyList<string> copy, IReadOnlyList<string> remove)
            {
                Copy = copy;
                Remove = remove;
            }

            public IReadOnlyList<string> Copy { get; }
            public IReadOnlyList<string> Remove { get; }
        }
    }
}
