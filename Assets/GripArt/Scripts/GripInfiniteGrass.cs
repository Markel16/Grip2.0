using System.Collections;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

// Hierba infinita (como "Infinite Grass" de Youssef Afella, MIT) y grava profunda (como GroundLite) para Grip.
//  - Hierba: al cargar el circuito se hace un mapa del suelo visto desde arriba (rayos hacia abajo: altura y si es
//    césped). Después, en cada fotograma, el compute shader GripGrassCompute recorre en la GPU la rejilla de alrededor
//    de la cámara (solo lo que se ve) y pone una brizna en cada celda con césped; lejos pone menos. Se dibujan todas con
//    una sola llamada (instancing indirecto) con el shader GripArt/HierbaGPU. Sustituye a GripGrassField.
//  - Grava profunda: activa en el shader de suelo los surcos hondos con reborde (_GripDeepGravel).
// F7 cambia entre lo nuevo y lo de antes. F10 guarda una captura de cada (carpeta Capturas, "hierba_..._1_antes/2_despues").
// La cantidad de hierba depende de la calidad gráfica (GripQuality). GripArtSurfaces lo añade solo.
[DisallowMultipleComponent]
public sealed class GripInfiniteGrass : MonoBehaviour
{
    [Header("Hierba (por calidad: Bajo, Medio, Alto)")]
    [Tooltip("Separación entre briznas (metros). Menos = más densa.")]
    [SerializeField] private float[] spacing = { 0.2f, 0.15f, 0.11f };
    [Tooltip("Hasta dónde se dibuja la hierba (metros).")]
    [SerializeField] private float[] drawDistance = { 55f, 85f, 120f };
    [Tooltip("Hasta aquí la hierba está con toda su densidad; más lejos va quedando menos.")]
    [SerializeField] private float[] fullDensityDistance = { 14f, 22f, 32f };
    [Tooltip("Máximo de briznas en pantalla.")]
    [SerializeField] private int[] maxBlades = { 250000, 600000, 1200000 };

    [Header("Aspecto")]
    [SerializeField, Range(0.15f, 1.2f)] private float bladeHeight = 0.42f;
    [SerializeField, Range(0.01f, 0.15f)] private float bladeWidth = 0.05f;
    [SerializeField, Range(0f, 1f)] private float windStrength = 0.35f;
    [SerializeField] private Color baseColor = new Color(0.1f, 0.32f, 0.06f);
    [SerializeField] private Color tipColor = new Color(0.42f, 0.78f, 0.2f);
    [SerializeField] private Color flattenedColor = new Color(0.78f, 0.86f, 0.36f);

    [Header("Mapa del suelo")]
    [Tooltip("Metros por texel del mapa de césped (menos = borde con el asfalto más preciso).")]
    [SerializeField, Range(0.15f, 1f)] private float mapMetersPerTexel = 0.3f;
    [SerializeField, Range(512, 4096)] private int mapMaxResolution = 3072;

    [Header("Teclas")]
    [SerializeField] private Key toggleKey = Key.F7;
    [SerializeField] private Key compareCaptureKey = Key.F10;
    [Tooltip("Para probar: deja el coche del jugador (\"Coche\") en la grava más cercana.")]
    [SerializeField] private Key gravelTestKey = Key.F6;

    // true: hierba nueva y grava profunda. false: GripGrassField y la grava de antes.
    public static bool Upgraded = true;
    // true mientras esta hierba se está dibujando (GripGrassField no dibuja entonces).
    public static bool Active { get; private set; }

