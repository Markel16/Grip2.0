using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

// Convierte un circuito generado (SplineCircuitBuilder) en un circuito urbano estilo Mónaco:
//   - fuera la grava, los muros de hormigón y los árboles; barreras pintadas pegadas a la pista con valla de malla encima;
//   - aceras con bordillo y farolas; las calles de la ciudad (el terreno) pasan a ser asfalto gastado;
//   - puerto al sur: el agua, el muelle de piedra con paseo de baldosas, pantalanes con yates (se mecen) y palmeras;
//   - edificios de 4 a 8 pisos pegados a la acera (fachadas de colores, contraventanas, balcones, toldos, tejados de
//     teja o azoteas), manzanas detrás y alguna torre; montañas al fondo con casitas;
//   - túnel opcional con un hotel encima (en CircuitoMonaco, la curva larga antes de la chicane);
//   - gradas en el paseo del puerto.
// Todo se apoya en el suelo (raycast) y nada tapa la pista: se usa una rejilla de ocupación de 1 m.
// Lee la pista de las mallas "Asfalto N" y el pit lane de la malla "Pit lane" (no hace falta el TrackDef).
// Las mallas se guardan en Assets/GripArt/Generated/Ciudad/<escena>. Se puede volver a ejecutar: rehace "Ciudad GripArt".
public static class GripUrbanCircuit
{
    public sealed class Options
    {
        public bool Tunnel;
        public Vector3 TunnelStart, TunnelEnd;   // en el sentido de la carrera
        public int Seed = 20261229;
    }

    private const string RootName = "Ciudad GripArt";
    private const string Folder = "Assets/GripArt/Generated/Ciudad";
    private const string ModelFolder = "Assets/GripArt/Entorno/";
    private const float KerbWidth = 1.1f;
    private const float BarrierGap = 1.2f;        // del final del piano a la barrera (la trazada abierta de la IA pisa el piano)
    private const float BarrierThickness = 0.5f;
    private const float SidewalkWidth = 3f;
    private const float CoastDistance = 26f;      // del centro de la pista al muelle
    private const float CapWidth = 9.5f;          // paseo de baldosas junto al muelle
    private const float Cell = 1f;

    [MenuItem("Grip/Circuitos/Ambientación urbana estilo Mónaco (escena abierta)")]
    private static void DressOpenScene()
    {
        Scene scene = SceneManager.GetActiveScene();
        if (!EditorUtility.DisplayDialog("Ciudad", $"Convertir {scene.name} en circuito urbano: se quitan la grava, los muros y los árboles, el césped pasa a ser calle, y se añaden barreras, edificios y puerto. ¿Seguir?", "Sí", "Cancelar"))
        {
            return;
        }

        string message = Dress(scene, GripNewCircuits.UrbanOptionsFor(scene.name));
        EditorSceneManager.MarkSceneDirty(scene);
        Debug.Log("[GripArt] Ciudad: " + message);
    }

    // ---------- Datos de la pista ----------

    private sealed class Track
    {
        public Vector3[] C;
        public Vector3[] R;
        public float[] Curv;
        public float Half;
        public int N;
        public bool[] InPit;
        public int PitSide;
        public bool[] InTunnel;
        public Index Index;
        public int Wrap(int i) => ((i % N) + N) % N;
        public int Gap(int a, int b)
        {
            int g = Mathf.Abs(a - b);
            return Mathf.Min(g, N - g);
        }

        public Vector3 Tangent(int i) => Flat(C[Wrap(i + 1)] - C[Wrap(i - 1)]).normalized;

        // Distancia en planta a otra parte de la pista (a más de minGap puntos de 'own').
        public float OtherDistance(Vector3 p, int own, int minGap = 30, float radius = 40f)
        {
            float best = radius;
            foreach (int j in Index.Near(p, radius))
            {
                if (Gap(own, j) <= minGap)
                {
                    continue;
                }

                float d = Flat(C[j] - p).magnitude;
                if (d < best)
                {
                    best = d;
                }
            }

            return best;
        }
    }

    private sealed class Index
    {
        private readonly Dictionary<long, List<int>> cells = new Dictionary<long, List<int>>();
        private readonly float size;

        public Index(Vector3[] points, float size)
        {
            this.size = size;
            for (int i = 0; i < points.Length; i++)
            {
                long key = Key(Mathf.FloorToInt(points[i].x / size), Mathf.FloorToInt(points[i].z / size));
                if (!cells.TryGetValue(key, out List<int> list))
                {
                    list = new List<int>();
                    cells[key] = list;
                }

                list.Add(i);
            }
        }

        private static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;

        public IEnumerable<int> Near(Vector3 p, float radius)
        {
            int x0 = Mathf.FloorToInt((p.x - radius) / size), x1 = Mathf.FloorToInt((p.x + radius) / size);
            int z0 = Mathf.FloorToInt((p.z - radius) / size), z1 = Mathf.FloorToInt((p.z + radius) / size);
            for (int x = x0; x <= x1; x++)
            {
                for (int z = z0; z <= z1; z++)
                {
                    if (cells.TryGetValue(Key(x, z), out List<int> list))
                    {
                        foreach (int i in list)
                        {
                            yield return i;
                        }
                    }
                }
            }
        }
    }

    // Rejilla de 1 m sobre el terreno: distancia a la pista, punto más cercano, "costa" y ocupación.
    private sealed class Field
    {
        public float MinX, MinZ;
        public int Nx, Nz;
        public float[] Dist;
        public int[] Nearest;
        public float[] Coast;     // > 0 = agua del puerto
        public byte[] Occupied;   // 0 libre, 1 prohibido, 2 ocupado por un edificio

        public int Id(int x, int z) => z * Nx + x;
        public Vector3 Point(int x, int z) => new Vector3(MinX + x * Cell, 0f, MinZ + z * Cell);

        public bool ToCell(Vector3 p, out int x, out int z)
        {
            x = Mathf.RoundToInt((p.x - MinX) / GripUrbanCircuit.Cell);
            z = Mathf.RoundToInt((p.z - MinZ) / GripUrbanCircuit.Cell);
            return x >= 0 && z >= 0 && x < Nx && z < Nz;
        }

        public float Sample(float[] values, Vector3 p)
        {
            float fx = Mathf.Clamp((p.x - MinX) / GripUrbanCircuit.Cell, 0f, Nx - 1.001f);
            float fz = Mathf.Clamp((p.z - MinZ) / GripUrbanCircuit.Cell, 0f, Nz - 1.001f);
            int x = (int)fx, z = (int)fz;
            float tx = fx - x, tz = fz - z;
            float a = Mathf.Lerp(values[Id(x, z)], values[Id(x + 1, z)], tx);
            float b = Mathf.Lerp(values[Id(x, z + 1)], values[Id(x + 1, z + 1)], tx);
            return Mathf.Lerp(a, b, tz);
        }

        public float CoastAt(Vector3 p) => Sample(Coast, p);
        public float DistAt(Vector3 p) => Sample(Dist, p);
    }

    // ---------- Mallas con estilo por vértice (ver GripArtCiudad.shader) ----------

    private sealed class MB
    {
        public readonly List<Vector3> V = new List<Vector3>();
        public readonly List<Vector3> N = new List<Vector3>();
        public readonly List<Color> Col = new List<Color>();
        public readonly List<Vector2> UV = new List<Vector2>();
        public readonly List<Vector4> D = new List<Vector4>();
        public readonly List<int>[] T;

        public MB(int submeshes)
        {
            T = new List<int>[submeshes];
            for (int i = 0; i < submeshes; i++)
            {
                T[i] = new List<int>();
            }
        }

        public int Count => V.Count;
        public bool Empty => V.Count == 0;

        private int Add(Vector3 p, Vector3 n, Color c, Vector2 uv, Vector4 d)
        {
            V.Add(p);
            N.Add(n);
            Col.Add(c);
            UV.Add(uv);
            D.Add(d);
            return V.Count - 1;
        }

        // a = abajo izquierda, b = abajo derecha, c = arriba derecha, d = arriba izquierda (vista desde fuera).
        // 'outward' corrige el sentido si hace falta (así no importa el orden en que se den las esquinas).
        public void Quad(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward, Color color, Vector4 data,
            Vector2 uvA, Vector2 uvB, Vector2 uvC, Vector2 uvD)
        {
            Vector3 n = Vector3.Cross(d - a, b - a);
            if (n.sqrMagnitude < 1e-10f)
            {
                n = Vector3.Cross(c - b, a - b);
            }

            if (Vector3.Dot(n, outward) < 0f)
            {
                (b, d) = (d, b);
                (uvB, uvD) = (uvD, uvB);
                n = -n;
            }

            n.Normalize();
            int i = Add(a, n, color, uvA, data);
            Add(b, n, color, uvB, data);
            Add(c, n, color, uvC, data);
            Add(d, n, color, uvD, data);
            T[sub].Add(i); T[sub].Add(i + 3); T[sub].Add(i + 2);
            T[sub].Add(i); T[sub].Add(i + 2); T[sub].Add(i + 1);
        }

        public void Quad(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward, Color color, Vector4 data)
        {
            Quad(sub, a, b, c, d, outward, color, data, Vector2.zero, Vector2.right, Vector2.one, Vector2.up);
        }

        public void Tri(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 outward, Color color, Vector4 data, Vector2 uvA, Vector2 uvB, Vector2 uvC)
        {
            Vector3 n = Vector3.Cross(b - a, c - a);
            if (Vector3.Dot(n, outward) < 0f)
            {
                (b, c) = (c, b);
                (uvB, uvC) = (uvC, uvB);
                n = -n;
            }

            n.Normalize();
            int i = Add(a, n, color, uvA, data);
            Add(b, n, color, uvB, data);
            Add(c, n, color, uvC, data);
            T[sub].Add(i); T[sub].Add(i + 1); T[sub].Add(i + 2);
        }

        // Caja orientada: centro, ejes (unitarios) y medias medidas. Color de los lados y de la tapa de arriba.
        public void Box(int sub, Vector3 center, Vector3 right, Vector3 up, Vector3 forward, Vector3 half, Color side, Color top, Vector4 data, bool bottom = false)
        {
            Vector3 x = right * half.x, y = up * half.y, z = forward * half.z;
            FaceOf(sub, center, z, y, x, side, data);
            FaceOf(sub, center, -z, y, x, side, data);
            FaceOf(sub, center, x, y, z, side, data);
            FaceOf(sub, center, -x, y, z, side, data);
            FaceOf(sub, center, y, z, x, top, data);
            if (bottom)
            {
                FaceOf(sub, center, -y, z, x, side * 0.7f, data);
            }
        }

        private void FaceOf(int sub, Vector3 center, Vector3 normalHalf, Vector3 upHalf, Vector3 otherHalf, Color color, Vector4 data)
        {
            Vector3 fc = center + normalHalf;
            Vector3 r = otherHalf * Mathf.Sign(Vector3.Dot(otherHalf, Vector3.Cross(normalHalf, upHalf)));
            float w = r.magnitude * 2f, h = upHalf.magnitude * 2f;
            Quad(sub, fc - r - upHalf, fc + r - upHalf, fc + r + upHalf, fc - r + upHalf, normalHalf, color, data,
                new Vector2(0f, 0f), new Vector2(w, 0f), new Vector2(w, h), new Vector2(0f, h));
        }

        public Mesh ToMesh(string name)
        {
            Mesh mesh = new Mesh { name = name, indexFormat = V.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(V);
            mesh.SetNormals(N);
            mesh.SetColors(Col);
            mesh.SetUVs(0, UV);
            mesh.SetUVs(1, D);
            mesh.subMeshCount = T.Length;
            for (int i = 0; i < T.Length; i++)
            {
                mesh.SetTriangles(T[i], i);
            }

            mesh.RecalculateBounds();
            return mesh;
        }
    }

    private static Vector4 Style(float style, float bay = 1f, float floorH = 3f, float groundH = 0f) => new Vector4(style, bay, floorH, groundH);

    private static readonly Vector4 Plain = Style(0);

    private static Color Hex(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f);

    private static Color WithA(Color c, float a) => new Color(c.r, c.g, c.b, a);

    private static readonly Color[] Facades =
    {
        Hex(0xE9C27C), Hex(0xE8A58A), Hex(0xF2CDAA), Hex(0xF3E7CB), Hex(0xF0D98C), Hex(0xD9826A),
        Hex(0xC9D9DD), Hex(0xF5F2EA), Hex(0xC7DDBF), Hex(0xE7B6B0), Hex(0xD8C3A5), Hex(0xEBD3B8),
    };

    private static readonly Color[] Modern = { Hex(0xE8ECEF), Hex(0xCBD3D8), Hex(0xB9C7CF), Hex(0xD9D4CC) };
    private static readonly Color[] Roofs = { Hex(0xB85C3E), Hex(0xC46A47), Hex(0xA9533B), Hex(0xB86B4B) };
    private static readonly Color[] Awnings = { Hex(0xC8362E), Hex(0x2F7F5A), Hex(0x2F5FA8), Hex(0xE0A82E), Hex(0x8A3A6A), Hex(0x2E8B8B) };

    // ---------- Proceso ----------

    private static Material solid, thin, palmMaterial, street, sidewalk, water;
    private static string meshFolder;
    private static readonly List<string> report = new List<string>();

