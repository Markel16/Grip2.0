using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Iguala las alturas del suelo en los circuitos generados (Circuito3, Circuito4): el césped quedaba 12 cm por debajo del
// asfalto y la grava 4 cm, y se veían como planchas levantadas. Esto pega el césped y la grava al borde del asfalto:
//   - césped junto a la pista: 1,5 cm por debajo del asfalto, y vuelve poco a poco a su altura lejos de la pista;
//   - grava: 1,2 cm por debajo del asfalto;
//   - el césped que queda tapado (debajo del asfalto, los pianos o la grava) baja un poco más, para que no asome.
// Solo cambia las mallas de "Terreno" y "Grava ..." (y sus colisiones). No toca el asfalto, los pianos ni la trazada.
// Si vuelves a generar un circuito con SplineCircuitBuilder, ejecuta esto otra vez.
public static class GripGroundHeightFix
{
    private const float GrassBelowRoad = 0.015f;
    private const float GravelBelowRoad = 0.008f;
    private const float HiddenUnderRoad = 0.03f;
    private const float HiddenUnderGravel = 0.04f;
    private const float KerbWidth = 1.1f;
    private const float BlendStart = 4f;     // metros desde el borde del asfalto en los que el césped está pegado a él
    private const float BlendEnd = 22f;      // a partir de aquí el terreno queda como estaba
    private const float SearchRadius = 30f;

    private static readonly string[] GeneratedCircuits =
    {
        "Assets/Scenes/Circuito3.unity",
        "Assets/Scenes/Circuito4.unity"
    };

    [MenuItem("Grip/Circuitos/Igualar alturas de asfalto, grava y césped (escena abierta)")]
    private static void FixOpenScene()
    {
        Scene scene = SceneManager.GetActiveScene();
        string result = Fix(scene, true);
        Debug.Log("[Alturas] " + result);
        EditorUtility.DisplayDialog("Igualar alturas", result + "\n\nGuarda la escena para conservarlo (Ctrl+S). Se puede deshacer con Ctrl+Z.", "Vale");
    }

    [MenuItem("Grip/Circuitos/Igualar alturas de asfalto, grava y césped (Circuito3 y Circuito4)")]
    private static void FixAllCircuits()
    {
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
            report.Add(Path.GetFileNameWithoutExtension(path) + ": " + Fix(scene, false));
            EditorSceneManager.SaveScene(scene);
        }

        if (!string.IsNullOrEmpty(current))
        {
            EditorSceneManager.OpenScene(current, OpenSceneMode.Single);
        }