    private static readonly int DeepGravelId = Shader.PropertyToID("_GripDeepGravel");
    private static readonly int BladesId = Shader.PropertyToID("_Blades");
    private static readonly int GroundMapId = Shader.PropertyToID("_GroundMap");
    private static readonly int MapRectId = Shader.PropertyToID("_MapRect");
    private static readonly int MapSizeId = Shader.PropertyToID("_MapSize");
    private static readonly int GridId = Shader.PropertyToID("_Grid");
    private static readonly int CameraPosId = Shader.PropertyToID("_CameraPos");
    private static readonly int FrustumId = Shader.PropertyToID("_FrustumPlanes");
    private static readonly int SpacingId = Shader.PropertyToID("_Spacing");
    private static readonly int DrawDistanceId = Shader.PropertyToID("_DrawDistance");
    private static readonly int FullDensityId = Shader.PropertyToID("_FullDensityDistance");
    private static readonly int CullRadiusId = Shader.PropertyToID("_CullRadius");

    private ComputeShader compute;
    private int kernel;
    private Material material;
    private Mesh bladeMesh;
    private ComputeBuffer blades;
    private ComputeBuffer args;
    private readonly uint[] argsData = new uint[5];
    private Texture2D groundMap;
    private Vector4 mapRect;
    private Vector2Int mapSize;
    private bool ready;
    private bool capturing;
    private int level = -1;
    private int appliedStyleVersion = -1;
    private readonly Plane[] planes = new Plane[6];
    private readonly Vector4[] planeVectors = new Vector4[6];
    private readonly Vector3[] corners = new Vector3[4];

