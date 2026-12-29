using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

// Líneas blancas pintadas en los dos bordes del asfalto, como las que tenían Circuito 1 y 2 (las piezas de Kenney).
// Una por lado, continua, 20 cm de ancho y a 10 cm del borde; en el lado del pit lane, donde ya está la línea
// discontinua de la entrada a boxes, no se pinta. Vista de cerca tiene algo de desgaste (tramos un poco más grises).
// Malla en Assets/GripArt/Generated/Lineas/<escena>; material con desplazamiento de profundidad (no parpadea).
// Se puede repetir: rehace "Líneas GripArt".
public static class GripTrackLines
{
    private const string RootName = "Líneas GripArt";
    private const string Folder = "Assets/GripArt/Generated/Lineas";
    private const float LineWidth = 0.2f;
    private const float FromEdge = 0.1f;

    private static readonly string[] Generated =
    {
        "Assets/Scenes/CircuitoHungria.unity",
        "Assets/Scenes/CircuitoMonaco.unity",
    };

    private static readonly string[] OlderGenerated =
    {
        "Assets/Scenes/Circuito3.unity",
        "Assets/Scenes/Circuito4.unity",
    };

    [MenuItem("Grip/Circuitos/Pintar líneas blancas del borde (escena abierta)")]
    private static void PaintOpenScene()
    {
        Scene scene = SceneManager.GetActiveScene();
        string message = Paint(scene);
        EditorSceneManager.MarkSceneDirty(scene);
        Debug.Log($"[GripArt] Líneas ({scene.name}): {message}");
    }

    [MenuItem("Grip/Circuitos/Pintar líneas blancas del borde (Hungría y Mónaco)")]
    private static void PaintNew() => PaintScenes(Generated);

    [MenuItem("Grip/Circuitos/Pintar líneas blancas del borde (Circuito3 y Circuito4)")]
    private static void PaintOld() => PaintScenes(OlderGenerated);

    private static void PaintScenes(string[] paths)
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            return;
        }

        string current = SceneManager.GetActiveScene().path;
        List<string> lines = new List<string>();
        foreach (string path in paths)
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null)
            {
                continue;
            }

            Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            lines.Add(scene.name + ": " + Paint(scene));
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        if (!string.IsNullOrEmpty(current) && current != SceneManager.GetActiveScene().path)
        {
            EditorSceneManager.OpenScene(current, OpenSceneMode.Single);
        }

        Debug.Log("[GripArt] Líneas blancas:\n" + string.Join("\n", lines));
    }

    internal static string Paint(Scene scene)
    {
        if (!GripUrbanCircuit.ReadTrackData(scene, out Vector3[] centre, out Vector3[] right, out float half, out bool[] inPit, out int pitSide))
        {
            return "no hay mallas 'Asfalto N' (no es un circuito generado). No se ha cambiado nada.";
        }

        foreach (GameObject rootObject in scene.GetRootGameObjects())
        {
            if (rootObject.name == RootName)
            {
                Object.DestroyImmediate(rootObject);
            }
        }

        int n = centre.Length;
        int Wrap(int i) => ((i % n) + n) % n;
        Material paint = PaintMaterial();
        List<Vector3> v = new List<Vector3>();
        List<Vector3> normals = new List<Vector3>();
        List<Color> colors = new List<Color>();
        List<int> tris = new List<int>();
        float inner = half - FromEdge - LineWidth, outer = half - FromEdge;
        int painted = 0;
        foreach (int side in new[] { -1, 1 })
        {
            int previousA = -1, previousB = -1;
            for (int i = 0; i <= n; i++)
            {
                int w = Wrap(i);
                // En el lado del pit lane manda la línea discontinua de boxes (la pinta SplineCircuitBuilder).
                bool skip = side == pitSide && inPit != null && inPit[Wrap(w - 10)] && inPit[Wrap(w + 10)];
                if (skip)
                {
                    previousA = previousB = -1;
                    continue;
                }

                float wear = Mathf.PerlinNoise(w * 0.07f + side * 13.1f, 3.7f);
                Color color = Color.Lerp(new Color(0.95f, 0.95f, 0.92f), new Color(0.78f, 0.78f, 0.76f), Mathf.SmoothStep(0.55f, 0.85f, wear));
                Vector3 lift = Vector3.up * 0.012f;
                Vector3 a = centre[w] + right[w] * side * inner + lift, b = centre[w] + right[w] * side * outer + lift;
                int ia = v.Count;
                v.Add(a); v.Add(b);
                normals.Add(Vector3.up); normals.Add(Vector3.up);
                colors.Add(color); colors.Add(color);
                if (previousA >= 0)
                {
                    // Cara hacia arriba en los dos lados (el orden de los bordes cambia con el lado).
                    if (side > 0)
                    {
                        tris.Add(previousA); tris.Add(ia); tris.Add(previousB);
                        tris.Add(previousB); tris.Add(ia); tris.Add(ia + 1);
                    }
                    else
                    {
                        tris.Add(previousA); tris.Add(previousB); tris.Add(ia);
                        tris.Add(previousB); tris.Add(ia + 1); tris.Add(ia);
                    }

                    painted++;
                }

                previousA = ia;
                previousB = ia + 1;
            }
        }

        Mesh mesh = new Mesh { name = scene.name + " líneas", indexFormat = v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        mesh.SetVertices(v);
        mesh.SetNormals(normals);
        mesh.SetColors(colors);
        mesh.SetUVs(0, new List<Vector2>(new Vector2[v.Count]));
        mesh.SetUVs(1, new List<Vector4>(new Vector4[v.Count]));   // estilo 0 del shader Ciudad: color liso
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        FixWinding(mesh);
        mesh = Save(mesh, scene.name);

        GameObject go = new GameObject(RootName);
        SceneManager.MoveGameObjectToScene(go, scene);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = paint;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
        return $"{painted} m de línea blanca en los bordes (sin tapar la línea de boxes).";
    }

    // Por si algún triángulo quedó mirando hacia abajo: se le da la vuelta.
    private static void FixWinding(Mesh mesh)
    {
        Vector3[] v = mesh.vertices;
        int[] t = mesh.triangles;
        for (int i = 0; i + 2 < t.Length; i += 3)
        {
            if (Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]).y < 0f)
            {
                (t[i + 1], t[i + 2]) = (t[i + 2], t[i + 1]);
            }
        }

        mesh.triangles = t;
    }

    private static Material PaintMaterial()
    {
        EnsureFolder();
        string path = Folder + "/GripArt Pintura de pista.mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        Shader shader = Shader.Find("Universal Render Pipeline/GripArt/Ciudad");
        if (material == null)
        {
            material = new Material(shader) { name = "GripArt Pintura de pista" };
            AssetDatabase.CreateAsset(material, path);
        }

        material.shader = shader;
        material.SetFloat("_OffsetFactor", -1f);
        material.SetFloat("_OffsetUnits", -1f);
        material.enableInstancing = true;
        EditorUtility.SetDirty(material);
        return material;
    }

    private static Mesh Save(Mesh mesh, string sceneName)
    {
        EnsureFolder();
        string path = $"{Folder}/{sceneName} líneas.asset";
        AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(mesh, path);
        return mesh;
    }

    private static void EnsureFolder()
    {
        if (!AssetDatabase.IsValidFolder("Assets/GripArt/Generated"))
        {
            AssetDatabase.CreateFolder("Assets/GripArt", "Generated");
        }

        if (!AssetDatabase.IsValidFolder(Folder))
        {
            AssetDatabase.CreateFolder("Assets/GripArt/Generated", "Lineas");
        }
    }
}
