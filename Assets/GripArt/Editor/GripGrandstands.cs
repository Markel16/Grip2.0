using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Rellena los circuitos generados con gradas y ambiente, para que no se vean vacíos:
//  - Curvas lentas: grupos de 3 gradas por fuera de la curva (donde se ven los adelantamientos), siguiendo la curva.
//  - Rectas: gradas sueltas, alternando el lado.
//  - Alrededor de cada grupo: valla delante, banderas encima, farolas, una torre con pancarta, carpas de "fan zone"
//    detrás y, en las curvas, una cámara de TV.
// Comprueba que todo queda sobre césped, lejos de la pista y de la grava y sin chocar con edificios. Los árboles de la
// decoración que estorban se desactivan (no se borran). Todo va en "Gradas GripArt"; al volver a ejecutarlo se rehace.
// Usa los modelos de Assets/GripArt/Entorno (los de Blender).
public static class GripGrandstands
{
    private const string RootName = "Gradas GripArt";
    private const string Folder = "Assets/GripArt/Entorno/";
    private const float TrackClearance = 19f;    // del centro de la trazada a la grada (pista, pianos y grava)
    private const float MinGroupSpacing = 70f;  // entre grupos de gradas
    private static readonly string[] Circuits = { "Assets/Scenes/Circuito3.unity", "Assets/Scenes/Circuito4.unity" };

