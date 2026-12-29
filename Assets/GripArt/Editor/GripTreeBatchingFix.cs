using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Quita "Batching Static" a los árboles de los circuitos. Con static batching Unity junta todas las mallas en una al
// darle a Play y cada árbol pierde su posición propia; el shader de viento (GripArt/ArbolViento) la necesita para saber
// dónde está la base del árbol (que no se mueve) y cuánto se dobla la copa. Los árboles siguen siendo estáticos para
// la luz y la navegación; solo se dibujan por separado (con GPU instancing cuesta muy poco).
public static class GripTreeBatchingFix
{
    private static readonly string[] Circuits =
    {
        "Assets/Scenes/Circuito3.unity",
        "Assets/Scenes/Circuito4.unity"
    };

    [MenuItem("Grip/Circuitos/Árboles sin static batching, para el viento (Circuito3 y Circuito4)")]
    private static void FixAllCircuits()
    {
        if (EditorApplication.isPlaying)
        {
            EditorUtility.DisplayDialog("Árboles y viento", "Sal de Play primero.", "Vale");
            return;
        }

        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            return;
        }

        string current = SceneManager.GetActiveScene().path;
        List<string> report = new List<string>();
        foreach (string path in Circuits)
        {
            if (!File.Exists(path))
            {
                continue;
            }

            string folder = Path.Combine(Path.GetDirectoryName(Application.dataPath), "CopiasDeSeguridad", "Arboles");
            Directory.CreateDirectory(folder);
            File.Copy(path, Path.Combine(folder, System.DateTime.Now.ToString("yyyyMMdd_HHmmss_") + Path.GetFileName(path)), true);

            Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            report.Add(Path.GetFileNameWithoutExtension(path) + ": " + Fix(scene) + " objetos de árbol cambiados");
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        if (!string.IsNullOrEmpty(current))
        {
            EditorSceneManager.OpenScene(current, OpenSceneMode.Single);
        }

        string text = string.Join("\n", report);
        Debug.Log("[Árboles]\n" + text);
        EditorUtility.DisplayDialog("Árboles y viento", text + "\n\nCopia de cada escena en CopiasDeSeguridad/Arboles.", "Vale");
    }

    internal static int Fix(Scene scene)
    {
        int changed = 0;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (!IsTreeOrInsideTree(t))
                {
                    continue;
                }

                StaticEditorFlags flags = GameObjectUtility.GetStaticEditorFlags(t.gameObject);
                if ((flags & StaticEditorFlags.BatchingStatic) == 0)
                {
                    continue;
                }

                GameObjectUtility.SetStaticEditorFlags(t.gameObject, flags & ~StaticEditorFlags.BatchingStatic);
                changed++;
            }
        }

        return changed;
    }

    // El mismo criterio que GripArtStyle: "tree", "pine", "arbol", "pino" como palabra (no "street").
    private static bool IsTreeOrInsideTree(Transform t)
    {
        for (Transform p = t; p != null; p = p.parent)
        {
            string name = p.name.ToLowerInvariant();
            if (System.Text.RegularExpressions.Regex.IsMatch(name, @"(^|[^a-z])(tree|pine|arbol|árbol|pino)"))
            {
                return true;
            }
        }

        return false;
    }
}
