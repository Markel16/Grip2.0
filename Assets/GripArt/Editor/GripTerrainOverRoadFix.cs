using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Busca y arregla los sitios donde el césped (malla "Terreno") queda por encima del asfalto o del pit lane y lo tapa
// (pasa en tramos con cuesta o donde el terreno tiene triángulos grandes: entre dos vértices el terreno sube más que
// la pista). Lanza un rayo desde arriba en cada punto del asfalto (vértices y centros de triángulo); si lo primero que
// toca es el terreno, baja esos vértices del terreno 2,5 cm por debajo del asfalto. Repite hasta que no quede ninguno.
// También vale para la grava. Hace copia de las escenas en CopiasDeSeguridad/Terreno.
public static class GripTerrainOverRoadFix
{
    private const float Below = 0.025f;
    private static readonly string[] Circuits = { "Assets/Scenes/Circuito3.unity", "Assets/Scenes/Circuito4.unity" };

    [MenuItem("Grip/Circuitos/Quitar césped que tapa el asfalto (Circuito3 y Circuito4)")]
    private static void FixAll()
    {
        if (EditorApplication.isPlaying)
        {
            EditorUtility.DisplayDialog("Césped y asfalto", "Sal de Play primero.", "Vale");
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

            string backup = Path.Combine(Path.GetDirectoryName(Application.dataPath), "CopiasDeSeguridad", "Terreno");
            Directory.CreateDirectory(backup);
            File.Copy(path, Path.Combine(backup, System.DateTime.Now.ToString("yyyyMMdd_HHmmss_") + Path.GetFileName(path)), true);
            Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            report.Add(Path.GetFileNameWithoutExtension(path) + ": " + Fix(scene));
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        if (!string.IsNullOrEmpty(current))
        {
            EditorSceneManager.OpenScene(current, OpenSceneMode.Single);
        }

        string text = string.Join("\n", report);
        Debug.Log("[Terreno]\n" + text);
        EditorUtility.DisplayDialog("Césped y asfalto", text + "\n\nCopia de cada escena en CopiasDeSeguridad/Terreno.", "Vale");
    }

    internal static string Fix(Scene scene)
    {
        MeshFilter terrain = null;
        List<MeshFilter> covers = new List<MeshFilter>();
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null)
                {
                    continue;
                }

                if (filter.name == "Terreno")
                {
                    terrain = filter;
                }
                else if (filter.name.StartsWith("Asfalto") || filter.name == "Pit lane" || filter.name.StartsWith("Grava") || filter.name.StartsWith("Pianos")
                    || (filter.transform.parent != null && filter.transform.parent.name == "Pianos"))
                {
                    covers.Add(filter);
                }
            }
        }

        MeshCollider terrainCollider = terrain != null ? terrain.GetComponent<MeshCollider>() : null;
        if (terrain == null || terrainCollider == null || covers.Count == 0)
        {
            return "no hay 'Terreno' con colisión o no hay asfalto. No se ha cambiado nada.";
        }

        // Puntos a comprobar: vértices y centros de triángulo del asfalto, pit lane, grava y pianos (solo caras de arriba).
        List<Vector3> points = new List<Vector3>();
        foreach (MeshFilter filter in covers)
        {
            Vector3[] v = filter.sharedMesh.vertices;
            int[] t = filter.sharedMesh.triangles;
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                Vector3 a = filter.transform.TransformPoint(v[t[i]]), b = filter.transform.TransformPoint(v[t[i + 1]]), c = filter.transform.TransformPoint(v[t[i + 2]]);
                if (Vector3.Cross(b - a, c - a).normalized.y < 0.7f)
                {
                    continue;
                }

                points.Add(a);
                points.Add((a + b + c) / 3f);
                points.Add((a + b) * 0.5f);
            }
        }

        Mesh mesh = terrain.sharedMesh;
        Undo.RecordObject(mesh, "Quitar césped que tapa el asfalto");
        Vector3[] vertices = mesh.vertices;
        int[] triangles = mesh.triangles;
        Matrix4x4 toWorld = terrain.transform.localToWorldMatrix, toLocal = terrain.transform.worldToLocalMatrix;
        HashSet<int> changed = new HashSet<int>();
        List<Vector3> problems = new List<Vector3>();
        int firstPassProblems = 0;
        for (int pass = 0; pass < 6; pass++)
        {
            Physics.SyncTransforms();
            int found = 0;
            foreach (Vector3 p in points)
            {
                // El terreno en la vertical del punto: si está por encima del asfalto (menos de 'Below' por debajo), se baja.
                Ray ray = new Ray(new Vector3(p.x, p.y + 2f, p.z), Vector3.down);
                if (!terrainCollider.Raycast(ray, out RaycastHit hit, 4f) || hit.point.y < p.y - 0.006f || hit.triangleIndex < 0)
                {
                    continue;
                }

                found++;
                if (pass == 0 && problems.Count < 400)
                {
                    problems.Add(p);
                }

                for (int k = 0; k < 3; k++)
                {
                    int index = triangles[hit.triangleIndex * 3 + k];
                    Vector3 w = toWorld.MultiplyPoint3x4(vertices[index]);
                    float target = p.y - Below;
                    if (w.y > target)
                    {
                        w.y = target;
                        vertices[index] = toLocal.MultiplyPoint3x4(w);
                        changed.Add(index);
                    }
                }
            }

            if (pass == 0)
            {
                firstPassProblems = found;
            }

            if (found == 0)
            {
                break;
            }

            mesh.vertices = vertices;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            terrainCollider.sharedMesh = null;
            terrainCollider.sharedMesh = mesh;
        }

        EditorUtility.SetDirty(mesh);
        EditorUtility.SetDirty(terrainCollider);

        // Dónde estaba el problema (agrupado en zonas de 20 m) para poder ir a verlo.
        Dictionary<Vector2Int, int> zones = new Dictionary<Vector2Int, int>();
        foreach (Vector3 p in problems)
        {
            Vector2Int key = new Vector2Int(Mathf.RoundToInt(p.x / 20f), Mathf.RoundToInt(p.z / 20f));
            zones[key] = zones.TryGetValue(key, out int n) ? n + 1 : 1;
        }

        List<string> where = new List<string>();
        foreach (KeyValuePair<Vector2Int, int> zone in zones)
        {
            where.Add($"({zone.Key.x * 20}, {zone.Key.y * 20}): {zone.Value}");
        }

        if (where.Count > 0)
        {
            Debug.Log($"[Terreno] {scene.name}: zonas donde el césped tapaba el asfalto (x, z): " + string.Join("; ", where));
        }

        return firstPassProblems == 0
            ? $"el césped no tapa el asfalto en ningún sitio ({points.Count} puntos comprobados)."
            : $"{firstPassProblems} puntos del asfalto/grava estaban tapados por el césped en {zones.Count} zonas; {changed.Count} vértices del terreno bajados.";
    }
}
