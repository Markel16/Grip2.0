using System.Collections.Generic;
using UnityEngine;

// Rastro de las ruedas sobre el césped y la grava, y partículas, para que el jugador note por dónde pisa.
//  - Mapa de rastro: una textura que cubre todo el circuito (vista desde arriba). Cada rueda que pisa césped o grava
//    deja una marca: R = hierba aplastada (se recupera en unos segundos), G = surco en la grava (se rellena despacio),
//    BA = dirección del coche (hacia ahí se tumba la hierba). La leen los shaders de suelo y de hierba de GripArt.
//  - Partículas: piedrecitas y polvo en la grava, trocitos de hierba en el césped (más cuanto más rápido).
// La superficie la decide el WheelSurface que pisa cada rueda (su nombre: Grava / Cesped / Grass).
// GripArtSurfaces lo añade solo al cargar un circuito.
[DisallowMultipleComponent]
public sealed class GripGroundInteraction : MonoBehaviour
{
    [Header("Mapa de rastro")]
    [Tooltip("Metros que cubre cada píxel del mapa. Menos = marcas más finas (y más memoria).")]
    [SerializeField, Range(0.08f, 1f)] private float metersPerTexel = 0.2f;
    [SerializeField, Range(256, 4096)] private int maxResolution = 2048;
    [Tooltip("Segundos que tarda la hierba aplastada en levantarse del todo.")]
    [SerializeField, Min(0.5f)] private float grassRecoverSeconds = 7f;
    [Tooltip("Segundos que tarda un surco en la grava en rellenarse del todo.")]
    [SerializeField, Min(1f)] private float gravelRecoverSeconds = 45f;
    [Tooltip("Cuánto se excava la grava por segundo con la rueda encima (pasar varias veces o patinar hace el surco más hondo).")]
    [SerializeField, Range(0f, 5f)] private float gravelDigRate = 1.4f;
    [Tooltip("Ancho de la marca respecto al radio de la rueda.")]
    [SerializeField, Range(0.5f, 3f)] private float markWidth = 1.2f;

    [Header("Partículas")]
    [SerializeField] private bool particles = true;
    [Tooltip("Piedrecitas por segundo por cada m/s de velocidad, en cada rueda.")]
    [SerializeField, Min(0f)] private float gravelChunksRate = 7f;
    [SerializeField, Min(0f)] private float dustRate = 1.6f;
    [SerializeField, Min(0f)] private float grassBitsRate = 3f;

    public static GripGroundInteraction Instance { get; private set; }
    public bool IsReady => current != null;

    private const int MaxStamps = 64;
    private enum Ground { None, Grass, Gravel }

    private sealed class TireState
    {
        public Vector3 LastContact;
        public bool HasLast;
        public Vector2 Direction = new Vector2(0.7071f, 0.7071f);
        public float ChunkCredit;
        public float DustCredit;
        public float GrassCredit;
    }

    private readonly Vector4[] stamps = new Vector4[MaxStamps];
    private readonly Vector4[] stampsB = new Vector4[MaxStamps];
    private readonly Dictionary<WheelTireWear, TireState> states = new Dictionary<WheelTireWear, TireState>();
    private WheelTireWear[] tires = System.Array.Empty<WheelTireWear>();
    private float rescanTimer;
    private int stampCount;
    private RenderTexture current;
    private RenderTexture next;
    private Material trailMaterial;
    private UnityEngine.Rendering.CommandBuffer commands;
    private Vector4 rect;

    private ParticleSystem gravelChunks;
    private ParticleSystem dust;
    private ParticleSystem grassBits;
    private static readonly Color[] gravelColors =
    {
        new Color(0.78f, 0.71f, 0.58f), new Color(0.66f, 0.6f, 0.5f), new Color(0.85f, 0.8f, 0.7f), new Color(0.55f, 0.5f, 0.44f),
    };
    private static readonly Color[] grassColors =
    {
        new Color(0.3f, 0.66f, 0.16f), new Color(0.42f, 0.76f, 0.2f), new Color(0.2f, 0.5f, 0.1f), new Color(0.5f, 0.7f, 0.25f),
    };

    private static readonly int TrailMapId = Shader.PropertyToID("_GripTrailMap");
    private static readonly int TrailRectId = Shader.PropertyToID("_GripTrailRect");
    private static readonly int TrailTexelId = Shader.PropertyToID("_GripTrailTexel");
    private static readonly int TrailOnId = Shader.PropertyToID("_GripTrailOn");

    private void Awake()
    {
        Instance = this;
        commands = new UnityEngine.Rendering.CommandBuffer { name = "Rastro GripArt" };
    }