        string text = string.Join("\n", report);
        Debug.Log("[Alturas]\n" + text);
        EditorUtility.DisplayDialog("Igualar alturas", text + "\n\nCopia de cada escena en CopiasDeSeguridad/Alturas.", "Vale");
    }

    private static void Backup(string scenePath)
    {
        string folder = Path.Combine(Path.GetDirectoryName(Application.dataPath), "CopiasDeSeguridad", "Alturas");
        Directory.CreateDirectory(folder);
        string target = Path.Combine(folder, System.DateTime.Now.ToString("yyyyMMdd_HHmmss_") + Path.GetFileName(scenePath));
        File.Copy(scenePath, target, true);
    }

    // ---------- Arreglo ----------
    private sealed class RoadIndex
    {
        private readonly Dictionary<Vector2Int, List<Vector3>> cells = new Dictionary<Vector2Int, List<Vector3>>();
        private const float CellSize = 10f;

        public int Count { get; private set; }

        public void Add(Vector3 p)
        {
            Vector2Int key = Key(p);
            if (!cells.TryGetValue(key, out List<Vector3> list))
            {
                list = new List<Vector3>();
                cells[key] = list;
            }

            list.Add(p);
            Count++;
        }

        private static Vector2Int Key(Vector3 p) => new Vector2Int(Mathf.FloorToInt(p.x / CellSize), Mathf.FloorToInt(p.z / CellSize));

        // Punto del asfalto más cercano en planta, solo entre los que están a una altura parecida (así el tablero de un
        // puente no levanta el terreno que hay debajo).
        public bool Nearest(Vector3 p, float maxHeightDifference, out Vector3 nearest, out float distance)
        {
            nearest = Vector3.zero;
            distance = float.MaxValue;
            Vector2Int center = Key(p);
            int reach = Mathf.CeilToInt(SearchRadius / CellSize);
            float best = float.MaxValue;
            for (int x = -reach; x <= reach; x++)
            {
                for (int z = -reach; z <= reach; z++)
                {
                    if (!cells.TryGetValue(new Vector2Int(center.x + x, center.y + z), out List<Vector3> list))
                    {
                        continue;
                    }

                    foreach (Vector3 q in list)
                    {
                        if (Mathf.Abs(q.y - p.y) > maxHeightDifference)
                        {
                            continue;
                        }

                        float dx = q.x - p.x, dz = q.z - p.z;
                        float d = dx * dx + dz * dz;
                        if (d < best)
                        {
                            best = d;
                            nearest = q;
                        }
                    }
                }
            }

            if (best == float.MaxValue)
            {
                return false;
            }

            distance = Mathf.Sqrt(best);
            return distance <= SearchRadius;
        }
    }

    internal static string Fix(Scene scene, bool undoable)
    {
        List<MeshFilter> roads = new List<MeshFilter>();
        List<MeshFilter> gravels = new List<MeshFilter>();
        List<MeshFilter> kerbs = new List<MeshFilter>();
        MeshFilter terrain = null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                string name = filter.gameObject.name;
                if (filter.sharedMesh == null)
                {
                    continue;
                }

                if (name.StartsWith("Asfalto") || name == "Pit lane")
                {
                    roads.Add(filter);
                }
                else if (name.StartsWith("Grava"))
                {
                    gravels.Add(filter);
                }
                else if (name.StartsWith("Pianos") || (filter.transform.parent != null && filter.transform.parent.name == "Pianos"))
                {
                    kerbs.Add(filter);
                }
                else if (name == "Terreno")
                {
                    terrain = filter;
                }
            }
        }

        if (roads.Count == 0 || terrain == null)
        {
            return "no es un circuito generado (no hay 'Asfalto' y 'Terreno'). No se ha cambiado nada.";
        }

        RoadIndex road = new RoadIndex();
        foreach (MeshFilter filter in roads)
        {
            foreach (Vector3 v in filter.sharedMesh.vertices)
            {
                road.Add(filter.transform.TransformPoint(v));
            }
        }

        // Huellas (en planta) de lo que tapa el césped: asfalto, pit lane, pianos y grava.
        List<MeshFilter> roadAndKerbs = new List<MeshFilter>(roads);
        roadAndKerbs.AddRange(kerbs);
        Footprint roadCovers = new Footprint(roadAndKerbs);
        Footprint gravelCovers = new Footprint(gravels);

        int gravelVertices = 0;
        foreach (MeshFilter filter in gravels)
        {
            gravelVertices += Reshape(filter, undoable, (world) =>
            {
                if (!road.Nearest(world, 1.5f, out Vector3 edge, out _))
                {
                    return world.y;
                }

                return edge.y - GravelBelowRoad;
            });
        }

        int terrainVertices = Reshape(terrain, undoable, (world) =>
        {
            if (!road.Nearest(world, 1.5f, out Vector3 edge, out float distance))
            {
                return world.y;
            }

            if (roadCovers.Contains(world, 0.3f) || distance < KerbWidth * 0.8f)
            {
                return edge.y - HiddenUnderRoad;
            }

            // Con margen: los triángulos del terreno son de 5 m y no deben asomar por encima del borde de la grava.
            if (gravelCovers.Contains(world, 2.5f))
            {
                return edge.y - GravelBelowRoad - HiddenUnderGravel;
            }

            float flush = edge.y - GrassBelowRoad;
            float t = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(BlendStart, BlendEnd, distance));
            return Mathf.Lerp(flush, world.y, t);
        });

        if (undoable && !Application.isPlaying)
        {
            EditorSceneManager.MarkSceneDirty(scene);
        }

        return $"césped ajustado en {terrainVertices} puntos y grava en {gravelVertices} puntos (asfalto de {road.Count} puntos como referencia).";
    }

    // Huella en planta (XZ) de unas mallas: ¿un punto queda debajo de alguno de sus triángulos, o a menos de 'margin'?
    private sealed class Footprint
    {
        private const float CellSize = 8f;
        private readonly List<(Vector2 a, Vector2 b, Vector2 c)> triangles = new List<(Vector2, Vector2, Vector2)>();
        private readonly Dictionary<Vector2Int, List<int>> cells = new Dictionary<Vector2Int, List<int>>();

        public Footprint(List<MeshFilter> filters)
        {
            foreach (MeshFilter filter in filters)
            {
                Mesh mesh = filter.sharedMesh;
                Vector3[] v = mesh.vertices;
                int[] t = mesh.triangles;
                for (int i = 0; i + 2 < t.Length; i += 3)
                {
                    Vector3 p0 = filter.transform.TransformPoint(v[t[i]]);
                    Vector3 p1 = filter.transform.TransformPoint(v[t[i + 1]]);
                    Vector3 p2 = filter.transform.TransformPoint(v[t[i + 2]]);
                    // Solo caras casi horizontales (no los costados de los pianos).
                    if (Mathf.Abs(Vector3.Cross(p1 - p0, p2 - p0).normalized.y) < 0.5f)
                    {
                        continue;
                    }

                    int index = triangles.Count;
                    triangles.Add((new Vector2(p0.x, p0.z), new Vector2(p1.x, p1.z), new Vector2(p2.x, p2.z)));
                    Vector2 min = Vector2.Min(Vector2.Min(triangles[index].a, triangles[index].b), triangles[index].c);
                    Vector2 max = Vector2.Max(Vector2.Max(triangles[index].a, triangles[index].b), triangles[index].c);
                    for (int x = Mathf.FloorToInt((min.x - 3f) / CellSize); x <= Mathf.FloorToInt((max.x + 3f) / CellSize); x++)
                    {
                        for (int z = Mathf.FloorToInt((min.y - 3f) / CellSize); z <= Mathf.FloorToInt((max.y + 3f) / CellSize); z++)
                        {
                            Vector2Int key = new Vector2Int(x, z);
                            if (!cells.TryGetValue(key, out List<int> list))
                            {
                                list = new List<int>();
                                cells[key] = list;
                            }

                            list.Add(index);
                        }
                    }
                }
            }
        }

        public bool Contains(Vector3 world, float margin)
        {
            Vector2 p = new Vector2(world.x, world.z);
            if (!cells.TryGetValue(new Vector2Int(Mathf.FloorToInt(p.x / CellSize), Mathf.FloorToInt(p.y / CellSize)), out List<int> list))
            {
                return false;
            }

            foreach (int index in list)
            {
                (Vector2 a, Vector2 b, Vector2 c) = triangles[index];
                if (Inside(p, a, b, c) || SegmentDistance(p, a, b) < margin || SegmentDistance(p, b, c) < margin || SegmentDistance(p, c, a) < margin)
                {
                    return true;
                }
            }

            return false;
        }

        private static float Cross(Vector2 o, Vector2 a, Vector2 b) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);

        private static bool Inside(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = Cross(p, a, b), d2 = Cross(p, b, c), d3 = Cross(p, c, a);
            bool negative = d1 < 0f || d2 < 0f || d3 < 0f;
            bool positive = d1 > 0f || d2 > 0f || d3 > 0f;
            return !(negative && positive);
        }

        private static float SegmentDistance(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-6f));
            return Vector2.Distance(p, a + ab * t);
        }
    }

    // Cambia la altura de cada vértice (en coordenadas del mundo) y actualiza normales y colisión.
    private static int Reshape(MeshFilter filter, bool undoable, System.Func<Vector3, float> newHeight)
    {
        Mesh mesh = filter.sharedMesh;
        if (undoable)
        {
            Undo.RecordObject(mesh, "Igualar alturas del suelo");
        }

        Vector3[] vertices = mesh.vertices;
        int changed = 0;
        Transform t = filter.transform;
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 world = t.TransformPoint(vertices[i]);
            float y = newHeight(world);
            if (Mathf.Abs(y - world.y) > 0.0005f)
            {
                world.y = y;
                vertices[i] = t.InverseTransformPoint(world);
                changed++;
            }
        }

        if (changed == 0)
        {
            return 0;
        }

        mesh.vertices = vertices;
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        EditorUtility.SetDirty(mesh);

        MeshCollider collider = filter.GetComponent<MeshCollider>();
        if (collider != null)
        {
            if (undoable)
            {
                Undo.RecordObject(collider, "Igualar alturas del suelo");
            }

            collider.sharedMesh = null;
            collider.sharedMesh = mesh;
        }

        return changed;
    }
}