    internal static string Dress(Scene scene, Options options)
    {
        report.Clear();
        options ??= new Options();
        System.Random random = new System.Random(options.Seed);
        Track track = ReadTrack(scene);
        if (track == null)
        {
            return "no hay mallas 'Asfalto N' (no es un circuito generado). No se ha cambiado nada.";
        }

        MeshFilter terrain = FindFilter(scene, "Terreno");
        if (terrain == null || terrain.GetComponent<MeshCollider>() == null)
        {
            return "no hay 'Terreno' con colisión. No se ha cambiado nada.";
        }

        GameObject old = FindRoot(scene, RootName);
        if (old != null)
        {
            Object.DestroyImmediate(old);
        }

        PrepareAssets(scene.name);
        RemoveCountrysideParts(scene);
        ReadPit(scene, track);
        MarkTunnel(track, options);

        GameObject root = new GameObject(RootName);
        SceneManager.MoveGameObjectToScene(root, scene);

        float waterY = float.MaxValue;
        foreach (Vector3 c in track.C)
        {
            waterY = Mathf.Min(waterY, c.y);
        }

        waterY -= 1.4f;
        Field field = BuildField(track, terrain.GetComponent<Renderer>().bounds);
        ReshapeTerrain(terrain, track, field, waterY);
        Physics.SyncTransforms();

        BuildBarriers(root.transform, track, field, random);
        if (options.Tunnel)
        {
            BuildTunnel(root.transform, track, field, random);
        }

        List<List<Vector3>> coasts = ExtractCoast(field);
        BuildHarbor(root.transform, track, field, coasts, waterY, terrain.GetComponent<MeshCollider>(), random);
        BlockSceneObjects(scene, field, root.transform);
        BuildCity(root.transform, track, field, terrain.GetComponent<MeshCollider>(), random);
        BuildBackdrop(root.transform, field, terrain.GetComponent<MeshCollider>(), waterY, random);
        root.AddComponent<GripHarborLife>().Collect();

        AssetDatabase.SaveAssets();
        return string.Join("; ", report);
    }

    private static void PrepareAssets(string sceneName)
    {
        if (!AssetDatabase.IsValidFolder("Assets/GripArt/Generated"))
        {
            AssetDatabase.CreateFolder("Assets/GripArt", "Generated");
        }

        if (!AssetDatabase.IsValidFolder(Folder))
        {
            AssetDatabase.CreateFolder("Assets/GripArt/Generated", "Ciudad");
        }

        meshFolder = Folder + "/" + sceneName;
        if (AssetDatabase.IsValidFolder(meshFolder))
        {
            AssetDatabase.DeleteAsset(meshFolder);
        }

        AssetDatabase.CreateFolder(Folder, sceneName);

        solid = Mat("GripArt Ciudad", false, m => { });
        thin = Mat("GripArt Ciudad doble cara", false, m => m.SetFloat("_Cull", 0f));
        palmMaterial = Mat("GripArt Ciudad palmeras", false, m =>
        {
            m.SetFloat("_Cull", 0f);
            m.SetFloat("_Sway", 0.35f);
            m.SetFloat("_SwayHeight", 9f);
        });
        street = Mat("GripArt Ciudad calle", false, m =>
        {
            m.SetFloat("_Ground", 1f);
            m.SetFloat("_Tiles", 0f);
            m.SetColor("_BaseColor", Hex(0x857F77));
        });
        sidewalk = Mat("GripArt Ciudad acera", false, m =>
        {
            m.SetFloat("_Ground", 1f);
            m.SetFloat("_Tiles", 1f);
            m.SetFloat("_TileSize", 0.6f);
            m.SetColor("_BaseColor", Hex(0xD3C9B6));
        });
        water = Mat("GripArt Ciudad agua", true, m =>
        {
            m.SetColor("_ShallowColor", new Color(0.1f, 0.52f, 0.62f, 1f));
            m.SetColor("_DeepColor", new Color(0.03f, 0.22f, 0.38f, 1f));
            m.SetFloat("_Smoothness", 0.88f);
        });
    }

    private static Material Mat(string name, bool isWater, System.Action<Material> setup)
    {
        string path = Folder + "/" + name + ".mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        Shader shader = Shader.Find(isWater ? "Universal Render Pipeline/GripArt/Agua" : "Universal Render Pipeline/GripArt/Ciudad");
        if (material == null)
        {
            material = new Material(shader) { name = name };
            AssetDatabase.CreateAsset(material, path);
        }
        else if (shader != null)
        {
            material.shader = shader;
        }

        material.enableInstancing = true;
        setup(material);
        EditorUtility.SetDirty(material);
        return material;
    }

    private static Mesh SaveMesh(Mesh mesh, string name)
    {
        string path = $"{meshFolder}/{name}.asset";
        AssetDatabase.CreateAsset(mesh, path);
        return mesh;
    }

    private static GameObject AddObject(string name, Transform parent, MB builder, Material[] materials, bool collider, bool shadows = true, bool batching = true)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        Mesh mesh = SaveMesh(builder.ToMesh(name), parent.name + " - " + name);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterials = materials;
        renderer.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        if (collider)
        {
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
        }

        GameObjectUtility.SetStaticEditorFlags(go, batching ? StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic : StaticEditorFlags.OccludeeStatic);
        return go;
    }

    private static Transform Group(Transform parent, string name)
    {
        Transform t = new GameObject(name).transform;
        t.SetParent(parent, false);
        return t;
    }

    // ---------- Leer la pista ----------

    // Línea central de un circuito generado (de sus mallas "Asfalto N"), para el contorno del menú.
    internal static Vector3[] Centerline(Scene scene) => ReadTrack(scene)?.C;

    // Línea central, lado derecho, media anchura del asfalto y tramo del pit lane (para GripTrackLines).
    internal static bool ReadTrackData(Scene scene, out Vector3[] centre, out Vector3[] right, out float half, out bool[] inPit, out int pitSide)
    {
        Track track = ReadTrack(scene);
        centre = right = null;
        half = 0f;
        inPit = null;
        pitSide = 0;
        if (track == null)
        {
            return false;
        }

        ReadPit(scene, track);
        centre = track.C;
        right = track.R;
        half = track.Half;
        inPit = track.InPit;
        pitSide = track.PitSide;
        return true;
    }

    private static Track ReadTrack(Scene scene)
    {
        List<(int order, MeshFilter filter)> chunks = new List<(int, MeshFilter)>();
        foreach (MeshFilter filter in AllFilters(scene))
        {
            string name = filter.gameObject.name;
            if (name.StartsWith("Asfalto ") && int.TryParse(name.Substring(8), out int order) && filter.sharedMesh != null)
            {
                chunks.Add((order, filter));
            }
        }

        if (chunks.Count == 0)
        {
            return null;
        }

        chunks.Sort((a, b) => a.order.CompareTo(b.order));
        List<Vector3> centers = new List<Vector3>();
        List<Vector3> rights = new List<Vector3>();
        float halfSum = 0f;
        for (int k = 0; k < chunks.Count; k++)
        {
            // La malla de la colisión: en Play el static batching junta las mallas visibles (y sus vértices ya no son de este trozo).
            MeshCollider collider = chunks[k].filter.GetComponent<MeshCollider>();
            Vector3[] v = (collider != null && collider.sharedMesh != null ? collider.sharedMesh : chunks[k].filter.sharedMesh).vertices;
            Transform t = chunks[k].filter.transform;
            for (int i = k == 0 ? 0 : 2; i + 1 < v.Length; i += 2)
            {
                Vector3 left = t.TransformPoint(v[i]), right = t.TransformPoint(v[i + 1]);
                centers.Add((left + right) * 0.5f);
                rights.Add(Flat(right - left).normalized);
                halfSum += Flat(right - left).magnitude * 0.5f;
            }
        }

        if (centers.Count > 2 && Vector3.Distance(centers[0], centers[centers.Count - 1]) < 0.05f)
        {
            centers.RemoveAt(centers.Count - 1);
            rights.RemoveAt(rights.Count - 1);
        }

        Track track = new Track { C = centers.ToArray(), R = rights.ToArray(), N = centers.Count, Half = halfSum / Mathf.Max(1, centers.Count) };
        track.Index = new Index(track.C, 10f);
        track.Curv = new float[track.N];
        for (int i = 0; i < track.N; i++)
        {
            Vector3 before = Flat(track.C[i] - track.C[track.Wrap(i - 4)]);
            Vector3 after = Flat(track.C[track.Wrap(i + 4)] - track.C[i]);
            track.Curv[i] = Vector3.SignedAngle(before, after, Vector3.up) * Mathf.Deg2Rad / 8f;
        }

        track.InPit = new bool[track.N];
        track.InTunnel = new bool[track.N];
        return track;
    }

    private static void ReadPit(Scene scene, Track track)
    {
        MeshFilter lane = FindFilter(scene, "Pit lane");
        if (lane == null || lane.sharedMesh == null)
        {
            return;
        }

        HashSet<int> samples = new HashSet<int>();
        int sideVotes = 0;
        foreach (Vector3 local in lane.sharedMesh.vertices)
        {
            Vector3 w = lane.transform.TransformPoint(local);
            int best = Nearest(track, w, out float distance);
            if (best < 0 || distance < track.Half + 0.6f)
            {
                continue;
            }

            samples.Add(best);
            sideVotes += Vector3.Dot(w - track.C[best], track.R[best]) > 0f ? 1 : -1;
        }

        if (samples.Count == 0)
        {
            return;
        }

        track.PitSide = sideVotes >= 0 ? 1 : -1;
        List<int> sorted = new List<int>(samples);
        sorted.Sort();
        int gapAt = 0, gapSize = -1;
        for (int k = 0; k < sorted.Count; k++)
        {
            int next = sorted[(k + 1) % sorted.Count] + (k + 1 == sorted.Count ? track.N : 0);
            if (next - sorted[k] > gapSize)
            {
                gapSize = next - sorted[k];
                gapAt = k;
            }
        }

        int start = sorted[(gapAt + 1) % sorted.Count] - 6, end = sorted[gapAt] + 6;
        for (int i = start; ; i++)
        {
            track.InPit[track.Wrap(i)] = true;
            if (track.Wrap(i) == track.Wrap(end))
            {
                break;
            }
        }
    }

    private static void MarkTunnel(Track track, Options options)
    {
        if (!options.Tunnel)
        {
            return;
        }

        int a = Nearest(track, options.TunnelStart, out _), b = Nearest(track, options.TunnelEnd, out _);
        if (a < 0 || b < 0)
        {
            options.Tunnel = false;
            return;
        }

        int length = track.Wrap(b - a);
        if (length < 30 || length > track.N / 3)
        {
            options.Tunnel = false;
            report.Add("túnel descartado (tramo raro)");
            return;
        }

        for (int k = 0; k <= length; k++)
        {
            track.InTunnel[track.Wrap(a + k)] = true;
        }
    }

    private static int Nearest(Track track, Vector3 p, out float distance)
    {
        int best = -1;
        distance = float.MaxValue;
        foreach (int j in track.Index.Near(p, 30f))
        {
            float d = Flat(track.C[j] - p).magnitude;
            if (d < distance)
            {
                distance = d;
                best = j;
            }
        }

        if (best < 0)
        {
            for (int j = 0; j < track.N; j++)
            {
                float d = Flat(track.C[j] - p).magnitude;
                if (d < distance)
                {
                    distance = d;
                    best = j;
                }
            }
        }

        return best;
    }

    // Lo que no pega en una ciudad: grava, muros de hormigón del campo y árboles.
    private static void RemoveCountrysideParts(Scene scene)
    {
        int removed = 0;
        List<GameObject> doomed = new List<GameObject>();
        foreach (GameObject rootObject in scene.GetRootGameObjects())
        {
            foreach (Transform t in rootObject.GetComponentsInChildren<Transform>(true))
            {
                string name = t.gameObject.name;
                bool tree = name.StartsWith("treeLarge") || name.StartsWith("treeSmall");
                if (name == "Grava" || name == "Muros" || name.StartsWith("Grava ") || tree)
                {
                    doomed.Add(t.gameObject);
                }
            }
        }

        foreach (GameObject go in doomed)
        {
            if (go != null)
            {
                Object.DestroyImmediate(go);
                removed++;
            }
        }

        report.Add($"quitados {removed} objetos de campo (grava, muros, árboles)");
    }

    // ---------- Rejilla: distancia a la pista, interior del circuito y costa ----------

