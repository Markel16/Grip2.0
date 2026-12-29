using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Estilo visual arcade de Grip (inspirado en Art of Rally / Over the Hill). Lo añade GripArtSurfaces al cargar un circuito.
// - Hierba del suelo en 2-3 tonos con manchas grandes (GripArtSuelo lee _GripStyleOn y los colores _GripGrass*).
// - Paleta: los materiales del entorno (pianos, muros, gradas, edificios...) pasan a los colores de Palette.
//   Se usan copias: los materiales del proyecto no se tocan.
// - Bosques: árboles agrupados fuera de la pista, dibujados con instancing (sin colisiones: están lejos de la pista).
// - Vista aérea de la cámara ("Aérea") con desenfoque de maqueta (tilt-shift).
// La luz, el cielo y la niebla del estilo están en RaceLighting (look "arcade"), que también lee Enabled.
// F8 activa y desactiva todo el estilo en Play, para comparar.
[DisallowMultipleComponent]
public sealed class GripArtStyle : MonoBehaviour
{
    // ---------- Paleta (sRGB) ----------
    public static class Palette
    {
        public static readonly Color GrassMid = Hex(0x3F7F2E);
        public static readonly Color GrassLight = Hex(0x5A9437);
        public static readonly Color GrassDark = Hex(0x2F6A28);
        public static readonly Color BladeBase = Hex(0x2F5A22);
        public static readonly Color BladeTip = Hex(0x74A43E);
        public static readonly Color Red = Hex(0xC8362E);
        public static readonly Color Orange = Hex(0xE07A2F);
        public static readonly Color Yellow = Hex(0xE6B53F);
        public static readonly Color Green = Hex(0x5E8F3E);
        public static readonly Color Teal = Hex(0x2F6F8F);
        public static readonly Color Purple = Hex(0x6E4F8A);
        public static readonly Color White = Hex(0xEFE8DA);
        public static readonly Color LightGrey = Hex(0xC9C3B6);
        public static readonly Color Grey = Hex(0x8A8780);
        public static readonly Color Dark = Hex(0x4A4C52);
        public static readonly Color TreeLight = Hex(0x5C8A3C);
        public static readonly Color TreeDark = Hex(0x3E6A33);
        public static readonly Color Trunk = Hex(0x6B4A33);

        private static Color Hex(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1f);
    }

    // Todo el estilo. Cambia con F8 en Play; Version sube con cada cambio (RaceLighting y GripGrassField lo miran).
    public static bool Enabled { get; private set; } = true;
    public static int Version { get; private set; }

    [Header("Partes del estilo")]
    [SerializeField] private bool grassTones = true;
    [SerializeField] private bool palette = true;
    [SerializeField] private bool forests = true;
    [SerializeField] private bool aerialTiltShift = true;
    [SerializeField] private Key toggleKey = Key.F8;
    [Tooltip("Hace dos capturas seguidas, sin y con el estilo, en la carpeta Capturas del proyecto.")]
    [SerializeField] private Key compareCaptureKey = Key.F9;

    [Header("Hierba")]
    [Tooltip("Metros de las manchas grandes de color de la hierba.")]
    [SerializeField, Min(5f)] private float grassPatchMeters = 55f;

    [Header("Bosques")]
    [SerializeField, Range(0, 6000)] private int maximumTrees = 3000;
    [Tooltip("Distancia mínima de un árbol a la trazada (metros).")]
    [SerializeField, Min(5f)] private float clearanceFromTrack = 24f;
    [Tooltip("Altura de los árboles del bosque, en metros (mínima y máxima).")]
    [SerializeField] private Vector2 treeHeightMeters = new Vector2(7f, 14f);
    [Tooltip("Los árboles que ya había en la escena se agrandan esto, para que tengan escala junto a las gradas.")]
    [SerializeField, Min(0.5f)] private float sceneTreeScale = 1.4f;
    [SerializeField, Min(50f)] private float forestDrawDistance = 450f;
    [SerializeField] private int seed = 7;