    private void Start()
    {
        if (!TryGetGroundArea(out Bounds area))
        {
            Debug.Log("[GripArt] No hay césped ni grava en la escena: no se crea el mapa de rastro.");
            enabled = false;
            return;
        }

        CreateMaps(area);
        if (particles)
        {
            CreateParticles();
        }
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
            Shader.SetGlobalFloat(TrailOnId, 0f);
        }

        if (current != null)
        {
            current.Release();
            Destroy(current);
        }

        if (next != null)
        {
            next.Release();
            Destroy(next);
        }

        if (trailMaterial != null)
        {
            Destroy(trailMaterial);
        }

        commands?.Release();
    }

    // ---------- Mapa ----------

    private bool TryGetGroundArea(out Bounds area)
    {
        area = default;
        bool found = false;
        foreach (MeshRenderer renderer in FindObjectsByType<MeshRenderer>())
        {
            if (renderer.GetComponentInParent<Rigidbody>() != null || !GripArtSurfaces.IsGround(renderer))
            {
                continue;
            }

            bool ground = false;
            foreach (Material material in renderer.sharedMaterials)
            {
                if (material == null)
                {
                    continue;
                }

                string name = material.name.ToLowerInvariant();
                if (name.Contains("grass") || name.Contains("cesped") || name.Contains("sand") || name.Contains("grava") || name.Contains("gravel"))
                {
                    ground = true;
                    break;
                }
            }

            if (!ground)
            {
                continue;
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

        if (found)
        {
            area.Expand(new Vector3(10f, 0f, 10f));
        }

        return found;
    }

    private void CreateMaps(Bounds area)
    {
        Shader shader = Shader.Find(GripArtSurfaces.TrailShaderName);
        if (shader == null)
        {
            Debug.LogWarning("[GripArt] No se encuentra el shader " + GripArtSurfaces.TrailShaderName + ".");
            enabled = false;
            return;
        }

        trailMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        float size = Mathf.Min(Mathf.Max(area.size.x, area.size.z), 2000f);
        int resolution = Mathf.Clamp(Mathf.NextPowerOfTwo(Mathf.CeilToInt(size / metersPerTexel)), 256, maxResolution);
        Vector3 center = area.center;
        rect = new Vector4(center.x - size * 0.5f, center.z - size * 0.5f, 1f / size, 1f / size);

        current = CreateMap(resolution, "Rastro A");
        next = CreateMap(resolution, "Rastro B");
        Shader.SetGlobalTexture(TrailMapId, current);
        Shader.SetGlobalVector(TrailRectId, rect);
        Shader.SetGlobalFloat(TrailTexelId, 1f / resolution);
        Shader.SetGlobalFloat(TrailOnId, 1f);
        trailMaterial.SetVector("_Rect", rect);
    }

    private static RenderTexture CreateMap(int resolution, string name)
    {
        RenderTextureFormat format = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf)
            ? RenderTextureFormat.ARGBHalf
            : RenderTextureFormat.ARGB32;
        RenderTexture map = new RenderTexture(resolution, resolution, 0, format, RenderTextureReadWrite.Linear)
        {
            name = name,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            useMipMap = false,
        };
        map.Create();
        RenderTexture previous = RenderTexture.active;
        RenderTexture.active = map;
        GL.Clear(false, true, Color.clear);
        RenderTexture.active = previous;
        return map;
    }

    // ---------- Cada fotograma ----------

    private void LateUpdate()
    {
        if (current == null)
        {
            return;
        }

        rescanTimer -= Time.deltaTime;
        if (rescanTimer <= 0f)
        {
            rescanTimer = 2f;
            tires = FindObjectsByType<WheelTireWear>();
        }

        float dt = Time.deltaTime;
        stampCount = 0;
        foreach (WheelTireWear tire in tires)
        {
            ProcessTire(tire, dt);
        }

        trailMaterial.SetVector("_Recover", new Vector4(dt / grassRecoverSeconds, dt / gravelRecoverSeconds, dt * gravelDigRate, 0f));
        trailMaterial.SetFloat("_StampCount", stampCount);
        trailMaterial.SetVectorArray("_Stamps", stamps);
        trailMaterial.SetVectorArray("_StampsB", stampsB);
        trailMaterial.SetTexture("_MainTex", current);
        commands.Clear();
        commands.SetRenderTarget(next);
        commands.DrawProcedural(Matrix4x4.identity, trailMaterial, 0, MeshTopology.Triangles, 3);
        Graphics.ExecuteCommandBuffer(commands);
        (current, next) = (next, current);
        Shader.SetGlobalTexture(TrailMapId, current);
    }

    private void ProcessTire(WheelTireWear tire, float dt)
    {
        if (tire == null || !tire.isActiveAndEnabled)
        {
            return;
        }

        if (!states.TryGetValue(tire, out TireState state))
        {
            state = new TireState();
            states[tire] = state;
        }

        WheelCollider wheel = tire.Collider;
        Ground ground = tire.IsGrounded ? Classify(tire.CurrentSurface) : Ground.None;
        if (ground == Ground.None || wheel == null || !wheel.GetGroundHit(out WheelHit hit))
        {
            state.HasLast = false;
            return;
        }

        Rigidbody body = wheel.attachedRigidbody;
        Vector3 velocity = body != null ? body.GetPointVelocity(hit.point) : Vector3.zero;
        Vector2 flatVelocity = new Vector2(velocity.x, velocity.z);
        float speed = flatVelocity.magnitude;
        if (speed > 0.5f)
        {
            state.Direction = flatVelocity / speed;
        }

        float radius = wheel.radius * Mathf.Abs(wheel.transform.lossyScale.y) * markWidth + 0.1f;
        float slip = Mathf.Clamp01(Mathf.Abs(tire.CurrentSlip));
        float grassStrength = ground == Ground.Grass ? Mathf.Clamp01(0.6f + speed * 0.06f) : 0f;
        float gravelStrength = ground == Ground.Gravel ? Mathf.Clamp01(0.45f + speed * 0.025f + slip * 0.4f) : 0f;
        if (ground == Ground.Grass)
        {
            radius *= 1.3f; // la hierba se tumba en una franja más ancha que la rueda
        }

        // Entre este fotograma y el anterior, marcas intermedias para que a mucha velocidad no queden huecos.
        Vector3 point = hit.point;
        if (state.HasLast)
        {
            float distance = Vector3.Distance(state.LastContact, point);
            if (distance > radius * 0.7f && distance < 8f)
            {
                int steps = Mathf.Min(6, Mathf.CeilToInt(distance / (radius * 0.7f)));
                for (int i = 1; i < steps; i++)
                {
                    AddStamp(Vector3.Lerp(state.LastContact, point, i / (float)steps), radius, grassStrength, state.Direction, gravelStrength);
                }
            }
        }

        AddStamp(point, radius, grassStrength, state.Direction, gravelStrength);
        state.LastContact = point;
        state.HasLast = true;

        if (particles && speed > 2f)
        {
            EmitParticles(ground, state, point, velocity, speed, slip, dt);
        }
    }

    private static Ground Classify(WheelSurface surface)
    {
        if (surface == null)
        {
            return Ground.None;
        }

        string name = surface.SurfaceName.ToLowerInvariant();
        if (name.Contains("grav") || name.Contains("sand"))
        {
            return Ground.Gravel;
        }

        if (name.Contains("cesp") || name.Contains("césp") || name.Contains("grass") || name.Contains("hierba"))
        {
            return Ground.Grass;
        }

        return Ground.None;
    }

    private void AddStamp(Vector3 point, float radius, float grassStrength, Vector2 direction, float gravelStrength)
    {
        if (stampCount >= MaxStamps)
        {
            return;
        }

        stamps[stampCount] = new Vector4(point.x, point.z, radius, grassStrength);
        stampsB[stampCount] = new Vector4(direction.x, direction.y, gravelStrength, 0f);
        stampCount++;
    }

    // ---------- Partículas ----------

    private void CreateParticles()
    {
        Texture2D soft = CreateSoftDot();
        Mesh cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
        gravelChunks = CreateSystem("Piedrecitas", null, 0.9f, 1.6f, 2500, cube);
        dust = CreateSystem("Polvo", soft, 1.3f, -0.05f, 1200, null);
        grassBits = CreateSystem("Trozos de hierba", null, 0.8f, 0.9f, 1500, cube);

        // El polvo crece y se desvanece; las piedras y la hierba solo se desvanecen al final.
        ParticleSystem.SizeOverLifetimeModule grow = dust.sizeOverLifetime;
        grow.enabled = true;
        grow.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 1.8f));
        foreach (ParticleSystem system in new[] { gravelChunks, dust, grassBits })
        {
            ParticleSystem.ColorOverLifetimeModule fade = system.colorOverLifetime;
            fade.enabled = true;
            Gradient gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(system == dust ? 0f : 1f, 0f), new GradientAlphaKey(1f, system == dust ? 0.15f : 0.7f), new GradientAlphaKey(0f, 1f) });
            fade.color = gradient;
        }
    }

    private ParticleSystem CreateSystem(string name, Texture2D texture, float lifetime, float gravity, int maxParticles, Mesh mesh)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(transform, false);
        ParticleSystem system = go.AddComponent<ParticleSystem>();
        system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = system.main;
        main.loop = true;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(lifetime * 0.6f, lifetime);
        main.startSpeed = 0f;
        main.gravityModifier = gravity;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = maxParticles;
        main.startRotation3D = mesh != null;
        main.startSize3D = mesh != null;

        ParticleSystem.EmissionModule emission = system.emission;
        emission.enabled = false;
        ParticleSystem.ShapeModule shape = system.shape;
        shape.enabled = false;

        if (mesh != null)
        {
            ParticleSystem.RotationOverLifetimeModule spin = system.rotationOverLifetime;
            spin.enabled = true;
            spin.separateAxes = true;
            spin.x = new ParticleSystem.MinMaxCurve(-6f, 6f);
            spin.y = new ParticleSystem.MinMaxCurve(-6f, 6f);
            spin.z = new ParticleSystem.MinMaxCurve(-6f, 6f);
        }

        ParticleSystemRenderer renderer = go.GetComponent<ParticleSystemRenderer>();
        Shader shader = Shader.Find("Sprites/Default");
        Material material = new Material(shader) { name = name };
        if (texture != null)
        {
            material.mainTexture = texture;
        }

        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        if (mesh != null)
        {
            renderer.renderMode = ParticleSystemRenderMode.Mesh;
            renderer.mesh = mesh;
        }
        else
        {
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
        }

        system.Play();
        return system;
    }

    private static Texture2D CreateSoftDot()
    {
        const int size = 64;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Punto suave" };
        Color[] pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size * 2f - 1f, dy = (y + 0.5f) / size * 2f - 1f;
                float alpha = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                pixels[y * size + x] = new Color(1f, 1f, 1f, alpha * alpha);
            }
        }

        texture.SetPixels(pixels);
        texture.Apply();
        return texture;
    }

    private void EmitParticles(Ground ground, TireState state, Vector3 point, Vector3 velocity, float speed, float slip, float dt)
    {
        float boost = 1f + slip * 1.5f;
        Vector3 back = -velocity * 0.22f;
        if (ground == Ground.Gravel)
        {
            state.ChunkCredit += speed * gravelChunksRate * boost * dt;
            while (state.ChunkCredit >= 1f)
            {
                state.ChunkCredit -= 1f;
                ParticleSystem.EmitParams chunk = new ParticleSystem.EmitParams
                {
                    position = point + Vector3.up * 0.08f + Random.insideUnitSphere * 0.15f,
                    velocity = back + Vector3.up * Random.Range(1.8f, 4.5f) + Random.insideUnitSphere * 1.4f,
                    startSize = Random.Range(0.05f, 0.13f),
                    startColor = gravelColors[Random.Range(0, gravelColors.Length)],
                    rotation3D = new Vector3(Random.Range(0f, 360f), Random.Range(0f, 360f), Random.Range(0f, 360f)),
                };
                gravelChunks.Emit(chunk, 1);
            }

            state.DustCredit += speed * dustRate * boost * dt;
            while (state.DustCredit >= 1f)
            {
                state.DustCredit -= 1f;
                ParticleSystem.EmitParams puff = new ParticleSystem.EmitParams
                {
                    position = point + Vector3.up * 0.3f + Random.insideUnitSphere * 0.3f,
                    velocity = back * 0.5f + Vector3.up * Random.Range(0.4f, 1.2f) + Random.insideUnitSphere * 0.6f,
                    startSize = Random.Range(1.0f, 2.2f),
                    startColor = new Color(0.82f, 0.75f, 0.62f, Random.Range(0.25f, 0.4f)),
                };
                dust.Emit(puff, 1);
            }
        }
        else if (ground == Ground.Grass && speed > 3f)
        {
            state.GrassCredit += speed * grassBitsRate * boost * dt;
            while (state.GrassCredit >= 1f)
            {
                state.GrassCredit -= 1f;
                Color color = grassColors[Random.Range(0, grassColors.Length)];
                ParticleSystem.EmitParams bit = new ParticleSystem.EmitParams
                {
                    position = point + Vector3.up * 0.1f + Random.insideUnitSphere * 0.15f,
                    velocity = back + Vector3.up * Random.Range(1.2f, 3f) + Random.insideUnitSphere * 1.2f,
                    startSize3D = new Vector3(Random.Range(0.04f, 0.07f), Random.Range(0.12f, 0.2f), 0.02f),
                    startColor = color,
                    rotation3D = new Vector3(Random.Range(0f, 360f), Random.Range(0f, 360f), Random.Range(0f, 360f)),
                };
                grassBits.Emit(bit, 1);
            }
        }
    }
}
