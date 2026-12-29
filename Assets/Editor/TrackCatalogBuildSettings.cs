using System.Collections.Generic;
using UnityEditor;

// Mete en Build Settings las escenas de todos los circuitos de TrackCatalog (y el menú) si faltan, cada vez que se
// compilan los scripts. Así un circuito nuevo se puede elegir en el menú sin tener que añadirlo a mano.
[InitializeOnLoad]
public static class TrackCatalogBuildSettings
{
    static TrackCatalogBuildSettings()
    {
        EditorApplication.delayCall += EnsureScenes;
    }

    [MenuItem("Grip/Circuitos/Añadir circuitos a Build Settings")]
    public static void EnsureScenes()
    {
        List<EditorBuildSettingsScene> scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        List<string> added = new List<string>();
        List<string> wanted = new List<string> { "MainMenu" };
        foreach (TrackCatalog.Track track in TrackCatalog.All)
        {
            wanted.Add(track.SceneName);
        }

        foreach (string sceneName in wanted)
        {
            string path = $"Assets/Scenes/{sceneName}.unity";
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null)
            {
                continue;
            }

            int existing = scenes.FindIndex(s => s.path == path);
            if (existing >= 0)
            {
                if (!scenes[existing].enabled)
                {
                    scenes[existing] = new EditorBuildSettingsScene(path, true);
                    added.Add(sceneName);
                }

                continue;
            }

            scenes.Add(new EditorBuildSettingsScene(path, true));
            added.Add(sceneName);
        }

        if (added.Count > 0)
        {
            EditorBuildSettings.scenes = scenes.ToArray();
            UnityEngine.Debug.Log("Escenas añadidas a Build Settings: " + string.Join(", ", added));
        }
    }
}
