using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Iluminación de las carreras (en lugar de la de Unity por defecto). Solo es visual: no toca coches ni cámara.
//  - Cielo propio (Grip/Sky) con sol, halo y nubes que se mueven.
//  - Sol cálido, luz ambiente de colores (cielo / horizonte / suelo) y neblina a lo lejos.
//  - Gradación de color: más viva y cálida con sol; fría, apagada y oscura con lluvia.
//  - Con lluvia (RaceWeather): cielo cubierto, sol casi apagado, sombras suaves, niebla, pista oscura y brillante
//    (charcos aparte) y algún relámpago si llueve fuerte.
// RaceHudController lo añade solo. Para ajustar los colores de forma permanente, añade este componente a un objeto
// de la escena y cámbialos en el Inspector.
[DisallowMultipleComponent]
public sealed class RaceLighting : MonoBehaviour
{
    [System.Serializable]
    public struct Look
    {
        public Color zenith;
        public Color horizon;
        public Color ground;
        [Range(0f, 1f)] public float clouds;
        public Color cloudLit;
        public Color cloudShade;
        public Color sunColor;
        [Min(0f)] public float sunIntensity;
        [Range(0f, 1f)] public float shadowStrength;
        public Color ambientSky;
        public Color ambientEquator;
        public Color ambientGround;
        [Min(0f)] public float fogDensity;
        [Tooltip("Multiplica el color de la imagen (más de 1 = más claro).")]
        public Color colorFilter;
        [Range(-100f, 100f)] public float saturation;
        [Range(-100f, 100f)] public float contrast;
        [Range(-100f, 100f)] public float temperature;
    }

    public static bool Active { get; private set; }

    [SerializeField] private Look sunny = new Look
    {
        // Aspecto arcade (GripArt): cielo más azul y colores más vivos.
        zenith = new Color(0.12f, 0.42f, 0.95f),
        horizon = new Color(0.68f, 0.84f, 1f),
        ground = new Color(0.38f, 0.36f, 0.32f),
        clouds = 0.4f,
        cloudLit = new Color(1f, 0.99f, 0.97f),
        cloudShade = new Color(0.64f, 0.68f, 0.76f),
        sunColor = new Color(1f, 0.98f, 0.95f),
        sunIntensity = 2f,
        shadowStrength = 0.85f,
        ambientSky = new Color(0.5f, 0.6f, 0.75f),
        ambientEquator = new Color(0.58f, 0.6f, 0.62f),
        ambientGround = new Color(0.29f, 0.29f, 0.28f),
        fogDensity = 0.0018f,
        colorFilter = new Color(1.05f, 1.04f, 1.03f),
        saturation = 18f,
        contrast = 14f,
        temperature = 2f
    };

    // Estilo arcade de GripArtStyle (tipo Art of Rally): sol cálido y bajo, sombras azuladas por la luz ambiente del cielo,
    // colores de paleta sin saturar de más y niebla del color del horizonte. Se usa en lugar de 'sunny' mientras el
    // estilo está activado (F8 lo cambia en Play).
    [SerializeField] private Look arcade = new Look
    {
        zenith = new Color(0.24f, 0.5f, 0.9f),
        horizon = new Color(0.74f, 0.85f, 0.94f),
        ground = new Color(0.45f, 0.42f, 0.36f),
        clouds = 0.35f,
        cloudLit = new Color(1f, 0.98f, 0.94f),
        cloudShade = new Color(0.7f, 0.72f, 0.8f),
        sunColor = new Color(1f, 0.94f, 0.84f),
        sunIntensity = 1.35f,
        shadowStrength = 1f,
        ambientSky = new Color(0.4f, 0.5f, 0.74f),
        ambientEquator = new Color(0.52f, 0.54f, 0.57f),
        ambientGround = new Color(0.36f, 0.34f, 0.3f),
        fogDensity = 0.0028f,
        colorFilter = new Color(1.02f, 1f, 0.97f),
        saturation = 20f,
        contrast = 15f,
        temperature = 2f
    };

