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
// Árboles con viento (shader GripArt/ArbolViento): se doblan con las mismas ráfagas que la hierba y las hojas tiemblan.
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
    [Tooltip("Viento en los árboles (shader GripArt/ArbolViento): se doblan con las mismas ráfagas que la hierba.")]
    [SerializeField] private bool treeWind = true;
    [SerializeField, Range(0f, 3f)] private float treeWindStrength = 1.2f;
    [SerializeField] private Key toggleKey = Key.F8;
    [Tooltip("Hace dos capturas seguidas, sin y con el estilo, en la carpeta Capturas del proyecto.")]
    [SerializeField] private Key compareCaptureKey = Key.F9;

    [Header("Hierba")]
    [Tooltip("Metros de las manchas grandes de color de la hierba.")]
    [SerializeField, Min(5f)] private float grassPatchMeters = 55f;

    [Header("Bosques")]
    [SerializeField, Range(0, 12000)] private int maximumTrees = 5000;
    [Tooltip("Distancia mínima de un árbol a la trazada (metros).")]
    [SerializeField, Min(5f)] private float clearanceFromTrack = 13f;
    [Tooltip("Altura de los árboles del bosque, en metros (mínima y máxima).")]
    [SerializeField] private Vector2 treeHeightMeters = new Vector2(7f, 14f);
    [Tooltip("Los árboles que ya había en la escena se agrandan esto, para que tengan escala junto a las gradas.")]
    [SerializeField, Min(0.5f)] private float sceneTreeScale = 1.4f;
    [SerializeField, Min(50f)] private float forestDrawDistance = 600f;
    [Tooltip("Separación de la rejilla en la que se prueban árboles (metros). Menos = bosque más tupido.")]
    [SerializeField, Range(2.5f, 10f)] private float forestSpacing = 4.2f;
    [Tooltip("A partir de esta distancia de la pista (sumada a la distancia mínima) el bosque es una masa continua.")]
    [SerializeField, Min(20f)] private float forestBackdropDistance = 110f;
    [Tooltip("Metros libres de árboles alrededor de gradas, boxes, carpas y edificios.")]
    [SerializeField, Min(0f)] private float clearanceFromBuildings = 14f;
    [SerializeField] private int seed = 7;

    private static readonly int StyleOnId = Shader.PropertyToID("_GripStyleOn");
    private static readonly int GrassAId = Shader.PropertyToID("_GripGrassA");
    private static readonly int GrassBId = Shader.PropertyToID("_GripGrassB");
    private static readonly int GrassCId = Shader.PropertyToID("_GripGrassC");
    private static readonly int GrassScaleId = Shader.PropertyToID("_GripGrassPatchScale");
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static readonly int TreeWindId = Shader.PropertyToID("_GripTreeWind");
    private static readonly int WindNoiseId = Shader.PropertyToID("_GripWindNoise");
    public const string TreeWindShaderName = "Universal Render Pipeline/GripArt/ArbolViento";
    private Shader windShader;
    private readonly Dictionary<Material, Material> windCopies = new Dictionary<Material, Material>();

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
    // Árboles sueltos de la escena que quedan en medio de un claro: con el estilo se esconden (el bosque los sustituye).
    private readonly List<Renderer> loneSceneTreeRenderers = new List<Renderer>();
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
        windShader = treeWind ? Shader.Find(TreeWindShaderName) : null;
        if (treeWind && windShader == null)
        {
            Debug.LogWarning("[GripArt] No se encuentra el shader " + TreeWindShaderName + ": árboles sin viento.");
        }

        Shader.SetGlobalTexture(WindNoiseId, Resources.Load<Texture2D>(GripArtSurfaces.TextureFolder + "ruido"));
        AddWindToSceneTrees();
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
        Shader.SetGlobalFloat(TreeWindId, 0f);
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
        Shader.SetGlobalFloat(TreeWindId, Enabled && treeWind ? treeWindStrength : 0f);

        if (Enabled && (palette || treeWind))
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

        foreach (Renderer renderer in loneSceneTreeRenderers)
        {
            if (renderer != null)
            {
                renderer.enabled = !(Enabled && forests);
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

    // ---------- Viento en los árboles ----------

    // Los árboles de la escena usan copias de sus materiales con el shader de viento (con la paleta si la tenían).
    private void AddWindToSceneTrees()
    {
        if (windShader == null)
        {
            return;
        }

        int count = 0;
        foreach ((Transform tree, _) in sceneTrees)
        {
            if (tree == null)
            {
                continue;
            }

            foreach (MeshRenderer renderer in tree.GetComponentsInChildren<MeshRenderer>())
            {
                Material[] current = styledMaterials.TryGetValue(renderer, out Material[] styled) ? styled : renderer.sharedMaterials;
                Material[] wind = new Material[current.Length];
                bool any = false;
                for (int i = 0; i < current.Length; i++)
                {
                    wind[i] = GetWindCopy(current[i]);
                    any |= wind[i] != current[i];
                }

                if (!any)
                {
                    continue;
                }

                if (!originalMaterials.ContainsKey(renderer))
                {
                    originalMaterials[renderer] = renderer.sharedMaterials;
                }

                styledMaterials[renderer] = wind;
                count++;
            }
        }

        if (count > 0)
        {
            Debug.Log($"[GripArt] Viento en {count} piezas de árbol de la escena (y en los bosques).");
        }
    }

    // Copia de un material con el shader de viento: mismo color y textura. Las partes verdes son copa (hojas que tiemblan).
    private Material GetWindCopy(Material source)
    {
        if (source == null || windShader == null)
        {
            return source;
        }

        if (windCopies.TryGetValue(source, out Material cached))
        {
            return cached;
        }

        string shader = source.shader != null ? source.shader.name : string.Empty;
        bool lit = shader.StartsWith("Universal Render Pipeline/Lit") || shader.StartsWith("Universal Render Pipeline/Simple Lit")
            || shader.StartsWith("Universal Render Pipeline/Unlit");
        if (!lit)
        {
            windCopies[source] = source;
            return source;
        }

        Color color = source.HasProperty(BaseColorId) ? source.GetColor(BaseColorId) : source.HasProperty(ColorId) ? source.GetColor(ColorId) : Color.white;
        Material result = new Material(windShader) { name = source.name + " (viento)", enableInstancing = true };
        result.SetColor(BaseColorId, color);
        if (source.HasProperty("_BaseMap") && source.GetTexture("_BaseMap") != null)
        {
            result.SetTexture("_BaseMap", source.GetTexture("_BaseMap"));
            result.SetTextureScale("_BaseMap", source.GetTextureScale("_BaseMap"));
            result.SetTextureOffset("_BaseMap", source.GetTextureOffset("_BaseMap"));
        }

        result.SetFloat("_Smoothness", source.HasProperty("_Smoothness") ? Mathf.Min(source.GetFloat("_Smoothness"), 0.25f) : 0.15f);
        Color.RGBToHSV(color, out float h, out float sat, out _);
        string name = source.name.ToLowerInvariant();
        bool leaves = (h > 0.15f && h < 0.5f && sat > 0.2f) || name.Contains("hoja") || name.Contains("leaf") || name.Contains("leaves")
            || name.Contains("copa") || name.Contains("foliage");
        result.SetFloat("_LeafFlutter", leaves ? 1f : 0f);
        ownedMaterials.Add(result);
        windCopies[source] = result;
        return result;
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

        area.Expand(new Vector3(300f, 0f, 300f));
        TrackGrid grid = new TrackGrid(line, 20f);

        System.Random random = new System.Random(seed);
        // Por cada plantilla y cada parte, tres variantes de color: normal, oscura (dentro del bosque) y clara (borde).
        Dictionary<(int template, int part, int sub, int variant), TreeBatch> batches = new Dictionary<(int, int, int, int), TreeBatch>();
        Dictionary<(int, int, int, int, Vector2Int), List<Matrix4x4>> chunked = new Dictionary<(int, int, int, int, Vector2Int), List<Matrix4x4>>();

        // Plantillas pequeñas (para arbolitos y arbustos del borde): por nombre, o la mitad más baja.
        List<int> smallTemplates = new List<int>();
        for (int i = 0; i < templates.Count; i++)
        {
            if (templateNames[i].ToLowerInvariant().Contains("small"))
            {
                smallTemplates.Add(i);
            }
        }

        if (smallTemplates.Count == 0)
        {
            smallTemplates.AddRange(System.Linq.Enumerable.Range(0, templates.Count));
        }

        // Mapa del bosque con ruido a dos escalas: dónde hay bosquecillos y dónde claros. Cerca de la pista solo los
        // centros de los grupos tienen árboles (grupos sueltos que no tapan la vista); lejos, casi todo es bosque y
        // cierra el horizonte. Dentro de cada grupo, en el borde arbolitos y arbustos, en el centro árboles altos.
        float ox = seed * 13.17f + 100f, oz = seed * 7.31f + 100f;
        float backdrop = clearanceFromTrack + forestBackdropDistance;
        int placed = 0, edgeTrees = 0;
        void Place(Vector3 ground, int t, float height, int variant, float yaw, float lean, Vector2 squash)
        {
            Quaternion rotation = Quaternion.Euler(lean * 0.6f, yaw, lean);
            Vector3 scale = new Vector3(squash.x, 1f, squash.y) * (height / templateHeights[t]);
            Matrix4x4 root = Matrix4x4.TRS(ground, rotation, scale);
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

        // Borde del terreno: ahí el bosque es una masa alta y continua, para que no se vea el final del césped.
        Bounds terrain = default;
        bool hasTerrain = false;
        foreach (MeshRenderer renderer in FindObjectsByType<MeshRenderer>())
        {
            if (!GripArtSurfaces.IsGround(renderer) || renderer.GetComponentInParent<Rigidbody>() != null)
            {
                continue;
            }

            foreach (Material material in renderer.sharedMaterials)
            {
                if (GripArtSurfaces.IsGrassMaterial(material))
                {
                    if (hasTerrain) terrain.Encapsulate(renderer.bounds); else terrain = renderer.bounds;
                    hasTerrain = true;
                    break;
                }
            }
        }

        float EdgeBand(Vector3 p)
        {
            if (!hasTerrain)
            {
                return 0f;
            }

            float edge = Mathf.Min(Mathf.Min(p.x - terrain.min.x, terrain.max.x - p.x), Mathf.Min(p.z - terrain.min.z, terrain.max.z - p.z));
            return 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(10f, 75f, edge));
        }

        float ForestNoise(Vector3 p) => Mathf.PerlinNoise(p.x / 85f + ox, p.z / 85f + oz) * 0.7f + Mathf.PerlinNoise(p.x / 28f - ox, p.z / 28f + oz) * 0.3f;
        float Threshold(Vector3 p, float d)
        {
            float band = Mathf.InverseLerp(clearanceFromTrack, backdrop, d);
            band = Mathf.Max(band * band * (3f - 2f * band), EdgeBand(p));
            return Mathf.Lerp(0.64f, 0.3f, band);
        }

        // Árboles sueltos de la escena en medio de un claro: se esconden casi todos (queda alguno, como árbol aislado).
        foreach ((Transform tree, _) in sceneTrees)
        {
            if (tree == null)
            {
                continue;
            }

            Vector3 tp = tree.position;
            float td = grid.Distance(tp);
            if (td > clearanceFromTrack && ForestNoise(tp) < Threshold(tp, td) - 0.04f && random.NextDouble() < 0.75)
            {
                loneSceneTreeRenderers.AddRange(tree.GetComponentsInChildren<Renderer>());
            }
        }

        // Gradas, boxes y edificios: alrededor no se ponen árboles (se tienen que ver, y no deben atravesarlos).
        List<Bounds> buildings = new List<Bounds>();
        foreach (MeshRenderer renderer in FindObjectsByType<MeshRenderer>())
        {
            if (GripArtSurfaces.IsGround(renderer) || renderer.GetComponentInParent<Rigidbody>() != null)
            {
                continue;
            }

            for (Transform t = renderer.transform; t != null; t = t.parent)
            {
                string name = t.name.ToLowerInvariant();
                if (name.Contains("grand") || name.Contains("grada") || name.Contains("tribuna") || name.Contains("pits") || name.Contains("garage")
                    || name.Contains("box") || name.Contains("tent") || name.Contains("carpa") || name.Contains("office") || name.Contains("edificio")
                    || name.Contains("building") || name.Contains("billboard") || name.Contains("banner"))
                {
                    Bounds b = renderer.bounds;
                    b.Expand(new Vector3(clearanceFromBuildings * 2f, 0f, clearanceFromBuildings * 2f));
                    buildings.Add(b);
                    break;
                }
            }
        }

        bool NearBuilding(Vector3 p)
        {
            foreach (Bounds b in buildings)
            {
                if (p.x > b.min.x && p.x < b.max.x && p.z > b.min.z && p.z < b.max.z)
                {
                    return true;
                }
            }

            return false;
        }

        float step = Mathf.Max(2.5f, forestSpacing);
        for (float x = area.min.x; x < area.max.x && placed < maximumTrees; x += step)
        {
            for (float z = area.min.z; z < area.max.z && placed < maximumTrees; z += step)
            {
                Vector3 p = new Vector3(x + Lerp(-0.45f, 0.45f, random) * step, 0f, z + Lerp(-0.45f, 0.45f, random) * step);
                float d = grid.Distance(p);
                if (d < clearanceFromTrack * 0.65f)
                {
                    continue;
                }

                float n = ForestNoise(p);
                float edgeBand = EdgeBand(p);
                float band = Mathf.Max(Mathf.InverseLerp(clearanceFromTrack, backdrop, d), edgeBand); // 0 junto a la pista, 1 al fondo
                float threshold = Threshold(p, d);
                if (n < threshold)
                {
                    continue; // claro
                }

                float depth = Mathf.Clamp01((n - threshold) / 0.16f);                   // 0 en el borde, 1 dentro
                bool nearTrack = d < clearanceFromTrack;
                float chance = nearTrack ? 0.12f : Mathf.Lerp(0.35f, 0.95f, depth) * Mathf.Lerp(0.65f, 1f, band);
                if (random.NextDouble() > chance || NearBuilding(p) || !TryGrassGround(p, out Vector3 ground))
                {
                    continue;
                }

                // Especies por zonas (manchas grandes), con algún árbol de otra especie mezclado.
                float species = Mathf.PerlinNoise(p.x / 150f - oz, p.z / 150f + ox);
                int t = random.NextDouble() < 0.72
                    ? Mathf.Clamp((int)(species * 1.5f * templates.Count - templates.Count * 0.25f), 0, templates.Count - 1)
                    : random.Next(templates.Count);
                float height;
                int variant;
                bool shrub = nearTrack || (depth < 0.3f && random.NextDouble() < 0.5);
                if (shrub)
                {
                    // Arbusto o arbolito: hace de transición entre el césped y el bosque.
                    t = smallTemplates[random.Next(smallTemplates.Count)];
                    height = Lerp(1.8f, 4.2f, random);
                    variant = random.NextDouble() < 0.6 ? 2 : 0;
                    edgeTrees++;
                }
                else
                {
                    height = Lerp(treeHeightMeters.x, treeHeightMeters.y, random) * Mathf.Lerp(0.6f, 1.15f, depth) * Mathf.Lerp(1f, 1.12f, band)
                        * Mathf.Lerp(1f, 1.35f, edgeBand);
                    variant = depth > 0.65f ? 1 : depth < 0.35f ? 2 : random.Next(2);
                }

                if (placed == 0)
                {
                    Debug.Log($"[GripArt] Bosques: {templates.Count} modelos de árbol ({string.Join(", ", templateNames)}), primer árbol en {ground} a {d:F0} m de la trazada.");
                }

                Vector2 squash = new Vector2(Lerp(0.88f, 1.12f, random), Lerp(0.88f, 1.12f, random));
                Place(ground, t, height, variant, (float)random.NextDouble() * 360f, Lerp(-3.5f, 3.5f, random), squash);
            }
        }

        Debug.Log($"[GripArt] Bosques: {buildings.Count} piezas de gradas/boxes/edificios con zona libre alrededor.");
        Debug.Log($"[GripArt] Bosques: {placed} árboles ({edgeTrees} arbolitos y arbustos de borde); {loneSceneTreeRenderers.Count} piezas de árboles sueltos escondidas.");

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

                Material material = new Material(GetWindCopy(source)) { name = source.name + " (bosque)", enableInstancing = true };
                if (material.HasProperty(BaseColorId) && pair.Key.variant != 0)
                {
                    // Variante 1: más oscura (dentro del bosque). Variante 2: más clara y cálida (borde, arbustos).
                    Color color = source.GetColor(BaseColorId);
                    material.SetColor(BaseColorId, pair.Key.variant == 1
                        ? new Color(color.r * 0.8f, color.g * 0.86f, color.b * 0.8f, color.a)
                        : new Color(Mathf.Min(1f, color.r * 1.1f), Mathf.Min(1f, color.g * 1.07f), color.b * 0.9f, color.a));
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