    [MenuItem("Grip/Circuitos/Añadir gradas y ambiente (Circuito3 y Circuito4)")]
    private static void BuildAll()
    {
        if (EditorApplication.isPlaying)
        {
            EditorUtility.DisplayDialog("Gradas", "Sal de Play primero.", "Vale");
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

            string backup = Path.Combine(Path.GetDirectoryName(Application.dataPath), "CopiasDeSeguridad", "Gradas");
            Directory.CreateDirectory(backup);
            File.Copy(path, Path.Combine(backup, System.DateTime.Now.ToString("yyyyMMdd_HHmmss_") + Path.GetFileName(path)), true);
            Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            report.Add(Path.GetFileNameWithoutExtension(path) + ": " + Build(scene));
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        if (!string.IsNullOrEmpty(current))
        {
            EditorSceneManager.OpenScene(current, OpenSceneMode.Single);
        }

        string text = string.Join("\n", report);
        Debug.Log("[Gradas]\n" + text);
        EditorUtility.DisplayDialog("Gradas", text + "\n\nCopia de cada escena en CopiasDeSeguridad/Gradas.", "Vale");
    }

    [MenuItem("Grip/Circuitos/Añadir gradas y ambiente (escena abierta)")]
    private static void BuildOpen()
    {
        if (EditorApplication.isPlaying)
        {
            EditorUtility.DisplayDialog("Gradas", "Sal de Play primero.", "Vale");
            return;
        }

        Scene scene = SceneManager.GetActiveScene();
        string result = Build(scene);
        EditorSceneManager.MarkSceneDirty(scene);
        Debug.Log("[Gradas] " + result);
        EditorUtility.DisplayDialog("Gradas", result + "\n\nGuarda la escena para conservarlo (Ctrl+S).", "Vale");
    }

    // ---------- Construcción ----------

    internal static string Build(Scene scene)
    {
        RacingLine line = FindLine(scene);
        if (line == null || line.Count < 20)
        {
            return "no hay trazada (RacingLine) en la escena. No se ha cambiado nada.";
        }

        // Rehacer: quitar lo anterior y volver a activar los árboles que se habían quitado.
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name == RootName)
            {
                Object.DestroyImmediate(root);
            }
        }

        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (!t.gameObject.activeSelf && t.name.StartsWith("tree") && t.GetComponent<GripHiddenByStands>() != null)
                {
                    Object.DestroyImmediate(t.GetComponent<GripHiddenByStands>());
                    t.gameObject.SetActive(true);
                }
            }
        }

        Physics.SyncTransforms();
        Transform parent = new GameObject(RootName).transform;
        SceneManager.MoveGameObjectToScene(parent.gameObject, scene);

        List<Bounds> blocked = CollectBlockers(scene);
        LineGrid grid = new LineGrid(line);
        System.Random random = new System.Random(scene.name.GetHashCode());
        int count = line.Count;
        int step = Mathf.Max(1, Mathf.RoundToInt(12f / line.PointSpacing));

        // Candidatos: las curvas más lentas primero, luego las rectas.
        List<(int index, float speed)> candidates = new List<(int, float)>();
        for (int i = 0; i < count; i += step)
        {
            candidates.Add((i, line.GetCornerSpeedKph(i)));
        }

        candidates.Sort((a, b) => a.speed.CompareTo(b.speed));
        List<Vector3> groups = new List<Vector3>();
        int stands = 0, groupCount = 0, extras = 0, straightSide = 1;
        float topSpeed = line.GetTopSpeedKph();
        foreach ((int index, float speed) in candidates)
        {
            bool corner = speed < topSpeed * 0.62f && line.GetInsideSign(index) != 0f;
            float side;
            if (corner)
            {
                side = -line.GetInsideSign(index); // por fuera de la curva
            }
            else
            {
                side = straightSide;
            }

            Vector3 anchor = line.GetPoint(index) + Flat(line.GetRight(index)).normalized * side * 30f;
            bool tooClose = false;
            foreach (Vector3 g in groups)
            {
                tooClose |= Flat(g - anchor).magnitude < MinGroupSpacing;
            }

            if (tooClose)
            {
                continue;
            }

            int placed = PlaceGroup(scene, line, grid, parent, index, side, corner, blocked, random, out Vector3 center, ref extras);
            if (placed > 0)
            {
                groups.Add(center);
                stands += placed;
                groupCount++;
                if (!corner)
                {
                    straightSide = -straightSide;
                }
            }

            if (groupCount >= 16)
            {
                break;
            }
        }

        int hidden = HideTreesInside(scene, parent);
        return $"{stands} gradas en {groupCount} grupos, {extras} piezas de ambiente (vallas, banderas, carpas...), {hidden} árboles quitados de en medio.";
    }

    private static int PlaceGroup(Scene scene, RacingLine line, LineGrid grid, Transform root, int index, float side, bool corner,
        List<Bounds> blocked, System.Random random, out Vector3 center, ref int extras)
    {
        center = Vector3.zero;
        Transform group = new GameObject(corner ? "Gradas de curva" : "Gradas de recta").transform;
        group.SetParent(root, false);
        int pieces = corner ? 3 : 2;
        float spacingMeters = 17f;
        int stride = Mathf.Max(1, Mathf.RoundToInt(spacingMeters / line.PointSpacing));
        string[] models = corner ? new[] { "grandStandCovered", "grandStand", "grandStandAwning" } : new[] { "grandStand", "grandStandAwning", "grandStandCovered" };
        string model = models[random.Next(models.Length)];
        List<GameObject> placed = new List<GameObject>();
        List<(Vector3 front, Vector3 facing, float width)> fronts = new List<(Vector3, Vector3, float)>();
        for (int k = 0; k < pieces; k++)
        {
            int i = line.Wrap(index + (k - (pieces - 1) / 2) * stride - (pieces % 2 == 0 ? stride / 2 : 0));
            Vector3 point = line.GetPoint(i);
            Vector3 right = Flat(line.GetRight(i)).normalized * side;
            // Se aleja de la pista hasta que cabe sobre césped, sin pisar la pista ni otros edificios.
            for (float distance = TrackClearance + 5f; distance <= TrackClearance + 26f; distance += 3f)
            {
                Vector3 position = point + right * distance;
                if (!GroundAt(position, out Vector3 ground))
                {
                    continue;
                }

                GameObject stand = PlaceKit(model, group, ground, -right, 0f, 16f, random);
                if (stand == null)
                {
                    break;
                }

                Bounds b = WorldBounds(stand);
                if (Fits(b, grid, blocked, stand.transform, out _))
                {
                    placed.Add(stand);
                    Bounds expanded = b;
                    expanded.Expand(new Vector3(3f, 0f, 3f));
                    blocked.Add(expanded);
                    fronts.Add((ground - right * (b.extents.magnitude * 0.0f), -right, 16f));
                    break;
                }

                Object.DestroyImmediate(stand);
            }
        }

        if (placed.Count == 0)
        {
            Object.DestroyImmediate(group.gameObject);
            return 0;
        }

        Bounds all = WorldBounds(placed[0]);
        foreach (GameObject stand in placed)
        {
            all.Encapsulate(WorldBounds(stand));
        }

        center = all.center;

        // Ambiente alrededor del grupo.
        for (int s = 0; s < placed.Count; s++)
        {
            GameObject stand = placed[s];
            Bounds b = WorldBounds(stand);
            Vector3 facing = fronts[s].facing;           // hacia la pista
            Vector3 along = Vector3.Cross(Vector3.up, facing);
            float halfDepth = Mathf.Abs(Vector3.Dot(b.extents, new Vector3(Mathf.Abs(facing.x), 0f, Mathf.Abs(facing.z))));
            float halfWidth = Mathf.Abs(Vector3.Dot(b.extents, new Vector3(Mathf.Abs(along.x), 0f, Mathf.Abs(along.z))));
            Vector3 frontMid = new Vector3(b.center.x, b.min.y, b.center.z) + facing * halfDepth;

            // Valla delante de la grada.
            Vector3 fencePos = frontMid + facing * 3f;
            if (GroundAt(fencePos, out Vector3 fenceGround) && Clear(fenceGround, grid, TrackClearance - 4f))
            {
                if (PlaceKit("fenceStraight", group, fenceGround, facing, 0f, halfWidth * 2f, random) != null) extras++;
            }

            // Banderas en las esquinas de arriba.
            string flag = random.NextDouble() < 0.5 ? "flagRed" : random.NextDouble() < 0.5 ? "flagGreen" : "flagCheckers";
            foreach (float end in new[] { -1f, 1f })
            {
                Vector3 top = new Vector3(b.center.x, b.max.y, b.center.z) + along * end * (halfWidth - 0.8f) - facing * (halfDepth - 0.8f);
                if (PlaceKit(flag, group, top, facing, 0f, 0f, random, 3.2f) != null) extras++;
            }

            // Farola detrás.
            Vector3 back = new Vector3(b.center.x, b.min.y, b.center.z) - facing * (halfDepth + 2.5f);
            if (GroundAt(back + along * (halfWidth * 0.6f), out Vector3 postGround))
            {
                if (PlaceKit(random.NextDouble() < 0.5 ? "lightPostLarge" : "lightPostModern", group, postGround, facing, 0f, 0f, random, 9f) != null) extras++;
            }
        }

        // Torre con pancarta en un extremo y, en las curvas, cámara de TV en el otro.
        {
            Bounds first = WorldBounds(placed[0]), last = WorldBounds(placed[placed.Count - 1]);
            Vector3 facing = fronts[0].facing;
            Vector3 along = (Flat(last.center - first.center).sqrMagnitude > 1f ? Flat(last.center - first.center).normalized : Vector3.Cross(Vector3.up, facing));
            Vector3 towerPos = new Vector3(first.center.x, first.min.y, first.center.z) - along * (first.extents.magnitude * 0.75f + 3f);
            if (GroundAt(towerPos, out Vector3 towerGround) && Clear(towerGround, grid, TrackClearance - 2f) && FreeOf(towerGround, blocked, 2f))
            {
                if (PlaceKit(random.NextDouble() < 0.5 ? "bannerTowerRed" : "bannerTowerGreen", group, towerGround, facing, 0f, 0f, random, 11f) != null) extras++;
            }

            if (corner)
            {
                Vector3 cameraPos = new Vector3(last.center.x, last.min.y, last.center.z) + along * (last.extents.magnitude * 0.75f + 3f) + facing * 4f;
                if (GroundAt(cameraPos, out Vector3 cameraGround) && Clear(cameraGround, grid, TrackClearance - 4f) && FreeOf(cameraGround, blocked, 2f))
                {
                    if (PlaceKit("camera_exclusive", group, cameraGround, facing, 0f, 0f, random, 4.5f) != null) extras++;
                }
            }

            // Carpas de "fan zone" detrás del grupo.
            int tents = 1 + random.Next(3);
            string[] tentModels = { "tent", "tentLong", "tentRoof", "tentRoofDouble", "tentClosed" };
            for (int t = 0; t < tents; t++)
            {
                Vector3 tentPos = new Vector3(all.center.x, all.min.y, all.center.z) - facing * (all.extents.magnitude * 0.45f + 10f + random.Next(6))
                    + along * ((t - (tents - 1) * 0.5f) * 11f);
                if (!GroundAt(tentPos, out Vector3 tentGround) || !FreeOf(tentGround, blocked, 6f) || !Clear(tentGround, grid, TrackClearance))
                {
                    continue;
                }

                GameObject tent = PlaceKit(tentModels[random.Next(tentModels.Length)], group, tentGround, facing, 0f, 7f, random);
                if (tent != null)
                {
                    Bounds tb = WorldBounds(tent);
                    tb.Expand(new Vector3(2f, 0f, 2f));
                    blocked.Add(tb);
                    extras++;
                }
            }

            // Cartel publicitario junto a la valla en las rectas.
            if (!corner && random.NextDouble() < 0.7)
            {
                Vector3 billPos = new Vector3(all.center.x, all.min.y, all.center.z) + facing * (all.extents.magnitude * 0.35f + 5f) + along * (all.extents.magnitude * 0.8f);
                if (GroundAt(billPos, out Vector3 billGround) && Clear(billGround, grid, TrackClearance - 5f) && FreeOf(billGround, blocked, 3f))
                {
                    if (PlaceKit(random.NextDouble() < 0.5 ? "billboard" : "billboardLow", group, billGround, facing, 0f, 9f, random) != null) extras++;
                }
            }
        }

        return placed.Count;
    }

    // ---------- Comprobaciones ----------

    private sealed class LineGrid
    {
        private readonly Dictionary<Vector2Int, List<Vector3>> cells = new Dictionary<Vector2Int, List<Vector3>>();
        private const float Cell = 20f;

        public LineGrid(RacingLine line)
        {
            for (int i = 0; i < line.Count; i++)
            {
                Vector3 p = line.GetPoint(i);
                Vector2Int key = Key(p);
                if (!cells.TryGetValue(key, out List<Vector3> list))
                {
                    list = new List<Vector3>();
                    cells[key] = list;
                }

                list.Add(p);
            }
        }

        private static Vector2Int Key(Vector3 p) => new Vector2Int(Mathf.FloorToInt(p.x / Cell), Mathf.FloorToInt(p.z / Cell));

        public float Distance(Vector3 p)
        {
            Vector2Int c = Key(p);
            float best = float.MaxValue;
            for (int x = -3; x <= 3; x++)
            {
                for (int z = -3; z <= 3; z++)
                {
                    if (!cells.TryGetValue(new Vector2Int(c.x + x, c.y + z), out List<Vector3> list))
                    {
                        continue;
                    }

                    foreach (Vector3 q in list)
                    {
                        best = Mathf.Min(best, Flat(q - p).sqrMagnitude);
                    }
                }
            }

            return Mathf.Sqrt(best);
        }
    }

    private static bool Clear(Vector3 p, LineGrid grid, float clearance) => grid.Distance(p) >= clearance;

    private static bool FreeOf(Vector3 p, List<Bounds> blocked, float margin)
    {
        foreach (Bounds b in blocked)
        {
            if (p.x > b.min.x - margin && p.x < b.max.x + margin && p.z > b.min.z - margin && p.z < b.max.z + margin)
            {
                return false;
            }
        }

        return true;
    }

    // La grada cabe si sus esquinas y su centro están sobre césped, lejos de la pista, y no toca otro edificio.
    private static bool Fits(Bounds b, LineGrid grid, List<Bounds> blocked, Transform stand, out string why)
    {
        why = string.Empty;
        foreach (Bounds other in blocked)
        {
            if (b.min.x < other.max.x && b.max.x > other.min.x && b.min.z < other.max.z && b.max.z > other.min.z)
            {
                why = "edificio";
                return false;
            }
        }

        Vector3[] probes =
        {
            b.center, new Vector3(b.min.x, b.center.y, b.min.z), new Vector3(b.max.x, b.center.y, b.min.z),
            new Vector3(b.min.x, b.center.y, b.max.z), new Vector3(b.max.x, b.center.y, b.max.z),
        };
        foreach (Vector3 p in probes)
        {
            if (grid.Distance(p) < TrackClearance)
            {
                why = "pista";
                return false;
            }
        }

        // Debajo, césped (no grava ni asfalto); la propia grada no tiene colisión que estorbe al rayo (se ignora).
        foreach (Vector3 p in probes)
        {
            if (!GroundAt(p, out _, stand))
            {
                why = "suelo";
                return false;
            }
        }

        return true;
    }

    // Suelo de césped en la vertical de p (sin nada encima salvo, si se da, el objeto 'ignore').
    private static bool GroundAt(Vector3 p, out Vector3 ground, Transform ignore = null)
    {
        ground = p;
        RaycastHit[] hits = Physics.RaycastAll(new Vector3(p.x, p.y + 300f, p.z), Vector3.down, 700f, ~0, QueryTriggerInteraction.Ignore);
        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        foreach (RaycastHit hit in hits)
        {
            if (ignore != null && hit.transform.IsChildOf(ignore))
            {
                continue;
            }

            if (hit.transform.name.StartsWith("tree"))
            {
                continue; // los árboles se quitan después
            }

            Renderer renderer = hit.collider.GetComponent<Renderer>();
            if (renderer == null || hit.normal.y < 0.85f)
            {
                return false;
            }

            foreach (Material material in renderer.sharedMaterials)
            {
                if (GripArtSurfaces.IsGrassMaterial(material))
                {
                    ground = hit.point;
                    return true;
                }
            }

            return false;
        }

        return false;
    }

    // Lo que no se puede pisar: todo lo que no es suelo ni árbol (gradas, garajes, muros, el pit lane de GripArt...).
    private static List<Bounds> CollectBlockers(Scene scene)
    {
        List<Bounds> list = new List<Bounds>();
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>())
            {
                if (GripArtSurfaces.IsGround(renderer) || renderer.GetComponentInParent<Rigidbody>() != null)
                {
                    continue;
                }

                bool tree = false;
                for (Transform t = renderer.transform; t != null; t = t.parent)
                {
                    tree |= t.name.StartsWith("tree");
                }

                Bounds b = renderer.bounds;
                if (tree || b.size.x * b.size.z < 0.5f)
                {
                    continue;
                }

                b.Expand(new Vector3(2f, 0f, 2f));
                list.Add(b);
            }
        }

        return list;
    }

    private static int HideTreesInside(Scene scene, Transform stands)
    {
        List<Bounds> areas = new List<Bounds>();
        foreach (Renderer renderer in stands.GetComponentsInChildren<Renderer>())
        {
            Bounds b = renderer.bounds;
            b.Expand(new Vector3(4f, 0f, 4f));
            areas.Add(b);
        }

        int hidden = 0;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.transform == stands)
            {
                continue;
            }

            foreach (Transform t in root.GetComponentsInChildren<Transform>())
            {
                if (!t.name.StartsWith("tree") || (t.parent != null && t.parent.name.StartsWith("tree")))
                {
                    continue;
                }

                Vector3 p = t.position;
                foreach (Bounds b in areas)
                {
                    if (p.x > b.min.x && p.x < b.max.x && p.z > b.min.z && p.z < b.max.z)
                    {
                        t.gameObject.AddComponent<GripHiddenByStands>();
                        t.gameObject.SetActive(false);
                        hidden++;
                        break;
                    }
                }
            }
        }

        return hidden;
    }

    private static RacingLine FindLine(Scene scene)
    {
        RacingLine best = null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (SplineRacingLine spline in root.GetComponentsInChildren<SplineRacingLine>(true))
            {
                RacingLine l = spline.GetComponent<RacingLine>();
                if (spline.IsReliable && l != null && l.Count > 0)
                {
                    return l;
                }
            }

            foreach (RacingLine l in root.GetComponentsInChildren<RacingLine>(true))
            {
                if (best == null || l.Count > best.Count)
                {
                    best = l;
                }
            }
        }

        return best;
    }

    // ---------- Colocar modelos ----------

    // Como PlaceKit de SplineCircuitBuilder: los modelos tienen el frente en -Z; se escalan para medir 'width' de ancho
    // o 'height' de alto, y se apoyan en el suelo por su caja.
    private static GameObject PlaceKit(string model, Transform parent, Vector3 position, Vector3 facing, float depth, float width, System.Random random, float height = 0f)
    {
        GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + model + ".fbx");
        if (asset == null)
        {
            return null;
        }

        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
        facing.y = 0f;
        instance.transform.rotation = Quaternion.LookRotation(facing.sqrMagnitude > 0.001f ? -facing.normalized : Vector3.back, Vector3.up);
        instance.transform.position = position;
        Bounds local = LocalBounds(instance);
        float scale = 1f;
        if (height > 0f && local.size.y > 0.01f)
        {
            scale = height / local.size.y;
        }
        else if (depth > 0f && local.size.z > 0.01f)
        {
            scale = depth / local.size.z;
        }
        else if (width > 0f && local.size.x > 0.01f)
        {
            scale = width / local.size.x;
        }

        instance.transform.localScale = Vector3.one * scale;
        Bounds world = WorldBounds(instance);
        instance.transform.position += new Vector3(position.x - world.center.x, position.y - world.min.y, position.z - world.center.z);
        instance.isStatic = true;
        return instance;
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
