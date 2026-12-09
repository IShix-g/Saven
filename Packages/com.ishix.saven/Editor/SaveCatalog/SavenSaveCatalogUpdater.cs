using System;
using System.Collections.Concurrent;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Saven.Editor
{
    [InitializeOnLoad]
    static class SavenSaveCatalogUpdater
    {
        static readonly ConcurrentQueue<SaveStoreEditor.EditorSaveObservation> s_pending = new();

        static SavenSaveCatalogUpdater()
        {
            SaveStoreEditor.EditorSaveObserved += s_pending.Enqueue;
            SaveStoreEditor.EditorActivityObserved += SavenEditorSaveActivity.Enqueue;
            EditorApplication.update += Flush;
            AssemblyReloadEvents.beforeAssemblyReload += Flush;
            EditorApplication.quitting += SavenEditorSaveActivity.Flush;
        }

        internal static void Flush()
        {
            SavenEditorSaveActivity.Flush();
            if (!s_pending.TryDequeue(out var observation))
                return;

            SavenSaveCatalog catalog = null;
            try
            {
                var settings = SavenSettings.LoadFromResources();
                var directory = settings == null ? null : Path.GetFullPath(settings.SaveDirectory);
                var changed = false;
                do
                {
                    if (!SavenSaveCatalog.IsInSaveDirectory(observation.Path, directory))
                        continue;

                    if (catalog == null)
                    {
                        catalog = AssetDatabase.LoadAssetAtPath<SavenSaveCatalog>(SavenSaveCatalog.AssetPath);
                        if (catalog == null)
                            catalog = ScriptableObject.CreateInstance<SavenSaveCatalog>();

                        if ((catalog.hideFlags & HideFlags.NotEditable) == 0)
                        {
                            catalog.hideFlags |= HideFlags.NotEditable;
                            changed = true;
                        }
                    }

                    changed |= catalog.Record(observation, settings);
                } while (s_pending.TryDequeue(out observation));

                if (catalog == null)
                    return;

                if (AssetDatabase.Contains(catalog))
                {
                    if (changed)
                        EditorUtility.SetDirty(catalog);
                    if (EditorUtility.IsDirty(catalog))
                        AssetDatabase.SaveAssetIfDirty(catalog);
                }
                else
                {
                    var projectDirectory = Path.GetDirectoryName(Application.dataPath);
                    if (File.Exists(Path.Combine(projectDirectory, SavenSaveCatalog.AssetPath)))
                        throw new InvalidOperationException("The catalog path is already occupied by a different asset.");
                    if (!AssetDatabase.IsValidFolder("Assets/Editor"))
                        AssetDatabase.CreateFolder("Assets", "Editor");
                    AssetDatabase.CreateAsset(catalog, SavenSaveCatalog.AssetPath);
                }
            }
            catch (Exception error)
            {
                Debug.LogWarning($"Saven could not update {SavenSaveCatalog.AssetPath}: {error.Message}");
            }
            finally
            {
                if (catalog != null && !AssetDatabase.Contains(catalog))
                    UnityEngine.Object.DestroyImmediate(catalog);
            }
        }
    }
}
