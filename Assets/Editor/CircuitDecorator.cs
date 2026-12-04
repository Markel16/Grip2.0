using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Completa el circuito abierto (por ejemplo CIrcuito1) sin tocar lo que ya tiene:
// - un suelo de grava que cubre todo y sigue las alturas de la pista (las partes altas quedan sobre terraplenes
//   y donde la pista pasa por encima de sí misma queda el hueco del paso inferior);
// - gradas en todas las rectas donde caben, con muro delante, mirando a la pista;
// - torres con banderolas en las curvas, focos, vallas publicitarias y árboles.
// Se puede repetir: borra lo que puso la vez anterior y lo vuelve a hacer.
public static class CircuitDecorator
{
    private const string KitFolder = "Assets/Assets/kenney_racing-kit/Models/FBX format/";
    private const string AssetFolder = "Assets/Circuito";
    private const string GroundName = "Suelo de grava";
    private const string DecorationName = "Decoración del circuito";
    private const float CellSize = 2f;
    // Metros de grava entre el borde del asfalto y lo primero que se construye (muros, gradas, focos, vallas).
    private const float RunOff = 6f;

    private static readonly List<string> report = new List<string>();
    private static readonly HashSet<string> collidersChecked = new HashSet<string>();
    private static GameObject ground;
    private static Transform decoration;

    [MenuItem("Grip/Circuitos/Poner suelo de grava y gradas al circuito abierto")]
    private static void DecorateFromMenu()
    {
        if (!Decorate(out string message))
        {
            EditorUtility.DisplayDialog("Decorar circuito", message, "OK");
            return;
        }

        Debug.Log(message);
    }

    public static bool Decorate(out string message)
    {
        report.Clear();
        collidersChecked.Clear();
        rejections.Clear();
        Scene scene = SceneManager.GetActiveScene();
        GameObject track = FindRoot(scene, "Circuito");
        if (track == null)
        {
            message = "No hay ningún objeto 'Circuito' en la escena abierta (la pista de CIrcuito1).";
            return false;
        }

        foreach (string previous in new[] { GroundName, DecorationName })
        {
            GameObject old = FindRoot(scene, previous);
            if (old != null)
            {
                Object.DestroyImmediate(old);
            }
        }

        if (!AssetDatabase.IsValidFolder(AssetFolder))
        {
            AssetDatabase.CreateFolder("Assets", "Circuito");
        }

        Physics.SyncTransforms();
        Bounds area = RendererBounds(track);
        area.Expand(new Vector3(70f, 0f, 70f));

        BuildGround(scene, area);
        Physics.SyncTransforms();

        decoration = new GameObject(DecorationName).transform;
        Undo.RegisterCreatedObjectUndo(decoration.gameObject, "Decorar circuito");
        RacingLine line = FindReliableLine();
        if (line == null)
        {
            report.Add("No hay trazada de la IA en la escena: sin ella no se pueden encontrar las rectas para las gradas.");
        }
        else
        {
            PlaceStandsAndDecoration(line);
            PlaceTrees(line, area);
        }

        EditorSceneManager.MarkSceneDirty(scene);
        message = "Circuito decorado (Ctrl+Z quita lo añadido):\n" + string.Join("\n", report);
        return true;
    }

    // ---------- Suelo ----------

