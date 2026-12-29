using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Mejora el pit lane de los circuitos generados (Circuito3, Circuito4), como el de un GP de Fórmula 1:
//  - Muro entre la pista y el pit lane, con una abertura en la entrada y otra en la salida (se ve por dónde entrar) y
//    un bloque de protección amarillo y negro en la punta. La IA entra por la abertura (pitApproachDistance).
//  - Pintura: banda de colores junto al muro, línea blanca y un box marcado en el color de cada escudería.
//  - Escuderías inventadas: pórtico de color sobre su box, cartel con el nombre en el garaje, mecánicos y neumáticos.
//  - Box del jugador: holograma del tamaño del coche, cartel "BOX", flechas en el suelo, piruleta y mecánicos que van
//    a las ruedas al parar (GripPitLaneLife).
// Todo va en el objeto "Pit lane GripArt"; al volver a ejecutarlo se rehace. No toca el asfalto ni la trazada.
public static class GripPitLaneBuilder
{
    private const string RootName = "Pit lane GripArt";
    private const string AssetFolder = "Assets/GripArt/Generated/PitLane";
    private const float WallStartBeforeBox = 26f;   // la abertura de entrada termina aquí (metros antes del box)
    private const float WallEndBeforeExit = 2f;
    private const float WallThickness = 0.45f;
    private const float WallHeight = 1.05f;

    private static readonly string[] Circuits = { "Assets/Scenes/Circuito3.unity", "Assets/Scenes/Circuito4.unity" };

    private struct Team
    {
        public string Name;
        public Color Main;
        public Color Second;

        public Team(string name, int main, int second)
        {
            Name = name;
            Main = Hex(main);
            Second = Hex(second);
        }
    }

    // El primero es el del jugador. Nombres y colores inventados (sin marcas reales).
    private static readonly Team[] Teams =
    {
        new Team("GRIP RACING", 0x2FA84F, 0xF2F2F2),
        new Team("VORTEX", 0x1F4FB8, 0xF2C230),
        new Team("NOVA CORSE", 0xC8362E, 0xF2F2F2),
        new Team("KESTREL", 0xE07A2F, 0x2B2B33),
        new Team("ORBITAL", 0x2F8F9F, 0xF26FA0),
        new Team("FALCO", 0x6E4F8A, 0xE6B53F),
        new Team("TEMPEST", 0x3A3D45, 0xE0503A),
        new Team("ARDENT", 0xE6B53F, 0x1F3F7A),
        new Team("HALCYON", 0x8AC0E8, 0x24303F),
        new Team("RIVET", 0xA33B6B, 0xEFE8DA),
    };