    private static readonly int StyleOnId = Shader.PropertyToID("_GripStyleOn");
    private static readonly int GrassAId = Shader.PropertyToID("_GripGrassA");
    private static readonly int GrassBId = Shader.PropertyToID("_GripGrassB");
    private static readonly int GrassCId = Shader.PropertyToID("_GripGrassC");
    private static readonly int GrassScaleId = Shader.PropertyToID("_GripGrassPatchScale");
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");

    // Materiales originales de cada renderer y sus copias con la paleta.
    private readonly Dictionary<Renderer, Material[]> originalMaterials = new Dictionary<Renderer, Material[]>();
    private readonly Dictionary<Renderer, Material[]> styledMaterials = new Dictionary<Renderer, Material[]>();
    private readonly Dictionary<Material, Material> paletteCopies = new Dictionary<Material, Material>();
    private readonly List<(Transform tree, Vector3 scale)> sceneTrees = new List<(Transform, Vector3)>();

    private sealed class TreeBatch
    {
        public Mesh Mesh;
        public int SubMesh;
        public Material Material;
        public readonly List<Matrix4x4[]> Chunks = new List<Matrix4x4[]>();
        public readonly List<Bounds> ChunkBounds = new List<Bounds>();
    }

    private readonly List<TreeBatch> treeBatches = new List<TreeBatch>();
    private readonly List<Material> ownedMaterials = new List<Material>();
    private readonly Plane[] frustum = new Plane[6];
    private int forestTreeCount;