    private static void BuildGround(Scene scene, Bounds area)
    {
        int nx = Mathf.CeilToInt(area.size.x / CellSize) + 1;
        int nz = Mathf.CeilToInt(area.size.z / CellSize) + 1;
        float top = area.max.y + 40f;
        float length = area.size.y + 120f;
        float[,] surface = new float[nx, nz];
        bool[,] under = new bool[nx, nz];

        // 1. Altura de lo más bajo de la pista en cada punto (asfalto, pianos, hierba). Los edificios y gradas no cuentan:
        //    de ellos el rayo solo toca el tejado, y el suelo los taparía. Debajo de ellos el suelo se rellena desde la pista.
        for (int i = 0; i < nx; i++)
        {
            for (int j = 0; j < nz; j++)
            {
                Vector3 origin = new Vector3(area.min.x + i * CellSize, top, area.min.z + j * CellSize);
                float lowest = float.MaxValue;
                foreach (RaycastHit hit in Physics.RaycastAll(origin, Vector3.down, length, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    if (hit.collider.attachedRigidbody == null && IsTrackSurface(hit))
                    {
                        lowest = Mathf.Min(lowest, hit.point.y);
                    }
                }

                under[i, j] = lowest < float.MaxValue;
                surface[i, j] = lowest;
            }
        }

        // 2. Bajo la pista, el suelo va justo por debajo de lo más bajo de alrededor (así, donde una carretera pasa por
        //    encima de otra, el suelo queda a la altura de la de abajo y deja el paso libre).
        float[,] heights = new float[nx, nz];
        bool[,] fixedCell = new bool[nx, nz];
        int fixedCount = 0;
        for (int i = 0; i < nx; i++)
        {
            for (int j = 0; j < nz; j++)
            {
                if (!under[i, j])
                {
                    continue;
                }

                float lowest = surface[i, j];
                for (int di = -1; di <= 1; di++)
                {
                    for (int dj = -1; dj <= 1; dj++)
                    {
                        int a = i + di, b = j + dj;
                        if (a >= 0 && b >= 0 && a < nx && b < nz && under[a, b])
                        {
                            lowest = Mathf.Min(lowest, surface[a, b]);
                        }
                    }
                }

                heights[i, j] = lowest - 0.15f;
                fixedCell[i, j] = true;
                fixedCount++;
            }
        }

        // 3. El resto: se rellena desde la pista más cercana y se suaviza, como un terreno con lomas entre los niveles.
        FillFromNearest(heights, fixedCell, nx, nz);
        for (int iteration = 0; iteration < 160; iteration++)
        {
            for (int i = 0; i < nx; i++)
            {
                for (int j = 0; j < nz; j++)
                {
                    if (fixedCell[i, j])
                    {
                        continue;
                    }

                    float sum = 0f;
                    int count = 0;
                    if (i > 0) { sum += heights[i - 1, j]; count++; }
                    if (i < nx - 1) { sum += heights[i + 1, j]; count++; }
                    if (j > 0) { sum += heights[i, j - 1]; count++; }
                    if (j < nz - 1) { sum += heights[i, j + 1]; count++; }
                    heights[i, j] = sum / count;
                }
            }
        }

        // 4. Junto a la pista el suelo nunca sube por encima de ella (si no, taparía el borde del asfalto).
        for (int i = 0; i < nx; i++)
        {
            for (int j = 0; j < nz; j++)
            {
                if (fixedCell[i, j])
                {
                    continue;
                }

                for (int di = -2; di <= 2; di++)
                {
                    for (int dj = -2; dj <= 2; dj++)
                    {
                        int a = i + di, b = j + dj;
                        if (a >= 0 && b >= 0 && a < nx && b < nz && fixedCell[a, b])
                        {
                            heights[i, j] = Mathf.Min(heights[i, j], heights[a, b]);
                        }
                    }
                }
            }
        }

        Mesh mesh = new Mesh { name = "SueloGrava_" + scene.name };
        Vector3[] vertices = new Vector3[nx * nz];
        Vector2[] uvs = new Vector2[nx * nz];
        for (int i = 0; i < nx; i++)
        {
            for (int j = 0; j < nz; j++)
            {
                Vector3 p = new Vector3(area.min.x + i * CellSize, heights[i, j], area.min.z + j * CellSize);
                vertices[i * nz + j] = p;
                uvs[i * nz + j] = new Vector2(p.x, p.z) / 4f;
            }
        }

        int[] triangles = new int[(nx - 1) * (nz - 1) * 6];
        int t = 0;
        for (int i = 0; i < nx - 1; i++)
        {
            for (int j = 0; j < nz - 1; j++)
            {
                int a = i * nz + j, b = (i + 1) * nz + j, c = i * nz + j + 1, d = (i + 1) * nz + j + 1;
                triangles[t++] = a; triangles[t++] = c; triangles[t++] = b;
                triangles[t++] = b; triangles[t++] = c; triangles[t++] = d;
            }
        }

        mesh.indexFormat = vertices.Length > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        mesh.vertices = vertices;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        string meshPath = $"{AssetFolder}/{mesh.name}.asset";
        AssetDatabase.DeleteAsset(meshPath);
        AssetDatabase.CreateAsset(mesh, meshPath);

        ground = new GameObject(GroundName);
        Undo.RegisterCreatedObjectUndo(ground, "Decorar circuito");
        ground.AddComponent<MeshFilter>().sharedMesh = mesh;
        ground.AddComponent<MeshRenderer>().sharedMaterial = GravelMaterial();
        ground.AddComponent<MeshCollider>().sharedMesh = mesh;

        // Fuera de la pista se frena y se agarra menos, como en una escapatoria de grava; sin pasarse,
        // para que salirse cueste tiempo pero no deje el coche clavado ni botando.
        SerializedObject surfaceData = new SerializedObject(ground.AddComponent<WheelSurface>());
        surfaceData.FindProperty("surfaceName").stringValue = "Grava";
        surfaceData.FindProperty("gripMultiplier").floatValue = 0.55f;
        surfaceData.FindProperty("wearMultiplier").floatValue = 1.5f;
        surfaceData.FindProperty("rollingResistance").floatValue = 0.45f;
        surfaceData.FindProperty("roughness").floatValue = 0.35f;
        surfaceData.FindProperty("dirtPerSecond").floatValue = 0.35f;
        surfaceData.ApplyModifiedPropertiesWithoutUndo();

        report.Add($"Suelo de grava: {area.size.x:F0} × {area.size.z:F0} m, {fixedCount} puntos ajustados bajo la pista y los edificios");
    }

    // Cada punto sin nada encima toma la altura del punto de pista más cercano (por capas, desde la pista hacia fuera).
    private static void FillFromNearest(float[,] heights, bool[,] fixedCell, int nx, int nz)
    {
        bool[,] done = (bool[,])fixedCell.Clone();
        Queue<Vector2Int> queue = new Queue<Vector2Int>();
        for (int i = 0; i < nx; i++)
        {
            for (int j = 0; j < nz; j++)
            {
                if (done[i, j])
                {
                    queue.Enqueue(new Vector2Int(i, j));
                }
            }
        }

        Vector2Int[] steps = { Vector2Int.left, Vector2Int.right, Vector2Int.up, Vector2Int.down };
        while (queue.Count > 0)
        {
            Vector2Int cell = queue.Dequeue();
            foreach (Vector2Int step in steps)
            {
                Vector2Int next = cell + step;
                if (next.x < 0 || next.y < 0 || next.x >= nx || next.y >= nz || done[next.x, next.y])
                {
                    continue;
                }

                heights[next.x, next.y] = heights[cell.x, cell.y];
                done[next.x, next.y] = true;
                queue.Enqueue(next);
            }
        }
    }

    // Material de grava: el color de la arena del kit con una textura de piedrecitas hecha aquí.
    private static Material GravelMaterial()
    {
        string materialPath = $"{AssetFolder}/Grava.mat";
        string texturePath = $"{AssetFolder}/Grava.png";
        Material existing = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
        if (existing != null)
        {
            return existing;
        }

        const int size = 256;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGB24, false);
        System.Random random = new System.Random(11);
        Color baseColor = new Color(0.74f, 0.68f, 0.56f);
        Color[] pixels = new Color[size * size];
        for (int i = 0; i < pixels.Length; i++)
        {
            float noise = (float)random.NextDouble() * 0.08f - 0.04f;
            pixels[i] = baseColor + new Color(noise, noise, noise);
        }

        // Piedrecitas: manchas redondas más claras y más oscuras (la textura se repite sin cortes).
        for (int stone = 0; stone < 900; stone++)
        {
            int cx = random.Next(size), cy = random.Next(size);
            float radius = 1.2f + (float)random.NextDouble() * 2.6f;
            float shade = (float)random.NextDouble() < 0.5 ? -0.16f : 0.12f;
            shade *= 0.5f + (float)random.NextDouble() * 0.5f;
            int r = Mathf.CeilToInt(radius);
            for (int dx = -r; dx <= r; dx++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    if (dx * dx + dy * dy > radius * radius)
                    {
                        continue;
                    }

                    int x = (cx + dx + size) % size, y = (cy + dy + size) % size;
                    pixels[y * size + x] = baseColor + new Color(shade, shade * 0.95f, shade * 0.85f);
                }
            }
        }