    [MenuItem("Grip/Circuitos/Mejorar pit lane: muro, holograma y escuderías (Circuito3 y Circuito4)")]
    private static void BuildAll()
    {
        if (EditorApplication.isPlaying)
        {
            EditorUtility.DisplayDialog("Pit lane", "Sal de Play primero.", "Vale");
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

            string folder = Path.Combine(Path.GetDirectoryName(Application.dataPath), "CopiasDeSeguridad", "PitLane");
            Directory.CreateDirectory(folder);
            File.Copy(path, Path.Combine(folder, System.DateTime.Now.ToString("yyyyMMdd_HHmmss_") + Path.GetFileName(path)), true);
            Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            report.Add(Path.GetFileNameWithoutExtension(path) + ": " + Build(scene));
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        AssetDatabase.SaveAssets();
        if (!string.IsNullOrEmpty(current))
        {
            EditorSceneManager.OpenScene(current, OpenSceneMode.Single);
        }

        string text = string.Join("\n", report);
        Debug.Log("[Pit lane]\n" + text);
        EditorUtility.DisplayDialog("Pit lane", text + "\n\nCopia de cada escena en CopiasDeSeguridad/PitLane.", "Vale");
    }

    [MenuItem("Grip/Circuitos/Mejorar pit lane (escena abierta)")]
    private static void BuildOpen()
    {
        if (EditorApplication.isPlaying)
        {
            EditorUtility.DisplayDialog("Pit lane", "Sal de Play primero.", "Vale");
            return;
        }

        Scene scene = SceneManager.GetActiveScene();
        string result = Build(scene);
        EditorSceneManager.MarkSceneDirty(scene);
        Debug.Log("[Pit lane] " + result);
        EditorUtility.DisplayDialog("Pit lane", result + "\n\nGuarda la escena para conservarlo (Ctrl+S).", "Vale");
    }

    // ---------- Construcción ----------

    private sealed class Lane
    {
        public Vector3 Box;          // donde para el jugador (PitStopManager)
        public Vector3 Forward;      // de la entrada a la salida
        public Vector3 ToTrack;      // hacia la pista
        public float ExitS;
        public readonly List<(float s, Vector3 inner, float width)> Edge = new List<(float, Vector3, float)>();

        public float S(Vector3 p) => Vector3.Dot(p - Box, Forward);

        // Punto a "d" metros del borde de la pista (hacia los garajes), a la altura de s.
        public Vector3 At(float s, float d, float up = 0f)
        {
            Vector3 inner = InnerAt(s, out _);
            return inner - ToTrack * d + Vector3.up * up;
        }

        public Vector3 InnerAt(float s, out float width)
        {
            width = 0f;
            if (Edge.Count == 0)
            {
                return Box;
            }

            if (s <= Edge[0].s)
            {
                width = Edge[0].width;
                return Edge[0].inner + Forward * (s - Edge[0].s);
            }

            for (int i = 1; i < Edge.Count; i++)
            {
                if (s <= Edge[i].s)
                {
                    float t = Mathf.InverseLerp(Edge[i - 1].s, Edge[i].s, s);
                    width = Mathf.Lerp(Edge[i - 1].width, Edge[i].width, t);
                    return Vector3.Lerp(Edge[i - 1].inner, Edge[i].inner, t);
                }
            }

            width = Edge[Edge.Count - 1].width;
            return Edge[Edge.Count - 1].inner + Forward * (s - Edge[Edge.Count - 1].s);
        }

        public Quaternion Facing(float s)
        {
            Vector3 a = InnerAt(s - 1f, out _), b = InnerAt(s + 1f, out _);
            Vector3 f = b - a;
            f.y = 0f;
            return Quaternion.LookRotation(f.sqrMagnitude > 0.01f ? f.normalized : Forward, Vector3.up);
        }
    }

    internal static string Build(Scene scene)
    {
        GameObject pits = FindRoot(scene, "PitStopManager");
        PitStopManager manager = pits != null ? pits.GetComponent<PitStopManager>() : null;
        MeshFilter laneFilter = FindFilter(scene, "Pit lane");
        if (manager == null || laneFilter == null || laneFilter.sharedMesh == null)
        {
            return "no hay PitStopManager o malla 'Pit lane' (no es un circuito generado). No se ha cambiado nada.";
        }

        GameObject old = FindRoot(scene, RootName);
        if (old != null)
        {
            Object.DestroyImmediate(old);
        }

        Lane lane = ReadLane(scene, manager, laneFilter);
        if (lane == null)
        {
            return "no se ha podido leer la forma del pit lane.";
        }

        EnsureFolder();
        GameObject root = new GameObject(RootName);
        SceneManager.MoveGameObjectToScene(root, scene);
        Transform parent = root.transform;

        BuildWall(scene, lane, parent);
        BuildPaint(scene, lane, parent);
        List<Transform> idleCrew = new List<Transform>();
        int teams = BuildTeams(scene, lane, parent, idleCrew);
        BuildPlayerBox(scene, lane, parent, manager, idleCrew);

        // La IA entra por la abertura del muro (antes iba en diagonal a 8 m del box y chocaría con él).
        int ai = 0;
        foreach (ArcadeWaypointAI driver in Object.FindObjectsByType<ArcadeWaypointAI>(FindObjectsInactive.Include))
        {
            if (driver.gameObject.scene != scene)
            {
                continue;
            }

            SerializedObject data = new SerializedObject(driver);
            SerializedProperty approach = data.FindProperty("pitApproachDistance");
            if (approach != null)
            {
                approach.floatValue = WallStartBeforeBox + 4f;
                data.ApplyModifiedPropertiesWithoutUndo();
                ai++;
            }
        }

        float wallLength = lane.ExitS - WallEndBeforeExit + WallStartBeforeBox;
        return $"muro de {wallLength:0} m, {teams} escuderías, box del jugador con holograma; IA ({ai}) entra por la abertura.";
    }

    private static Lane ReadLane(Scene scene, PitStopManager manager, MeshFilter laneFilter)
    {
        SerializedObject data = new SerializedObject(manager);
        Vector3 entryLocal = data.FindProperty("entryZoneLocalPosition").vector3Value;
        Vector3 exitLocal = data.FindProperty("exitZoneLocalPosition").vector3Value;
        Lane lane = new Lane { Box = manager.transform.TransformPoint(entryLocal) };
        Vector3 exit = manager.transform.TransformPoint(exitLocal);
        Vector3 forward = exit - lane.Box;
        forward.y = 0f;
        if (forward.sqrMagnitude < 1f)
        {
            return null;
        }

        lane.Forward = forward.normalized;
        lane.ExitS = lane.S(exit);

        // Lado de la pista: hacia el vértice de asfalto más cercano al box.
        Vector3 nearest = lane.Box;
        float best = float.MaxValue;
        foreach (MeshFilter filter in FindFilters(scene))
        {
            if (!filter.name.StartsWith("Asfalto") || filter.sharedMesh == null)
            {
                continue;
            }

            foreach (Vector3 v in filter.sharedMesh.vertices)
            {
                Vector3 w = filter.transform.TransformPoint(v);
                float d = (w - lane.Box).sqrMagnitude;
                if (d < best)
                {
                    best = d;
                    nearest = w;
                }
            }
        }

        Vector3 side = Vector3.Cross(Vector3.up, lane.Forward);
        lane.ToTrack = Vector3.Dot(nearest - lane.Box, side) >= 0f ? side : -side;

        // Bordes del pit lane: la malla tiene un par de vértices (borde de la pista / borde exterior) por cada tramo.
        Vector3[] vertices = laneFilter.sharedMesh.vertices;
        for (int i = 0; i + 1 < vertices.Length; i += 2)
        {
            Vector3 a = laneFilter.transform.TransformPoint(vertices[i]);
            Vector3 b = laneFilter.transform.TransformPoint(vertices[i + 1]);
            bool aInner = Vector3.Dot(a - b, lane.ToTrack) > 0f;
            Vector3 inner = aInner ? a : b, outer = aInner ? b : a;
            lane.Edge.Add((lane.S(inner), inner, Vector3.Distance(Flat(inner), Flat(outer))));
        }

        lane.Edge.Sort((x, y) => x.s.CompareTo(y.s));
        return lane.Edge.Count >= 4 ? lane : null;
    }

    // ---------- Muro ----------

    private static void BuildWall(Scene scene, Lane lane, Transform parent)
    {
        float start = -WallStartBeforeBox, end = lane.ExitS - WallEndBeforeExit;
        List<Vector3> line = new List<Vector3>();
        for (float s = start; s <= end + 0.01f; s += 2f)
        {
            line.Add(lane.At(Mathf.Min(s, end), WallThickness * 0.5f + 0.05f));
        }

        Mesh body = new Mesh { name = scene.name + " muro del pit lane" };
        List<Vector3> v = new List<Vector3>();
        List<Vector3> n = new List<Vector3>();
        List<Vector2> uv = new List<Vector2>();
        List<int> sides = new List<int>(), cap = new List<int>();
        float band = 0.22f; // franja de color arriba
        float distance = 0f;
        for (int i = 0; i + 1 < line.Count; i++)
        {
            Vector3 a = line[i], b = line[i + 1];
            Vector3 dir = Flat(b - a).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, dir) * (WallThickness * 0.5f);
            float length = Vector3.Distance(a, b);
            // Lados (cuerpo y franja de arriba), techo.
            foreach (float sign in new[] { 1f, -1f })
            {
                Vector3 o = right * sign;
                Quad(v, n, uv, sides, a + o + Vector3.down * 0.1f, b + o + Vector3.down * 0.1f, b + o + Vector3.up * (WallHeight - band), a + o + Vector3.up * (WallHeight - band), o.normalized, distance, length, sign > 0);
                Quad(v, n, uv, cap, a + o + Vector3.up * (WallHeight - band), b + o + Vector3.up * (WallHeight - band), b + o + Vector3.up * WallHeight, a + o + Vector3.up * WallHeight, o.normalized, distance, length, sign > 0);
            }

            Quad(v, n, uv, cap, a + right + Vector3.up * WallHeight, b + right + Vector3.up * WallHeight, b - right + Vector3.up * WallHeight, a - right + Vector3.up * WallHeight, Vector3.up, distance, length, true);
            distance += length;
        }

        // Tapas de los extremos.
        foreach ((Vector3 p, Vector3 dir) in new[] { (line[0], Flat(line[0] - line[1]).normalized), (line[line.Count - 1], Flat(line[line.Count - 1] - line[line.Count - 2]).normalized) })
        {
            Vector3 right = Vector3.Cross(Vector3.up, dir) * (WallThickness * 0.5f);
            Quad(v, n, uv, sides, p - right + Vector3.down * 0.1f, p + right + Vector3.down * 0.1f, p + right + Vector3.up * WallHeight, p - right + Vector3.up * WallHeight, dir, 0f, 1f, false);
        }

        body.SetVertices(v);
        body.SetNormals(n);
        body.SetUVs(0, uv);
        body.subMeshCount = 2;
        body.SetTriangles(sides, 0);
        body.SetTriangles(cap, 1);
        body.RecalculateBounds();
        body = SaveMesh(body, scene.name + "_muro");

        GameObject wall = new GameObject("Muro del pit lane");
        wall.transform.SetParent(parent, false);
        wall.AddComponent<MeshFilter>().sharedMesh = body;
        wall.AddComponent<MeshRenderer>().sharedMaterials = new[] { Mat("Muro", Hex(0xE9E5DC), 0.15f), Mat("Muro franja", Hex(0xC8362E), 0.2f) };
        wall.AddComponent<MeshCollider>().sharedMesh = body;
        GameObjectUtility.SetStaticEditorFlags(wall, StaticEditorFlags.BatchingStatic | StaticEditorFlags.ContributeGI | StaticEditorFlags.OccluderStatic);

        // Bloque de protección en la punta del muro (amarillo y negro), mirando a los coches que llegan.
        Quaternion facing = lane.Facing(start);
        Vector3 nose = lane.At(start - 1.3f, 0.6f);
        for (int k = 0; k < 4; k++)
        {
            GameObject part = Cube("Protección " + (k + 1), parent, nose + facing * new Vector3(0f, 0.55f, (k - 1.5f) * 0.6f), facing,
                new Vector3(0.9f, 1.1f, 0.58f), Mat(k % 2 == 0 ? "Protección amarilla" : "Protección negra", k % 2 == 0 ? Hex(0xF2C230) : Hex(0x26262B), 0.2f));
            part.AddComponent<BoxCollider>();
        }

        // Puestos de los equipos sobre el muro (como en F1): mesa y techo del color de cada escudería.
        int count = 0;
        for (float s = start + 8f; s < end - 4f && count < Teams.Length; s += 7f, count++)
        {
            Team team = Teams[count];
            Quaternion q = lane.Facing(s);
            Vector3 p = lane.At(s, WallThickness * 0.5f + 0.05f, WallHeight);
            Cube("Puesto " + team.Name + " base", parent, p + Vector3.up * 0.45f, q, new Vector3(0.6f, 0.9f, 2.4f), Mat("Puesto", Hex(0x3A3D45), 0.3f));
            Cube("Puesto " + team.Name + " techo", parent, p + Vector3.up * 2.1f - lane.ToTrack * 0.3f, q, new Vector3(1.6f, 0.12f, 2.8f), Mat("Equipo " + team.Name, team.Main, 0.25f));
            Cube("Puesto " + team.Name + " poste", parent, p + Vector3.up * 1.25f + lane.ToTrack * 0.2f, q, new Vector3(0.08f, 1.6f, 0.08f), Mat("Puesto", Hex(0x3A3D45), 0.3f));
            Cube("Puesto " + team.Name + " pantalla", parent, p + Vector3.up * 1.15f - lane.ToTrack * 0.05f, q * Quaternion.Euler(0f, 0f, 12f), new Vector3(0.05f, 0.45f, 1.8f), Mat("Pantalla", Hex(0x5FC8FF), 0.8f, 1.5f));
        }
    }