    // Suelos con césped (igual que GripGrassField): null = toda la pieza es césped; si no, qué submallas lo son.
    private readonly Dictionary<Collider, bool[]> grassColliders = new Dictionary<Collider, bool[]>();
    private readonly Dictionary<Collider, int[]> submeshStarts = new Dictionary<Collider, int[]>();
    private readonly HashSet<Collider> gravelColliders = new HashSet<Collider>();
    // Máscara de grava (1 = debajo hay grava): el césped que queda tapado por la grava no se dibuja, para que no asome
    // por el fondo de los surcos profundos. La lee GripArt/Suelo.
    private Texture2D gravelMask;
    private bool drawGrass;
    private static readonly int GravelMaskId = Shader.PropertyToID("_GripGravelMask");
    private static readonly int GravelMaskRectId = Shader.PropertyToID("_GripGravelMaskRect");
    private static readonly int GravelMaskOnId = Shader.PropertyToID("_GripGravelMaskOn");

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Upgraded = true;
        Active = false;
    }

    private void Start()
    {
        Shader.SetGlobalFloat(DeepGravelId, Upgraded ? 1f : 0f);
        compute = Resources.Load<ComputeShader>("GripGrassCompute");
        Shader shader = Shader.Find("Universal Render Pipeline/GripArt/HierbaGPU");
        drawGrass = SystemInfo.supportsComputeShaders && compute != null && shader != null;
        if (!drawGrass)
        {
            Debug.LogWarning("[GripArt] Hierba infinita no disponible (sin compute shaders o falta GripGrassCompute / GripArt/HierbaGPU). Se usa la hierba de antes.");
            StartCoroutine(BakeGroundMap());
            return;
        }

        kernel = compute.FindKernel("Generate");
        material = new Material(shader) { name = "Hierba infinita (GripArt)" };
        material.SetTexture("_NoiseTex", Resources.Load<Texture2D>(GripArtSurfaces.TextureFolder + "ruido"));
        material.SetColor("_ColorFlat", flattenedColor);
        material.SetFloat("_BladeHeight", bladeHeight);
        material.SetFloat("_BladeWidth", bladeWidth);
        material.SetFloat("_WindStrength", windStrength);
        bladeMesh = BuildBlade();
        args = new ComputeBuffer(5, sizeof(uint), ComputeBufferType.IndirectArguments);
        argsData[0] = bladeMesh.GetIndexCount(0);
        args.SetData(argsData);
        StartCoroutine(BakeGroundMap());
    }

    private void OnDestroy()
    {
        Active = false;
        blades?.Release();
        args?.Release();
        if (material != null)
        {
            Destroy(material);
        }

        if (bladeMesh != null)
        {
            Destroy(bladeMesh);
        }

        if (groundMap != null)
        {
            Destroy(groundMap);
        }

        if (gravelMask != null)
        {
            Shader.SetGlobalFloat(GravelMaskOnId, 0f);
            Destroy(gravelMask);
        }
    }

    // ---------- Mapa del suelo ----------

    private IEnumerator BakeGroundMap()
    {
        Bounds area = default;
        bool found = false;
        foreach (MeshRenderer renderer in FindObjectsByType<MeshRenderer>())
        {
            if (renderer.GetComponentInParent<Rigidbody>() != null || !GripArtSurfaces.IsGround(renderer))
            {
                continue;
            }

            Material[] materials = renderer.sharedMaterials;
            bool[] grassSubmeshes = new bool[materials.Length];
            int grassCount = 0;
            bool gravel = false;
            for (int i = 0; i < materials.Length; i++)
            {
                grassSubmeshes[i] = GripArtSurfaces.IsGrassMaterial(materials[i]);
                grassCount += grassSubmeshes[i] ? 1 : 0;
                gravel |= IsGravelMaterial(materials[i]);
            }

            Collider collider = renderer.GetComponent<Collider>();
            if (gravel && collider != null)
            {
                gravelColliders.Add(collider);
            }

            if (grassCount == 0 || collider == null)
            {
                continue;
            }

            if (grassCount == materials.Length)
            {
                grassColliders[collider] = null;
            }
            else
            {
                MeshCollider meshCollider = collider as MeshCollider;
                MeshFilter filter = renderer.GetComponent<MeshFilter>();
                Mesh mesh = meshCollider != null && meshCollider.sharedMesh != null ? meshCollider.sharedMesh : filter != null ? filter.sharedMesh : null;
                if (mesh == null)
                {
                    continue;
                }

                int[] starts = new int[mesh.subMeshCount + 1];
                for (int i = 0; i < mesh.subMeshCount; i++)
                {
                    starts[i + 1] = starts[i] + (int)(mesh.GetSubMesh(i).indexCount / 3);
                }

                grassColliders[collider] = grassSubmeshes;
                submeshStarts[collider] = starts;
            }

            if (!found)
            {
                area = renderer.bounds;
                found = true;
            }
            else
            {
                area.Encapsulate(renderer.bounds);
            }
        }

        if (!found)
        {
            yield break;
        }

        float size = Mathf.Max(area.size.x, area.size.z);
        float texel = Mathf.Max(mapMetersPerTexel, size / mapMaxResolution);
        mapSize = new Vector2Int(Mathf.CeilToInt(area.size.x / texel) + 2, Mathf.CeilToInt(area.size.z / texel) + 2);
        Vector2 origin = new Vector2(area.min.x - texel, area.min.z - texel);
        mapRect = new Vector4(origin.x, origin.y, 1f / (mapSize.x * texel), 1f / (mapSize.y * texel));

        int total = mapSize.x * mapSize.y;
        float[] data = new float[total * 2];
        byte[] gravelData = new byte[total];
        float top = area.max.y + 30f;
        float length = area.size.y + 60f;
        const int batch = 131072;
        QueryParameters query = new QueryParameters(Physics.DefaultRaycastLayers, false, QueryTriggerInteraction.Ignore, false);
        float startTime = Time.realtimeSinceStartup;
        int grassTexels = 0;

        NativeArray<RaycastCommand> commands = new NativeArray<RaycastCommand>(batch, Allocator.Persistent);
        NativeArray<RaycastHit> hits = new NativeArray<RaycastHit>(batch, Allocator.Persistent);
        try
        {
            for (int start = 0; start < total; start += batch)
            {
                int count = Mathf.Min(batch, total - start);
                for (int i = 0; i < count; i++)
                {
                    int index = start + i;
                    float x = origin.x + (index % mapSize.x + 0.5f) * texel;
                    float z = origin.y + (index / mapSize.x + 0.5f) * texel;
                    commands[i] = new RaycastCommand(new Vector3(x, top, z), Vector3.down, query, length);
                }

                RaycastCommand.ScheduleBatch(commands.GetSubArray(0, count), hits.GetSubArray(0, count), 256, 1).Complete();
                for (int i = 0; i < count; i++)
                {
                    RaycastHit hit = hits[i];
                    Collider collider = hit.collider;
                    int index = (start + i) * 2;
                    if (collider == null)
                    {
                        continue;
                    }

                    data[index] = hit.point.y;
                    if (gravelColliders.Contains(collider))
                    {
                        gravelData[start + i] = 255;
                    }

                    if (hit.normal.y >= 0.6f && IsGrass(collider, hit.triangleIndex))
                    {
                        data[index + 1] = 1f;
                        grassTexels++;
                    }
                }

                yield return null; // un trozo por fotograma: la carga no se congela
            }
        }
        finally
        {
            commands.Dispose();
            hits.Dispose();
        }

        // Borde del césped: a cuántos texels está el borde (asfalto, grava...), hasta 3. G = 0 fuera del césped,
        // 1/3 en la primera fila, 2/3 en la segunda y 1 dentro. Las briznas del borde salen más bajas y rectas, para
        // que no se doblen por encima del asfalto.
        EdgeDistance(data, mapSize.x, mapSize.y);

        groundMap = new Texture2D(mapSize.x, mapSize.y, TextureFormat.RGFloat, false, true)
        {
            name = "Mapa de césped (GripArt)",
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
        };
        groundMap.SetPixelData(data, 0);
        groundMap.Apply(false, true);

        gravelMask = new Texture2D(mapSize.x, mapSize.y, TextureFormat.R8, false, true)
        {
            name = "Máscara de grava (GripArt)",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
        };
        gravelMask.SetPixelData(gravelData, 0);
        gravelMask.Apply(false, true);
        Shader.SetGlobalTexture(GravelMaskId, gravelMask);
        Shader.SetGlobalVector(GravelMaskRectId, mapRect);
        Shader.SetGlobalFloat(GravelMaskOnId, 1f);
        ready = drawGrass;
        Debug.Log($"[GripArt] Hierba infinita: mapa de {mapSize.x}x{mapSize.y} ({texel * 100f:0} cm por texel, {grassTexels * texel * texel:0} m² de césped) y {gravelColliders.Count} piezas de grava, en {(Time.realtimeSinceStartup - startTime) * 1000f:0} ms. F7 cambia entre la hierba y grava nuevas y las de antes; F10 captura antes/después.");
    }

    private static bool IsGravelMaterial(Material material)
    {
        if (material == null)
        {
            return false;
        }

        string name = material.name.ToLowerInvariant();
        return name.Contains("grava") || name.Contains("gravel") || name.Contains("sand");
    }

    private static void EdgeDistance(float[] data, int w, int h)
    {
        const int Max = 3;
        int[] d = new int[w * h];
        for (int i = 0; i < d.Length; i++)
        {
            d[i] = data[i * 2 + 1] > 0.5f ? Max : 0;
        }

        // Distancia de tablero (8 vecinos) en dos pasadas.
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                if (d[i] == 0) continue;
                int m = d[i];
                if (x > 0) m = Mathf.Min(m, d[i - 1] + 1);
                if (y > 0) m = Mathf.Min(m, d[i - w] + 1);
                if (x > 0 && y > 0) m = Mathf.Min(m, d[i - w - 1] + 1);
                if (x < w - 1 && y > 0) m = Mathf.Min(m, d[i - w + 1] + 1);
                d[i] = m;
            }
        }

        for (int y = h - 1; y >= 0; y--)
        {
            for (int x = w - 1; x >= 0; x--)
            {
                int i = y * w + x;
                if (d[i] == 0) continue;
                int m = d[i];
                if (x < w - 1) m = Mathf.Min(m, d[i + 1] + 1);
                if (y < h - 1) m = Mathf.Min(m, d[i + w] + 1);
                if (x < w - 1 && y < h - 1) m = Mathf.Min(m, d[i + w + 1] + 1);
                if (x > 0 && y < h - 1) m = Mathf.Min(m, d[i + w - 1] + 1);
                d[i] = m;
            }
        }

        for (int i = 0; i < d.Length; i++)
        {
            data[i * 2 + 1] = d[i] / (float)Max;
        }
    }

    private bool IsGrass(Collider collider, int triangle)
    {
        if (!grassColliders.TryGetValue(collider, out bool[] grassSubmeshes))
        {
            return false;
        }

        if (grassSubmeshes == null)
        {
            return true;
        }

        if (triangle < 0 || !submeshStarts.TryGetValue(collider, out int[] starts))
        {
            return false;
        }

        for (int i = 0; i < starts.Length - 1; i++)
        {
            if (triangle < starts[i + 1])
            {
                return i < grassSubmeshes.Length && grassSubmeshes[i];
            }
        }

        return false;
    }

    // ---------- Cada fotograma ----------

    private void Update()
    {
        if (Keyboard.current != null && Keyboard.current[toggleKey].wasPressedThisFrame && !capturing)
        {
            SetUpgraded(!Upgraded);
            Debug.Log("[GripArt] Hierba infinita y grava profunda " + (Upgraded ? "activadas" : "desactivadas (se ve la versión anterior)") + " (F7).");
        }

        if (Keyboard.current != null && Keyboard.current[compareCaptureKey].wasPressedThisFrame && !capturing)
        {
            StartCoroutine(CaptureComparison());
        }

        if (Keyboard.current != null && Keyboard.current[gravelTestKey].wasPressedThisFrame)
        {
            MoveCarToGravel();
        }

        Active = false;
        Camera camera = Camera.main;
        if (!ready || !Upgraded || camera == null)
        {
            return;
        }

        int quality = (int)GripQuality.Current;
        if (quality != level || blades == null)
        {
            level = quality;
            blades?.Release();
            blades = new ComputeBuffer(maxBlades[level], sizeof(float) * 4, ComputeBufferType.Append);
            material.SetBuffer(BladesId, blades);
            material.SetFloat("_MaxBlades", maxBlades[level]);
            material.SetFloat("_DrawDistance", drawDistance[level]);
        }

        if (GripArtStyle.Version != appliedStyleVersion)
        {
            appliedStyleVersion = GripArtStyle.Version;
            material.SetColor("_ColorBase", baseColor);
            material.SetColor("_ColorTip", GripArtStyle.Enabled ? GripArtStyle.Palette.BladeTip : tipColor);
        }

        float distance = drawDistance[level];
        float step = spacing[level];
        Vector3 eye = camera.transform.position;

        // Rectángulo de la rejilla que puede verse: la cámara y las esquinas del campo de visión a "distance".
        camera.CalculateFrustumCorners(new Rect(0, 0, 1, 1), Mathf.Min(distance, camera.farClipPlane), Camera.MonoOrStereoscopicEye.Mono, corners);
        float minX = eye.x, maxX = eye.x, minZ = eye.z, maxZ = eye.z;
        foreach (Vector3 corner in corners)
        {
            Vector3 world = camera.transform.TransformPoint(corner);
            minX = Mathf.Min(minX, world.x); maxX = Mathf.Max(maxX, world.x);
            minZ = Mathf.Min(minZ, world.z); maxZ = Mathf.Max(maxZ, world.z);
        }

        minX = Mathf.Max(minX, eye.x - distance, mapRect.x); maxX = Mathf.Min(maxX, eye.x + distance, mapRect.x + 1f / mapRect.z);
        minZ = Mathf.Max(minZ, eye.z - distance, mapRect.y); maxZ = Mathf.Min(maxZ, eye.z + distance, mapRect.y + 1f / mapRect.w);
        if (maxX <= minX || maxZ <= minZ)
        {
            return;
        }

        int gx = Mathf.FloorToInt(minX / step), gz = Mathf.FloorToInt(minZ / step);
        int nx = Mathf.Min(Mathf.CeilToInt(maxX / step) - gx + 1, 8192);
        int nz = Mathf.Min(Mathf.CeilToInt(maxZ / step) - gz + 1, 8192);

        GeometryUtility.CalculateFrustumPlanes(camera, planes);
        for (int i = 0; i < 6; i++)
        {
            planeVectors[i] = new Vector4(planes[i].normal.x, planes[i].normal.y, planes[i].normal.z, planes[i].distance);
        }

        blades.SetCounterValue(0);
        compute.SetBuffer(kernel, BladesId, blades);
        compute.SetTexture(kernel, GroundMapId, groundMap);
        compute.SetVector(MapRectId, mapRect);
        compute.SetVector(MapSizeId, new Vector4(mapSize.x, mapSize.y, 0f, 0f));
        compute.SetVector(GridId, new Vector4(gx, gz, nx, nz));
        compute.SetVector(CameraPosId, eye);
        compute.SetVectorArray(FrustumId, planeVectors);
        compute.SetFloat(SpacingId, step);
        compute.SetFloat(DrawDistanceId, distance);
        compute.SetFloat(FullDensityId, fullDensityDistance[level]);
        compute.SetFloat(CullRadiusId, bladeHeight * 1.5f);
        compute.Dispatch(kernel, Mathf.CeilToInt(nx / 8f), Mathf.CeilToInt(nz / 8f), 1);
        ComputeBuffer.CopyCount(blades, args, sizeof(uint));

        Bounds bounds = new Bounds(eye, new Vector3(distance * 2f, distance * 2f, distance * 2f));
        Graphics.DrawMeshInstancedIndirect(bladeMesh, 0, material, bounds, args, 0, null, ShadowCastingMode.Off, true, gameObject.layer);
        Active = true;
    }

    // Prueba: busca en espiral la zona de grava más cercana (con grava a 3,5 m en las cuatro direcciones) al coche del jugador y lo deja allí, parado y mirando igual.
    private void MoveCarToGravel()
    {
        GameObject car = GameObject.Find("Coche");
        Rigidbody body = car != null ? car.GetComponent<Rigidbody>() : null;
        if (body == null || gravelColliders.Count == 0)
        {
            return;
        }

        Vector3 start = body.position;
        for (float radius = 2f; radius < 400f; radius += 1.5f)
        {
            for (int i = 0; i < 24; i++)
            {
                float angle = i / 24f * Mathf.PI * 2f;
                Vector3 origin = start + new Vector3(Mathf.Cos(angle) * radius, 40f, Mathf.Sin(angle) * radius);
                if (IsGravelAt(origin, out RaycastHit hit)
                    && IsGravelAt(origin + new Vector3(3.5f, 0f, 0f), out _) && IsGravelAt(origin - new Vector3(3.5f, 0f, 0f), out _)
                    && IsGravelAt(origin + new Vector3(0f, 0f, 3.5f), out _) && IsGravelAt(origin - new Vector3(0f, 0f, 3.5f), out _))
                {
                    body.linearVelocity = Vector3.zero;
                    body.angularVelocity = Vector3.zero;
                    body.position = hit.point + Vector3.up * 0.6f;
                    body.transform.position = body.position;
                    Debug.Log("[GripArt] Coche en la grava (F6): " + hit.point + " (" + hit.collider.name + ")");
                    StartCoroutine(ReportWheels(car));
                    return;
                }
            }
        }
    }

    private IEnumerator ReportWheels(GameObject car)
    {
        yield return new WaitForSeconds(1f);
        List<string> parts = new List<string>();
        foreach (WheelTireWear tire in car.GetComponentsInChildren<WheelTireWear>())
        {
            parts.Add(tire.name + ": " + (tire.IsGrounded ? (tire.CurrentSurface != null ? tire.CurrentSurface.SurfaceName : "sin WheelSurface") : "en el aire"));
        }

        Debug.Log("[GripArt] Ruedas (F6): " + string.Join(", ", parts) + ". Mapa de rastro listo: " + (GripGroundInteraction.Instance != null && GripGroundInteraction.Instance.IsReady));

        // Lee el mapa de rastro debajo de la primera rueda (para comprobar que los surcos se guardan).
        WheelCollider wheel = car.GetComponentInChildren<WheelCollider>();
        Texture map = Shader.GetGlobalTexture("_GripTrailMap");
        Vector4 rect = Shader.GetGlobalVector("_GripTrailRect");
        if (wheel != null && map != null && wheel.GetGroundHit(out WheelHit hit))
        {
            int x = Mathf.Clamp(Mathf.FloorToInt((hit.point.x - rect.x) * rect.z * map.width), 0, map.width - 1);
            int y = Mathf.Clamp(Mathf.FloorToInt((hit.point.z - rect.y) * rect.w * map.height), 0, map.height - 1);
            UnityEngine.Rendering.AsyncGPUReadback.Request(map, 0, x, 1, y, 1, 0, 1, TextureFormat.RGBAFloat, request =>
            {
                Color value = request.hasError ? Color.magenta : request.GetData<Color>()[0];
                Debug.Log($"[GripArt] Rastro bajo la rueda ({x},{y} de {map.width}): {value}. Grava profunda {Shader.GetGlobalFloat(DeepGravelId)}, rastro {Shader.GetGlobalFloat("_GripTrailOn")}, rect {rect}.");
            });
        }
    }

    private bool IsGravelAt(Vector3 origin, out RaycastHit hit)
    {
        return Physics.Raycast(origin, Vector3.down, out hit, 120f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
            && gravelColliders.Contains(hit.collider);
    }

    private static void SetUpgraded(bool value)
    {
        Upgraded = value;
        Shader.SetGlobalFloat(DeepGravelId, value ? 1f : 0f);
    }

    // Captura con lo de antes y con lo nuevo desde la misma cámara (el juego se pausa un momento).
    private IEnumerator CaptureComparison()
    {
        capturing = true;
        string folder = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.dataPath), "Capturas");
        System.IO.Directory.CreateDirectory(folder);
        string stamp = System.DateTime.Now.ToString("HHmmss");
        bool was = Upgraded;
        float timeScale = Time.timeScale;
        Time.timeScale = 0f;
        for (int pass = 0; pass < 2; pass++)
        {
            SetUpgraded(pass == 1);
            for (int frame = 0; frame < 3; frame++)
            {
                yield return new WaitForEndOfFrame();
            }

            ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(folder, $"hierba_{stamp}_{(pass == 0 ? "1_antes" : "2_despues")}.png"));
            yield return new WaitForEndOfFrame();
            yield return new WaitForEndOfFrame();
        }

        SetUpgraded(was);
        Time.timeScale = timeScale;
        capturing = false;
        Debug.Log("[GripArt] Capturas de la hierba y la grava (antes y después) guardadas en " + folder);
    }

    // Una brizna: 4 tramos que se estrechan y acaban en punta. UV: x = lado (-1..1), y = altura relativa.
    private static Mesh BuildBlade()
    {
        const int segments = 4;
        List<Vector3> vertices = new List<Vector3>();
        List<Vector2> uvs = new List<Vector2>();
        List<int> triangles = new List<int>();
        for (int s = 0; s < segments; s++)
        {
            float t = s / (float)segments;
            vertices.Add(new Vector3(-1f, t, 0f)); uvs.Add(new Vector2(-1f, t));
            vertices.Add(new Vector3(1f, t, 0f)); uvs.Add(new Vector2(1f, t));
        }

        vertices.Add(new Vector3(0f, 1f, 0f)); uvs.Add(new Vector2(0f, 1f));
        for (int s = 0; s < segments - 1; s++)
        {
            int i = s * 2;
            triangles.Add(i); triangles.Add(i + 2); triangles.Add(i + 1);
            triangles.Add(i + 1); triangles.Add(i + 2); triangles.Add(i + 3);
        }

        int last = (segments - 1) * 2;
        triangles.Add(last); triangles.Add(last + 2); triangles.Add(last + 1);

        Mesh mesh = new Mesh { name = "Brizna (GripArt)" };
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(triangles, 0);
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 10000f);
        return mesh;
    }
}