    [Tooltip("Giro del sol con el estilo arcade: 32° de altura para sombras largas.")]
    [SerializeField] private Vector3 arcadeSunAngles = new Vector3(32f, -40f, 0f);

    private Quaternion originalSunRotation;
    private bool sunRotationSaved;
    private int appliedStyleVersion = -1;

    private Look Day => GripArtStyle.Enabled ? arcade : sunny;

    [SerializeField] private Look rainy = new Look
    {
        zenith = new Color(0.34f, 0.37f, 0.42f),
        horizon = new Color(0.52f, 0.55f, 0.6f),
        ground = new Color(0.22f, 0.22f, 0.22f),
        clouds = 1f,
        cloudLit = new Color(0.58f, 0.6f, 0.65f),
        cloudShade = new Color(0.3f, 0.32f, 0.37f),
        sunColor = new Color(0.75f, 0.8f, 0.9f),
        sunIntensity = 0.3f,
        shadowStrength = 0.2f,
        ambientSky = new Color(0.4f, 0.43f, 0.5f),
        ambientEquator = new Color(0.36f, 0.38f, 0.41f),
        ambientGround = new Color(0.17f, 0.17f, 0.17f),
        fogDensity = 0.0075f,
        colorFilter = new Color(0.86f, 0.88f, 0.91f),
        saturation = -25f,
        contrast = 8f,
        temperature = -6f
    };

    [Header("Pista mojada")]
    [SerializeField] private bool wetSurfaces = true;
    [Tooltip("Cuánto se oscurece el asfalto mojado (1 = nada).")]
    [SerializeField, Range(0.3f, 1f)] private float wetRoadDarkening = 0.6f;
    [SerializeField, Range(0f, 1f)] private float wetRoadSmoothness = 0.62f;

    [Header("Relámpagos")]
    [SerializeField] private bool lightning = true;
    [SerializeField] private Vector2 lightningIntervalSeconds = new Vector2(14f, 40f);

    [Header("Postprocesado")]
    [Tooltip("ACES da un aspecto más de cine que el Neutral de Unity, pero apaga los colores vivos del estilo arcade.")]
    [SerializeField] private bool filmicTonemapping = false;
    [SerializeField, Range(0f, 1f)] private float bloom = 0.4f;
    [SerializeField, Range(0f, 0.6f)] private float vignette = 0.22f;

    private Material skyMaterial;
    private Light sun;
    private Volume volume;
    private ColorAdjustments colorAdjustments;
    private WhiteBalance whiteBalance;
    private ReflectionProbe skyProbe;
    private Bloom bloomEffect;
    private int appliedQuality = -1;
    private float lastProbeCloud = -1f;
    private float probeTimer;
    private float nextLightning;
    private float flash;
    private float flashTimer;
    private float cloudSmoothed = -1f;
    private float lastWetness = -1f;

    private sealed class WetMaterial
    {
        public Material Copy;
        public Color BaseColor;
        public float Smoothness;
        public float Darken;
        public float WetSmoothness;
    }

    private readonly List<WetMaterial> wetMaterials = new List<WetMaterial>();
    private bool wetMaterialsReady;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Active = false;

    private void Awake()
    {
        Active = true;
        FindSun();
        CreateSky();
        CreateVolume();
        CreateReflectionProbe();
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        nextLightning = Random.Range(lightningIntervalSeconds.x, lightningIntervalSeconds.y);
        Apply(RaceWeather.CurrentCloud, true);
    }

    private void OnDestroy()
    {
        Active = false;
        if (skyMaterial != null)
        {
            Destroy(skyMaterial);
        }

        if (volume != null && volume.sharedProfile != null)
        {
            Destroy(volume.sharedProfile);
        }

        foreach (WetMaterial wet in wetMaterials)
        {
            Destroy(wet.Copy);
        }
    }