    // ---------- Pintura ----------

    private static void BuildPaint(Scene scene, Lane lane, Transform parent)
    {
        Mesh paint = new Mesh { name = scene.name + " pintura del pit lane" };
        List<Vector3> v = new List<Vector3>();
        List<Vector3> n = new List<Vector3>();
        List<Vector2> uv = new List<Vector2>();
        List<int> white = new List<int>(), colorA = new List<int>(), colorB = new List<int>();
        float first = lane.Edge[0].s + 18f, last = lane.Edge[lane.Edge.Count - 1].s - 18f;
        int segment = 0;
        for (float s = first; s < last; s += 3f, segment++)
        {
            float e = Mathf.Min(s + 3f, last);
            // Banda de dos colores junto al muro.
            Strip(lane, v, n, uv, segment % 2 == 0 ? colorA : colorB, s, e, 0.55f, 1.25f);
            // Línea blanca continua entre el carril rápido y la zona de trabajo.
            Strip(lane, v, n, uv, white, s, e, 1.95f, 2.08f);
        }

        paint.SetVertices(v);
        paint.SetNormals(n);
        paint.SetUVs(0, uv);
        paint.subMeshCount = 3;
        paint.SetTriangles(white, 0);
        paint.SetTriangles(colorA, 1);
        paint.SetTriangles(colorB, 2);
        paint.RecalculateBounds();
        paint = SaveMesh(paint, scene.name + "_pintura");
        GameObject go = new GameObject("Pintura del pit lane");
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = paint;
        go.AddComponent<MeshRenderer>().sharedMaterials = new[] { Mat("Pintura blanca", Hex(0xF2F2F2), 0.3f), Mat("Pintura azul", Hex(0x2F7FD0), 0.3f), Mat("Pintura verde", Hex(0x2FA84F), 0.3f) };
    }

