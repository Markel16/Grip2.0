using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

// Densifica las mallas de grava de los circuitos generados ("Grava ..."), para que los surcos de las ruedas se hundan de
// verdad (el shader GripArt/Suelo mueve los vértices con el mapa de rastro; con pocos vértices el surco no se ve).
// Parte los triángulos cuyos lados miden más de MaxEdge metros, sin dejar grietas (los lados compartidos se parten igual
// en los dos triángulos). Solo cambia la malla que se dibuja (MeshFilter); la colisión sigue siendo la original.
// Las mallas nuevas se guardan en Assets/GripArt/Generated/Grava. Si vuelves a generar un circuito, ejecútalo otra vez.
public static class GripGravelDensify
{
    private const float MaxEdge = 0.3f;
    private const int MaxVertices = 1500000;
    private const string OutputFolder = "Assets/GripArt/Generated/Grava";

    private static readonly string[] GeneratedCircuits =
    {
        "Assets/Scenes/Circuito3.unity",
        "Assets/Scenes/Circuito4.unity"
    };

    [MenuItem("Grip/Circuitos/Densificar grava para surcos profundos (escena abierta)")]
    private static void DensifyOpenScene()
    {
        if (EditorApplication.isPlaying)
        {
            EditorUtility.DisplayDialog("Densificar grava", "Sal de Play primero.", "Vale");
            return;
        }

        Scene scene = SceneManager.GetActiveScene();
        string result = Densify(scene);
        EditorSceneManager.MarkSceneDirty(scene);
        Debug.Log("[Grava] " + result);
        EditorUtility.DisplayDialog("Densificar grava", result + "\n\nGuarda la escena para conservarlo (Ctrl+S).", "Vale");
    }

    [MenuItem("Grip/Circuitos/Densificar grava para surcos profundos (Circuito3 y Circuito4)")]
    private static void DensifyAllCircuits()
    {
        if (EditorApplication.isPlaying)
        {
            EditorUtility.DisplayDialog("Densificar grava", "Sal de Play primero.", "Vale");
            return;
        }

        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            return;
        }

        string current = SceneManager.GetActiveScene().path;
        List<string> report = new List<string>();
        foreach (string path in GeneratedCircuits)
        {
            if (!File.Exists(path))
            {
                continue;
            }

            Backup(path);
            Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            report.Add(Path.GetFileNameWithoutExtension(path) + ": " + Densify(scene));
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        AssetDatabase.SaveAssets();
        if (!string.IsNullOrEmpty(current))
        {
            EditorSceneManager.OpenScene(current, OpenSceneMode.Single);
        }

        string text = string.Join("\n", report);
        Debug.Log("[Grava]\n" + text);
        EditorUtility.DisplayDialog("Densificar grava", text + "\n\nCopia de cada escena en CopiasDeSeguridad/Grava.", "Vale");
    }

    private static void Backup(string scenePath)
    {
        string folder = Path.Combine(Path.GetDirectoryName(Application.dataPath), "CopiasDeSeguridad", "Grava");
        Directory.CreateDirectory(folder);
        string target = Path.Combine(folder, System.DateTime.Now.ToString("yyyyMMdd_HHmmss_") + Path.GetFileName(scenePath));
        File.Copy(scenePath, target, true);
    }

    internal static string Densify(Scene scene)
    {
        if (!AssetDatabase.IsValidFolder("Assets/GripArt/Generated"))
        {
            AssetDatabase.CreateFolder("Assets/GripArt", "Generated");
        }

        if (!AssetDatabase.IsValidFolder(OutputFolder))
        {
            AssetDatabase.CreateFolder("Assets/GripArt/Generated", "Grava");
        }

        int meshes = 0, before = 0, after = 0;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!filter.name.StartsWith("Grava") || filter.sharedMesh == null)
                {
                    continue;
                }