    private void Update()
    {
        if (QualitySettings.GetQualityLevel() != appliedQuality)
        {
            ApplyQuality();
        }

        UpdateLightning();
        float cloud = RaceWeather.CurrentCloud;
        if (GripArtStyle.Version != appliedStyleVersion)
        {
            appliedStyleVersion = GripArtStyle.Version;
            ApplySunAngle();
            Apply(cloud, true);
        }

        Apply(cloud, false);
        UpdateWetSurfaces(RaceWeather.CurrentWetness);

        // El reflejo del cielo (en la pista mojada, cristales...) se rehace cuando cambia el cielo.
        probeTimer -= Time.deltaTime;
        if (skyProbe != null && probeTimer <= 0f && Mathf.Abs(cloud - lastProbeCloud) > 0.04f)
        {
            lastProbeCloud = cloud;
            probeTimer = 1.5f;
            skyProbe.RenderProbe();
        }
    }

    private void Apply(float cloud, bool force)
    {
        if (!force && Mathf.Abs(cloud - cloudSmoothed) < 0.0005f && flash <= 0f && flashTimer <= 0f)
        {
            return;
        }

        cloudSmoothed = cloud;
        Look day = Day;
        float t = Mathf.SmoothStep(0f, 1f, cloud);

        if (skyMaterial != null)
        {
            skyMaterial.SetColor("_ZenithColor", Color.Lerp(day.zenith, rainy.zenith, t));
            skyMaterial.SetColor("_HorizonColor", Color.Lerp(day.horizon, rainy.horizon, t));
            skyMaterial.SetColor("_GroundColor", Color.Lerp(day.ground, rainy.ground, t));
            skyMaterial.SetFloat("_CloudCover", Mathf.Lerp(day.clouds, rainy.clouds, t));
            skyMaterial.SetColor("_CloudColor", Color.Lerp(day.cloudLit, rainy.cloudLit, t));
            skyMaterial.SetColor("_CloudShade", Color.Lerp(day.cloudShade, rainy.cloudShade, t));
            skyMaterial.SetColor("_SunColor", Color.Lerp(day.sunColor, rainy.sunColor, t));
            skyMaterial.SetFloat("_Overcast", t);
            skyMaterial.SetFloat("_Flash", flash);
            if (sun != null)
            {
                skyMaterial.SetVector("_SunDirection", -sun.transform.forward);
            }
        }

        if (sun != null)
        {
            sun.color = Color.Lerp(day.sunColor, rainy.sunColor, t);
            sun.intensity = Mathf.Lerp(day.sunIntensity, rainy.sunIntensity, t) + flash * 1.5f;
            sun.shadowStrength = Mathf.Lerp(day.shadowStrength, rainy.shadowStrength, t);
        }

        float flashBoost = 1f + flash * 2.5f;
        RenderSettings.ambientSkyColor = Color.Lerp(day.ambientSky, rainy.ambientSky, t) * flashBoost;
        RenderSettings.ambientEquatorColor = Color.Lerp(day.ambientEquator, rainy.ambientEquator, t) * flashBoost;
        RenderSettings.ambientGroundColor = Color.Lerp(day.ambientGround, rainy.ambientGround, t) * flashBoost;
        RenderSettings.fogColor = Color.Lerp(day.horizon, rainy.horizon, t) * Mathf.Lerp(0.95f, 0.85f, t);
        RenderSettings.fogDensity = Mathf.Lerp(day.fogDensity, rainy.fogDensity, t);

        if (colorAdjustments != null)
        {
            colorAdjustments.colorFilter.value = Color.Lerp(day.colorFilter, rainy.colorFilter, t);
            colorAdjustments.saturation.value = Mathf.Lerp(day.saturation, rainy.saturation, t);
            colorAdjustments.contrast.value = Mathf.Lerp(day.contrast, rainy.contrast, t);
        }

        if (whiteBalance != null)
        {
            whiteBalance.temperature.value = Mathf.Lerp(day.temperature, rainy.temperature, t);
        }
    }