    private static void Strip(Lane lane, List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<int> tris, float s0, float s1, float d0, float d1)
    {
        Vector3 a0 = lane.At(s0, d0, 0.012f), a1 = lane.At(s1, d0, 0.012f), b0 = lane.At(s0, d1, 0.012f), b1 = lane.At(s1, d1, 0.012f);
        Quad(v, n, uv, tris, a0, a1, b1, b0, Vector3.up, 0f, 1f, Vector3.Dot(Vector3.Cross(a1 - a0, b0 - a0), Vector3.up) < 0f);
    }

    // Rectángulo pintado en el suelo (contorno), centrado en "center" y orientado con el pit lane.
    private static void BoxOutline(Transform parent, string name, Vector3 center, Quaternion q, Vector2 size, Material material)
    {
        float t = 0.14f;
        Cube(name + " izquierda", parent, center + q * new Vector3(-size.x * 0.5f, 0.012f, 0f), q, new Vector3(t, 0.01f, size.y), material, false);
        Cube(name + " derecha", parent, center + q * new Vector3(size.x * 0.5f, 0.012f, 0f), q, new Vector3(t, 0.01f, size.y), material, false);
        Cube(name + " delante", parent, center + q * new Vector3(0f, 0.012f, size.y * 0.5f), q, new Vector3(size.x + t, 0.01f, t * 2f), material, false);
        Cube(name + " detrás", parent, center + q * new Vector3(0f, 0.012f, -size.y * 0.5f), q, new Vector3(size.x + t, 0.01f, t), material, false);
    }

    // ---------- Escuderías ----------