    private Volume tiltShiftVolume;
    private DepthOfField depthOfField;
    private CarFollowCamera followCamera;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Enabled = true;
        Version = 0;
    }

    private void Start()
    {
        CollectPalette();
        CollectSceneTrees();
        if (forests)
        {
            BuildForests();
        }

        CreateTiltShift();
        followCamera = FindAnyObjectByType<CarFollowCamera>();
        Apply();
        Debug.Log($"[GripArt] Estilo arcade: {styledMaterials.Count} objetos con la paleta, {forestTreeCount} árboles en bosques. F8 lo activa y desactiva.");
    }

    private void OnDestroy()
    {
        Shader.SetGlobalFloat(StyleOnId, 0f);
        RestoreMaterials();
        foreach (Material material in ownedMaterials)
        {
            if (material != null)
            {
                Destroy(material);
            }
        }

        if (tiltShiftVolume != null && tiltShiftVolume.sharedProfile != null)
        {
            Destroy(tiltShiftVolume.sharedProfile);
        }
    }

    private void Update()
    {
        if (Keyboard.current != null && Keyboard.current[toggleKey].wasPressedThisFrame)
        {
            Enabled = !Enabled;
            Apply();
            Debug.Log("[GripArt] Estilo arcade " + (Enabled ? "activado" : "desactivado") + " (F8).");
        }

        if (Keyboard.current != null && Keyboard.current[compareCaptureKey].wasPressedThisFrame && !capturing)
        {
            StartCoroutine(CaptureComparison());
        }

        UpdateTiltShift();
    }

    private bool capturing;

    // Captura sin estilo y con estilo desde la misma cámara (el juego se pausa un momento para que sea el mismo instante).
    private System.Collections.IEnumerator CaptureComparison()
    {
        capturing = true;
        string folder = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.dataPath), "Capturas");
        System.IO.Directory.CreateDirectory(folder);
        string stamp = System.DateTime.Now.ToString("HHmmss");
        bool wasEnabled = Enabled;
        float timeScale = Time.timeScale;
        Time.timeScale = 0f;
        for (int pass = 0; pass < 2; pass++)
        {
            Enabled = pass == 1;
            Apply();
            for (int frame = 0; frame < 3; frame++)
            {
                yield return new WaitForEndOfFrame();
            }

            string file = System.IO.Path.Combine(folder, $"estilo_{stamp}_{(pass == 0 ? "1_antes" : "2_despues")}.png");
            ScreenCapture.CaptureScreenshot(file);
            yield return new WaitForEndOfFrame();
            yield return new WaitForEndOfFrame();
        }

        Enabled = wasEnabled;
        Apply();
        Time.timeScale = timeScale;
        capturing = false;
        Debug.Log("[GripArt] Capturas de antes y después guardadas en " + folder);
    }

    private void LateUpdate()
    {
        if (Enabled && forests)
        {
            DrawForests();
        }
    }

    private void Apply()
    {
        Version++;
        Shader.SetGlobalFloat(StyleOnId, Enabled && grassTones ? 1f : 0f);
        Shader.SetGlobalColor(GrassAId, Palette.GrassMid);
        Shader.SetGlobalColor(GrassBId, Palette.GrassLight);
        Shader.SetGlobalColor(GrassCId, Palette.GrassDark);
        Shader.SetGlobalFloat(GrassScaleId, 1f / Mathf.Max(5f, grassPatchMeters));

        if (Enabled && palette)
        {
            foreach (KeyValuePair<Renderer, Material[]> pair in styledMaterials)
            {
                if (pair.Key != null)
                {
                    pair.Key.sharedMaterials = pair.Value;
                }
            }
        }
        else
        {
            RestoreMaterials();
        }

        foreach ((Transform tree, Vector3 scale) in sceneTrees)
        {
            if (tree != null)
            {
                tree.localScale = Enabled && forests ? scale * sceneTreeScale : scale;
            }
        }
    }

    private void RestoreMaterials()
    {
        foreach (KeyValuePair<Renderer, Material[]> pair in originalMaterials)
        {
            if (pair.Key != null)
            {
                pair.Key.sharedMaterials = pair.Value;
            }
        }
    }

    // ---------- Paleta ----------
    private void CollectPalette()
    {
        foreach (Renderer renderer in FindObjectsByType<Renderer>())
        {
            if (!(renderer is MeshRenderer) || renderer.GetComponentInParent<Rigidbody>() != null)
            {
                continue;
            }

            Material[] materials = renderer.sharedMaterials;
            Material[] styled = new Material[materials.Length];
            bool any = false;
            for (int i = 0; i < materials.Length; i++)
            {
                styled[i] = GetPaletteCopy(materials[i]);
                any |= styled[i] != materials[i];
            }

            if (any)
            {
                originalMaterials[renderer] = materials;
                styledMaterials[renderer] = styled;
            }
        }
    }

    private Material GetPaletteCopy(Material original)
    {
        if (original == null)
        {
            return null;
        }

        if (paletteCopies.TryGetValue(original, out Material cached))
        {
            return cached;
        }

        Material result = original;
        string shader = original.shader != null ? original.shader.name : string.Empty;
        bool editable = shader.StartsWith("Universal Render Pipeline/Lit") || shader.StartsWith("Universal Render Pipeline/Simple Lit")
            || shader.StartsWith("Universal Render Pipeline/Unlit");
        // Los materiales con textura (paletas de colores de los kits) se dejan: teñirlos cambiaría todo el objeto de color.
        bool textured = original.HasProperty("_BaseMap") && original.GetTexture("_BaseMap") != null;
        if (editable && !textured && !original.name.ToLowerInvariant().Contains("gripart") && original.HasProperty(BaseColorId))
        {
            Color source = original.GetColor(BaseColorId);
            Color target = MapToPalette(source);
            target.a = source.a;
            result = new Material(original) { name = original.name };
            result.SetColor(BaseColorId, target);
            if (result.HasProperty(ColorId))
            {
                result.SetColor(ColorId, target);
            }

            // Menos brillo de plástico: aspecto mate de maqueta.
            if (result.HasProperty("_Smoothness"))
            {
                result.SetFloat("_Smoothness", Mathf.Min(result.GetFloat("_Smoothness"), 0.25f));
            }

            ownedMaterials.Add(result);
        }

        paletteCopies[original] = result;
        return result;
    }

    // Lleva un color al más parecido de la paleta: los grises a los neutros cálidos y los colores por su tono.
    public static Color MapToPalette(Color color)
    {
        Color.RGBToHSV(color, out float h, out float s, out float v);
        if (s < 0.18f || v < 0.12f)
        {
            if (v > 0.8f) return Palette.White;
            if (v > 0.55f) return Palette.LightGrey;
            if (v > 0.3f) return Palette.Grey;
            return Palette.Dark;
        }

        if (h < 0.04f || h >= 0.92f) return Palette.Red;
        if (h < 0.11f) return v < 0.45f ? Palette.Trunk : Palette.Orange;
        if (h < 0.18f) return Palette.Yellow;
        if (h < 0.45f) return v < 0.45f ? Palette.TreeDark : Palette.Green;
        if (h < 0.72f) return Palette.Teal;
        return Palette.Purple;
    }

    // ---------- Árboles ----------
    private static bool IsTree(Transform t)
    {
        // "tree" como palabra (no "street", que también lo contiene).
        string name = t.name.ToLowerInvariant();
        return System.Text.RegularExpressions.Regex.IsMatch(name, @"(^|[^a-z])(tree|pine|arbol|árbol|pino)");
    }

    private void CollectSceneTrees()
    {
        HashSet<Transform> roots = new HashSet<Transform>();
        foreach (MeshFilter filter in FindObjectsByType<MeshFilter>())
        {
            Transform t = filter.transform;
            // El árbol es el objeto con nombre de árbol más cercano (no una carpeta "Árboles" con muchos dentro).
            Transform treeRoot = null;
            for (Transform p = t; p != null; p = p.parent)
            {
                if (IsTree(p))
                {
                    treeRoot = p;
                    break;
                }
            }

            while (treeRoot != null && treeRoot.parent != null && IsTree(treeRoot.parent) && treeRoot.parent.childCount == 1)
            {
                treeRoot = treeRoot.parent;
            }

            if (treeRoot != null && treeRoot.GetComponentsInChildren<MeshFilter>().Length > 6)
            {
                treeRoot = null;
            }

            if (treeRoot != null && filter.GetComponentInParent<Rigidbody>() == null)
            {
                roots.Add(treeRoot);
            }
        }

        foreach (Transform root in roots)
        {
            sceneTrees.Add((root, root.localScale));
        }
    }

    private void BuildForests()
    {
        if (sceneTrees.Count == 0)
        {
            Debug.Log("[GripArt] Estilo arcade: no hay árboles en la escena para copiar; no se hacen bosques.");
            return;
        }

        RacingLine line = RaceTracker.FindReliableLine();
        if (line == null || line.Count < 4)
        {
            return;
        }

        // Plantillas: cada árbol distinto de la escena (malla + materiales, relativos a su raíz).
        List<List<(Mesh mesh, Material[] materials, Matrix4x4 local)>> templates = new List<List<(Mesh, Material[], Matrix4x4)>>();
        List<float> templateHeights = new List<float>();
        List<string> templateNames = new List<string>();
        HashSet<string> seen = new HashSet<string>();
        foreach ((Transform tree, _) in sceneTrees)
        {
            List<(Mesh, Material[], Matrix4x4)> parts = new List<(Mesh, Material[], Matrix4x4)>();
            string key = string.Empty;
            foreach (MeshFilter filter in tree.GetComponentsInChildren<MeshFilter>())
            {
                MeshRenderer renderer = filter.GetComponent<MeshRenderer>();
                if (filter.sharedMesh == null || renderer == null)
                {
                    continue;
                }

                // Respecto a la raíz del árbol, sin su giro horizontal ni su escala (el bosque pone los suyos).
                // Se conserva el resto del giro (los FBX a veces vienen girados -90° en X).
                Quaternion yaw = Quaternion.Euler(0f, tree.eulerAngles.y, 0f);
                float rootScale = Mathf.Max(UniformScale(tree), 1e-4f);
                Matrix4x4 local = Matrix4x4.Scale(Vector3.one / rootScale) * Matrix4x4.Rotate(Quaternion.Inverse(yaw))
                    * Matrix4x4.Translate(-tree.position) * filter.transform.localToWorldMatrix;
                parts.Add((filter.sharedMesh, renderer.sharedMaterials, local));
                key += filter.sharedMesh.GetInstanceID() + ",";
            }

            if (parts.Count > 0 && seen.Add(key))
            {
                float bottom = float.MaxValue, top = float.MinValue;
                Bounds footprint = new Bounds();
                bool hasFootprint = false;
                foreach ((Mesh mesh, Material[] _, Matrix4x4 local) in parts)
                {
                    Bounds b = mesh.bounds;
                    for (int corner = 0; corner < 8; corner++)
                    {
                        Vector3 c = b.center + Vector3.Scale(b.extents, new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1));
                        Vector3 w = local.MultiplyPoint3x4(c);
                        bottom = Mathf.Min(bottom, w.y);
                        top = Mathf.Max(top, w.y);
                        if (!hasFootprint)
                        {
                            footprint = new Bounds(w, Vector3.zero);
                            hasFootprint = true;
                        }

                        footprint.Encapsulate(w);
                    }
                }

                // Solo árboles de verdad: más altos que anchos (fuera planos, setos, carteles...).
                float height = top - bottom;
                float width = Mathf.Max(footprint.size.x, footprint.size.z);
                if (height > 0.5f && height >= width * 0.9f)
                {
                    templates.Add(parts);
                    templateHeights.Add(height);
                    templateNames.Add(tree.name);
                }
            }
        }

        if (templates.Count == 0)
        {
            return;
        }


        // Zona: el césped que rodea el circuito.
        Bounds area = new Bounds(line.GetPoint(0), Vector3.zero);
        for (int i = 0; i < line.Count; i++)
        {
            area.Encapsulate(line.GetPoint(i));
        }

        area.Expand(new Vector3(220f, 0f, 220f));
        TrackGrid grid = new TrackGrid(line, 20f);

        System.Random random = new System.Random(seed);
        // Por cada plantilla y cada parte, dos variantes de color (más claro y más oscuro).
        Dictionary<(int template, int part, int sub, int variant), TreeBatch> batches = new Dictionary<(int, int, int, int), TreeBatch>();
        Dictionary<(int, int, int, int, Vector2Int), List<Matrix4x4>> chunked = new Dictionary<(int, int, int, int, Vector2Int), List<Matrix4x4>>();

        int clusters = Mathf.Clamp(Mathf.RoundToInt(area.size.x * area.size.z / 6000f), 20, 200);
        int placed = 0;
        for (int c = 0; c < clusters && placed < maximumTrees; c++)
        {
            Vector3 center = new Vector3(Lerp(area.min.x, area.max.x, random), 0f, Lerp(area.min.z, area.max.z, random));
            float centerClear = grid.Distance(center);
            if (centerClear < clearanceFromTrack + 10f)
            {
                continue;
            }

            float radius = Lerp(14f, 34f, random);
            int count = Mathf.RoundToInt(radius * radius * Lerp(0.06f, 0.1f, random));
            int template = random.Next(templates.Count);
            for (int k = 0; k < count && placed < maximumTrees; k++)
            {
                float angle = (float)random.NextDouble() * Mathf.PI * 2f;
                float distance = Mathf.Sqrt((float)random.NextDouble()) * radius;
                Vector3 p = center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * distance;
                if (grid.Distance(p) < clearanceFromTrack || !TryGrassGround(p, out Vector3 ground))
                {
                    continue;
                }

                // Mezcla de plantillas dentro del grupo, pero sobre todo la del grupo.
                int t = random.NextDouble() < 0.75 ? template : random.Next(templates.Count);
                // Altura en metros (más altos en el centro del grupo), sea cual sea el tamaño del modelo.
                float height = Lerp(treeHeightMeters.x, treeHeightMeters.y, random) * (distance < radius * 0.5f ? 1.1f : 0.9f);
                Matrix4x4 root = Matrix4x4.TRS(ground, Quaternion.Euler(0f, (float)random.NextDouble() * 360f, 0f), Vector3.one * (height / templateHeights[t]));
                if (placed == 0)
                {
                    Debug.Log($"[GripArt] Bosques: {templates.Count} modelos de árbol ({string.Join(", ", templateNames)}), primer árbol en {ground} a {grid.Distance(p):F0} m de la trazada.");
                }
                int variant = random.Next(2);
                Vector2Int chunk = new Vector2Int(Mathf.FloorToInt(ground.x / 100f), Mathf.FloorToInt(ground.z / 100f));
                List<(Mesh mesh, Material[] materials, Matrix4x4 local)> parts = templates[t];
                for (int part = 0; part < parts.Count; part++)
                {
                    for (int sub = 0; sub < parts[part].mesh.subMeshCount; sub++)
                    {
                        var key = (t, part, sub, variant, chunk);
                        if (!chunked.TryGetValue(key, out List<Matrix4x4> list))
                        {
                            list = new List<Matrix4x4>();
                            chunked[key] = list;
                        }

                        list.Add(root * parts[part].local);
                    }
                }

                placed++;
            }
        }

        foreach (KeyValuePair<(int t, int part, int sub, int variant, Vector2Int chunk), List<Matrix4x4>> pair in chunked)
        {
            var batchKey = (pair.Key.t, pair.Key.part, pair.Key.sub, pair.Key.variant);
            if (!batches.TryGetValue(batchKey, out TreeBatch batch))
            {
                (Mesh mesh, Material[] materials, Matrix4x4 _) = templates[pair.Key.t][pair.Key.part];
                Material source = materials[Mathf.Min(pair.Key.sub, materials.Length - 1)];
                if (source == null)
                {
                    continue;
                }

                Material material = new Material(source) { name = source.name + " (bosque)", enableInstancing = true };
                if (material.HasProperty(BaseColorId) && pair.Key.variant == 1)
                {
                    // Segunda variante: un poco más oscura, para que el bosque no sea de un solo verde.
                    Color color = source.GetColor(BaseColorId);
                    material.SetColor(BaseColorId, new Color(color.r * 0.8f, color.g * 0.86f, color.b * 0.8f, color.a));
                }

                ownedMaterials.Add(material);
                batch = new TreeBatch { Mesh = mesh, SubMesh = pair.Key.sub, Material = material };
                batches[batchKey] = batch;
                treeBatches.Add(batch);
            }

            Matrix4x4[] matrices = pair.Value.ToArray();
            Bounds bounds = new Bounds(matrices[0].GetColumn(3), Vector3.zero);
            foreach (Matrix4x4 m in matrices)
            {
                bounds.Encapsulate(m.GetColumn(3));
            }

            bounds.Expand(new Vector3(20f, 40f, 20f));
            for (int start = 0; start < matrices.Length; start += 1023)
            {
                int length = Mathf.Min(1023, matrices.Length - start);
                Matrix4x4[] slice = new Matrix4x4[length];
                System.Array.Copy(matrices, start, slice, 0, length);
                batch.Chunks.Add(slice);
                batch.ChunkBounds.Add(bounds);
            }
        }

        forestTreeCount = placed;
    }

    private static float UniformScale(Transform t)
    {
        Vector3 s = t.lossyScale;
        return (Mathf.Abs(s.x) + Mathf.Abs(s.y) + Mathf.Abs(s.z)) / 3f;
    }

    private static float Lerp(float a, float b, System.Random random) => a + (b - a) * (float)random.NextDouble();

    // Suelo de césped en la vertical de p, sin nada encima (ni gradas, ni muros, ni pista).
    private static bool TryGrassGround(Vector3 p, out Vector3 ground)
    {
        ground = p;
        if (!Physics.Raycast(new Vector3(p.x, 400f, p.z), Vector3.down, out RaycastHit hit, 900f, ~0, QueryTriggerInteraction.Ignore))
        {
            return false;
        }

        if (hit.normal.y < 0.85f || hit.collider.GetComponentInParent<Rigidbody>() != null)
        {
            return false;
        }

        Renderer renderer = hit.collider.GetComponent<Renderer>();
        if (renderer == null)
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

    private void DrawForests()
    {
        Camera camera = Camera.main;
        if (camera == null || treeBatches.Count == 0)
        {
            return;
        }

        GeometryUtility.CalculateFrustumPlanes(camera, frustum);
        Vector3 cameraPosition = camera.transform.position;
        float maxDistanceSq = forestDrawDistance * forestDrawDistance;
        foreach (TreeBatch batch in treeBatches)
        {
            RenderParams parameters = new RenderParams(batch.Material)
            {
                shadowCastingMode = ShadowCastingMode.On,
                receiveShadows = true,
                layer = 0
            };
            for (int i = 0; i < batch.Chunks.Count; i++)
            {
                Bounds bounds = batch.ChunkBounds[i];
                if (bounds.SqrDistance(cameraPosition) > maxDistanceSq || !GeometryUtility.TestPlanesAABB(frustum, bounds))
                {
                    continue;
                }

                parameters.worldBounds = bounds;
                Graphics.RenderMeshInstanced(parameters, batch.Mesh, batch.SubMesh, batch.Chunks[i]);
            }
        }
    }

    // Distancia rápida a la trazada (rejilla de puntos).
    private sealed class TrackGrid
    {
        private readonly Dictionary<Vector2Int, List<Vector3>> cells = new Dictionary<Vector2Int, List<Vector3>>();
        private readonly float cellSize;

        public TrackGrid(RacingLine line, float cellSize)
        {
            this.cellSize = cellSize;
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

        private Vector2Int Key(Vector3 p) => new Vector2Int(Mathf.FloorToInt(p.x / cellSize), Mathf.FloorToInt(p.z / cellSize));

        public float Distance(Vector3 p)
        {
            Vector2Int center = Key(p);
            float best = float.MaxValue;
            for (int x = -3; x <= 3; x++)
            {
                for (int z = -3; z <= 3; z++)
                {
                    if (!cells.TryGetValue(new Vector2Int(center.x + x, center.y + z), out List<Vector3> list))
                    {
                        continue;
                    }

                    foreach (Vector3 q in list)
                    {
                        float dx = q.x - p.x;
                        float dz = q.z - p.z;
                        best = Mathf.Min(best, dx * dx + dz * dz);
                    }
                }
            }

            return best == float.MaxValue ? cellSize * 3f : Mathf.Sqrt(best);
        }
    }

    // ---------- Vista aérea con efecto maqueta ----------
    private void CreateTiltShift()
    {
        if (!aerialTiltShift)
        {
            return;
        }

        GameObject volumeObject = new GameObject("GripArt Tilt-shift");
        volumeObject.transform.SetParent(transform, false);
        tiltShiftVolume = volumeObject.AddComponent<Volume>();
        tiltShiftVolume.isGlobal = true;
        tiltShiftVolume.priority = 50f;
        tiltShiftVolume.weight = 0f;
        VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();
        depthOfField = profile.Add<DepthOfField>();
        depthOfField.mode.Override(DepthOfFieldMode.Bokeh);
        depthOfField.focalLength.Override(160f);
        depthOfField.aperture.Override(2.8f);
        depthOfField.focusDistance.Override(30f);
        tiltShiftVolume.sharedProfile = profile;
    }

    private void UpdateTiltShift()
    {
        if (tiltShiftVolume == null)
        {
            return;
        }

        if (followCamera == null)
        {
            followCamera = FindAnyObjectByType<CarFollowCamera>();
        }

        bool aerial = Enabled && followCamera != null && followCamera.IsAerialView;
        tiltShiftVolume.weight = Mathf.MoveTowards(tiltShiftVolume.weight, aerial ? 1f : 0f, Time.unscaledDeltaTime * 4f);
        if (aerial && followCamera.FocusDistance > 0f)
        {
            depthOfField.focusDistance.value = followCamera.FocusDistance;
        }
    }
}