    // Relámpago: dos destellos seguidos de luz fría, solo con lluvia fuerte.
    private void UpdateLightning()
    {
        if (!lightning)
        {
            return;
        }

        if (flashTimer > 0f)
        {
            flashTimer -= Time.deltaTime;
            float elapsed = 0.45f - flashTimer;
            flash = elapsed < 0.08f ? 1f : elapsed < 0.16f ? 0.15f : elapsed < 0.24f ? 0.75f : Mathf.Clamp01(flashTimer / 0.21f) * 0.4f;
            if (flashTimer <= 0f)
            {
                flash = 0f;
                Apply(RaceWeather.CurrentCloud, true);
            }

            return;
        }

        if (RaceWeather.CurrentRain < 0.85f)
        {
            return;
        }

        nextLightning -= Time.deltaTime;
        if (nextLightning <= 0f)
        {
            nextLightning = Random.Range(lightningIntervalSeconds.x, lightningIntervalSeconds.y);
            flashTimer = 0.45f;
        }
    }

    private void ApplySunAngle()
    {
        if (sun == null)
        {
            return;
        }

        if (!sunRotationSaved)
        {
            originalSunRotation = sun.transform.rotation;
            sunRotationSaved = true;
        }

        sun.transform.rotation = GripArtStyle.Enabled ? Quaternion.Euler(arcadeSunAngles) : originalSunRotation;
        if (skyProbe != null)
        {
            skyProbe.RenderProbe();
        }
    }

    // ---------- Montaje ----------
    private void FindSun()
    {
        sun = RenderSettings.sun;
        if (sun == null)
        {
            foreach (Light light in FindObjectsByType<Light>())
            {
                if (light.type == LightType.Directional)
                {
                    sun = light;
                    break;
                }
            }
        }

        if (sun != null)
        {
            RenderSettings.sun = sun;
            sun.shadows = LightShadows.Soft;
        }
    }

    private void CreateSky()
    {
        Shader shader = Shader.Find("Grip/Sky");
        if (shader == null)
        {
            Debug.LogWarning("RaceLighting: no se encuentra el shader Grip/Sky (debe estar en Assets/Resources).", this);
            return;
        }

        skyMaterial = new Material(shader) { name = "Cielo (RaceLighting)" };
        RenderSettings.skybox = skyMaterial;
    }

    private void CreateVolume()
    {
        GameObject volumeObject = new GameObject("Postprocesado (RaceLighting)");
        volumeObject.transform.SetParent(transform, false);
        volume = volumeObject.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 50f;
        VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();

        Tonemapping tonemapping = profile.Add<Tonemapping>(true);
        tonemapping.mode.value = filmicTonemapping ? TonemappingMode.ACES : TonemappingMode.Neutral;

        colorAdjustments = profile.Add<ColorAdjustments>();
        colorAdjustments.colorFilter.overrideState = true;
        colorAdjustments.saturation.overrideState = true;
        colorAdjustments.contrast.overrideState = true;

        whiteBalance = profile.Add<WhiteBalance>();
        whiteBalance.temperature.overrideState = true;

        bloomEffect = profile.Add<Bloom>();
        bloomEffect.intensity.Override(bloom);
        bloomEffect.threshold.Override(0.95f);
        bloomEffect.scatter.Override(0.65f);

        Vignette vignetteEffect = profile.Add<Vignette>();
        vignetteEffect.intensity.Override(vignette);
        vignetteEffect.smoothness.Override(0.45f);

        volume.sharedProfile = profile;
    }

    // Bloom según la calidad gráfica (GripQuality): en Bajo no hay; en Medio se calcula a un cuarto de resolución.
    private void ApplyQuality()
    {
        appliedQuality = QualitySettings.GetQualityLevel();
        if (bloomEffect == null)
        {
            return;
        }

        GripQuality.Level level = GripQuality.Current;
        bloomEffect.active = level != GripQuality.Level.Bajo;
        bloomEffect.downscale.Override(level == GripQuality.Level.Medio ? BloomDownscaleMode.Quarter : BloomDownscaleMode.Half);
    }