    private static int BuildTeams(Scene scene, Lane lane, Transform parent, List<Transform> idleCrew)
    {
        // Garajes del circuito, en orden a lo largo del pit lane.
        List<(float s, Transform t, Bounds b)> garages = new List<(float, Transform, Bounds)>();
        HashSet<Transform> seen = new HashSet<Transform>();
        foreach (Renderer renderer in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
        {
            if (renderer.gameObject.scene != scene)
            {
                continue;
            }

            Transform top = null;
            for (Transform t = renderer.transform; t != null; t = t.parent)
            {
                if (t.name.ToLowerInvariant().Contains("garage"))
                {
                    top = t;
                }
            }

            if (top == null || !seen.Add(top))
            {
                continue;
            }

            Bounds bounds = new Bounds(top.position, Vector3.zero);
            foreach (Renderer r in top.GetComponentsInChildren<Renderer>())
            {
                bounds.Encapsulate(r.bounds);
            }

            float s = lane.S(top.position);
            float d = Vector3.Dot(lane.InnerAt(s, out _) - top.position, lane.ToTrack);
            if (s > lane.Edge[0].s && s < lane.Edge[lane.Edge.Count - 1].s && d > 3f && d < 25f)
            {
                garages.Add((s, top, bounds));
            }
        }

        garages.Sort((a, b) => a.s.CompareTo(b.s));
        // El garaje más cercano al box del jugador es el de su equipo (el primero de la lista de escuderías).
        int playerGarage = 0;
        for (int i = 1; i < garages.Count; i++)
        {
            if (Mathf.Abs(garages[i].s) < Mathf.Abs(garages[playerGarage].s))
            {
                playerGarage = i;
            }
        }

        Material tyre = Mat("Neumático", Hex(0x1E1E22), 0.35f);
        for (int i = 0; i < garages.Count; i++)
        {
            int teamIndex = i == playerGarage ? 0 : 1 + ((i < playerGarage ? i : i - 1) % (Teams.Length - 1));
            Team team = Teams[teamIndex];
            (float s, Transform garage, Bounds bounds) = garages[i];
            Quaternion q = lane.Facing(s);
            Material main = Mat("Equipo " + team.Name, team.Main, 0.25f);
            Material second = Mat("Equipo " + team.Name + " 2", team.Second, 0.3f);
            Material light = Mat("Luz de pórtico", Hex(0xFFF4DA), 0.5f, 2.5f);
            float extent = Mathf.Abs(lane.ToTrack.x) * bounds.extents.x + Mathf.Abs(lane.ToTrack.z) * bounds.extents.z;
            float centerD = Vector3.Dot(lane.InnerAt(s, out float width) - bounds.center, lane.ToTrack);
            float frontD = Mathf.Max(width + 0.3f, centerD - extent);
            Transform group = new GameObject("Escudería " + team.Name).transform;
            group.SetParent(parent, false);

            // Cartel con el nombre en la fachada del garaje.
            float signHeight = Mathf.Clamp(bounds.max.y - lane.At(s, 0f).y - 0.6f, 3f, 6f);
            Vector3 signPos = lane.At(s, frontD - 0.08f, signHeight);
            Quaternion toLane = Quaternion.LookRotation(lane.ToTrack, Vector3.up);
            Cube("Cartel", group, signPos, toLane, new Vector3(5.4f, 0.9f, 0.12f), main);
            Cube("Cartel franja", group, signPos + Vector3.down * 0.5f, toLane, new Vector3(5.4f, 0.12f, 0.13f), second);
            Text("Nombre", group, signPos + lane.ToTrack * 0.08f, toLane, team.Name, 0.62f, team.Second, new Vector2(5.1f, 0.8f));

            // Pórtico sobre el box: brazo del color del equipo, con luces colgando.
            float boomEnd = 2.3f;
            Vector3 boomA = lane.At(s, frontD, 3.4f), boomB = lane.At(s, boomEnd, 3.4f);
            Vector3 boomMid = (boomA + boomB) * 0.5f;
            Quaternion boomRot = Quaternion.LookRotation(boomB - boomA, Vector3.up);
            Cube("Pórtico", group, boomMid, boomRot, new Vector3(0.28f, 0.32f, Vector3.Distance(boomA, boomB)), main);
            Cube("Pórtico franja", group, boomMid + Vector3.down * 0.19f, boomRot, new Vector3(0.3f, 0.06f, Vector3.Distance(boomA, boomB)), second);
            Cube("Luces", group, lane.At(s, (frontD + boomEnd) * 0.5f, 3.05f), q, new Vector3(1.6f, 0.08f, 0.5f), light);
            Text("Nombre pórtico", group, boomMid - (q * Vector3.forward) * 0.16f, Quaternion.LookRotation(-(q * Vector3.forward), Vector3.up), team.Name, 0.26f, team.Second, new Vector2(Vector3.Distance(boomA, boomB) - 0.4f, 0.3f));

            // Box pintado en el suelo, en el color del equipo.
            float boxD = Mathf.Lerp(2.3f, frontD, 0.45f);
            BoxOutline(group, "Box", lane.At(s, boxD), q, new Vector2(2.6f, 5.2f), main);

            // Neumáticos apilados junto al garaje.
            for (int stack = 0; stack < 2; stack++)
            {
                Vector3 basePos = lane.At(s + (stack == 0 ? -2.6f : 2.6f), frontD - 0.6f);
                for (int k = 0; k < (stack == 0 ? 4 : 3); k++)
                {
                    Cylinder("Neumático", group, basePos + Vector3.up * (0.14f + k * 0.27f), Quaternion.identity, new Vector3(0.62f, 0.13f, 0.62f), tyre);
                }

                Cylinder("Funda", group, basePos + Vector3.up * (0.14f + 3 * 0.27f + 0.15f), Quaternion.identity, new Vector3(0.64f, 0.04f, 0.64f), second);
            }

            // Mecánicos esperando delante del garaje (el del jugador tiene los suyos en el box).
            if (i != playerGarage)
            {
                int crew = 2 + (i % 2);
                for (int k = 0; k < crew; k++)
                {
                    Vector3 p = lane.At(s + (k - (crew - 1) * 0.5f) * 1.3f, frontD - 1.1f - (k % 2) * 0.5f);
                    idleCrew.Add(Mechanic("Mecánico " + team.Name, group, p, Quaternion.LookRotation(lane.ToTrack + q * Vector3.forward * (k - 1) * 0.3f, Vector3.up), team));
                }
            }
        }

        return garages.Count;
    }

    // ---------- Box del jugador ----------

    private static void BuildPlayerBox(Scene scene, Lane lane, Transform parent, PitStopManager manager, List<Transform> idleCrew)
    {
        Team team = Teams[0];
        Transform group = new GameObject("Box del jugador").transform;
        group.SetParent(parent, false);
        Quaternion q = lane.Facing(0f);
        Vector3 forward = q * Vector3.forward;
        Vector3 center = lane.Box;
        center.y = lane.At(0f, 0f).y;

        // Tamaño del coche del jugador.
        Vector2 car = new Vector2(1.3f, 2.6f);
        GameObject playerCar = FindRoot(scene, "Coche");
        if (playerCar != null)
        {
            Bounds b = new Bounds(playerCar.transform.position, Vector3.zero);
            foreach (Renderer r in playerCar.GetComponentsInChildren<Renderer>())
            {
                b.Encapsulate(r.bounds);
            }

            float a = b.size.x, c = b.size.z;
            car = new Vector2(Mathf.Clamp(Mathf.Min(a, c) * 0.5f, 0.6f, 2f), Mathf.Clamp(Mathf.Max(a, c) * 0.5f, 1.2f, 4f));
        }

        Vector2 half = car + new Vector2(0.35f, 0.5f);
        Material holo = HoloMaterial("Holograma box", 0f);
        Material arrows = HoloMaterial("Holograma flechas", 1f);
        GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.name = "Holograma";
        Object.DestroyImmediate(cube.GetComponent<Collider>());
        cube.transform.SetParent(group, false);
        cube.transform.SetPositionAndRotation(center + Vector3.up * 0.8f, q);
        cube.transform.localScale = new Vector3(half.x * 2f, 1.6f, half.y * 2f);
        Renderer cubeRenderer = cube.GetComponent<Renderer>();
        cubeRenderer.sharedMaterial = holo;
        cubeRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        cubeRenderer.receiveShadows = false;

        // Flechas en el suelo que llevan al box (los últimos 10 m antes) y marco en el suelo.
        GameObject arrowQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        arrowQuad.name = "Flechas al box";
        Object.DestroyImmediate(arrowQuad.GetComponent<Collider>());
        arrowQuad.transform.SetParent(group, false);
        Vector3 arrowCenter = center - forward * (half.y + 5.5f) + Vector3.up * 0.03f;
        arrowQuad.transform.SetPositionAndRotation(arrowCenter, q * Quaternion.Euler(90f, 0f, 0f));
        arrowQuad.transform.localScale = new Vector3(half.x * 1.6f, 10f, 1f);
        Renderer arrowRenderer = arrowQuad.GetComponent<Renderer>();
        arrowRenderer.sharedMaterial = arrows;
        arrowRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        BoxOutline(group, "Box del jugador", center, q, half * 2f, Mat("Equipo " + team.Name, team.Main, 0.25f));

        // Cartel "BOX" flotando encima.
        GameObject label = new GameObject("Cartel BOX");
        label.transform.SetParent(group, false);
        label.transform.position = center + Vector3.up * 2.6f;
        TextMeshPro text = label.AddComponent<TextMeshPro>();
        text.text = "BOX";
        text.fontSize = 12f;
        text.fontStyle = FontStyles.Bold;
        text.alignment = TextAlignmentOptions.Center;
        text.color = new Color(0.55f, 0.95f, 1f);
        text.rectTransform.sizeDelta = new Vector2(4f, 1.5f);
        text.outlineWidth = 0.15f;
        text.outlineColor = new Color32(10, 60, 90, 255);

        // Piruleta (lollipop) delante del morro, en el lado del muro.
        Vector3 lollipopPos = center + forward * (half.y + 1.4f) + lane.ToTrack * (half.x + 0.2f);
        Transform lollipopMan = Mechanic("Piruleta", group, lollipopPos, Quaternion.LookRotation(-forward, Vector3.up), team);
        Vector3 hand = lollipopPos + Vector3.up * 1.1f - lane.ToTrack * 0.35f;
        Cylinder("Palo", lollipopMan, hand + Vector3.up * 0.6f - forward * 0.4f, Quaternion.Euler(0f, 0f, 0f), new Vector3(0.05f, 0.6f, 0.05f), Mat("Palo", Hex(0x2B2B33), 0.3f));
        GameObject sign = Cylinder("Señal", lollipopMan, hand + Vector3.up * 1.25f - forward * 0.4f, Quaternion.LookRotation(Vector3.up, -forward), new Vector3(0.7f, 0.03f, 0.7f), UnlitMat("Piruleta", new Color(0.15f, 0.85f, 0.25f)));

        // Mecánicos del box: esperan a los lados y van a las ruedas al parar.
        List<Transform> crew = new List<Transform>();
        List<Vector3> wait = new List<Vector3>(), work = new List<Vector3>();
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        float garageSide = Vector3.Dot(-lane.ToTrack, right) > 0f ? 1f : -1f; // lado de los garajes
        Vector3[] wheels =
        {
            center + forward * (car.y * 0.6f) + right * (car.x + 0.55f), center + forward * (car.y * 0.6f) - right * (car.x + 0.55f),
            center - forward * (car.y * 0.6f) + right * (car.x + 0.55f), center - forward * (car.y * 0.6f) - right * (car.x + 0.55f),
            center + forward * (car.y + 0.9f), center - forward * (car.y + 0.9f),
        };
        for (int k = 0; k < wheels.Length; k++)
        {
            Vector3 waitPos = center + right * garageSide * (half.x + 1.6f + (k % 2) * 0.8f) + forward * ((k / 2) - 1f) * 1.6f;
            crew.Add(Mechanic("Mecánico " + team.Name, group, waitPos, Quaternion.LookRotation(forward, Vector3.up), team));
            wait.Add(waitPos);
            work.Add(wheels[k]);
        }

        // Mantas de neumáticos preparadas.
        for (int k = 0; k < 4; k++)
        {
            Vector3 p = center + right * garageSide * (half.x + 3.6f) + forward * (k - 1.5f) * 0.9f;
            Cylinder("Neumático preparado", group, p + Vector3.up * 0.33f, q * Quaternion.Euler(0f, 0f, 90f), new Vector3(0.66f, 0.15f, 0.66f), Mat("Manta " + team.Name, team.Main, 0.4f));
        }

        GripPitLaneLife life = parent.gameObject.AddComponent<GripPitLaneLife>();
        idleCrew.Add(lollipopMan);
        life.Configure(manager, new[] { cubeRenderer, arrowRenderer }, label.transform, center, forward, half,
            sign.GetComponent<Renderer>(), idleCrew.ToArray(), crew.ToArray(), wait.ToArray(), work.ToArray());
        EditorUtility.SetDirty(life);
    }

    // ---------- Piezas ----------

    // Mecánico low-poly hecho con piezas sencillas (mono del color del equipo, casco o gorra).
    private static Transform Mechanic(string name, Transform parent, Vector3 position, Quaternion rotation, Team team)
    {
        Transform root = new GameObject(name).transform;
        root.SetParent(parent, false);
        root.SetPositionAndRotation(position, rotation);
        Material suit = Mat("Equipo " + team.Name, team.Main, 0.25f);
        Material second = Mat("Equipo " + team.Name + " 2", team.Second, 0.3f);
        Material skin = Mat("Piel", Hex(0xD9A077), 0.3f);
        Material dark = Mat("Botas", Hex(0x26262B), 0.3f);
        Local(root, PrimitiveType.Cube, "Pierna izq", new Vector3(-0.12f, 0.42f, 0f), new Vector3(0.18f, 0.84f, 0.2f), suit);
        Local(root, PrimitiveType.Cube, "Pierna der", new Vector3(0.12f, 0.42f, 0f), new Vector3(0.18f, 0.84f, 0.2f), suit);
        Local(root, PrimitiveType.Cube, "Botas", new Vector3(0f, 0.05f, 0.04f), new Vector3(0.44f, 0.1f, 0.3f), dark);
        Local(root, PrimitiveType.Cube, "Cuerpo", new Vector3(0f, 1.12f, 0f), new Vector3(0.5f, 0.6f, 0.28f), suit);
        Local(root, PrimitiveType.Cube, "Franja", new Vector3(0f, 1.05f, 0f), new Vector3(0.52f, 0.1f, 0.3f), second);
        Local(root, PrimitiveType.Cube, "Brazo izq", new Vector3(-0.32f, 1.08f, 0.04f), new Vector3(0.14f, 0.58f, 0.16f), suit);
        Local(root, PrimitiveType.Cube, "Brazo der", new Vector3(0.32f, 1.08f, 0.04f), new Vector3(0.14f, 0.58f, 0.16f), suit);
        Local(root, PrimitiveType.Sphere, "Cabeza", new Vector3(0f, 1.58f, 0f), new Vector3(0.3f, 0.32f, 0.3f), skin);
        Local(root, PrimitiveType.Sphere, "Casco", new Vector3(0f, 1.64f, -0.01f), new Vector3(0.34f, 0.28f, 0.34f), second);
        return root;
    }

    private static void Local(Transform parent, PrimitiveType type, string name, Vector3 position, Vector3 scale, Material material)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = position;
        go.transform.localScale = scale;
        go.GetComponent<Renderer>().sharedMaterial = material;
    }