    private static Field BuildField(Track track, Bounds terrainBounds)
    {
        Field f = new Field
        {
            MinX = terrainBounds.min.x,
            MinZ = terrainBounds.min.z,
            Nx = Mathf.CeilToInt(terrainBounds.size.x / Cell) + 1,
            Nz = Mathf.CeilToInt(terrainBounds.size.z / Cell) + 1,
        };
        int total = f.Nx * f.Nz;
        f.Dist = new float[total];
        f.Nearest = new int[total];
        f.Coast = new float[total];
        f.Occupied = new byte[total];
        for (int i = 0; i < total; i++)
        {
            f.Dist[i] = float.MaxValue;
            f.Nearest[i] = -1;
        }

        // Semillas exactas junto a la pista y propagación (transformada de distancia por vecinos).
        for (int s = 0; s < track.N; s++)
        {
            Vector3 c = track.C[s];
            if (!f.ToCell(c, out int cx, out int cz))
            {
                continue;
            }

            for (int dz = -4; dz <= 4; dz++)
            {
                for (int dx = -4; dx <= 4; dx++)
                {
                    int x = cx + dx, z = cz + dz;
                    if (x < 0 || z < 0 || x >= f.Nx || z >= f.Nz)
                    {
                        continue;
                    }

                    int id = f.Id(x, z);
                    float d = Flat(f.Point(x, z) - c).magnitude;
                    if (d < f.Dist[id])
                    {
                        f.Dist[id] = d;
                        f.Nearest[id] = s;
                    }
                }
            }
        }

        int[,] forward = { { -1, 0 }, { -1, -1 }, { 0, -1 }, { 1, -1 } };
        int[,] backward = { { 1, 0 }, { 1, 1 }, { 0, 1 }, { -1, 1 } };
        for (int pass = 0; pass < 2; pass++)
        {
            for (int z = 0; z < f.Nz; z++)
            {
                for (int x = 0; x < f.Nx; x++)
                {
                    Relax(f, track, x, z, forward);
                }
            }

            for (int z = f.Nz - 1; z >= 0; z--)
            {
                for (int x = f.Nx - 1; x >= 0; x--)
                {
                    Relax(f, track, x, z, backward);
                }
            }
        }

        // Interior del circuito (por filas, contando cruces con la línea central).
        bool[] interior = new bool[total];
        List<float> crossings = new List<float>();
        for (int z = 0; z < f.Nz; z++)
        {
            float pz = f.MinZ + z * Cell;
            crossings.Clear();
            for (int i = 0; i < track.N; i++)
            {
                Vector3 a = track.C[i], b = track.C[track.Wrap(i + 1)];
                if ((a.z <= pz && b.z > pz) || (b.z <= pz && a.z > pz))
                {
                    crossings.Add(a.x + (pz - a.z) / (b.z - a.z) * (b.x - a.x));
                }
            }

            crossings.Sort();
            int k = 0;
            for (int x = 0; x < f.Nx; x++)
            {
                float px = f.MinX + x * Cell;
                while (k < crossings.Count && crossings[k] < px)
                {
                    k++;
                }

                interior[f.Id(x, z)] = (k & 1) == 1;
            }
        }

        // Borde sur de la pista por columnas, suavizado: el puerto queda al sur de él.
        float[] low = new float[f.Nx];
        for (int x = 0; x < f.Nx; x++)
        {
            low[x] = float.MaxValue;
        }

        foreach (Vector3 c in track.C)
        {
            int col = Mathf.RoundToInt((c.x - f.MinX) / Cell);
            for (int d = -12; d <= 12; d++)
            {
                int x = col + d;
                if (x >= 0 && x < f.Nx)
                {
                    low[x] = Mathf.Min(low[x], c.z);
                }
            }
        }

        int firstDefined = -1, lastDefined = -1;
        for (int x = 0; x < f.Nx; x++)
        {
            if (low[x] < float.MaxValue)
            {
                if (firstDefined < 0) firstDefined = x;
                lastDefined = x;
            }
        }

        for (int x = 0; x < f.Nx; x++)
        {
            if (low[x] == float.MaxValue)
            {
                low[x] = x < firstDefined ? low[firstDefined] : x > lastDefined ? low[lastDefined] : low[Mathf.Max(firstDefined, x - 1)];
            }
        }

        for (int pass = 0; pass < 2; pass++)
        {
            float[] blurred = new float[f.Nx];
            for (int x = 0; x < f.Nx; x++)
            {
                float sum = 0f;
                int count = 0;
                for (int d = -15; d <= 15; d++)
                {
                    int xx = Mathf.Clamp(x + d, 0, f.Nx - 1);
                    sum += low[xx];
                    count++;
                }

                blurred[x] = sum / count;
            }

            low = blurred;
        }

        int harbor = 0;
        for (int z = 0; z < f.Nz; z++)
        {
            float pz = f.MinZ + z * Cell;
            for (int x = 0; x < f.Nx; x++)
            {
                int id = f.Id(x, z);
                float value = interior[id] ? -60f : Mathf.Min(f.Dist[id] - CoastDistance, low[x] - pz);
                f.Coast[id] = Mathf.Clamp(value, -60f, 60f);
                harbor += f.Coast[id] > 0f ? 1 : 0;
            }
        }

        report.Add($"rejilla {f.Nx}×{f.Nz} m, puerto {harbor / 1000f:0.0} mil m²");
        return f;
    }

    private static void Relax(Field f, Track track, int x, int z, int[,] offsets)
    {
        int id = f.Id(x, z);
        Vector3 p = f.Point(x, z);
        for (int k = 0; k < 4; k++)
        {
            int nx = x + offsets[k, 0], nz = z + offsets[k, 1];
            if (nx < 0 || nz < 0 || nx >= f.Nx || nz >= f.Nz)
            {
                continue;
            }

            int candidate = f.Nearest[f.Id(nx, nz)];
            if (candidate < 0)
            {
                continue;
            }

            float d = Flat(p - track.C[candidate]).magnitude;
            if (d < f.Dist[id])
            {
                f.Dist[id] = d;
                f.Nearest[id] = candidate;
            }
        }
    }

    // Altura de la pista cerca de p (media ponderada de los puntos cercanos: sin escalones entre tramos).
    private static float TrackHeight(Track track, Field field, Vector3 p)
    {
        float sum = 0f, weights = 0f;
        foreach (int j in track.Index.Near(p, 55f))
        {
            if ((j & 1) == 1)
            {
                continue;
            }

            float d2 = Flat(track.C[j] - p).sqrMagnitude;
            if (d2 > 55f * 55f)
            {
                continue;
            }

            float w = 1f / (d2 + 4f);
            sum += track.C[j].y * w;
            weights += w;
        }

        if (weights > 0f)
        {
            return sum / weights;
        }

        int id = field.ToCell(p, out int x, out int z) ? field.Nearest[field.Id(x, z)] : -1;
        return id >= 0 ? track.C[id].y : track.C[0].y;
    }