    // Sonda que solo ve el cielo: lo que reflejan la pista mojada y los cristales.
    private void CreateReflectionProbe()
    {
        GameObject probeObject = new GameObject("Reflejo del cielo (RaceLighting)");
        probeObject.transform.SetParent(transform, false);
        skyProbe = probeObject.AddComponent<ReflectionProbe>();
        skyProbe.mode = ReflectionProbeMode.Realtime;
        skyProbe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
        skyProbe.timeSlicingMode = ReflectionProbeTimeSlicingMode.AllFacesAtOnce;
        skyProbe.clearFlags = ReflectionProbeClearFlags.Skybox;
        skyProbe.cullingMask = 0;
        skyProbe.resolution = 128;
        skyProbe.hdr = true;
        skyProbe.importance = 0;
        skyProbe.size = new Vector3(5000f, 2000f, 5000f);
        skyProbe.boxProjection = false;
        probeTimer = 0f;
    }

    // ---------- Pista mojada ----------
    // Copias de los materiales del circuito (con el mismo nombre: la detección del asfalto va por nombre).
    // Solo se hacen la primera vez que la pista se moja; en seco no se toca nada.
    private void UpdateWetSurfaces(float wetness)
    {
        if (!wetSurfaces || (!wetMaterialsReady && wetness < 0.01f) || Mathf.Abs(wetness - lastWetness) < 0.01f)
        {
            return;
        }

        if (!wetMaterialsReady)
        {
            PrepareWetMaterials();
        }

        lastWetness = wetness;
        foreach (WetMaterial wet in wetMaterials)
        {
            wet.Copy.SetColor("_BaseColor", wet.BaseColor * Mathf.Lerp(1f, wet.Darken, wetness));
            wet.Copy.SetFloat("_Smoothness", Mathf.Lerp(wet.Smoothness, wet.WetSmoothness, wetness));
        }
    }

    private void PrepareWetMaterials()
    {
        wetMaterialsReady = true;
        Dictionary<Material, Material> copies = new Dictionary<Material, Material>();
        foreach (MeshRenderer renderer in FindObjectsByType<MeshRenderer>())
        {
            // Los coches no (tienen sus propios materiales y el fantasma los cambia).
            if (renderer.GetComponentInParent<Rigidbody>() != null)
            {
                continue;
            }

            Material[] materials = renderer.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < materials.Length; i++)
            {
                Material original = materials[i];
                if (original == null || !original.HasProperty("_BaseColor") || !original.HasProperty("_Smoothness")
                    || !original.shader.name.StartsWith("Universal Render Pipeline/"))
                {
                    continue;
                }

                if (!copies.TryGetValue(original, out Material copy))
                {
                    copy = CreateWetCopy(original);
                    copies[original] = copy;
                }

                if (copy != null)
                {
                    materials[i] = copy;
                    changed = true;
                }
            }

            if (changed)
            {
                renderer.sharedMaterials = materials;
            }
        }
    }

    private Material CreateWetCopy(Material original)
    {
        string name = original.name.ToLowerInvariant();
        float darken;
        float smoothness;
        if (name.Contains("road") || name.Contains("asphalt") || name.Contains("asfalto"))
        {
            darken = wetRoadDarkening;
            smoothness = wetRoadSmoothness;
        }
        else if (name.Contains("grey") || name.Contains("red") || name.Contains("white") || name.Contains("checker") || name.Contains("wall"))
        {
            darken = 0.82f;
            smoothness = 0.45f;
        }
        else if (name.Contains("grass") || name.Contains("cesped") || name.Contains("sand") || name.Contains("grava") || name.Contains("bark"))
        {
            darken = 0.78f;
            smoothness = 0.2f;
        }
        else
        {
            return null; // cristal, redes, carteles...
        }

        Material copy = new Material(original) { name = original.name };
        wetMaterials.Add(new WetMaterial
        {
            Copy = copy,
            BaseColor = original.GetColor("_BaseColor"),
            Smoothness = original.GetFloat("_Smoothness"),
            Darken = darken,
            WetSmoothness = Mathf.Max(original.GetFloat("_Smoothness"), smoothness)
        });
        return copy;
    }
}