        texture.SetPixels(pixels);
        texture.Apply();
        File.WriteAllBytes(texturePath, texture.EncodeToPNG());
        Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(texturePath);
        TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(texturePath);
        importer.wrapMode = TextureWrapMode.Repeat;
        importer.SaveAndReimport();

        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        Material material = new Material(lit != null ? lit : Shader.Find("Standard")) { name = "Grava" };
        Texture2D gravel = AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath);
        material.SetTexture("_BaseMap", gravel);
        material.SetTexture("_MainTex", gravel);
        material.SetColor("_BaseColor", Color.white);
        material.SetFloat("_Smoothness", 0.05f);
        AssetDatabase.CreateAsset(material, materialPath);
        return material;
    }

    // ---------- Gradas y decoración ----------

    private static void PlaceStandsAndDecoration(RacingLine line)
    {
        int count = line.Count;
        float[] turn = new float[count];
        for (int i = 0; i < count; i++)
        {
            turn[i] = Vector3.SignedAngle(Flat(line.GetPoint(i) - line.GetPoint(i - 2)), Flat(line.GetPoint(i + 2) - line.GetPoint(i)), Vector3.up);
        }

        Vector3 middle = Vector3.zero;
        for (int i = 0; i < count; i++)
        {
            middle += line.GetPoint(i);
        }

        middle /= count;

        string[] standTypes = { "grandStandCovered", "grandStand", "grandStandAwning", "grandStandCovered", "grandStand" };
        int stands = 0, banners = 0, lights = 0, billboards = 0;

        // Rectas: tramos seguidos en los que la trazada casi no gira.
        int start = 0;
        while (start < count)
        {
            if (Mathf.Abs(turn[start]) > 3f)
            {
                start++;
                continue;
            }

            int end = start;
            while (end + 1 < count && Mathf.Abs(turn[end + 1]) <= 3f)
            {
                end++;
            }

            float length = (end - start) * line.PointSpacing;
            if (length >= 24f)
            {
                foreach (float side in new[] { 1f, -1f })
                {
                    float travelled = 6f;
                    int placedOnSide = 0;
                    while (travelled < length - 6f)
                    {
                        int index = start + Mathf.RoundToInt(travelled / line.PointSpacing);
                        Vector3 anchor = line.GetPoint(index);
                        Vector3 outward = line.GetRight(index) * side;
                        float edge = EdgeDistance(anchor, outward);
                        string type = standTypes[stands % standTypes.Length];
                        bool standPlaced = false;
                        // Siempre con escapatoria: el muro queda a RunOff metros del asfalto y la grada detrás.
                        // (Con el muro pegado a la pista, quien se abría un poco se paraba en seco contra él.)
                        foreach (float gap in new[] { RunOff + 1.8f, RunOff + 4.5f, RunOff + 7f })
                        {
                            if (TryPlaceFacing(type, anchor + outward * (edge + gap), -outward, anchor.y, out _))
                            {
                                TryPlaceFacing("barrierWall", anchor + outward * (edge + gap - 1.8f), -outward, anchor.y, out _, false);
                                standPlaced = true;
                                break;
                            }
                        }

                        if (standPlaced)
                        {
                            stands++;
                            placedOnSide++;
                            travelled += 10.5f;
                            continue;
                        }

                        // Donde no cabe una grada, de vez en cuando una valla publicitaria o un foco.
                        bool outside = Vector3.Dot(outward, anchor - middle) > 0f;
                        if (outside && billboards < 10 && placedOnSide == 0 && TryPlaceFacing(billboards % 2 == 0 ? "billboard" : "billboardLow", anchor + outward * (edge + RunOff), -outward, anchor.y, out _))
                        {
                            billboards++;
                            travelled += 12f;
                            continue;
                        }

                        if (!outside && lights < 12 && TryPlaceFacing("lightPostLarge", anchor + outward * (edge + RunOff), -outward, anchor.y, out _))
                        {
                            lights++;
                            travelled += 30f;
                            continue;
                        }

                        travelled += 5f;
                    }
                }
            }

            start = end + 1;
        }

        // Curvas: torre con banderolas por fuera de las más cerradas.
        for (int i = 0; i < count && banners < 8; i++)
        {
            float bend = 0f;
            for (int k = -3; k <= 3; k++)
            {
                bend += turn[(i + k + count) % count];
            }

            if (Mathf.Abs(bend) < 35f || Mathf.Abs(turn[i]) < Mathf.Abs(turn[(i + 1) % count]))
            {
                continue;
            }

            Vector3 anchor = line.GetPoint(i);
            Vector3 outward = line.GetRight(i) * -Mathf.Sign(bend);
            float edge = EdgeDistance(anchor, outward);
            if (TryPlaceFacing(banners % 2 == 0 ? "bannerTowerRed" : "bannerTowerGreen", anchor + outward * (edge + RunOff + 2f), -outward, anchor.y, out _))
            {
                banners++;
                i += 12;
            }
        }

        report.Add($"Gradas nuevas: {stands} (con su muro delante), {banners} torres con banderolas, {lights} focos, {billboards} vallas publicitarias");
        List<string> reasons = new List<string>();
        foreach (KeyValuePair<string, int> pair in rejections)
        {
            reasons.Add($"{pair.Key}: {pair.Value}");
        }

        report.Add("Sitios descartados: " + string.Join(", ", reasons));
    }

    private static void PlaceTrees(RacingLine line, Bounds area)
    {
        System.Random random = new System.Random(5);
        int trees = 0;
        List<Vector3> placed = new List<Vector3>();
        for (int attempt = 0; attempt < 4000 && trees < 140; attempt++)
        {
            Vector3 p = new Vector3(
                area.min.x + (float)random.NextDouble() * area.size.x,
                0f,
                area.min.z + (float)random.NextDouble() * area.size.z);

            int nearest = line.FindClosestIndex(new Vector3(p.x, line.GetPoint(0).y, p.z));
            Vector3 linePoint = line.GetPoint(nearest);
            if (Flat(linePoint - p).magnitude < 22f)
            {
                continue;
            }

            bool crowded = false;
            foreach (Vector3 other in placed)
            {
                crowded |= Flat(other - p).sqrMagnitude < 49f;
            }

            if (crowded || !GroundOnlyAt(p, 2.5f, out float height))
            {
                continue;
            }

            p.y = height;
            string model = random.NextDouble() < 0.6 ? "treeLarge" : "treeSmall";
            GameObject tree = Spawn(model);
            if (tree == null)
            {
                break;
            }

            tree.transform.SetPositionAndRotation(p, Quaternion.Euler(0f, (float)random.NextDouble() * 360f, 0f));
            tree.transform.localScale *= 0.8f + (float)random.NextDouble() * 0.5f;
            placed.Add(p);
            trees++;
        }

        report.Add($"Árboles: {trees}");
    }

    // Coloca un modelo con su frente (lado -Z del modelo) mirando a 'facing', con el centro del frente en 'frontCenter',
    // solo si el sitio está libre (sin pista ni otros objetos) y el suelo es bastante llano.
    private static bool TryPlaceFacing(string model, Vector3 frontCenter, Vector3 facing, float referenceHeight, out GameObject placed, bool requireFree = true)
    {
        placed = null;
        facing = Flat(facing);
        GameObject probe = Spawn(model);
        if (probe == null)
        {
            return false;
        }

        Bounds local = RendererBounds(probe);
        // Mientras se comprueba el sitio, el modelo se aparta para que su propia colisión no estorbe.
        probe.transform.position = new Vector3(0f, -1000f, 0f);
        Physics.SyncTransforms();
        Quaternion rotation = Quaternion.LookRotation(-facing);
        Vector3 frontLocal = new Vector3(local.center.x, 0f, local.min.z);
        Vector3 right = rotation * Vector3.right;
        Vector3 back = -facing;

        // Comprobar el sitio: puntos repartidos por la huella del modelo.
        float width = local.size.x, depth = local.size.z;
        List<float> groundHeights = new List<float>();
        for (int a = 0; a <= 3; a++)
        {
            for (int b = 0; b <= 3; b++)
            {
                Vector3 sample = frontCenter + right * ((a / 3f - 0.5f) * width * 0.9f) + back * (b / 3f * depth * 0.95f + 0.2f);
                sample.y = referenceHeight;
                bool free = GroundOnlyAt(sample, 8f, out float h);
                if ((requireFree && !free) || !float.IsFinite(h) || h == float.MaxValue)
                {
                    CountRejection(h == float.MaxValue ? "sin suelo" : "ocupado por " + StripNumber(lastRejection));
                    Object.DestroyImmediate(probe);
                    return false;
                }

                groundHeights.Add(h);
            }
        }

        groundHeights.Sort();
        float low = groundHeights[0], high = groundHeights[groundHeights.Count - 1];
        if (high - low > 2f || Mathf.Abs(groundHeights[groundHeights.Count / 2] - referenceHeight) > 3f)
        {
            CountRejection(high - low > 2f ? "suelo en cuesta" : "suelo a otra altura que la pista");
            Object.DestroyImmediate(probe);
            return false;
        }

        float baseHeight = groundHeights[groundHeights.Count / 2];
        Vector3 position = frontCenter - rotation * frontLocal;
        position.y = baseHeight;
        probe.transform.SetPositionAndRotation(position, rotation);
        Physics.SyncTransforms();
        placed = probe;
        return true;
    }

    // ¿Se puede construir en la vertical de 'point'? Sí si solo hay suelo de grava o la hierba de los bordes de las
    // piezas de la pista; no si hay asfalto, pianos, gradas, vallas, árboles... Devuelve la altura de ese suelo.
    private static bool GroundOnlyAt(Vector3 point, float range, out float groundHeight)
    {
        groundHeight = float.MaxValue;
        float highest = float.MinValue;
        bool buildable = true;
        foreach (RaycastHit hit in Physics.RaycastAll(new Vector3(point.x, point.y + range + 20f, point.z), Vector3.down, range * 2f + 40f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            bool groundLike = hit.collider.gameObject == ground
                || (IsTrackSurface(hit) && MaterialName(hit).Contains("grass"));
            if (groundLike)
            {
                highest = Mathf.Max(highest, hit.point.y);
            }
            else
            {
                buildable = false;
                lastRejection = hit.collider.name;
            }
        }

        if (highest > float.MinValue)
        {
            groundHeight = highest;
        }

        return buildable && groundHeight < float.MaxValue;
    }

    private static string lastRejection;
    private static readonly Dictionary<string, int> rejections = new Dictionary<string, int>();

    private static void CountRejection(string reason)
    {
        rejections.TryGetValue(reason, out int n);
        rejections[reason] = n + 1;
    }

    // Distancia desde 'point' hasta donde se acaba el asfalto (o los pianos) en la dirección 'direction'.
    private static float EdgeDistance(Vector3 point, Vector3 direction)
    {
        for (float d = 0.5f; d < 25f; d += 0.25f)
        {
            Vector3 sample = point + direction * d;
            bool road = false;
            foreach (RaycastHit hit in Physics.RaycastAll(sample + Vector3.up * 3f, Vector3.down, 6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider.gameObject == ground || hit.collider.attachedRigidbody != null)
                {
                    continue;
                }

                string material = MaterialName(hit);
                road |= material.Contains("road") || material.Contains("grey") || material.Contains("red") || material.Contains("white");
            }

            if (!road)
            {
                return d;
            }
        }

        return 25f;
    }

    private static GameObject Spawn(string model)
    {
        string path = KitFolder + model + ".fbx";
        if (collidersChecked.Add(model))
        {
            ModelImporter importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer != null && !importer.addCollider)
            {
                importer.addCollider = true;
                importer.SaveAndReimport();
            }
        }

        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null)
        {
            report.Add($"Falta el modelo {model}");
            return null;
        }

        GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, decoration);
        instance.transform.localPosition = Vector3.zero;
        instance.transform.localRotation = Quaternion.identity;
        return instance;
    }

    private static string MaterialName(RaycastHit hit)
    {
        MeshCollider meshCollider = hit.collider as MeshCollider;
        Renderer surfaceRenderer = hit.collider.GetComponent<Renderer>();
        if (meshCollider == null || meshCollider.sharedMesh == null || surfaceRenderer == null || hit.triangleIndex < 0)
        {
            return "";
        }

        Mesh mesh = meshCollider.sharedMesh;
        int index = hit.triangleIndex * 3;
        Material[] materials = surfaceRenderer.sharedMaterials;
        for (int i = 0; i < mesh.subMeshCount && i < materials.Length; i++)
        {
            UnityEngine.Rendering.SubMeshDescriptor sub = mesh.GetSubMesh(i);
            if (index >= sub.indexStart && index < sub.indexStart + sub.indexCount)
            {
                return materials[i] != null ? materials[i].name.ToLowerInvariant() : "";
            }
        }

        return "";
    }

    // Suelo de la pista: las piezas de carretera del kit (se llaman "road...") y las de césped o con WheelSurface.
    // No se mira el material: el kit usa el mismo rojo y blanco para los pianos que para los asientos de las gradas.
    private static bool IsTrackSurface(RaycastHit hit)
    {
        for (Transform t = hit.collider.transform; t != null; t = t.parent)
        {
            string name = t.name.ToLowerInvariant();
            if (name.StartsWith("road") || name.Contains("grass") || name.Contains("cesped"))
            {
                return true;
            }

            if (name == "circuito")
            {
                break;
            }
        }

        return hit.collider.GetComponentInParent<WheelSurface>() != null;
    }

    private static RacingLine FindReliableLine()
    {
        RacingLine fallback = null;
        foreach (SplineRacingLine splineLine in Object.FindObjectsByType<SplineRacingLine>())
        {
            if (splineLine.Line != null && splineLine.Line.Count >= 3)
            {
                if (splineLine.IsReliable)
                {
                    return splineLine.Line;
                }

                fallback = splineLine.Line;
            }
        }

        return fallback;
    }

    private static Bounds RendererBounds(GameObject target)
    {
        Bounds bounds = new Bounds(target.transform.position, Vector3.zero);
        bool any = false;
        foreach (Renderer r in target.GetComponentsInChildren<Renderer>())
        {
            if (!any)
            {
                bounds = r.bounds;
                any = true;
            }
            else
            {
                bounds.Encapsulate(r.bounds);
            }
        }

        return bounds;
    }

    private static GameObject FindRoot(Scene scene, string name)
    {
        foreach (GameObject go in scene.GetRootGameObjects())
        {
            if (go.name == name)
            {
                return go;
            }
        }

        return null;
    }

    private static string StripNumber(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return "?";
        }

        int bracket = name.IndexOf(" (");
        return bracket > 0 ? name.Substring(0, bracket) : name;
    }

    private static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude > 0.0001f ? v.normalized * v.magnitude : Vector3.forward;
    }
}
