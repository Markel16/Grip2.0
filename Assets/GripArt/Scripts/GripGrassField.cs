using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Hierba de verdad sobre el césped: matas de briznas dibujadas con instancing (muy barato) solo cerca de la cámara.
// El terreno se divide en trozos que se rellenan la primera vez que la cámara se acerca (rayos hacia abajo: solo donde el
// rayo da en el césped, así no sale hierba en el asfalto, la grava ni debajo de las gradas). La hierba se mueve con el
// viento y se tumba al pasar las ruedas (mapa de rastro de GripGroundInteraction). GripArtSurfaces lo añade solo.
// La cantidad de hierba depende de la calidad gráfica (GripQuality): density y drawDistance son los valores de Alto.
[DisallowMultipleComponent]
public sealed class GripGrassField : MonoBehaviour
{
    [Tooltip("Matas por metro cuadrado (calidad Alta; Media y Baja ponen menos).")]
    [SerializeField, Range(0.5f, 8f)] private float density = 3f;
    [Tooltip("Hasta dónde se dibuja la hierba (metros desde la cámara, calidad Alta; Media y Baja llegan menos lejos).")]
    [SerializeField, Range(15f, 120f)] private float drawDistance = 70f;
    [SerializeField, Range(4f, 32f)] private float chunkSize = 10f;
    [Tooltip("Trozos nuevos que se rellenan por fotograma (más = aparece antes, pero cuesta más).")]
    [SerializeField, Range(1, 16)] private int chunksPerFrame = 4;
    [SerializeField, Range(0.2f, 1.5f)] private float bladeHeight = 0.55f;
    [SerializeField] private Color baseColor = new Color(0.1f, 0.32f, 0.06f);
    [SerializeField] private Color tipColor = new Color(0.42f, 0.78f, 0.2f);
    [SerializeField] private Color flattenedColor = new Color(0.78f, 0.86f, 0.36f);

    private const int BatchSize = 1023;

    // Por nivel de calidad (Bajo, Medio, Alto): parte de density y de drawDistance que se usa.
    private static readonly float[] DensityPerQuality = { 0.67f, 0.83f, 1f };
    private static readonly float[] DistancePerQuality = { 0.43f, 0.64f, 1f };

    private sealed class Chunk
    {
        public readonly List<Matrix4x4[]> Batches = new List<Matrix4x4[]>();
        public readonly List<int> Counts = new List<int>();
        public Bounds Bounds;
        public bool Empty = true;
    }

    private readonly Dictionary<Vector2Int, Chunk> chunks = new Dictionary<Vector2Int, Chunk>();
    // Suelos con césped. Valor null = toda la pieza es césped. Si no, qué submallas lo son: las piezas de carretera de Kenney
    // llevan el asfalto, el bordillo y el césped del borde en una sola malla, y solo se planta hierba en la parte de césped.
    private readonly Dictionary<Collider, bool[]> grassColliders = new Dictionary<Collider, bool[]>();
    private readonly Dictionary<Collider, Mesh> grassMeshes = new Dictionary<Collider, Mesh>();
    private readonly Plane[] frustum = new Plane[6];
    private Bounds area;
    private Material material;
    private Mesh clump;
    private float activeDensity;
    private float activeDistance;
    private int appliedQuality = -1;
    private int appliedStyleVersion = -1;

    private void Start()
    {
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
            for (int i = 0; i < materials.Length; i++)
            {
                grassSubmeshes[i] = GripArtSurfaces.IsGrassMaterial(materials[i]);
                grassCount += grassSubmeshes[i] ? 1 : 0;
            }

            bool grass = grassCount > 0;

            Collider collider = renderer.GetComponent<Collider>();
            if (!grass || collider == null)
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
                grassColliders[collider] = grassSubmeshes;
                grassMeshes[collider] = meshCollider != null && meshCollider.sharedMesh != null ? meshCollider.sharedMesh : filter != null ? filter.sharedMesh : null;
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

        Shader shader = Shader.Find(GripArtSurfaces.GrassShaderName);
        if (!found || shader == null)
        {
            if (found)
            {
                Debug.LogWarning("[GripArt] No se encuentra el shader " + GripArtSurfaces.GrassShaderName + ".");
            }

            enabled = false;
            return;
        }

        material = new Material(shader) { name = "Hierba (GripArt)", enableInstancing = true };
        material.SetColor("_ColorBase", baseColor);
        material.SetColor("_ColorTip", tipColor);
        material.SetColor("_ColorFlat", flattenedColor);
        clump = BuildClump(bladeHeight);
        ApplyQuality();
    }