    // Suelo de la ciudad: a la altura de la pista y subiendo hacia el interior (las cuestas de Mónaco), plano junto al puerto.
    private static float CityHeight(Track track, Field field, Vector3 p)
    {
        float d = field.DistAt(p);
        float coast = field.CoastAt(p);
        float rise = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(40f, 170f, d))
            * (3f + 9f * Mathf.PerlinNoise(p.x * 0.008f + 5.1f, p.z * 0.008f + 2.3f))
            * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 35f, -coast));
        return TrackHeight(track, field, p) - 0.015f + rise;
    }

    // El terreno: calles (asfalto) en vez de césped, alturas de ciudad y un agujero donde va el agua del puerto.
    private static void ReshapeTerrain(MeshFilter terrain, Track track, Field field, float waterY)
    {
        Mesh mesh = terrain.sharedMesh;
        Vector3[] v = mesh.vertices;
        Transform t = terrain.transform;
        float[] coast = new float[v.Length];
        for (int i = 0; i < v.Length; i++)
        {
            Vector3 w = t.TransformPoint(v[i]);
            coast[i] = field.CoastAt(w);
            float d = field.DistAt(w);
            float blend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(9f, 14f, d));
            if (blend > 0f)
            {
                w.y = Mathf.Lerp(w.y, CityHeight(track, field, w), blend);
            }

            w.y = Mathf.Max(w.y, waterY + 0.4f);
            v[i] = t.InverseTransformPoint(w);
        }

        int[] triangles = mesh.triangles;
        List<int> kept = new List<int>(triangles.Length);
        int cut = 0;
        for (int i = 0; i + 2 < triangles.Length; i += 3)
        {
            if (coast[triangles[i]] > -1.5f || coast[triangles[i + 1]] > -1.5f || coast[triangles[i + 2]] > -1.5f)
            {
                cut++;
                continue;
            }

            kept.Add(triangles[i]);
            kept.Add(triangles[i + 1]);
            kept.Add(triangles[i + 2]);
        }

        mesh.vertices = v;
        mesh.subMeshCount = 1;
        mesh.SetTriangles(kept, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        MeshCollider collider = terrain.GetComponent<MeshCollider>();
        collider.sharedMesh = null;
        collider.sharedMesh = mesh;

        terrain.GetComponent<MeshRenderer>().sharedMaterials = new[] { street };
        WheelSurface surface = terrain.GetComponent<WheelSurface>();
        if (surface != null)
        {
            Object.DestroyImmediate(surface);
        }

        report.Add($"terreno: calles de ciudad, {cut} triángulos quitados para el puerto");
    }

    // ---------- Barreras, vallas, aceras y farolas ----------

    private static void BuildBarriers(Transform root, Track track, Field field, System.Random random)
    {
        Transform parent = Group(root, "Barreras y aceras");
        MB barriers = new MB(1);
        MB fences = new MB(1);
        MB walks = new MB(2);
        MB furniture = new MB(1);
        Color red = Hex(0xC8362E), white = Hex(0xF1F0EC), capColor = Hex(0x9A9C9F), postColor = Hex(0x3B4045);
        Color[] sponsors = { Hex(0x1F8A8C), Hex(0xE5B42E), Hex(0x2C4E9B), Hex(0x2E8B4F), Hex(0x8E3B76) };
        float inner = track.Half + KerbWidth + BarrierGap;
        float outer = inner + BarrierThickness;
        int barrierSegments = 0, lamps = 0;

        foreach (int side in new[] { -1, 1 })
        {
            bool[] valid = new bool[track.N];
            float[] walkEnd = new float[track.N];
            for (int i = 0; i < track.N; i++)
            {
                if ((track.InPit[i] && side == track.PitSide) || track.InTunnel[i])
                {
                    continue;
                }

                Vector3 p = track.C[i] + track.R[i] * side * inner;
                if (track.OtherDistance(p, i) < track.Half + 1.2f)
                {
                    continue;
                }

                valid[i] = true;
                // La acera llega hasta la mitad entre este tramo y otro cercano (nunca se pisan dos aceras).
                float end = outer;
                for (float o = outer + 0.5f; o <= outer + SidewalkWidth + 0.01f; o += 0.5f)
                {
                    Vector3 q = track.C[i] + track.R[i] * side * o;
                    if (track.OtherDistance(q, i, 30, o + 2f) < o + 0.6f || field.CoastAt(q) > -1f)
                    {
                        break;
                    }

                    end = o;
                }

                walkEnd[i] = end;
            }

            // En las curvas muy cerradas (la chicane) la línea de la barrera por dentro se dobla sobre sí misma: ahí no va.
            bool Folds(int i, float offset)
            {
                int j = track.Wrap(i + 1);
                Vector3 step = Flat(track.C[j] - track.C[i]);
                Vector3 bi = track.C[i] + track.R[i] * side * offset, bj = track.C[j] + track.R[j] * side * offset;
                return Vector3.Dot(Flat(bj - bi), step.normalized) < 0.35f * step.magnitude;
            }

            bool[] folded = new bool[track.N];
            for (int i = 0; i < track.N; i++)
            {
                if (Folds(i, outer))
                {
                    for (int d = -3; d <= 4; d++) folded[track.Wrap(i + d)] = true;
                }
            }

            for (int i = 0; i < track.N; i++)
            {
                valid[i] &= !folded[i];
            }

            for (int i = 0; i < track.N; i++)
            {
                int j = track.Wrap(i + 1);
                if (!valid[i] || !valid[j])
                {
                    continue;
                }

                Vector3 ci = track.C[i], cj = track.C[j];
                Vector3 ri = track.R[i] * side, rj = track.R[j] * side;
                Vector3 ai = ci + ri * inner, aj = cj + rj * inner, bi = ci + ri * outer, bj = cj + rj * outer;
                int panel = i / 4;
                Color color = (i / 60) % 5 == 2 && (i % 60) < 16 ? sponsors[(i / 300 + side + 5) % sponsors.Length] : (panel % 2 == 0 ? red : white);
                Vector3 up = Vector3.up * 1.0f, down = Vector3.up * 0.6f;
                barriers.Quad(0, ai - down, aj - down, aj + up, ai + up, -ri, color, Plain);
                barriers.Quad(0, bi - down, bj - down, bj + up, bi + up, ri, color * 0.9f, Plain);
                barriers.Quad(0, ai + up, aj + up, bj + up, bi + up, Vector3.up, capColor, Plain);
                barrierSegments++;

                // Valla encima: postes cada 4 m, tres cables y el tubo de arriba (sin malla: de lejos parpadearía).
                Vector3 fi = (ai + bi) * 0.5f + up, fj = (aj + bj) * 0.5f + up;
                foreach (float cable in new[] { 0.55f, 1.05f, 1.55f })
                {
                    Vector3 lift = Vector3.up * cable, thick = Vector3.up * 0.035f;
                    fences.Quad(0, fi + lift, fj + lift, fj + lift + thick, fi + lift + thick, -ri, Hex(0x50565C), Plain);
                }

                fences.Quad(0, fi + Vector3.up * 1.95f, fj + Vector3.up * 1.95f, fj + Vector3.up * 2.03f, fi + Vector3.up * 2.03f, -ri, postColor, Plain);
                if (i % 4 == 0)
                {
                    furniture.Box(0, fi + Vector3.up * 1.02f, ri, Vector3.up, Flat(cj - ci).normalized, new Vector3(0.05f, 1.02f, 0.05f), postColor, postColor, Plain);
                }

                float wi = walkEnd[i], wj = walkEnd[j];
                if (wi > outer + 1f && wj > outer + 1f && !Folds(i, Mathf.Max(wi, wj)) && !Folds(track.Wrap(i - 1), Mathf.Max(wi, wj)))
                {
                    Vector3 lift = Vector3.up * 0.12f;
                    Vector3 si = ci + ri * outer + lift, sj = cj + rj * outer + lift, ei = ci + ri * wi + lift, ej = cj + rj * wj + lift;
                    walks.Quad(0, si, sj, ej, ei, Vector3.up, Color.white, Plain);
                    walks.Quad(1, ei - Vector3.up * 0.3f, ej - Vector3.up * 0.3f, ej, ei, ri, Hex(0xBDB7AC), Plain);
                    if (i % 26 == 0 && wi > outer + 2f)
                    {
                        AddLamp(furniture, ci + ri * (wi - 0.6f) + lift, -ri);
                        lamps++;
                    }
                }
            }
        }

        AddObject("Barreras", parent, barriers, new[] { solid }, true);
        AddObject("Vallas", parent, fences, new[] { thin }, false);
        AddObject("Aceras", parent, walks, new[] { sidewalk, solid }, true);
        AddObject("Postes y farolas", parent, furniture, new[] { solid }, false);
        report.Add($"{barrierSegments} m de barreras con valla, {lamps} farolas");
    }

    private static void AddLamp(MB mb, Vector3 foot, Vector3 towardTrack)
    {
        Vector3 f = Flat(towardTrack).normalized, r = Vector3.Cross(Vector3.up, f);
        Color pole = Hex(0x2E3B36), lantern = Hex(0xFFE2A8);
        mb.Box(0, foot + Vector3.up * 0.25f, r, Vector3.up, f, new Vector3(0.22f, 0.25f, 0.22f), pole, pole, Plain);
        mb.Box(0, foot + Vector3.up * 3f, r, Vector3.up, f, new Vector3(0.08f, 3f, 0.08f), pole, pole, Plain);
        mb.Box(0, foot + Vector3.up * 5.9f + f * 0.7f, r, Vector3.up, f, new Vector3(0.06f, 0.06f, 0.75f), pole, pole, Plain);
        mb.Box(0, foot + Vector3.up * 5.62f + f * 1.35f, r, Vector3.up, f, new Vector3(0.22f, 0.2f, 0.22f), lantern, lantern, Style(5), true);
    }

    // ---------- Túnel con hotel encima ----------

    private static void BuildTunnel(Transform root, Track track, Field field, System.Random random)
    {
        Transform parent = Group(root, "Túnel");
        MB walls = new MB(1);
        MB lights = new MB(1);
        MB hotel = new MB(1);
        float wallIn = track.Half + 1.0f, wallOut = wallIn + 0.7f, roof = 6.4f, roofTop = 7.2f;
        Color wallColor = Hex(0xD9D6CF), lowBand = Hex(0x55585C), ceiling = Hex(0x8E8F92), stone = Hex(0xC9B79A);
        int first = -1, last = -1;
        for (int i = 0; i < track.N; i++)
        {
            if (track.InTunnel[i] && !track.InTunnel[track.Wrap(i - 1)]) first = i;
            if (track.InTunnel[i] && !track.InTunnel[track.Wrap(i + 1)]) last = i;
        }

        if (first < 0 || last < 0)
        {
            return;
        }

        int length = track.Wrap(last - first);
        for (int k = 0; k < length; k++)
        {
            int i = track.Wrap(first + k), j = track.Wrap(i + 1);
            Vector3 ci = track.C[i], cj = track.C[j];
            foreach (int side in new[] { -1, 1 })
            {
                Vector3 ri = track.R[i] * side, rj = track.R[j] * side;
                Vector3 ai = ci + ri * wallIn, aj = cj + rj * wallIn, bi = ci + ri * wallOut, bj = cj + rj * wallOut;
                Vector3 down = Vector3.up * 0.6f, band = Vector3.up * 1.1f, top = Vector3.up * roof;
                walls.Quad(0, ai - down, aj - down, aj + band, ai + band, -ri, lowBand, Plain);
                walls.Quad(0, ai + band, aj + band, aj + top, ai + top, -ri, wallColor, Plain);
                walls.Quad(0, bi - down, bj - down, bj + Vector3.up * roofTop, bi + Vector3.up * roofTop, ri, stone, Style(6), new Vector2(k, -0.6f), new Vector2(k + 1, -0.6f), new Vector2(k + 1, roofTop), new Vector2(k, roofTop));
            }

            Vector3 li = ci - track.R[i] * wallOut, lj = cj - track.R[j] * wallOut, ri2 = ci + track.R[i] * wallOut, rj2 = cj + track.R[j] * wallOut;
            walls.Quad(0, li + Vector3.up * roof, lj + Vector3.up * roof, rj2 + Vector3.up * roof, ri2 + Vector3.up * roof, Vector3.down, ceiling, Plain);
            walls.Quad(0, li + Vector3.up * roofTop, lj + Vector3.up * roofTop, rj2 + Vector3.up * roofTop, ri2 + Vector3.up * roofTop, Vector3.up, Hex(0x8C8A84), Plain);
            if (k % 5 == 0)
            {
                Vector3 t = Flat(cj - ci).normalized;
                foreach (float o in new[] { -2.2f, 2.2f })
                {
                    lights.Box(0, ci + track.R[i] * o + Vector3.up * (roof - 0.08f), track.R[i], Vector3.up, t, new Vector3(0.18f, 0.06f, 0.9f), Hex(0xFFF0C8), Hex(0xFFF0C8), Style(5), true);
                }
            }
        }

        // Pórticos de piedra en la entrada y la salida.
        foreach (int end in new[] { first, last })
        {
            Vector3 c = track.C[end], r = track.R[end], t = track.Tangent(end);
                        foreach (int side in new[] { -1, 1 })
            {
                walls.Box(0, c + r * side * (wallOut + 1.0f) + Vector3.up * (roofTop * 0.5f - 0.3f), r, Vector3.up, t, new Vector3(1.0f, roofTop * 0.5f + 0.3f, 0.6f), stone, stone, Style(6));
            }

            walls.Box(0, c + Vector3.up * (roofTop + 0.6f), r, Vector3.up, t, new Vector3(wallOut + 2f, 0.6f, 0.6f), stone, stone, Style(6));
        }

        // Hotel: un bloque largo que sigue la curva, encima del túnel y al lado (hacia dentro de la curva).
        float turn = 0f;
        float lowest = float.MaxValue, highest = float.MinValue;
        for (int k = -6; k <= length + 6; k++)
        {
            int i = track.Wrap(first + k);
            if (k >= 0 && k < length) turn += track.Curv[i];
            lowest = Mathf.Min(lowest, track.C[i].y);
            highest = Mathf.Max(highest, track.C[i].y);
        }

        int inside = turn >= 0f ? 1 : -1;
        int floors = 6;
        float floorH = 3.2f;
        float topY = highest + roofTop + floors * floorH;   // azotea plana
        float outerBase = lowest + roofTop;                  // referencia de las ventanas (filas horizontales)
        float innerBase = lowest;
        Color facade = Hex(0xF3E7CB);
        float uOuter = 0f, uInner = 0f;
        for (int k = -6; k < length + 6; k += 2)
        {
            int i = track.Wrap(first + k), j = track.Wrap(first + k + 2);
            Vector3 ci = track.C[i], cj = track.C[j];
            Vector3 ri = track.R[i] * inside, rj = track.R[j] * inside;
            float reachI = Mathf.Max(wallOut + 2f, Mathf.Min(wallOut + 13f, track.OtherDistance(ci, i, 30, 60f) - track.Half - 9f));
            float reachJ = Mathf.Max(wallOut + 2f, Mathf.Min(wallOut + 13f, track.OtherDistance(cj, j, 30, 60f) - track.Half - 9f));
            Vector3 oi = Flat(ci - ri * wallOut), oj = Flat(cj - rj * wallOut);   // lado de fuera de la curva
            Vector3 ii = Flat(ci + ri * reachI), ij = Flat(cj + rj * reachJ);     // lado de dentro
            float yi = ci.y + roofTop, yj = cj.y + roofTop;
            float len = Vector3.Distance(oi, oj);
            Vector4 upper = Style(1, 2.8f, floorH, 0f);
            hotel.Quad(0, oi + Vector3.up * yi, oj + Vector3.up * yj, oj + Vector3.up * topY, oi + Vector3.up * topY, -ri, facade, upper,
                new Vector2(uOuter, yi - outerBase), new Vector2(uOuter + len, yj - outerBase), new Vector2(uOuter + len, topY - outerBase), new Vector2(uOuter, topY - outerBase));
            uOuter += len;
            float lenIn = Vector3.Distance(ii, ij);
            float gi = ci.y - 3f, gj = cj.y - 3f;
            Vector4 lower = Style(1, 2.8f, floorH, 4.2f);
            hotel.Quad(0, ii + Vector3.up * gi, ij + Vector3.up * gj, ij + Vector3.up * topY, ii + Vector3.up * topY, ri, WithA(facade, 0.25f), lower,
                new Vector2(uInner, gi - innerBase), new Vector2(uInner + lenIn, gj - innerBase), new Vector2(uInner + lenIn, topY - innerBase), new Vector2(uInner, topY - innerBase));
            uInner += lenIn;
            hotel.Quad(0, oi + Vector3.up * topY, oj + Vector3.up * topY, ij + Vector3.up * topY, ii + Vector3.up * topY, Vector3.up, Hex(0xBDB6AA), Plain);
            MarkStrip(field, ci, cj, -ri * (wallOut + 2f), ri * (reachI + 2f));
            if (k == -6 || k + 2 >= length + 6)
            {
                bool startCap = k == -6;
                Vector3 n = startCap ? -Flat(cj - ci).normalized : Flat(cj - ci).normalized;
                Vector3 o = startCap ? oi : oj, ins = startCap ? ii : ij, wall = startCap ? Flat(ci + ri * wallOut) : Flat(cj + rj * wallOut);
                float y = startCap ? yi : yj, g = startCap ? gi : gj;
                float w = Vector3.Distance(o, ins), wLow = Vector3.Distance(wall, ins);
                hotel.Quad(0, o + Vector3.up * y, ins + Vector3.up * y, ins + Vector3.up * topY, o + Vector3.up * topY, n, facade, upper,
                    new Vector2(0f, y - outerBase), new Vector2(w, y - outerBase), new Vector2(w, topY - outerBase), new Vector2(0f, topY - outerBase));
                hotel.Quad(0, wall + Vector3.up * g, ins + Vector3.up * g, ins + Vector3.up * y, wall + Vector3.up * y, n, WithA(facade, 0.25f), lower,
                    new Vector2(0f, g - innerBase), new Vector2(wLow, g - innerBase), new Vector2(wLow, y - innerBase), new Vector2(0f, y - innerBase));
            }
        }

        // Efecto de luces y de los ojos al entrar y salir (GripTunnelLights, en Play).
        List<Vector3> centre = new List<Vector3>();
        for (int k = 0; k <= length; k++)
        {
            centre.Add(track.C[track.Wrap(first + k)]);
        }

        parent.gameObject.AddComponent<GripTunnelLights>().Setup(centre, wallIn, roof);

        AddObject("Paredes y techo", parent, walls, new[] { solid }, true);
        AddObject("Luces", parent, lights, new[] { solid }, false, false);
        AddObject("Hotel", parent, hotel, new[] { solid }, true);
        report.Add($"túnel de {length} m con hotel encima");
    }

    private static void MarkStrip(Field field, Vector3 a, Vector3 b, Vector3 fromOffset, Vector3 toOffset)
    {
        for (float t = 0f; t <= 1.001f; t += 0.25f)
        {
            Vector3 c = Vector3.Lerp(a, b, t);
            for (float s = 0f; s <= 1.001f; s += 0.05f)
            {
                Vector3 p = c + Vector3.Lerp(fromOffset, toOffset, s);
                Stamp(field, p, 1.5f, 1);
            }
        }
    }

    private static void Stamp(Field field, Vector3 p, float radius, byte value)
    {
        if (!field.ToCell(p, out int cx, out int cz))
        {
            return;
        }

        int r = Mathf.CeilToInt(radius / Cell);
        for (int dz = -r; dz <= r; dz++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                int x = cx + dx, z = cz + dz;
                if (x >= 0 && z >= 0 && x < field.Nx && z < field.Nz && dx * dx + dz * dz <= r * r)
                {
                    int id = field.Id(x, z);
                    if (field.Occupied[id] == 0)
                    {
                        field.Occupied[id] = value;
                    }
                }
            }
        }
    }

    // ---------- Costa del puerto ----------

    // Línea de costa (Coast = 0) con marching squares, encadenada en polilíneas y suavizada.
    private static List<List<Vector3>> ExtractCoast(Field f)
    {
        Dictionary<int, Vector3> points = new Dictionary<int, Vector3>();
        Dictionary<int, List<int>> links = new Dictionary<int, List<int>>();

        Vector3 EdgePoint(int ax, int az, int bx, int bz)
        {
            float va = f.Coast[f.Id(ax, az)], vb = f.Coast[f.Id(bx, bz)];
            float t = Mathf.Clamp01(va / (va - vb));
            return Vector3.Lerp(f.Point(ax, az), f.Point(bx, bz), t);
        }

        void Link(int a, int b)
        {
            if (!links.TryGetValue(a, out List<int> la)) links[a] = la = new List<int>();
            if (!links.TryGetValue(b, out List<int> lb)) links[b] = lb = new List<int>();
            la.Add(b);
            lb.Add(a);
        }

        for (int z = 0; z + 1 < f.Nz; z++)
        {
            for (int x = 0; x + 1 < f.Nx; x++)
            {
                float f00 = f.Coast[f.Id(x, z)], f10 = f.Coast[f.Id(x + 1, z)], f01 = f.Coast[f.Id(x, z + 1)], f11 = f.Coast[f.Id(x + 1, z + 1)];
                bool s00 = f00 > 0f, s10 = f10 > 0f, s01 = f01 > 0f, s11 = f11 > 0f;
                if (s00 == s10 && s00 == s01 && s00 == s11)
                {
                    continue;
                }

                int bottom = f.Id(x, z) * 2, left = f.Id(x, z) * 2 + 1, top = f.Id(x, z + 1) * 2, right = f.Id(x + 1, z) * 2 + 1;
                List<int> edges = new List<int>(4);
                if (s00 != s10) { edges.Add(bottom); points[bottom] = EdgePoint(x, z, x + 1, z); }
                if (s10 != s11) { edges.Add(right); points[right] = EdgePoint(x + 1, z, x + 1, z + 1); }
                if (s01 != s11) { edges.Add(top); points[top] = EdgePoint(x, z + 1, x + 1, z + 1); }
                if (s00 != s01) { edges.Add(left); points[left] = EdgePoint(x, z, x, z + 1); }
                if (edges.Count == 2)
                {
                    Link(edges[0], edges[1]);
                }
                else if (edges.Count == 4)
                {
                    bool centre = (f00 + f10 + f01 + f11) * 0.25f > 0f;
                    if (centre == s00) { Link(bottom, right); Link(top, left); }
                    else { Link(bottom, left); Link(top, right); }
                }
            }
        }

        HashSet<int> used = new HashSet<int>();
        List<List<Vector3>> chains = new List<List<Vector3>>();
        List<int> starts = new List<int>();
        foreach (KeyValuePair<int, List<int>> pair in links)
        {
            if (pair.Value.Count == 1) starts.Add(pair.Key);
        }

        foreach (int key in links.Keys)
        {
            if (links[key].Count != 1) starts.Add(key);
        }

        foreach (int start in starts)
        {
            if (used.Contains(start))
            {
                continue;
            }

            List<Vector3> chain = new List<Vector3>();
            int current = start, previous = -1;
            while (current >= 0 && !used.Contains(current))
            {
                used.Add(current);
                chain.Add(points[current]);
                int next = -1;
                foreach (int n in links[current])
                {
                    if (n != previous && !used.Contains(n))
                    {
                        next = n;
                        break;
                    }
                }

                previous = current;
                current = next;
            }

            float length = 0f;
            for (int i = 1; i < chain.Count; i++) length += Vector3.Distance(chain[i - 1], chain[i]);
            if (length < 25f)
            {
                continue;
            }

            for (int pass = 0; pass < 4; pass++)
            {
                List<Vector3> smoothed = new List<Vector3>(chain);
                for (int i = 1; i + 1 < chain.Count; i++)
                {
                    smoothed[i] = (chain[i - 1] + chain[i] * 2f + chain[i + 1]) * 0.25f;
                }

                chain = smoothed;
            }

            chains.Add(chain);
        }

        return chains;
    }

    private static Vector3 WaterNormal(Field f, List<Vector3> chain, int i)
    {
        Vector3 a = chain[Mathf.Max(0, i - 2)], b = chain[Mathf.Min(chain.Count - 1, i + 2)];
        Vector3 t = Flat(b - a).normalized;
        Vector3 n = Vector3.Cross(Vector3.up, t);
        return f.CoastAt(chain[i] + n * 0.8f) >= f.CoastAt(chain[i] - n * 0.8f) ? n : -n;
    }

    // Muelle de piedra, paseo de baldosas, bolardos, pantalanes con yates, yates fondeados, palmeras y gradas.
    private static void BuildHarbor(Transform root, Track track, Field field, List<List<Vector3>> coasts, float waterY, MeshCollider ground, System.Random random)
    {
        Transform parent = Group(root, "Puerto");
        MB quay = new MB(2);
        MB piers = new MB(1);
        Color stone = Hex(0xC2B49C), bollard = Hex(0x2B2D31), wood = Hex(0x8A6A4A);
        float seabed = waterY - 3f;
        List<(Vector3 p, Vector3 n)> pierRoots = new List<(Vector3, Vector3)>();
        List<Vector3> palmSpots = new List<Vector3>();
        float totalLength = 0f;

        foreach (List<Vector3> chain in coasts)
        {
            float u = 0f;
            float sincePier = 30f, sincePalm = 0f, sinceBollard = 0f;
            for (int i = 0; i + 1 < chain.Count; i++)
            {
                Vector3 a = chain[i], b = chain[i + 1];
                Vector3 na = WaterNormal(field, chain, i), nb = WaterNormal(field, chain, i + 1);
                float ha = CityHeight(track, field, a) + 0.1f, hb = CityHeight(track, field, b) + 0.1f;
                Vector3 ta = new Vector3(a.x, ha, a.z), tb = new Vector3(b.x, hb, b.z);
                Vector3 ia = a - na * CapWidth, ib = b - nb * CapWidth;
                ia.y = CityHeight(track, field, ia) + 0.1f;
                ib.y = CityHeight(track, field, ib) + 0.1f;
                float len = Vector3.Distance(a, b);
                quay.Quad(1, new Vector3(a.x, seabed, a.z), new Vector3(b.x, seabed, b.z), tb, ta, (na + nb) * 0.5f, stone, Style(6),
                    new Vector2(u, seabed - waterY), new Vector2(u + len, seabed - waterY), new Vector2(u + len, hb - waterY), new Vector2(u, ha - waterY));
                quay.Quad(0, ia, ib, tb, ta, Vector3.up, Color.white, Plain);
                quay.Quad(1, ia - Vector3.up * 0.35f, ib - Vector3.up * 0.35f, ib, ia, -(na + nb) * 0.5f, stone * 0.95f, Plain);
                MarkStrip(field, a, b, na * 2f, -na * (CapWidth + 1f));
                u += len;
                totalLength += len;
                sincePier += len;
                sincePalm += len;
                sinceBollard += len;
                if (sinceBollard > 9f)
                {
                    sinceBollard = 0f;
                    quay.Box(1, ta - na * 0.6f + Vector3.up * 0.28f, Vector3.Cross(Vector3.up, na), Vector3.up, na, new Vector3(0.18f, 0.28f, 0.18f), bollard, bollard, Plain);
                }

                if (sincePalm > 13f && field.DistAt(a) < CoastDistance + 12f)
                {
                    sincePalm = 0f;
                    palmSpots.Add(new Vector3(a.x, ha, a.z) - na * 2.6f);
                }

                // Pantalán: donde hay agua delante en 40 m y no es junto a la pista.
                if (sincePier > 70f && i > 10 && i + 10 < chain.Count && PierFits(field, a, na))
                {
                    sincePier = 0f;
                    pierRoots.Add((new Vector3(a.x, waterY, a.z), na));
                }
            }
        }

        // Pantalanes de madera con yates a los dos lados.
        Transform yachts = Group(parent, "Yates");
        Mesh[] yachtMeshes = BuildYachtMeshes();
        List<Vector3> yachtSpots = new List<Vector3>();
        int yachtCount = 0;
        foreach ((Vector3 p, Vector3 n) in pierRoots)
        {
            Vector3 side = Vector3.Cross(Vector3.up, n);
            float deck = waterY + 0.9f;
            Vector3 start = new Vector3(p.x, deck, p.z) - n * 0.5f, end = start + n * 40f;
            piers.Box(0, (start + end) * 0.5f, side, Vector3.up, n, new Vector3(1.6f, 0.12f, 20.25f), wood, wood, Plain);
            for (float s = 2f; s <= 40f; s += 4f)
            {
                foreach (float o in new[] { -1.45f, 1.45f })
                {
                    piers.Box(0, start + n * s + side * o + Vector3.down * 1.4f, side, Vector3.up, n, new Vector3(0.14f, 1.4f, 0.14f), wood * 0.7f, wood * 0.7f, Plain);
                }
            }

            foreach (int o in new[] { -1, 1 })
            {
                for (float s = 3f; s < 38f;)
                {
                    int variant = random.Next(yachtMeshes.Length);
                    float beam = YachtBeam(variant), length = YachtLengths[variant];
                    s += beam * 0.5f;
                    Vector3 dir = side * o;
                    Vector3 spot = new Vector3(p.x, waterY, p.z) + n * s + dir * (1.6f + 0.6f + length * 0.5f);
                    s += beam * 0.5f + 1.4f;
                    if (s > 40f || field.CoastAt(spot) < 4f || field.CoastAt(spot + dir * length * 0.5f) < 3f)
                    {
                        continue;
                    }

                    // Amarrados de popa al pantalán (la proa hacia fuera), como en un puerto deportivo.
                    PlaceYacht(yachts, yachtMeshes[variant], spot, Quaternion.LookRotation(dir, Vector3.up) * Quaternion.Euler(0f, -90f, 0f), yachtCount++);
                    yachtSpots.Add(spot);
                }
            }

            MarkStrip(field, start, end, side * -6f, side * 6f);
        }

        // Yates fondeados en el puerto.
        for (int attempt = 0; attempt < 400 && yachtCount < 34; attempt++)
        {
            Vector3 spot = new Vector3(Mathf.Lerp(field.MinX, field.MinX + field.Nx * Cell, (float)random.NextDouble()), waterY, Mathf.Lerp(field.MinZ, field.MinZ + field.Nz * Cell, (float)random.NextDouble()));
            float coast = field.CoastAt(spot);
            if (coast < 22f || coast > 59f)
            {
                continue;
            }

            bool clear = true;
            foreach (Vector3 other in yachtSpots)
            {
                if ((other - spot).sqrMagnitude < 26f * 26f) { clear = false; break; }
            }

            foreach ((Vector3 p, _) in pierRoots)
            {
                if ((p - spot).sqrMagnitude < 50f * 50f) { clear = false; break; }
            }

            if (!clear)
            {
                continue;
            }

            int variant = random.Next(yachtMeshes.Length);
            PlaceYacht(yachts, yachtMeshes[variant], spot, Quaternion.Euler(0f, (float)random.NextDouble() * 360f, 0f), yachtCount++);
            yachtSpots.Add(spot);
        }

        AddObject("Muelle y paseo", parent, quay, new[] { sidewalk, solid }, true);
        if (!piers.Empty)
        {
            AddObject("Pantalanes", parent, piers, new[] { solid }, false);
        }

        // Agua: un plano grande (llega al horizonte por el sur; bajo la ciudad no se ve).
        GameObject sea = GameObject.CreatePrimitive(PrimitiveType.Quad);
        sea.name = "Agua";
        Object.DestroyImmediate(sea.GetComponent<Collider>());
        sea.transform.SetParent(parent, false);
        Vector3 middle = field.Point(field.Nx / 2, field.Nz / 2);
        sea.transform.position = new Vector3(middle.x, waterY, middle.z);
        sea.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        sea.transform.localScale = new Vector3(4000f, 4000f, 1f);
        MeshRenderer seaRenderer = sea.GetComponent<MeshRenderer>();
        seaRenderer.sharedMaterial = water;
        seaRenderer.shadowCastingMode = ShadowCastingMode.Off;

        // Palmeras del paseo y gradas mirando a la pista.
        int stands = BuildHarborStands(parent, track, field, ground, random);
        Transform palms = Group(parent, "Palmeras");
        Mesh[] palmMeshes = BuildPalmMeshes();
        int palmCount = 0;
        foreach (Vector3 spot in palmSpots)
        {
            if (field.ToCell(spot, out int x, out int z) && field.Occupied[field.Id(x, z)] == 2)
            {
                continue;   // ahí hay una grada
            }

            GameObject palm = new GameObject("Palmera " + (++palmCount));
            palm.transform.SetParent(palms, false);
            palm.transform.position = spot;
            palm.transform.rotation = Quaternion.Euler(0f, (float)random.NextDouble() * 360f, 0f);
            float scale = 0.85f + (float)random.NextDouble() * 0.35f;
            palm.transform.localScale = Vector3.one * scale;
            palm.AddComponent<MeshFilter>().sharedMesh = palmMeshes[random.Next(palmMeshes.Length)];
            palm.AddComponent<MeshRenderer>().sharedMaterial = palmMaterial;
            GameObjectUtility.SetStaticEditorFlags(palm, StaticEditorFlags.OccludeeStatic);
        }

        report.Add($"puerto: {totalLength:0} m de muelle, {pierRoots.Count} pantalanes, {yachtCount} yates, {palmCount} palmeras, {stands} gradas");
    }

    private static bool PierFits(Field field, Vector3 p, Vector3 n)
    {
        for (float s = 3f; s <= 46f; s += 3f)
        {
            if (field.CoastAt(p + n * s) < Mathf.Min(s * 0.5f, 6f))
            {
                return false;
            }
        }

        return field.DistAt(p) > CoastDistance - 2f;
    }

    private static void PlaceYacht(Transform parent, Mesh mesh, Vector3 position, Quaternion rotation, int index)
    {
        GameObject yacht = new GameObject("Yate " + (index + 1));
        yacht.transform.SetParent(parent, false);
        yacht.transform.SetPositionAndRotation(position, rotation);
        yacht.AddComponent<MeshFilter>().sharedMesh = mesh;
        yacht.AddComponent<MeshRenderer>().sharedMaterial = solid;
    }

    private static int BuildHarborStands(Transform parent, Track track, Field field, MeshCollider ground, System.Random random)
    {
        Transform stands = Group(parent, "Gradas del puerto");
        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelFolder + "grandStandCovered.fbx");
        if (asset == null)
        {
            return 0;
        }

        int placed = 0;
        int lastPlaced = -1;
        for (int i = 0; i < track.N && placed < 5; i += 3)
        {
            if (Mathf.Abs(track.Curv[i]) > 1f / 90f || track.InPit[i] || track.InTunnel[i] || (lastPlaced >= 0 && track.Gap(i, lastPlaced) < 40))
            {
                continue;
            }

            foreach (int side in new[] { -1, 1 })
            {
                // ¿Muelle a este lado y a la distancia del paseo?
                float coastAt = -1f;
                for (float o = 14f; o < 40f; o += 0.5f)
                {
                    if (field.CoastAt(track.C[i] + track.R[i] * side * o) > -CapWidth + 0.5f)
                    {
                        coastAt = o;
                        break;
                    }
                }

                if (coastAt < 0f)
                {
                    continue;
                }

                float near = track.Half + KerbWidth + BarrierGap + BarrierThickness + SidewalkWidth + 1f;
                float depth = coastAt + CapWidth - 2f - near;
                if (depth < 6f)
                {
                    continue;
                }

                Vector3 center = track.C[i] + track.R[i] * side * (near + depth * 0.5f);
                if (field.CoastAt(center) > -2f)
                {
                    continue;
                }

                GameObject stand = (GameObject)PrefabUtility.InstantiatePrefab(asset, stands);
                stand.transform.rotation = Quaternion.LookRotation(track.R[i] * side, Vector3.up);   // frente (-Z) hacia la pista
                stand.transform.position = center;
                Bounds local = LocalBounds(stand);
                float scale = Mathf.Min(16f / Mathf.Max(0.01f, local.size.x), Mathf.Min(depth, 9f) / Mathf.Max(0.01f, local.size.z));
                stand.transform.localScale = Vector3.one * scale;
                Bounds world = WorldBounds(stand);
                float baseY = CityHeight(track, field, center) + 0.1f;
                stand.transform.position += new Vector3(center.x - world.center.x, baseY - world.min.y, center.z - world.center.z);
                GameObjectUtility.SetStaticEditorFlags(stand, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic);
                Bounds placedBounds = WorldBounds(stand);
                for (float x = placedBounds.min.x; x <= placedBounds.max.x; x += 1f)
                {
                    for (float z = placedBounds.min.z; z <= placedBounds.max.z; z += 1f)
                    {
                        if (field.ToCell(new Vector3(x, 0f, z), out int cx, out int cz))
                        {
                            field.Occupied[field.Id(cx, cz)] = 2;
                        }
                    }
                }

                placed++;
                lastPlaced = i;
                break;
            }
        }

        return placed;
    }

    // ---------- Edificios ----------

    // Lo que ya hay en la escena (boxes, gradas, pórtico, coches...) no se tapa.
    private static void BlockSceneObjects(Scene scene, Field field, Transform cityRoot)
    {
        foreach (GameObject rootObject in scene.GetRootGameObjects())
        {
            if (rootObject.transform == cityRoot)
            {
                continue;
            }

            foreach (Renderer renderer in rootObject.GetComponentsInChildren<Renderer>(true))
            {
                string name = renderer.gameObject.name;
                if (name == "Terreno" || name.StartsWith("Asfalto") || name.StartsWith("Pianos") || renderer is ParticleSystemRenderer)
                {
                    continue;
                }

                Bounds b = renderer.bounds;
                if (Mathf.Max(b.size.x, b.size.z) > 25f)
                {
                    // Algo largo y en diagonal (pit lane, muro del pit, líneas pintadas): por sus vértices.
                    MeshFilter filter = renderer.GetComponent<MeshFilter>();
                    if (filter != null && filter.sharedMesh != null && filter.sharedMesh.isReadable)
                    {
                        Vector3[] vertices = filter.sharedMesh.vertices;
                        for (int i = 0; i < vertices.Length; i += Mathf.Max(1, vertices.Length / 4000))
                        {
                            Stamp(field, renderer.transform.TransformPoint(vertices[i]), 3f, 1);
                        }
                    }

                    continue;
                }

                for (float x = b.min.x - 1.5f; x <= b.max.x + 1.5f; x += 1f)
                {
                    for (float z = b.min.z - 1.5f; z <= b.max.z + 1.5f; z += 1f)
                    {
                        if (field.ToCell(new Vector3(x, 0f, z), out int cx, out int cz) && field.Occupied[field.Id(cx, cz)] == 0)
                        {
                            field.Occupied[field.Id(cx, cz)] = 1;
                        }
                    }
                }
            }
        }
    }

    private sealed class Plan
    {
        public Vector3 Center, Ax, Az;   // Az: de la fachada principal hacia atrás (la principal mira a -Az)
        public float W, D, BaseY;
        public int Floors;
        public float FloorH, GroundH;
        public bool Front, Modern, Hip;
        public Color Facade, Roof;
        public float Shutter;
        public int Balconies;            // 0 no, 1 en cada ventana, 2 alternos, 3 corrido
    }

    private static void BuildCity(Transform root, Track track, Field field, MeshCollider ground, System.Random random)
    {
        float frontLine = track.Half + KerbWidth + BarrierGap + BarrierThickness + SidewalkWidth + 0.4f;
        // Prohibido: la pista con sus barreras y aceras, el agua y el paseo, y el borde del terreno.
        for (int z = 0; z < field.Nz; z++)
        {
            for (int x = 0; x < field.Nx; x++)
            {
                int id = field.Id(x, z);
                bool edge = x < 4 || z < 4 || x >= field.Nx - 4 || z >= field.Nz - 4;
                if (field.Dist[id] < frontLine - 0.3f || field.Coast[id] > -(CapWidth + 1f) || edge)
                {
                    if (field.Occupied[id] == 0) field.Occupied[id] = 1;
                }
            }
        }

        List<Plan> plans = new List<Plan>();
        // 1. Fachadas a la pista, una detrás de otra, a los dos lados.
        foreach (int side in new[] { -1, 1 })
        {
            for (int i = 0; i < track.N;)
            {
                bool placed = false;
                float[] widths = { 10f + (float)random.NextDouble() * 8f, 8f, 6f };
                foreach (float w in widths)
                {
                    int mid = track.Wrap(i + Mathf.RoundToInt(w * 0.5f));
                    Vector3 t = track.Tangent(mid), r = track.R[mid] * side;
                    float d = 10f + (float)random.NextDouble() * 6f;
                    for (int attempt = 0; attempt < 2 && !placed; attempt++, d = 8f)
                    {
                        Vector3 center = track.C[mid] + r * (frontLine + d * 0.5f);
                        if (RectFree(field, center, t, r, w * 0.5f, d * 0.5f))
                        {
                            Plan plan = NewPlan(random, center, t, r, w, d, true);
                            if (SetBase(plan, ground))
                            {
                                Mark(field, plan);
                                plans.Add(plan);
                                placed = true;
                            }
                        }
                    }

                    if (placed)
                    {
                        i += Mathf.RoundToInt(w) + (random.NextDouble() < 0.12 ? 3 : 0);
                        break;
                    }
                }

                if (!placed)
                {
                    i += 2;
                }
            }
        }

        int front = plans.Count;
        // 2. Manzanas detrás: puntos en rejilla con algo de desorden, de cerca a lejos de la pista.
        List<(float d, Vector3 p)> candidates = new List<(float, Vector3)>();
        for (float x = field.MinX + 8f; x < field.MinX + field.Nx * Cell - 8f; x += 11f)
        {
            for (float z = field.MinZ + 8f; z < field.MinZ + field.Nz * Cell - 8f; z += 11f)
            {
                Vector3 p = new Vector3(x + (float)(random.NextDouble() - 0.5) * 5f, 0f, z + (float)(random.NextDouble() - 0.5) * 5f);
                float d = field.DistAt(p);
                if (field.CoastAt(p) < -(CapWidth + 3f))
                {
                    candidates.Add((d, p));
                }
            }
        }

        candidates.Sort((a, b) => a.d.CompareTo(b.d));
        foreach ((float d, Vector3 p) in candidates)
        {
            if (plans.Count > 1500)
            {
                break;
            }

            if (!field.ToCell(p, out int cx, out int cz))
            {
                continue;
            }

            int nearest = field.Nearest[field.Id(cx, cz)];
            Vector3 t = nearest >= 0 ? track.Tangent(nearest) : Vector3.right;
            t = Quaternion.Euler(0f, (float)(random.NextDouble() - 0.5) * 10f, 0f) * t;
            Vector3 az = Vector3.Cross(t, Vector3.up);
            if (nearest >= 0 && Vector3.Dot(az, Flat(p - track.C[nearest])) < 0f)
            {
                az = -az;   // la fachada principal mira hacia la pista
            }

            float[] sizes = { 18f, 13f, 9f };
            foreach (float size in sizes)
            {
                float w = size + (float)random.NextDouble() * 5f, depth = size * 0.8f + (float)random.NextDouble() * 5f;
                if (RectFree(field, p, t, az, w * 0.5f, depth * 0.5f))
                {
                    Plan plan = NewPlan(random, p, t, az, w, depth, false);
                    if (d > 70f && random.NextDouble() < 0.1)
                    {
                        plan.Modern = true;
                        plan.Hip = false;
                        plan.Floors = 11 + random.Next(9);
                        plan.Facade = Modern[random.Next(Modern.Length)];
                        plan.Balconies = 3;
                    }

                    if (SetBase(plan, ground))
                    {
                        Mark(field, plan);
                        plans.Add(plan);
                    }

                    break;
                }
            }
        }

        // Mallas por zonas de 100 m (se recortan bien con la cámara).
        Transform parent = Group(root, "Edificios");
        Dictionary<Vector2Int, MB> chunks = new Dictionary<Vector2Int, MB>();
        foreach (Plan plan in plans)
        {
            Vector2Int key = new Vector2Int(Mathf.FloorToInt(plan.Center.x / 100f), Mathf.FloorToInt(plan.Center.z / 100f));
            if (!chunks.TryGetValue(key, out MB mb))
            {
                mb = new MB(2);
                chunks[key] = mb;
            }

            AddBuilding(mb, plan, random);
        }

        foreach (KeyValuePair<Vector2Int, MB> pair in chunks)
        {
            AddObject($"Edificios {pair.Key.x}_{pair.Key.y}", parent, pair.Value, new[] { solid, thin }, false);
        }

        report.Add($"{plans.Count} edificios ({front} con fachada a la pista)");
    }

    private static Plan NewPlan(System.Random random, Vector3 center, Vector3 ax, Vector3 az, float w, float d, bool front)
    {
        Plan plan = new Plan
        {
            Center = center,
            Ax = ax.normalized,
            Az = az.normalized,
            W = w,
            D = d,
            Front = front,
            Floors = front ? 4 + random.Next(4) : 4 + random.Next(5),
            FloorH = 3.05f + (float)random.NextDouble() * 0.3f,
            GroundH = front ? 4.2f : 3.6f,
            Facade = Facades[random.Next(Facades.Length)],
            Roof = Roofs[random.Next(Roofs.Length)],
            Shutter = random.Next(5) * 0.25f,
            Balconies = random.Next(4),
        };
        plan.Hip = plan.Floors <= 6 && w < 20f && d < 20f && random.NextDouble() < 0.45;
        plan.Modern = random.NextDouble() < 0.08;
        if (plan.Modern)
        {
            plan.Facade = Modern[random.Next(Modern.Length)];
            plan.Hip = false;
            plan.Balconies = 3;
        }

        return plan;
    }

    private static bool RectFree(Field field, Vector3 center, Vector3 ax, Vector3 az, float hw, float hd)
    {
        for (float a = -hw; a <= hw + 0.01f; a += 0.8f)
        {
            for (float b = -hd; b <= hd + 0.01f; b += 0.8f)
            {
                Vector3 p = center + ax * a + az * b;
                if (!field.ToCell(p, out int x, out int z) || field.Occupied[field.Id(x, z)] != 0)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static void Mark(Field field, Plan plan)
    {
        for (float a = -plan.W * 0.5f - 0.3f; a <= plan.W * 0.5f + 0.31f; a += 0.6f)
        {
            for (float b = -plan.D * 0.5f - 0.3f; b <= plan.D * 0.5f + 0.31f; b += 0.6f)
            {
                if (field.ToCell(plan.Center + plan.Ax * a + plan.Az * b, out int x, out int z))
                {
                    field.Occupied[field.Id(x, z)] = 2;
                }
            }
        }
    }

    // El edificio se apoya en el punto más bajo de su huella (y baja 3 m más, por las cuestas).
    private static bool SetBase(Plan plan, MeshCollider ground)
    {
        float lowest = float.MaxValue;
        for (int k = 0; k < 9; k++)
        {
            float a = (k % 3 - 1) * plan.W * 0.48f, b = (k / 3 - 1) * plan.D * 0.48f;
            Vector3 p = plan.Center + plan.Ax * a + plan.Az * b;
            if (!ground.Raycast(new Ray(new Vector3(p.x, 500f, p.z), Vector3.down), out RaycastHit hit, 1000f))
            {
                return false;
            }

            lowest = Mathf.Min(lowest, hit.point.y);
        }

        plan.BaseY = lowest;
        plan.Center.y = lowest;
        return true;
    }

    private static void AddBuilding(MB mb, Plan p, System.Random random)
    {
        float top = p.BaseY + p.GroundH + p.Floors * p.FloorH;
        float bottom = p.BaseY - 3f;
        float style = p.Modern ? 2f : 1f;
        Vector3 hx = p.Ax * (p.W * 0.5f), hz = p.Az * (p.D * 0.5f);
        Vector3 c = new Vector3(p.Center.x, 0f, p.Center.z);
        Color facade = WithA(p.Facade, p.Shutter);
        // Cuatro fachadas: la principal mira a -Az.
        (Vector3 normal, Vector3 left, Vector3 right, float length, bool main)[] faces =
        {
            (-p.Az, c - hz + hx, c - hz - hx, p.W, true),
            (p.Az, c + hz - hx, c + hz + hx, p.W, false),
            (p.Ax, c + hx + hz, c + hx - hz, p.D, false),
            (-p.Ax, c - hx - hz, c - hx + hz, p.D, false),
        };

        foreach ((Vector3 normal, Vector3 left, Vector3 right, float length, bool main) in faces)
        {
            float bays = Mathf.Max(1f, Mathf.Round(length / (p.Modern ? 3.2f : 2.9f)));
            float bay = length / bays;
            Vector4 data = Style(style, bay, p.FloorH, p.GroundH);
            float h = top - p.BaseY;
            mb.Quad(0, new Vector3(left.x, bottom, left.z), new Vector3(right.x, bottom, right.z), new Vector3(right.x, top, right.z), new Vector3(left.x, top, left.z), normal, facade, data,
                new Vector2(0f, -3f), new Vector2(length, -3f), new Vector2(length, h), new Vector2(0f, h));

            if (main && p.Front && !p.Modern)
            {
                AddShopAwnings(mb, p, left, right, normal, bay, (int)bays, random);
            }

            if (main && p.Balconies > 0 && p.Floors >= 3)
            {
                AddBalconies(mb, p, left, right, normal, bay, (int)bays, random);
            }
        }

        Color trim = p.Modern ? p.Facade * 0.85f : Color.Lerp(p.Facade, Color.white, 0.35f);
        trim.a = 1f;
        Color roofFlat = Hex(0xBDB6AA);
        if (p.Hip)
        {
            mb.Box(0, new Vector3(c.x, top - 0.18f, c.z), p.Ax, Vector3.up, p.Az, new Vector3(p.W * 0.5f + 0.12f, 0.18f, p.D * 0.5f + 0.12f), trim, trim, Plain);
            AddHipRoof(mb, c, p.Ax, p.Az, p.W * 0.5f + 0.45f, p.D * 0.5f + 0.45f, top, p.Roof);
        }
        else
        {
            // Cornisa (su tapa es la azotea), pretil y casetón.
            mb.Box(0, new Vector3(c.x, top + 0.17f, c.z), p.Ax, Vector3.up, p.Az, new Vector3(p.W * 0.5f + 0.22f, 0.22f, p.D * 0.5f + 0.22f), trim, roofFlat, Plain);
            float ph = 0.75f, py = top + 0.39f + ph * 0.5f, inset = 0.1f, thick = 0.22f;
            float ex = p.W * 0.5f + 0.22f - inset, ez = p.D * 0.5f + 0.22f - inset;
            mb.Box(0, new Vector3(c.x, py, c.z) + p.Az * (ez - thick * 0.5f), p.Ax, Vector3.up, p.Az, new Vector3(ex, ph * 0.5f, thick * 0.5f), facade, trim, Plain);
            mb.Box(0, new Vector3(c.x, py, c.z) - p.Az * (ez - thick * 0.5f), p.Ax, Vector3.up, p.Az, new Vector3(ex, ph * 0.5f, thick * 0.5f), facade, trim, Plain);
            mb.Box(0, new Vector3(c.x, py, c.z) + p.Ax * (ex - thick * 0.5f), p.Ax, Vector3.up, p.Az, new Vector3(thick * 0.5f, ph * 0.5f, ez - thick), facade, trim, Plain);
            mb.Box(0, new Vector3(c.x, py, c.z) - p.Ax * (ex - thick * 0.5f), p.Ax, Vector3.up, p.Az, new Vector3(thick * 0.5f, ph * 0.5f, ez - thick), facade, trim, Plain);
            if (p.W > 9f && p.D > 9f)
            {
                Vector3 hut = new Vector3(c.x, top + 0.39f + 1.2f, c.z) + p.Ax * ((float)random.NextDouble() - 0.5f) * (p.W - 6f) + p.Az * ((float)random.NextDouble() - 0.5f) * (p.D - 6f);
                mb.Box(0, hut, p.Ax, Vector3.up, p.Az, new Vector3(1.4f, 1.2f, 1.4f), p.Facade * 0.95f, roofFlat * 0.9f, Plain);
            }
        }
    }

    private static void AddHipRoof(MB mb, Vector3 c, Vector3 ax, Vector3 az, float hx, float hz, float y, Color roof)
    {
        bool alongX = hx >= hz;
        float rise = Mathf.Min(hx, hz) * 0.55f;
        Vector3 long1 = alongX ? ax : az, short1 = alongX ? az : ax;
        float hl = alongX ? hx : hz, hs = alongX ? hz : hx;
        float ridgeHalf = Mathf.Max(0f, hl - hs);
        Vector3 baseC = new Vector3(c.x, y, c.z);
        Vector3 r0 = baseC + Vector3.up * rise - long1 * ridgeHalf, r1 = baseC + Vector3.up * rise + long1 * ridgeHalf;
        Vector3 e00 = baseC - long1 * hl - short1 * hs, e10 = baseC + long1 * hl - short1 * hs;
        Vector3 e01 = baseC - long1 * hl + short1 * hs, e11 = baseC + long1 * hl + short1 * hs;
        Vector4 tiles = Style(3);
        float slope = Mathf.Sqrt(rise * rise + hs * hs);
        float slopeEnd = Mathf.Sqrt(rise * rise + (hl - ridgeHalf) * (hl - ridgeHalf));
        // Faldones largos (trapecios) y cortos (triángulos).
        mb.Quad(0, e00, e10, r1, r0, -short1 + Vector3.up, roof, tiles, new Vector2(0f, 0f), new Vector2(hl * 2f, 0f), new Vector2(hl + ridgeHalf, slope), new Vector2(hl - ridgeHalf, slope));
        mb.Quad(0, e11, e01, r0, r1, short1 + Vector3.up, roof, tiles, new Vector2(0f, 0f), new Vector2(hl * 2f, 0f), new Vector2(hl + ridgeHalf, slope), new Vector2(hl - ridgeHalf, slope));
        mb.Tri(0, e01, e00, r0, -long1 + Vector3.up, roof, tiles, new Vector2(0f, 0f), new Vector2(hs * 2f, 0f), new Vector2(hs, slopeEnd));
        mb.Tri(0, e10, e11, r1, long1 + Vector3.up, roof, tiles, new Vector2(0f, 0f), new Vector2(hs * 2f, 0f), new Vector2(hs, slopeEnd));
        mb.Quad(0, e00, e10, e11, e01, Vector3.down, Hex(0x6E5A4C), Plain);
    }

    private static void AddShopAwnings(MB mb, Plan p, Vector3 left, Vector3 right, Vector3 normal, float bay, int bays, System.Random random)
    {
        Vector3 along = (right - left).normalized;
        for (int b = 0; b < bays; b++)
        {
            if (random.NextDouble() > 0.6)
            {
                continue;
            }

            Color color = Awnings[random.Next(Awnings.Length)];
            Vector3 centre = left + along * (bay * (b + 0.5f));
            float half = bay * 0.42f;
            float y = p.BaseY + p.GroundH - 0.9f;
            Vector3 a = new Vector3(centre.x, y, centre.z) - along * half + normal * 0.02f;
            Vector3 bb = new Vector3(centre.x, y, centre.z) + along * half + normal * 0.02f;
            Vector3 a2 = a + normal * 1.5f + Vector3.down * 0.65f, b2 = bb + normal * 1.5f + Vector3.down * 0.65f;
            float u = half * 2f;
            mb.Quad(1, a2, b2, bb, a, Vector3.up + normal, color, Style(7), new Vector2(0f, 0f), new Vector2(u, 0f), new Vector2(u, 1f), new Vector2(0f, 1f));
            mb.Quad(1, a2 + Vector3.down * 0.28f, b2 + Vector3.down * 0.28f, b2, a2, normal, color, Style(7), new Vector2(0f, 0f), new Vector2(u, 0f), new Vector2(u, 0.28f), new Vector2(0f, 0.28f));
        }
    }

    private static void AddBalconies(MB mb, Plan p, Vector3 left, Vector3 right, Vector3 normal, float bay, int bays, System.Random random)
    {
        Vector3 along = (right - left).normalized;
        Color slab = Color.Lerp(p.Facade, Color.white, 0.4f);
        Color rail = p.Modern ? Hex(0x9AA6AE) : Hex(0x2F3437);
        int maxFloor = Mathf.Min(p.Floors - 1, p.Modern ? p.Floors - 1 : 6);
        for (int floor = 1; floor <= maxFloor; floor++)
        {
            float y = p.BaseY + p.GroundH + floor * p.FloorH;
            if (p.Balconies == 3)
            {
                // Balcón corrido de lado a lado.
                float length = (right - left).magnitude - 0.8f;
                Vector3 centre = (left + right) * 0.5f;
                AddBalcony(mb, new Vector3(centre.x, y, centre.z), along, normal, length * 0.5f, p.Modern ? 1.1f : 0.85f, slab, rail);
                continue;
            }

            for (int b = 0; b < bays; b++)
            {
                if (p.Balconies == 2 && (b + floor) % 2 == 1)
                {
                    continue;
                }

                Vector3 centre = left + along * (bay * (b + 0.5f));
                AddBalcony(mb, new Vector3(centre.x, y, centre.z), along, normal, bay * 0.33f, 0.7f, slab, rail);
            }
        }
    }

    private static void AddBalcony(MB mb, Vector3 floorCentre, Vector3 along, Vector3 normal, float halfWidth, float depth, Color slab, Color rail)
    {
        mb.Box(0, floorCentre + normal * (depth * 0.5f) + Vector3.up * 0.07f, along, Vector3.up, normal, new Vector3(halfWidth, 0.08f, depth * 0.5f), slab, slab, Plain, true);
        Vector3 front = floorCentre + normal * (depth - 0.03f) + Vector3.up * 0.15f;
        Vector3 a = front - along * halfWidth, b = front + along * halfWidth;
        float w = halfWidth * 2f;
        Vector4 data = Style(8);
        mb.Quad(1, a, b, b + Vector3.up, a + Vector3.up, normal, rail, data, new Vector2(0f, 0f), new Vector2(w, 0f), new Vector2(w, 1f), new Vector2(0f, 1f));
        Vector3 backA = floorCentre - along * halfWidth + Vector3.up * 0.15f, backB = floorCentre + along * halfWidth + Vector3.up * 0.15f;
        mb.Quad(1, backA, a, a + Vector3.up, backA + Vector3.up, -along, rail, data, new Vector2(0f, 0f), new Vector2(depth, 0f), new Vector2(depth, 1f), new Vector2(0f, 1f));
        mb.Quad(1, b, backB, backB + Vector3.up, b + Vector3.up, along, rail, data, new Vector2(0f, 0f), new Vector2(depth, 0f), new Vector2(depth, 1f), new Vector2(0f, 1f));
    }

    // ---------- Montañas del fondo (con casitas) ----------

    private static void BuildBackdrop(Transform root, Field field, MeshCollider ground, float waterY, System.Random random)
    {
        float minX = field.MinX, minZ = field.MinZ, maxX = field.MinX + (field.Nx - 1) * Cell, maxZ = field.MinZ + (field.Nz - 1) * Cell;
        const float step = 25f, reach = 650f;
        int nx = Mathf.CeilToInt((maxX - minX + reach * 2f) / step) + 1, nz = Mathf.CeilToInt((maxZ - minZ + reach * 2f) / step) + 1;
        float[,] h = new float[nx, nz];
        bool[,] inside = new bool[nx, nz];
        for (int x = 0; x < nx; x++)
        {
            for (int z = 0; z < nz; z++)
            {
                Vector3 p = new Vector3(minX - reach + x * step, 0f, minZ - reach + z * step);
                float ex = Mathf.Max(minX - p.x, p.x - maxX, 0f), ez = Mathf.Max(minZ - p.z, p.z - maxZ, 0f);
                float outside = Mathf.Sqrt(ex * ex + ez * ez);
                Vector3 edge = new Vector3(Mathf.Clamp(p.x, minX + 6f, maxX - 6f), 0f, Mathf.Clamp(p.z, minZ + 6f, maxZ - 6f));
                float land = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(5f, -30f, field.CoastAt(edge)));
                float baseY = waterY + 1f;
                if (land > 0.01f && ground.Raycast(new Ray(new Vector3(edge.x, 500f, edge.z), Vector3.down), out RaycastHit hit, 1000f))
                {
                    baseY = hit.point.y - 0.6f;
                }

                float noise = Mathf.PerlinNoise(p.x / 260f + 3.3f, p.z / 260f + 8.1f) * 0.65f + Mathf.PerlinNoise(p.x / 90f + 1.7f, p.z / 90f + 4.4f) * 0.35f;
                float mountain = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 260f, outside)) * (45f + 120f * noise);
                // Dentro del terreno de la ciudad, por debajo de él (así la montaña empieza justo en el borde, sin huecos).
                inside[x, z] = outside < 0.5f;
                h[x, z] = inside[x, z] ? Mathf.Lerp(waterY - 8f, baseY - 1.5f, land) : Mathf.Lerp(waterY - 8f, baseY + mountain, land);
            }
        }

        MB mb = new MB(1);
        Color grass = Hex(0x6E8F4E), scrub = Hex(0x5B7A45), rock = Hex(0xA39A8A);
        for (int x = 0; x + 1 < nx; x++)
        {
            for (int z = 0; z + 1 < nz; z++)
            {
                if (inside[x, z] && inside[x + 1, z] && inside[x, z + 1] && inside[x + 1, z + 1])
                {
                    continue;   // dentro del terreno de la ciudad
                }

                Vector3 p00 = new Vector3(minX - reach + x * step, h[x, z], minZ - reach + z * step);
                Vector3 p10 = p00 + new Vector3(step, h[x + 1, z] - h[x, z], 0f);
                Vector3 p01 = p00 + new Vector3(0f, h[x, z + 1] - h[x, z], step);
                Vector3 p11 = p00 + new Vector3(step, h[x + 1, z + 1] - h[x, z], step);
                foreach ((Vector3 a, Vector3 b, Vector3 cc) in new[] { (p00, p01, p11), (p00, p11, p10) })
                {
                    float y = (a.y + b.y + cc.y) / 3f - waterY;
                    Vector3 n = Vector3.Cross(b - a, cc - a).normalized;
                    float steep = 1f - Mathf.Abs(n.y);
                    float noise = Mathf.PerlinNoise(a.x * 0.01f, a.z * 0.01f);
                    Color color = Color.Lerp(Color.Lerp(grass, scrub, noise), rock, Mathf.Clamp01((y - 70f) / 60f + steep * 1.2f - 0.3f));
                    mb.Tri(0, a, b, cc, Vector3.up, color, Plain, Vector2.zero, Vector2.zero, Vector2.zero);
                }
            }
        }

        // Casitas en las laderas bajas (de lejos dan la idea de pueblo en la montaña).
        int houses = 0;
        for (int attempt = 0; attempt < 6000 && houses < 420; attempt++)
        {
            int x = 1 + random.Next(nx - 3), z = 1 + random.Next(nz - 3);
            float hh = h[x, z];
            if (hh < waterY + 3f)
            {
                continue;
            }

            Vector3 p = new Vector3(minX - reach + x * step + (float)random.NextDouble() * step, 0f, minZ - reach + z * step + (float)random.NextDouble() * step);
            float ex = Mathf.Max(minX - p.x, p.x - maxX, 0f), ez = Mathf.Max(minZ - p.z, p.z - maxZ, 0f);
            float outside = Mathf.Sqrt(ex * ex + ez * ez);
            if (outside < 20f || outside > 320f || random.NextDouble() > 1.2f - outside / 300f)
            {
                continue;
            }

            float fx = (p.x - (minX - reach)) / step, fz = (p.z - (minZ - reach)) / step;
            int ix = Mathf.Clamp((int)fx, 0, nx - 2), iz = Mathf.Clamp((int)fz, 0, nz - 2);
            float tx = fx - ix, tz = fz - iz;
            float y = Mathf.Lerp(Mathf.Lerp(h[ix, iz], h[ix + 1, iz], tx), Mathf.Lerp(h[ix, iz + 1], h[ix + 1, iz + 1], tx), tz);
            Vector3 ax = Quaternion.Euler(0f, (float)random.NextDouble() * 360f, 0f) * Vector3.right;
            Vector3 az = Vector3.Cross(ax, Vector3.up);
            float w = 6f + (float)random.NextDouble() * 6f, d = 6f + (float)random.NextDouble() * 5f, hgt = 6f + (float)random.NextDouble() * 9f;
            Color facade = Facades[random.Next(Facades.Length)];
            mb.Box(0, new Vector3(p.x, y + hgt * 0.5f - 3f, p.z), ax, Vector3.up, az, new Vector3(w * 0.5f, hgt * 0.5f + 3f, d * 0.5f), facade, Roofs[random.Next(Roofs.Length)], Plain);
            houses++;
        }

        GameObject go = AddObject("Montañas", Group(root, "Fondo"), mb, new[] { solid }, false, false);
        go.GetComponent<MeshRenderer>().receiveShadows = false;
        report.Add($"montañas al fondo con {houses} casitas");
    }

    // ---------- Palmeras y yates (mallas compartidas) ----------

    private static Mesh[] BuildPalmMeshes()
    {
        Mesh[] meshes = new Mesh[3];
        System.Random random = new System.Random(77);
        for (int variant = 0; variant < meshes.Length; variant++)
        {
            MB mb = new MB(1);
            float height = 7f + variant * 1.3f;
            float lean = 0.6f + variant * 0.35f;
            Vector3 leanDir = Quaternion.Euler(0f, variant * 110f, 0f) * Vector3.forward;
            const int rings = 8, sides = 7;
            Vector3 TrunkAt(float t) => Vector3.up * (height * t) + leanDir * (lean * t * t);
            for (int r = 0; r < rings; r++)
            {
                float t0 = r / (float)rings, t1 = (r + 1) / (float)rings;
                float rad0 = Mathf.Lerp(0.3f, 0.17f, t0), rad1 = Mathf.Lerp(0.3f, 0.17f, t1);
                Color bark = r % 2 == 0 ? Hex(0x8A7158) : Hex(0x7A6350);
                for (int s = 0; s < sides; s++)
                {
                    float a0 = s / (float)sides * Mathf.PI * 2f, a1 = (s + 1) / (float)sides * Mathf.PI * 2f;
                    Vector3 d0 = new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0)), d1 = new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1));
                    Vector3 c0 = TrunkAt(t0), c1 = TrunkAt(t1);
                    mb.Quad(0, c0 + d0 * rad0, c0 + d1 * rad0, c1 + d1 * rad1, c1 + d0 * rad1, d0 + d1, bark, Plain);
                }
            }

            Vector3 crown = TrunkAt(1f);
            mb.Box(0, crown + Vector3.down * 0.15f, Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.32f, 0.3f, 0.32f), Hex(0x5E4B36), Hex(0x5E4B36), Plain);
            int fronds = 10;
            for (int k = 0; k < fronds; k++)
            {
                float angle = (k + (float)random.NextDouble() * 0.4f) / fronds * Mathf.PI * 2f;
                Vector3 dir = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                Vector3 side = Vector3.Cross(Vector3.up, dir);
                float length = 3.4f + (float)random.NextDouble() * 1.2f;
                float lift = 0.45f + (float)random.NextDouble() * 0.35f;
                Color green = Color.Lerp(Hex(0x3F7A2E), Hex(0x6E9B3A), (float)random.NextDouble());
                const int segs = 7;
                for (int s = 0; s < segs; s++)
                {
                    float s0 = s / (float)segs, s1 = (s + 1) / (float)segs;
                    Vector3 p0 = crown + dir * (length * s0) + Vector3.up * (length * (lift * s0 - 0.85f * s0 * s0));
                    Vector3 p1 = crown + dir * (length * s1) + Vector3.up * (length * (lift * s1 - 0.85f * s1 * s1));
                    float w0 = 0.65f, w1 = 0.65f;
                    Vector3 droop0 = Vector3.down * (0.18f * s0), droop1 = Vector3.down * (0.18f * s1);
                    mb.Quad(0, p0 - side * w0 + droop0, p1 - side * w1 + droop1, p1 + side * w1 + droop1, p0 + side * w0 + droop0, Vector3.up, green, Style(9),
                        new Vector2(s0, -1f), new Vector2(s1, -1f), new Vector2(s1, 1f), new Vector2(s0, 1f));
                }
            }

            meshes[variant] = SaveMesh(mb.ToMesh("Palmera " + (variant + 1)), "Palmera " + (variant + 1));
        }

        return meshes;
    }

    private static readonly float[] YachtLengths = { 13f, 17f, 23f, 31f };

    private static float YachtBeam(int variant) => YachtLengths[variant] * 0.27f;

    private static Mesh[] BuildYachtMeshes()
    {
        Mesh[] meshes = new Mesh[YachtLengths.Length];
        Color[] stripes = { Hex(0x1E3F7A), Hex(0x2C8C99), Hex(0x8C2A2A), Hex(0x30343A) };
        for (int variant = 0; variant < YachtLengths.Length; variant++)
        {
            MB mb = new MB(1);
            float length = YachtLengths[variant], beam = YachtBeam(variant), half = beam * 0.5f;
            bool sail = variant == 0;
            Color stripe = stripes[variant % stripes.Length];
            const int sections = 10;
            // Casco: secciones de popa (x = -L/2) a proa (x = +L/2), en Z el ancho (luego se gira el yate entero).
            Vector3[,] ring = new Vector3[sections + 1, 4];
            for (int s = 0; s <= sections; s++)
            {
                float t = s / (float)sections;
                float x = -length * 0.5f + length * t;
                float width = half * (t < 0.55f ? 1f : Mathf.Pow(Mathf.Cos((t - 0.55f) / 0.45f * Mathf.PI * 0.5f), 0.75f)) + 0.02f;
                float deck = 1.3f + 0.5f * t * t;
                ring[s, 0] = new Vector3(x, deck, width);
                ring[s, 1] = new Vector3(x, 0.25f, width * 0.95f);
                ring[s, 2] = new Vector3(x, -0.55f, width * 0.45f);
                ring[s, 3] = new Vector3(x + (t > 0.95f ? 0.3f : 0f), -0.75f, 0f);
            }

            for (int s = 0; s < sections; s++)
            {
                for (int k = 0; k < 3; k++)
                {
                    foreach (float sideSign in new[] { 1f, -1f })
                    {
                        Vector3 Mirror(Vector3 v) => new Vector3(v.x, v.y, v.z * sideSign);
                        Vector3 a = Mirror(ring[s, k + 1]), b = Mirror(ring[s + 1, k + 1]), c = Mirror(ring[s + 1, k]), d = Mirror(ring[s, k]);
                        mb.Quad(0, a, b, c, d, new Vector3(0f, 0f, sideSign), Color.white, Style(11), new Vector2(0f, a.y + 0.35f), new Vector2(1f, b.y + 0.35f), new Vector2(1f, c.y + 0.35f), new Vector2(0f, d.y + 0.35f));
                    }
                }

                // Cubierta de teca.
                Vector3 da = ring[s, 0], db = ring[s + 1, 0];
                mb.Quad(0, new Vector3(da.x, da.y, -da.z), new Vector3(db.x, db.y, -db.z), db, da, Vector3.up, stripe == stripes[3] ? Hex(0xB89A72) : Hex(0xC2A27A), Plain);
            }

            // Espejo de popa y franja de color.
            Vector3 s0 = ring[0, 0], s1 = ring[0, 1], s2 = ring[0, 2];
            mb.Quad(0, new Vector3(s1.x, s1.y, -s1.z), s1, s0, new Vector3(s0.x, s0.y, -s0.z), Vector3.left, Color.white, Style(11), new Vector2(0, 0.6f), new Vector2(1, 0.6f), new Vector2(1, 2f), new Vector2(0, 2f));
            mb.Quad(0, new Vector3(s2.x, s2.y, -s2.z), s2, s1, new Vector3(s1.x, s1.y, -s1.z), Vector3.left, Color.white, Style(11), new Vector2(0, 0f), new Vector2(1, 0f), new Vector2(1, 0.6f), new Vector2(0, 0.6f));
            for (int s = 0; s < sections; s++)
            {
                foreach (float sideSign in new[] { 1f, -1f })
                {
                    Vector3 a = ring[s, 1], b = ring[s + 1, 1];
                    Vector3 pa = new Vector3(a.x, 0.95f + 0.4f * (s / (float)sections) * (s / (float)sections), (a.z + (ring[s, 0].z - a.z) * 0.85f) * sideSign + 0.012f * sideSign);
                    Vector3 pb = new Vector3(b.x, 0.95f + 0.4f * ((s + 1f) / sections) * ((s + 1f) / sections), (b.z + (ring[s + 1, 0].z - b.z) * 0.85f) * sideSign + 0.012f * sideSign);
                    mb.Quad(0, pa, pb, pb + Vector3.up * 0.16f, pa + Vector3.up * 0.16f, new Vector3(0f, 0f, sideSign), stripe, Plain);
                }
            }

            Color white = Hex(0xF4F4F2), glass = Hex(0x2A3440);
            if (sail)
            {
                mb.Box(0, new Vector3(-length * 0.15f, 1.75f, 0f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(length * 0.18f, 0.35f, half * 0.55f), white, white, Plain);
                mb.Box(0, new Vector3(-length * 0.1f, 1.62f, 0f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(length * 0.16f, 0.1f, half * 0.57f), glass, white, Style(4));
                mb.Box(0, new Vector3(length * 0.05f, 1.3f + 7.5f, 0f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.08f, 7.5f, 0.08f), Hex(0xCFD2D6), Hex(0xCFD2D6), Plain);
                mb.Box(0, new Vector3(-length * 0.13f, 2.6f, 0f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(length * 0.18f, 0.07f, 0.07f), Hex(0xCFD2D6), Hex(0xCFD2D6), Plain);
                mb.Box(0, new Vector3(-length * 0.13f, 2.78f, 0f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(length * 0.17f, 0.11f, 0.18f), Hex(0x24395E), Hex(0x24395E), Plain);
            }
            else
            {
                float cabinH = 1.25f, cabinLen = length * 0.24f;
                mb.Box(0, new Vector3(-length * 0.05f, 1.55f + cabinH * 0.5f, 0f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(cabinLen, cabinH * 0.5f, half * 0.78f), white, white, Plain);
                mb.Box(0, new Vector3(-length * 0.04f, 1.55f + cabinH * 0.55f, 0f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(cabinLen * 0.92f, cabinH * 0.22f, half * 0.79f), glass, white, Style(4));
                if (length > 16f)
                {
                    float upper = 1.55f + cabinH + 0.5f;
                    mb.Box(0, new Vector3(-length * 0.09f, upper, 0f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(cabinLen * 0.7f, 0.5f, half * 0.68f), white, white, Plain);
                    mb.Box(0, new Vector3(-length * 0.08f, upper + 0.08f, 0f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(cabinLen * 0.64f, 0.2f, half * 0.69f), glass, white, Style(4));
                    mb.Box(0, new Vector3(-length * 0.12f, upper + 1.1f, 0f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(0.12f, 0.6f, half * 0.5f), white, white, Plain);
                }

                if (length > 26f)
                {
                    float third = 1.55f + cabinH + 1.9f;
                    mb.Box(0, new Vector3(-length * 0.13f, third, 0f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(cabinLen * 0.45f, 0.45f, half * 0.55f), white, white, Plain);
                    mb.Box(0, new Vector3(-length * 0.12f, third + 0.05f, 0f), Vector3.right, Vector3.up, Vector3.forward, new Vector3(cabinLen * 0.42f, 0.17f, half * 0.56f), glass, white, Style(4));
                }
            }

            meshes[variant] = SaveMesh(mb.ToMesh("Yate " + (variant + 1)), "Yate " + (variant + 1));
        }

        return meshes;
    }

    // ---------- Utilidades ----------

    private static IEnumerable<MeshFilter> AllFilters(Scene scene)
    {
        foreach (GameObject rootObject in scene.GetRootGameObjects())
        {
            foreach (MeshFilter filter in rootObject.GetComponentsInChildren<MeshFilter>(true))
            {
                yield return filter;
            }
        }
    }

    private static MeshFilter FindFilter(Scene scene, string name)
    {
        foreach (MeshFilter filter in AllFilters(scene))
        {
            if (filter.gameObject.name == name)
            {
                return filter;
            }
        }

        return null;
    }

    private static GameObject FindRoot(Scene scene, string name)
    {
        foreach (GameObject rootObject in scene.GetRootGameObjects())
        {
            if (rootObject.name == name)
            {
                return rootObject;
            }
        }

        return null;
    }

    private static Bounds LocalBounds(GameObject instance)
    {
        Quaternion rotation = instance.transform.rotation;
        Vector3 position = instance.transform.position;
        instance.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        Bounds bounds = WorldBounds(instance);
        instance.transform.SetPositionAndRotation(position, rotation);
        return bounds;
    }

    private static Bounds WorldBounds(GameObject instance)
    {
        Bounds bounds = new Bounds(instance.transform.position, Vector3.zero);
        bool any = false;
        foreach (Renderer renderer in instance.GetComponentsInChildren<Renderer>())
        {
            if (!any)
            {
                bounds = renderer.bounds;
                any = true;
            }
            else
            {
                bounds.Encapsulate(renderer.bounds);
            }
        }

        return bounds;
    }

    private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);
}