                Mesh source = filter.sharedMesh;
                Vector3 scale = filter.transform.lossyScale;
                float maxScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z), 1e-4f);
                Mesh dense = Subdivide(source, MaxEdge / maxScale);
                if (dense == null)
                {
                    continue; // ya era densa
                }

                string file = $"{OutputFolder}/{scene.name}_{Safe(filter.name)}_{meshes:00}.asset";
                Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(file);
                if (existing != null)
                {
                    EditorUtility.CopySerialized(dense, existing);
                    Object.DestroyImmediate(dense);
                    dense = existing;
                }
                else
                {
                    AssetDatabase.CreateAsset(dense, file);
                }

                before += source.vertexCount;
                after += dense.vertexCount;
                filter.sharedMesh = dense;
                EditorUtility.SetDirty(filter);
                meshes++;
            }
        }

        return meshes == 0
            ? "no hay mallas 'Grava' que densificar (o ya lo estaban)."
            : $"{meshes} mallas de grava, {before} → {after} vértices (lados de {MaxEdge * 100f:0} cm como máximo).";
    }

    // ---------- Subdivisión sin grietas ----------

    private struct Vertex
    {
        public Vector3 Position;
        public Vector3 Normal;
        public Vector2 Uv;
        public Color Color;

        public static Vertex Mid(Vertex a, Vertex b) => new Vertex
        {
            Position = (a.Position + b.Position) * 0.5f,
            Normal = (a.Normal + b.Normal).normalized,
            Uv = (a.Uv + b.Uv) * 0.5f,
            Color = Color.Lerp(a.Color, b.Color, 0.5f),
        };
    }

    private static Mesh Subdivide(Mesh source, float maxEdge)
    {
        List<Vertex> vertices = new List<Vertex>(source.vertexCount * 8);
        Vector3[] positions = source.vertices;
        Vector3[] normals = source.normals;
        Vector2[] uvs = source.uv;
        Color[] colors = source.colors;
        bool hasNormals = normals.Length == positions.Length;
        bool hasUv = uvs.Length == positions.Length;
        bool hasColors = colors.Length == positions.Length;
        for (int i = 0; i < positions.Length; i++)
        {
            vertices.Add(new Vertex
            {
                Position = positions[i],
                Normal = hasNormals ? normals[i] : Vector3.up,
                Uv = hasUv ? uvs[i] : Vector2.zero,
                Color = hasColors ? colors[i] : Color.white,
            });
        }

        List<List<int>> submeshes = new List<List<int>>();
        for (int s = 0; s < source.subMeshCount; s++)
        {
            submeshes.Add(new List<int>(source.GetTriangles(s)));
        }

        float maxSqr = maxEdge * maxEdge;
        bool changedAny = false;
        for (int round = 0; round < 12; round++)
        {
            Dictionary<long, int> midpoints = new Dictionary<long, int>();
            int Mark(int a, int b)
            {
                if ((vertices[a].Position - vertices[b].Position).sqrMagnitude <= maxSqr)
                {
                    return -1;
                }

                long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                if (!midpoints.TryGetValue(key, out int index))
                {
                    index = vertices.Count;
                    vertices.Add(Vertex.Mid(vertices[a], vertices[b]));
                    midpoints[key] = index;
                }

                return index;
            }

            // Primero se marcan todos los lados largos (compartidos por los triángulos vecinos)...
            foreach (List<int> triangles in submeshes)
            {
                for (int t = 0; t < triangles.Count; t += 3)
                {
                    Mark(triangles[t], triangles[t + 1]);
                    Mark(triangles[t + 1], triangles[t + 2]);
                    Mark(triangles[t + 2], triangles[t]);
                }
            }

            if (midpoints.Count == 0)
            {
                break;
            }

            changedAny = true;
            if (vertices.Count > MaxVertices)
            {
                Debug.LogWarning("[Grava] Malla demasiado grande para densificarla más: " + source.name);
                break;
            }

            int Get(int a, int b)
            {
                long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                return midpoints.TryGetValue(key, out int index) ? index : -1;
            }

            // ...y luego cada triángulo se parte según cuántos de sus lados se han partido (1, 2 o 3).
            for (int s = 0; s < submeshes.Count; s++)
            {
                List<int> triangles = submeshes[s];
                List<int> result = new List<int>(triangles.Count * 4);
                for (int t = 0; t < triangles.Count; t += 3)
                {
                    int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                    int ab = Get(a, b), bc = Get(b, c), ca = Get(c, a);
                    int marked = (ab >= 0 ? 1 : 0) + (bc >= 0 ? 1 : 0) + (ca >= 0 ? 1 : 0);
                    if (marked == 0)
                    {
                        result.Add(a); result.Add(b); result.Add(c);
                        continue;
                    }

                    if (marked == 3)
                    {
                        Add(result, a, ab, ca); Add(result, ab, b, bc); Add(result, ca, bc, c); Add(result, ab, bc, ca);
                        continue;
                    }

                    // Gira el triángulo para que el caso quede siempre igual (mismo sentido de giro).
                    for (int r = 0; r < 3 && !(marked == 1 ? ab >= 0 : (ab >= 0 && bc >= 0)); r++)
                    {
                        (a, b, c) = (b, c, a);
                        (ab, bc, ca) = (bc, ca, ab);
                    }

                    if (marked == 1)
                    {
                        Add(result, a, ab, c); Add(result, ab, b, c);
                    }
                    else
                    {
                        Add(result, ab, b, bc);
                        // El cuadrilátero a-ab-bc-c, por su diagonal más corta.
                        if ((vertices[a].Position - vertices[bc].Position).sqrMagnitude < (vertices[ab].Position - vertices[c].Position).sqrMagnitude)
                        {
                            Add(result, a, ab, bc); Add(result, a, bc, c);
                        }
                        else
                        {
                            Add(result, a, ab, c); Add(result, ab, bc, c);
                        }
                    }
                }

                submeshes[s] = result;
            }
        }

        if (!changedAny)
        {
            return null;
        }

        Mesh mesh = new Mesh { name = source.name + " (densa)" };
        mesh.indexFormat = vertices.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        Vector3[] p = new Vector3[vertices.Count];
        Vector3[] n = new Vector3[vertices.Count];
        Vector2[] uv = new Vector2[vertices.Count];
        Color[] col = new Color[vertices.Count];
        for (int i = 0; i < vertices.Count; i++)
        {
            p[i] = vertices[i].Position;
            n[i] = vertices[i].Normal;
            uv[i] = vertices[i].Uv;
            col[i] = vertices[i].Color;
        }

        mesh.vertices = p;
        mesh.normals = n;
        if (hasUv)
        {
            mesh.uv = uv;
        }

        if (hasColors)
        {
            mesh.colors = col;
        }

        mesh.subMeshCount = submeshes.Count;
        for (int s = 0; s < submeshes.Count; s++)
        {
            mesh.SetTriangles(submeshes[s], s, false);
        }

        mesh.RecalculateBounds();
        // Margen vertical para que los surcos y los rebordes no se recorten al dibujar.
        Bounds bounds = mesh.bounds;
        bounds.Expand(new Vector3(0f, 0.6f, 0f));
        mesh.bounds = bounds;
        return mesh;
    }

    private static string Safe(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(c, '_');
        }

        return name.Replace(' ', '_');
    }

    private static void Add(List<int> list, int a, int b, int c)
    {
        list.Add(a); list.Add(b); list.Add(c);
    }
}