    // Hierba del nivel de calidad actual. Si cambia la densidad, los trozos se vuelven a rellenar.
    private void ApplyQuality()
    {
        appliedQuality = QualitySettings.GetQualityLevel();
        int level = (int)GripQuality.Current;
        float newDensity = density * DensityPerQuality[level];
        if (!Mathf.Approximately(newDensity, activeDensity))
        {
            chunks.Clear();
        }

        activeDensity = newDensity;
        activeDistance = drawDistance * DistancePerQuality[level];
        material.SetFloat("_FadeStart", activeDistance * 0.65f);
        material.SetFloat("_FadeEnd", activeDistance);
    }

    private void OnDestroy()
    {
        if (material != null)
        {
            Destroy(material);
        }

        if (clump != null)
        {
            Destroy(clump);
        }
    }

    private void Update()
    {
        Camera camera = Camera.main;
        if (camera == null || material == null)
        {
            return;
        }

        if (QualitySettings.GetQualityLevel() != appliedQuality)
        {
            ApplyQuality();
        }

        if (GripArtStyle.Version != appliedStyleVersion)
        {
            appliedStyleVersion = GripArtStyle.Version;
            // Con el estilo arcade, las briznas usan los verdes de la paleta (menos chillones).
            material.SetColor("_ColorBase", GripArtStyle.Enabled ? GripArtStyle.Palette.BladeBase : baseColor);
            material.SetColor("_ColorTip", GripArtStyle.Enabled ? GripArtStyle.Palette.BladeTip : tipColor);
        }

        // Con la hierba infinita (GripInfiniteGrass) activa, esta no se dibuja. F7 vuelve a esta para comparar.
        if (GripInfiniteGrass.Active)
        {
            return;
        }

        GeometryUtility.CalculateFrustumPlanes(camera, frustum);
        Vector3 eye = camera.transform.position;
        int reach = Mathf.CeilToInt(activeDistance / chunkSize);
        int cx = Mathf.FloorToInt(eye.x / chunkSize), cz = Mathf.FloorToInt(eye.z / chunkSize);
        int budget = chunksPerFrame;
        float maxDistance = activeDistance + chunkSize * 0.75f;

        // De cerca a lejos, para que lo primero que se rellene sea lo que tiene delante.
        for (int ring = 0; ring <= reach; ring++)
        {
            for (int dx = -ring; dx <= ring; dx++)
            {
                for (int dz = -ring; dz <= ring; dz++)
                {
                    if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dz)) != ring)
                    {
                        continue;
                    }

                    Vector2Int key = new Vector2Int(cx + dx, cz + dz);
                    Vector2 center = new Vector2((key.x + 0.5f) * chunkSize, (key.y + 0.5f) * chunkSize);
                    if (Vector2.Distance(center, new Vector2(eye.x, eye.z)) > maxDistance)
                    {
                        continue;
                    }

                    if (!chunks.TryGetValue(key, out Chunk chunk))
                    {
                        if (budget <= 0)
                        {
                            continue;
                        }

                        budget--;
                        chunk = Generate(key);
                        chunks[key] = chunk;
                    }

                    if (!chunk.Empty && GeometryUtility.TestPlanesAABB(frustum, chunk.Bounds))
                    {
                        Draw(chunk);
                    }
                }
            }
        }
    }

    private void Draw(Chunk chunk)
    {
        RenderParams parameters = new RenderParams(material)
        {
            worldBounds = chunk.Bounds,
            shadowCastingMode = ShadowCastingMode.Off,
            receiveShadows = true,
            layer = gameObject.layer,
        };

        for (int i = 0; i < chunk.Batches.Count; i++)
        {
            Graphics.RenderMeshInstanced(parameters, clump, 0, chunk.Batches[i], chunk.Counts[i]);
        }
    }

    // ¿El rayo ha dado en césped? En una pieza mixta, mira la submalla del triángulo que ha tocado.
    private bool IsGrassHit(RaycastHit hit)
    {
        if (!grassColliders.TryGetValue(hit.collider, out bool[] grassSubmeshes))
        {
            return false;
        }

        if (grassSubmeshes == null)
        {
            return true;
        }

        if (hit.triangleIndex < 0 || !grassMeshes.TryGetValue(hit.collider, out Mesh mesh) || mesh == null)
        {
            return false;
        }

        int firstTriangle = 0;
        for (int i = 0; i < mesh.subMeshCount; i++)
        {
            int triangles = (int)(mesh.GetSubMesh(i).indexCount / 3);
            if (hit.triangleIndex < firstTriangle + triangles)
            {
                return i < grassSubmeshes.Length && grassSubmeshes[i];
            }

            firstTriangle += triangles;
        }

        return false;
    }

    private Chunk Generate(Vector2Int key)
    {
        Chunk chunk = new Chunk();
        float x0 = key.x * chunkSize, z0 = key.y * chunkSize;
        if (x0 > area.max.x || x0 + chunkSize < area.min.x || z0 > area.max.z || z0 + chunkSize < area.min.z)
        {
            return chunk;
        }

        System.Random random = new System.Random(key.x * 73856093 ^ key.y * 19349663);
        float spacing = 1f / Mathf.Sqrt(activeDensity);
        int steps = Mathf.Max(1, Mathf.RoundToInt(chunkSize / spacing));
        float top = area.max.y + 5f;
        float rayLength = area.size.y + 20f;
        List<Matrix4x4> matrices = new List<Matrix4x4>();
        Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;

        for (int ix = 0; ix < steps; ix++)
        {
            for (int iz = 0; iz < steps; iz++)
            {
                float x = x0 + (ix + (float)random.NextDouble()) * spacing;
                float z = z0 + (iz + (float)random.NextDouble()) * spacing;
                if (!Physics.Raycast(new Vector3(x, top, z), Vector3.down, out RaycastHit hit, rayLength, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                    || hit.normal.y < 0.6f || !IsGrassHit(hit))
                {
                    continue;
                }

                Quaternion rotation = Quaternion.FromToRotation(Vector3.up, hit.normal) * Quaternion.Euler(0f, (float)random.NextDouble() * 360f, 0f);
                float scale = 0.7f + (float)random.NextDouble() * 0.6f;
                matrices.Add(Matrix4x4.TRS(hit.point, rotation, new Vector3(scale, scale, scale)));
                min = Vector3.Min(min, hit.point);
                max = Vector3.Max(max, hit.point);
            }
        }

        if (matrices.Count == 0)
        {
            return chunk;
        }

        chunk.Empty = false;
        chunk.Bounds = new Bounds((min + max) * 0.5f, max - min + new Vector3(2f, bladeHeight * 3f, 2f));
        for (int start = 0; start < matrices.Count; start += BatchSize)
        {
            int count = Mathf.Min(BatchSize, matrices.Count - start);
            chunk.Batches.Add(matrices.GetRange(start, count).ToArray());
            chunk.Counts.Add(count);
        }

        return chunk;
    }

    // Una mata: varias briznas finas y curvadas. Color del vértice: R = altura relativa, G = número al azar.
    private static Mesh BuildClump(float height)
    {
        System.Random random = new System.Random(5);
        List<Vector3> vertices = new List<Vector3>();
        List<Color> colors = new List<Color>();
        List<Vector3> normals = new List<Vector3>();
        List<int> triangles = new List<int>();
        const int blades = 7;
        const int segments = 3;
        for (int b = 0; b < blades; b++)
        {
            float angle = (float)random.NextDouble() * Mathf.PI * 2f;
            float radius = (float)random.NextDouble() * 0.16f;
            Vector3 root = new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
            float yaw = (float)random.NextDouble() * Mathf.PI * 2f;
            Vector3 side = new Vector3(Mathf.Cos(yaw), 0f, Mathf.Sin(yaw));
            Vector3 lean = new Vector3(-side.z, 0f, side.x) * (0.12f + (float)random.NextDouble() * 0.2f);
            float h = height * (0.65f + (float)random.NextDouble() * 0.5f);
            float width = 0.035f + (float)random.NextDouble() * 0.02f;
            float rnd = (float)random.NextDouble();
            int first = vertices.Count;
            for (int s = 0; s <= segments; s++)
            {
                float t = s / (float)segments;
                Vector3 center = root + Vector3.up * (h * t) + lean * (t * t * h);
                float w = width * (1f - t * 0.92f);
                vertices.Add(center - side * w);
                vertices.Add(center + side * w);
                colors.Add(new Color(t, rnd, 0f, 1f));
                colors.Add(new Color(t, rnd, 0f, 1f));
                normals.Add(Vector3.up);
                normals.Add(Vector3.up);
            }

            for (int s = 0; s < segments; s++)
            {
                int i = first + s * 2;
                triangles.Add(i); triangles.Add(i + 2); triangles.Add(i + 1);
                triangles.Add(i + 1); triangles.Add(i + 2); triangles.Add(i + 3);
            }
        }

        Mesh mesh = new Mesh { name = "Mata de hierba" };
        mesh.SetVertices(vertices);
        mesh.SetColors(colors);
        mesh.SetNormals(normals);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
        return mesh;
    }
}
