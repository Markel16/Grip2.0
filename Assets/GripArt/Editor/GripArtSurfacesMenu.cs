using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Menú para ver el suelo de GripArt también fuera de Play (en Play se pone solo). Crea los materiales en
// Assets/GripArt/Materiales (puedes retocarlos ahí: escala de la textura, brillo, profundidad de los surcos...) y los pone
// en la escena abierta. Se puede deshacer con Ctrl+Z.
public static class GripArtSurfacesMenu
{
    private const string MaterialFolder = "Assets/GripArt/Materiales";

    [MenuItem("Grip/Arte/Poner suelo GripArt en la escena abierta (asfalto, grava, césped)")]
    private static void ApplyToOpenScene()
    {
        Scene scene = SceneManager.GetActiveScene();
        Undo.IncrementCurrentGroup();
        Undo.SetCurrentGroupName("Poner suelo GripArt");
        int group = Undo.GetCurrentGroup();
        int changed = GripArtSurfaces.ApplyToScene(scene, GetOrCreateMaterial, renderer => Undo.RecordObject(renderer, "Poner suelo GripArt"));
        Undo.CollapseUndoOperations(group);
        if (changed > 0)
        {
            EditorSceneManager.MarkSceneDirty(scene);
        }

        EditorUtility.DisplayDialog("Suelo GripArt",
            changed > 0
                ? $"{changed} materiales cambiados en '{scene.name}'.\nLos materiales están en {MaterialFolder}. La hierba y las marcas de las ruedas se ven al darle a Play."
                : "No había materiales de suelo que cambiar (o ya eran de GripArt).",
            "OK");
    }

    [MenuItem("Grip/Arte/Actualizar materiales de suelo GripArt")]
    private static void RefreshMaterials()
    {
        foreach (GripSurfaceKind kind in System.Enum.GetValues(typeof(GripSurfaceKind)))
        {
            if (kind == GripSurfaceKind.None)
            {
                continue;
            }

            Material material = AssetDatabase.LoadAssetAtPath<Material>(PathFor(kind));
            if (material != null)
            {
                GripArtSurfaces.Configure(material, kind);
                EditorUtility.SetDirty(material);
            }
        }

        AssetDatabase.SaveAssets();
        Debug.Log("[GripArt] Materiales de suelo restablecidos a los valores de GripArt.");
    }

    private static Material GetOrCreateMaterial(GripSurfaceKind kind)
    {
        string path = PathFor(kind);
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material != null)
        {
            return material;
        }

        material = GripArtSurfaces.CreateMaterial(kind);
        if (material == null)
        {
            return null;
        }

        if (!AssetDatabase.IsValidFolder(MaterialFolder))
        {
            AssetDatabase.CreateFolder("Assets/GripArt", "Materiales");
        }

        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    private static string PathFor(GripSurfaceKind kind)
    {
        string file;
        switch (kind)
        {
            case GripSurfaceKind.Asphalt: file = "road (GripArt)"; break;
            case GripSurfaceKind.PitAsphalt: file = "asfaltoBoxes road (GripArt)"; break;
            case GripSurfaceKind.Concrete: file = "grey (GripArt)"; break;
            case GripSurfaceKind.Gravel: file = "sand grava (GripArt)"; break;
            default: file = "grass (GripArt)"; break;
        }

        return Path.Combine(MaterialFolder, file + ".mat").Replace('\\', '/');
    }
}
