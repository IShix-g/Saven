using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Saven.Editor;
using UnityEngine;

namespace Saven.Tests
{
    public sealed class SavenSampleParityTests
    {
        [Test]
        public void PackagedSamplesMatchDevelopmentSamples()
        {
            var changes = SavenSampleSync.CompareDevelopmentSamples();
            var differences = changes.Copy.Select(path => $"Missing or different in package: {path}")
                .Concat(changes.Remove.Select(path => $"Only in package: {path}"));

            Assert.That(differences, Is.Empty, string.Join(Environment.NewLine, differences));
        }

        [Test]
        public void PackageManifestRegistersEveryDevelopmentSample()
        {
            var expected = SavenSampleSync.GetDevelopmentSampleNames()
                .Select(name => "Samples~/" + name)
                .ToArray();
            Assert.That(expected, Is.Not.Empty);

            var manifest = JsonUtility.FromJson<SampleManifest>(
                File.ReadAllText(Path.Combine(SavenSampleSync.PackageRoot, "package.json")));
            var registered = (manifest.samples ?? Array.Empty<SampleEntry>()).Select(sample => sample.path)
                .OrderBy(path => path, StringComparer.Ordinal);

            Assert.That(registered, Is.EqualTo(expected));
            foreach (var path in expected)
            {
                Assert.That(Directory.Exists(Path.Combine(SavenSampleSync.PackageRoot, path)), Is.True, path);
                var folder = Path.Combine(SavenSampleSync.PackageRoot, path);
                Assert.That(File.Exists(folder + ".meta"), Is.True, path + ".meta");
                Assert.That(Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                    .Any(file => Path.GetFileName(file) != ".DS_Store"), Is.True, $"No files in {path}.");
                Assert.That(File.Exists(Path.Combine(SavenSampleSync.DevelopmentRoot,
                    Path.GetFileName(folder) + ".meta")), Is.True, path + " development .meta");
            }
        }

        [Test]
        public void SyncCopiesUpdatedAssetsAndRemovesPackageOnlyFiles()
        {
            var root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Library",
                "SavenSampleSyncTest-" + Guid.NewGuid().ToString("N")));
            var source = Path.Combine(root, "Samples");
            var destination = Path.Combine(root, "Samples~");
            var sourceSample = Path.Combine(source, "NewSample");
            var destinationSample = Path.Combine(destination, "NewSample");
            Directory.CreateDirectory(sourceSample);
            Directory.CreateDirectory(destinationSample);

            try
            {
                File.WriteAllText(sourceSample + ".meta", "sample GUID");
                File.WriteAllText(Path.Combine(sourceSample, "example.txt"), "updated asset");
                File.WriteAllText(Path.Combine(sourceSample, "example.txt.meta"), "asset GUID");
                File.WriteAllText(Path.Combine(destinationSample, "example.txt"), "old asset");
                File.WriteAllText(Path.Combine(destinationSample, "old.txt"), "obsolete asset");

                var changes = SavenSampleSync.Compare(source, destination);
                Assert.That(changes.Copy, Has.Count.EqualTo(3));
                Assert.That(changes.Remove, Is.EqualTo(new[] { Path.Combine("NewSample", "old.txt") }));

                SavenSampleSync.CopyToPackage(source, destination, changes);

                Assert.That(File.ReadAllText(Path.Combine(sourceSample, "example.txt")), Is.EqualTo("updated asset"));
                Assert.That(File.ReadAllText(Path.Combine(destinationSample, "example.txt")), Is.EqualTo("updated asset"));
                Assert.That(File.ReadAllText(destinationSample + ".meta"), Is.EqualTo("sample GUID"));
                Assert.That(File.ReadAllText(Path.Combine(destinationSample, "example.txt.meta")), Is.EqualTo("asset GUID"));
                Assert.That(File.Exists(Path.Combine(destinationSample, "old.txt")), Is.False);
                var remaining = SavenSampleSync.Compare(source, destination);
                Assert.That(remaining.Copy, Is.Empty);
                Assert.That(remaining.Remove, Is.Empty);
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Serializable]
        sealed class SampleManifest
        {
            public SampleEntry[] samples;
        }

        [Serializable]
        sealed class SampleEntry
        {
            public string path;
        }
    }
}
