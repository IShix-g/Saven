#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace Saven.Tests
{
    public static class ViewerPreviewFixtureWindow
    {
        const string _sceneGuid = "cc471db8b673644289cbe123d4b082cb";

        [MenuItem("Window/Saven/Viewer Preview Sample")]
        static void Open()
        {
            try
            {
                // Package Manager imports sample assets under a versioned folder.
                var scenePath = AssetDatabase.GUIDToAssetPath(_sceneGuid);
                if (string.IsNullOrEmpty(scenePath))
                    throw new InvalidOperationException("Import the ViewerPreview sample to open its scene.");

                if (SceneManager.GetActiveScene().path != scenePath)
                {
                    if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                        return;
                    EditorSceneManager.OpenScene(scenePath);
                }

                var store = ViewerPreviewFixture.CreateStore();
                if (!File.Exists(store.FilePath))
                    store.Save(new ViewerPreviewFixture.Model());

                EditorApplication.ExecuteMenuItem("Window/Saven/Save File Viewer");
            }
            catch (Exception error)
            {
                EditorUtility.DisplayDialog("Viewer Preview Sample", error.Message, "OK");
            }
        }

        [MenuItem("Window/Saven/Viewer Preview Sample", true)]
        static bool CanOpen() => !EditorApplication.isPlayingOrWillChangePlaymode;
    }
}
#endif