    private static GameObject Cube(string name, Transform parent, Vector3 position, Quaternion rotation, Vector3 scale, Material material, bool shadows = true)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(position, rotation);
        go.transform.localScale = scale;
        Renderer renderer = go.GetComponent<Renderer>();
        renderer.sharedMaterial = material;
        if (!shadows)
        {
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        return go;
    }

    private static GameObject Cylinder(string name, Transform parent, Vector3 position, Quaternion rotation, Vector3 scale, Material material)
    {
        GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        go.name = name;
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, true);
        go.transform.SetPositionAndRotation(position, rotation);
        go.transform.localScale = scale;
        go.GetComponent<Renderer>().sharedMaterial = material;
        return go;
    }

    private static void Text(string name, Transform parent, Vector3 position, Quaternion rotation, string value, float size, Color color, Vector2 area)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        // El texto de TextMeshPro se lee mirando a su -Z: se gira para que se lea desde la pista.
        go.transform.SetPositionAndRotation(position, rotation * Quaternion.Euler(0f, 180f, 0f));
        TextMeshPro text = go.AddComponent<TextMeshPro>();
        text.text = value;
        text.fontSize = size * 10f;
        text.fontStyle = FontStyles.Bold;
        text.alignment = TextAlignmentOptions.Center;
        text.color = color;
        // Cabe siempre en su cartel: si el nombre es largo, la letra se hace más pequeña.
        text.rectTransform.sizeDelta = area;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.enableAutoSizing = true;
        text.fontSizeMin = 0.5f;
        text.fontSizeMax = size * 10f;
    }

    private static void Quad(List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<int> tris, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, float u0, float length, bool flip)
    {
        int i = v.Count;
        v.Add(a); v.Add(b); v.Add(c); v.Add(d);
        for (int k = 0; k < 4; k++)
        {
            n.Add(normal);
        }

        uv.Add(new Vector2(u0, 0f)); uv.Add(new Vector2(u0 + length, 0f)); uv.Add(new Vector2(u0 + length, 1f)); uv.Add(new Vector2(u0, 1f));
        if (flip)
        {
            tris.Add(i); tris.Add(i + 2); tris.Add(i + 1);
            tris.Add(i); tris.Add(i + 3); tris.Add(i + 2);
        }
        else
        {
            tris.Add(i); tris.Add(i + 1); tris.Add(i + 2);
            tris.Add(i); tris.Add(i + 2); tris.Add(i + 3);
        }
    }

    // ---------- Materiales y utilidades ----------

    private static readonly Dictionary<string, Material> cache = new Dictionary<string, Material>();

    // Materiales guardados en Assets/GripArt/Generated/PitLane ("GripArt" en el nombre: la paleta del estilo no los toca).
    private static Material Mat(string name, Color color, float smoothness, float emission = 0f)
    {
        string key = "GripArt Pit " + name;
        if (cache.TryGetValue(key, out Material cached) && cached != null)
        {
            return cached;
        }

        string path = $"{AssetFolder}/{Safe(key)}.mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = key };
            AssetDatabase.CreateAsset(material, path);
        }

        material.SetColor("_BaseColor", color);
        material.SetFloat("_Smoothness", smoothness);
        material.enableInstancing = true;
        if (emission > 0f)
        {
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", color * emission);
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }

        EditorUtility.SetDirty(material);
        cache[key] = material;
        return material;
    }

    private static Material UnlitMat(string name, Color color)
    {
        string key = "GripArt Pit " + name;
        string path = $"{AssetFolder}/{Safe(key)}.mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            material = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { name = key };
            AssetDatabase.CreateAsset(material, path);
        }

        material.SetColor("_BaseColor", color);
        EditorUtility.SetDirty(material);
        return material;
    }

    private static Material HoloMaterial(string name, float mode)
    {
        string key = "GripArt Pit " + name;
        string path = $"{AssetFolder}/{Safe(key)}.mat";
        Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
        Shader shader = Shader.Find("GripArt/Holograma");
        if (material == null)
        {
            material = new Material(shader) { name = key };
            AssetDatabase.CreateAsset(material, path);
        }

        material.shader = shader;
        material.SetFloat("_Mode", mode);
        material.SetFloat("_Chevrons", 3f);
        EditorUtility.SetDirty(material);
        return material;
    }

    private static Mesh SaveMesh(Mesh mesh, string name)
    {
        string path = $"{AssetFolder}/{Safe(name)}.asset";
        Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing != null)
        {
            EditorUtility.CopySerialized(mesh, existing);
            Object.DestroyImmediate(mesh);
            return existing;
        }

        AssetDatabase.CreateAsset(mesh, path);
        return mesh;
    }

    private static void EnsureFolder()
    {
        if (!AssetDatabase.IsValidFolder("Assets/GripArt/Generated"))
        {
            AssetDatabase.CreateFolder("Assets/GripArt", "Generated");
        }

        if (!AssetDatabase.IsValidFolder(AssetFolder))
        {
            AssetDatabase.CreateFolder("Assets/GripArt/Generated", "PitLane");
        }
    }

    private static GameObject FindRoot(Scene scene, string name)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name == name)
            {
                return root;
            }
        }

        return null;
    }

    private static IEnumerable<MeshFilter> FindFilters(Scene scene)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                yield return filter;
            }
        }
    }

    private static MeshFilter FindFilter(Scene scene, string name)
    {
        foreach (MeshFilter filter in FindFilters(scene))
        {
            if (filter.name == name)
            {
                return filter;
            }
        }

        return null;
    }

    private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

    private static Color Hex(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f);

    private static string Safe(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(c, '_');
        }

        return name.Replace(' ', '_');
    }
}
