using System.Collections.Generic;
using UnityEngine;

// Tiempo de la carrera: lluvia, pista mojada, temperatura del aire y de la pista, y charcos.
//  - Seco, Lluvia (desde la salida) o Variable (puede empezar a llover a mitad de carrera y parar).
//  - La pista se moja poco a poco con la lluvia y tarda más en secarse. Con lluvia baja la temperatura.
//  - Charcos en tramos fijos de cada circuito (siempre los mismos): aparecen con la pista bastante mojada.
//  - Lluvia de partículas, luz más apagada, algo de niebla y avisos ("EMPIEZA A LLOVER").
// Los neumáticos de cada coche (CarTyreState) leen de aquí cómo está la pista. RaceHudController lo crea solo.
[DisallowMultipleComponent]
public sealed class RaceWeather : MonoBehaviour
{
    public enum WeatherMode
    {
        Seco,
        Lluvia,
        Variable
    }

    private sealed class Puddle
    {
        public Vector3 Center;
        public Vector3 Forward;
        public Vector3 Right;
        public float HalfLength;
        public float HalfWidth;
    }

    [Header("Tiempo")]
    [SerializeField] private WeatherMode mode = WeatherMode.Variable;
    [Tooltip("En Variable: probabilidad de que llueva en algún momento de la carrera.")]
    [SerializeField, Range(0f, 1f)] private float rainChance = 0.75f;
    [Tooltip("En Variable: segundos de carrera tras los que puede empezar a llover (mínimo y máximo).")]
    [SerializeField] private Vector2 rainStartSeconds = new Vector2(40f, 120f);
    [Tooltip("En Variable: cuánto dura la lluvia (segundos, mínimo y máximo).")]
    [SerializeField] private Vector2 rainDurationSeconds = new Vector2(100f, 200f);
    [SerializeField, Min(1f)] private float rainRampSeconds = 15f;
    [Tooltip("Segundos de lluvia fuerte que tarda la pista en mojarse del todo.")]
    [SerializeField, Min(1f)] private float wettingSeconds = 25f;
    [Tooltip("Segundos sin llover que tarda la pista en secarse del todo.")]
    [SerializeField, Min(1f)] private float dryingSeconds = 90f;

    [Header("Temperatura (°C)")]
    [SerializeField] private float dryTrackTemperature = 34f;
    [SerializeField] private float wetTrackTemperature = 19f;
    [SerializeField] private float dryAirTemperature = 24f;
    [SerializeField] private float wetAirTemperature = 16f;
    [Tooltip("Segundos que tarda la temperatura en cambiar al llover o dejar de llover.")]
    [SerializeField, Min(1f)] private float temperatureChangeSeconds = 40f;

    [Header("Charcos")]
    [SerializeField, Min(0)] private int puddleCount = 6;
    [Tooltip("0 = los charcos salen siempre en los mismos sitios de cada circuito. Otro número = otra colocación.")]
    [SerializeField] private int puddleSeed;
    [Tooltip("Los charcos solo se ponen donde la trazada va a esta velocidad o menos (no en rectas rápidas junto a un muro).")]
    [SerializeField, Min(30f)] private float maxPuddleSpeedKph = 100f;

    [Header("Efectos")]
    [SerializeField] private bool rainVisuals = true;
    [SerializeField, Min(0f)] private float maximumFogDensity = 0.006f;
    [SerializeField, Range(0f, 1f)] private float rainLightFactor = 0.45f;

    private static RaceWeather instance;
    private static readonly List<Puddle> Puddles = new List<Puddle>();

    private float rain;
    private float targetRain;
    private float wetness;
    private float trackTemperature;
    private float airTemperature;
    private float puddleLevel;
    private bool raceStarted;
    private float raceTime;
    private bool rainPlanned;
    private float plannedRainStart;
    private float plannedRainEnd;
    private bool forcedRain;
    private bool forcedDry;
    private bool announcedRain;
    private bool announcedWetTrack;
    private ArcadeCarController playerCar;

    private ParticleSystem rainParticles;
    private Material puddleMaterial;
    private readonly List<GameObject> puddleObjects = new List<GameObject>();
    private Light sun;
    private float sunIntensity;
    private Color sunColor;
    private bool fogWasOn;
    private Color fogColor;
    private FogMode fogMode;
    private float fogDensity;
    private float ambientIntensity;
    private Material originalSkybox;
    private Material skyboxCopy;
    private float skyboxExposure = -1f;
    private float cloud;

    public static RaceWeather Instance => instance;
    public static float CurrentRain => instance != null ? instance.rain : 0f;
    public static float CurrentWetness => instance != null ? instance.wetness : 0f;
    // Nubes (0 = despejado, 1 = cubierto). Lo usa RaceLighting para el cielo y la luz.
    public static float CurrentCloud => instance != null ? instance.cloud : 0f;
    public static float CurrentTrackTemperature => instance != null ? instance.trackTemperature : 34f;
    public static float CurrentAirTemperature => instance != null ? instance.airTemperature : 24f;

    public WeatherMode Mode => mode;

    // "SECO", "LLOVIZNA", "LLUVIA", "MOJADO" o "SECÁNDOSE".
    public string StateLabel => rain > 0.6f ? "LLUVIA"
        : rain > 0.05f ? "LLOVIZNA"
        : wetness > 0.45f ? "MOJADO"
        : wetness > 0.1f ? "SECÁNDOSE"
        : "SECO";

    public Color StateColor => rain > 0.05f || wetness > 0.45f ? TyreCompounds.Color(TyreCompound.Wet)
        : wetness > 0.1f ? new Color(0.65f, 0.8f, 1f)
        : new Color(1f, 0.85f, 0.4f);

    // 0 = seco, 1 = en lo más hondo de un charco (con la pista empapada).
    public static float PuddleDepthAt(Vector3 position)
    {
        if (instance == null || instance.puddleLevel <= 0.001f)
        {
            return 0f;
        }

        float deepest = 0f;
        foreach (Puddle puddle in Puddles)
        {
            Vector3 offset = position - puddle.Center;
            if (Mathf.Abs(offset.y) > 1.5f)
            {
                continue;
            }

            float along = Vector3.Dot(offset, puddle.Forward) / puddle.HalfLength;
            float across = Vector3.Dot(offset, puddle.Right) / puddle.HalfWidth;
            float inside = 1f - (along * along + across * across);
            if (inside > 0f)
            {
                deepest = Mathf.Max(deepest, Mathf.Clamp01(inside * 2f));
            }
        }

        return deepest * instance.puddleLevel;
    }

    // Lo llama RaceHudController en Start (las trazadas ya están hechas). Pone neumáticos a todos los coches.
    public void Configure(ArcadeCarController player)
    {
        instance = this;
        int chosenMode = GameSettings.ResolvedWeatherMode();
        if (chosenMode >= 0)
        {
            mode = (WeatherMode)chosenMode;
            // "Cambiante" en el menú: empieza seco y seguro que llueve. "Al azar" deja la probabilidad del Inspector.
            if (mode == WeatherMode.Variable && GameSettings.RaceWeatherChoice == 2)
            {
                rainChance = 1f;
            }
        }

        playerCar = player;
        bool startsWet = mode == WeatherMode.Lluvia;
        rain = targetRain = startsWet ? 1f : 0f;
        wetness = startsWet ? 1f : 0f;
        trackTemperature = (startsWet ? wetTrackTemperature : dryTrackTemperature) + Random.Range(-2f, 2f);
        airTemperature = (startsWet ? wetAirTemperature : dryAirTemperature) + Random.Range(-1.5f, 1.5f);
        cloud = startsWet ? 1f : 0f;

        rainPlanned = mode == WeatherMode.Variable && Random.value < rainChance;
        plannedRainStart = Random.Range(Mathf.Min(rainStartSeconds.x, rainStartSeconds.y), Mathf.Max(rainStartSeconds.x, rainStartSeconds.y));
        plannedRainEnd = plannedRainStart + Random.Range(Mathf.Min(rainDurationSeconds.x, rainDurationSeconds.y), Mathf.Max(rainDurationSeconds.x, rainDurationSeconds.y));

        foreach (ArcadeCarController car in FindObjectsByType<ArcadeCarController>())
        {
            if (car.isActiveAndEnabled)
            {
                CarTyreState.For(car).Configure(car == player, startsWet ? TyreCompound.Wet : TyreCompound.Soft);
            }
        }

        BuildPuddles();
        if (rainVisuals)
        {
            // Con RaceLighting, la luz y el cielo los lleva él; aquí solo la lluvia.
            if (!RaceLighting.Active)
            {
                CaptureLighting();
            }

            BuildRain();
        }

        UpdatePuddleLevel();
        ApplyVisuals();
    }

    public void StartRace()
    {
        raceStarted = true;
        raceTime = 0f;
    }

    [ContextMenu("Forzar lluvia ahora")]
    public void StartRainNow()
    {
        forcedRain = true;
        forcedDry = false;
    }

    [ContextMenu("Parar la lluvia ahora")]
    public void StopRainNow()
    {
        forcedDry = true;
        forcedRain = false;
    }

    private void Awake()
    {
        instance = this;
    }

    private void OnDestroy()
    {
        if (instance == this)
        {
            instance = null;
            Puddles.Clear();
        }

        RestoreLighting();
        if (puddleMaterial != null)
        {
            Destroy(puddleMaterial);
        }

        if (skyboxCopy != null)
        {
            Destroy(skyboxCopy);
        }
    }

    private void Update()
    {
        float deltaTime = Time.deltaTime;
        if (raceStarted)
        {
            raceTime += deltaTime;
        }

        UpdateRainTarget();
        rain = Mathf.MoveTowards(rain, targetRain, deltaTime / rainRampSeconds);
        cloud = Mathf.MoveTowards(cloud, Mathf.Max(targetRain, rain), deltaTime / (rainRampSeconds * 1.5f));

        if (rain > 0.05f)
        {
            wetness = Mathf.MoveTowards(wetness, Mathf.Max(wetness, rain), deltaTime * rain / wettingSeconds);
        }
        else
        {
            wetness = Mathf.MoveTowards(wetness, 0f, deltaTime / dryingSeconds);
        }

        float cooling = Mathf.Max(rain, wetness * 0.8f);
        float blend = 1f - Mathf.Exp(-deltaTime / temperatureChangeSeconds);
        trackTemperature = Mathf.Lerp(trackTemperature, Mathf.Lerp(dryTrackTemperature, wetTrackTemperature, cooling), blend);
        airTemperature = Mathf.Lerp(airTemperature, Mathf.Lerp(dryAirTemperature, wetAirTemperature, rain), blend);

        UpdatePuddleLevel();
        UpdateAnnouncements();
        ApplyVisuals();
    }

    private void UpdateRainTarget()
    {
        if (forcedRain)
        {
            targetRain = 1f;
            return;
        }

        if (forcedDry)
        {
            targetRain = 0f;
            return;
        }

        switch (mode)
        {
            case WeatherMode.Seco:
                targetRain = 0f;
                break;
            case WeatherMode.Lluvia:
                targetRain = Mathf.Lerp(0.75f, 1f, Mathf.PerlinNoise(Time.time * 0.02f, 3.7f));
                break;
            default:
                bool raining = rainPlanned && raceStarted && raceTime >= plannedRainStart && raceTime < plannedRainEnd;
                targetRain = raining ? Mathf.Lerp(0.7f, 1f, Mathf.PerlinNoise(Time.time * 0.02f, 3.7f)) : 0f;
                break;
        }
    }

    private void UpdatePuddleLevel()
    {
        float t = Mathf.InverseLerp(0.35f, 0.8f, wetness);
        puddleLevel = t * t * (3f - 2f * t);
    }

    // ---------- Avisos ----------

    private void UpdateAnnouncements()
    {
        if (!raceStarted)
        {
            return;
        }

        CarTyreState playerTyres = playerCar != null ? playerCar.GetComponent<CarTyreState>() : null;
        if (!announcedRain && rain > 0.2f)
        {
            announcedRain = true;
            bool onSlicks = playerTyres != null && playerTyres.Compound != TyreCompound.Wet;
            Announce("LLUVIA", "Empieza a llover", onSlicks ? "Pon LLUVIA en boxes" : "", TyreCompounds.Color(TyreCompound.Wet));
        }
        else if (announcedRain && rain < 0.02f && targetRain <= 0f)
        {
            announcedRain = false;
            Announce("TIEMPO", "Deja de llover", "", new Color(1f, 0.8f, 0.3f));
        }

        if (!announcedWetTrack && wetness > 0.45f)
        {
            announcedWetTrack = true;
        }
        else if (announcedWetTrack && wetness < 0.15f && rain < 0.02f)
        {
            announcedWetTrack = false;
            bool onWets = playerTyres != null && playerTyres.Compound == TyreCompound.Wet;
            Announce("PISTA", "Pista seca", onWets ? "Pon SLICKS en boxes" : "", new Color(1f, 0.8f, 0.3f));
        }
    }

    private void Announce(string title, string message, string detail, Color color)
    {
        FastestLapPopup popup = FindAnyObjectByType<FastestLapPopup>();
        if (popup != null)
        {
            popup.ShowMessage(title, message, detail, color);
        }
    }

    // ---------- Charcos ----------

    private void BuildPuddles()
    {
        Puddles.Clear();
        RacingLine line = RaceTracker.FindReliableLine();
        if (line == null || line.Count < 10 || puddleCount <= 0)
        {
            return;
        }

        int seed = puddleSeed != 0 ? puddleSeed : UnityEngine.SceneManagement.SceneManager.GetActiveScene().name.GetHashCode();
        System.Random random = new System.Random(seed);
        Shader shader = Resources.Load<Shader>("GripPuddle");
        Mesh quad = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
        if (shader != null && shader.isSupported)
        {
            puddleMaterial = new Material(shader) { name = "Charco" };
        }

        for (int k = 0; k < puddleCount; k++)
        {
            // Repartidos por la vuelta, cada uno en un sitio al azar de su tramo, cerca de la trazada.
            // Se prueban varios sitios del tramo y se queda el primero lento (o el más lento de todos).
            int index = 0;
            float slowest = float.MaxValue;
            for (int attempt = 0; attempt < 24; attempt++)
            {
                int candidate = line.Wrap(Mathf.RoundToInt((k + 0.1f + 0.8f * (float)random.NextDouble()) / puddleCount * line.Count));
                float speed = line.GetSpeedKph(candidate);
                if (speed < slowest)
                {
                    slowest = speed;
                    index = candidate;
                }

                if (speed <= maxPuddleSpeedKph)
                {
                    break;
                }
            }

            Vector3 point = line.GetPoint(index);
            Vector3 right = line.GetRight(index);
            float lateral = Mathf.Clamp(((float)random.NextDouble() * 2f - 1f) * 1.5f, -line.GetLeftRoom(index) + 1f, line.GetRightRoom(index) - 1f);
            Vector3 forward = line.GetPoint(index + 1) - line.GetPoint(index - 1);
            forward.y = 0f;
            forward = forward.sqrMagnitude > 0.0001f ? forward.normalized : Vector3.forward;
            right = Vector3.Cross(Vector3.up, forward);

            Vector3 center = point + right * lateral;
            center.y = GroundHeight(center, point.y);
            Puddle puddle = new Puddle
            {
                Center = center,
                Forward = forward,
                Right = right,
                HalfLength = 2f + 1.5f * (float)random.NextDouble(),
                HalfWidth = 1.3f + 1f * (float)random.NextDouble()
            };
            Puddles.Add(puddle);

            if (puddleMaterial != null && quad != null)
            {
                GameObject visual = new GameObject("Charco " + (k + 1));
                visual.transform.SetParent(transform, false);
                visual.transform.SetPositionAndRotation(center + Vector3.up * 0.02f, Quaternion.LookRotation(Vector3.down, forward));
                visual.transform.localScale = new Vector3(puddle.HalfWidth * 2f, puddle.HalfLength * 2f, 1f);
                visual.AddComponent<MeshFilter>().sharedMesh = quad;
                MeshRenderer renderer = visual.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = puddleMaterial;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                puddleObjects.Add(visual);
            }
        }
    }

    // Asfalto más cercano a la altura de la trazada (por si hay un puente o un pórtico encima).
    private static float GroundHeight(Vector3 position, float trackHeight)
    {
        float best = trackHeight;
        float bestDifference = float.MaxValue;
        Vector3 from = new Vector3(position.x, trackHeight + 2.5f, position.z);
        foreach (RaycastHit hit in Physics.RaycastAll(from, Vector3.down, 6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider.attachedRigidbody != null || hit.normal.y < 0.7f)
            {
                continue;
            }

            float difference = Mathf.Abs(hit.point.y - trackHeight);
            if (difference < bestDifference)
            {
                bestDifference = difference;
                best = hit.point.y;
            }
        }

        return best;
    }

    // ---------- Efectos ----------

    private void BuildRain()
    {
        Shader shader = Resources.Load<Shader>("GripRain");
        if (shader == null || !shader.isSupported)
        {
            return;
        }

        GameObject rainObject = new GameObject("Lluvia");
        rainObject.transform.SetParent(transform, false);
        rainParticles = rainObject.AddComponent<ParticleSystem>();
        rainParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        ParticleSystem.MainModule main = rainParticles.main;
        main.loop = true;
        main.duration = 5f;
        main.startLifetime = 1f;
        main.startSpeed = 0f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.025f, 0.045f);
        main.startColor = new Color(0.8f, 0.85f, 0.95f, 0.5f);
        main.maxParticles = 6000;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.playOnAwake = false;

        ParticleSystem.EmissionModule emission = rainParticles.emission;
        emission.rateOverTime = 0f;

        ParticleSystem.ShapeModule shape = rainParticles.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(40f, 0.5f, 40f);

        ParticleSystem.VelocityOverLifetimeModule velocity = rainParticles.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.World;
        velocity.x = new ParticleSystem.MinMaxCurve(1.5f, 2.5f);
        velocity.y = new ParticleSystem.MinMaxCurve(-26f, -30f);
        velocity.z = new ParticleSystem.MinMaxCurve(0f, 0f);

        ParticleSystemRenderer renderer = rainObject.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Stretch;
        renderer.velocityScale = 0.03f;
        renderer.lengthScale = 1f;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.sharedMaterial = new Material(shader) { name = "Lluvia" };
        rainParticles.Play();
    }

    private void CaptureLighting()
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
            sunIntensity = sun.intensity;
            sunColor = sun.color;
        }

        fogWasOn = RenderSettings.fog;
        fogColor = RenderSettings.fogColor;
        fogMode = RenderSettings.fogMode;
        fogDensity = RenderSettings.fogDensity;
        ambientIntensity = RenderSettings.ambientIntensity;

        // Copia del cielo para oscurecerlo sin tocar el material del proyecto.
        originalSkybox = RenderSettings.skybox;
        if (originalSkybox != null && originalSkybox.HasProperty("_Exposure"))
        {
            skyboxCopy = new Material(originalSkybox);
            skyboxExposure = originalSkybox.GetFloat("_Exposure");
            RenderSettings.skybox = skyboxCopy;
        }
    }

    private void RestoreLighting()
    {
        if (!rainVisuals || RaceLighting.Active)
        {
            return;
        }

        if (sun != null)
        {
            sun.intensity = sunIntensity;
            sun.color = sunColor;
        }

        RenderSettings.fog = fogWasOn;
        RenderSettings.fogColor = fogColor;
        RenderSettings.fogMode = fogMode;
        RenderSettings.fogDensity = fogDensity;
        RenderSettings.ambientIntensity = ambientIntensity;
        if (originalSkybox != null)
        {
            RenderSettings.skybox = originalSkybox;
        }
    }

    private void LateUpdate()
    {
        // La lluvia cae alrededor de la cámara (en el mundo, así que no se mueve con ella).
        Camera view = Camera.main;
        if (rainParticles != null && view != null)
        {
            Vector3 ahead = view.transform.forward;
            ahead.y = 0f;
            rainParticles.transform.position = view.transform.position + Vector3.up * 14f + ahead.normalized * 8f;
        }
    }

    private void ApplyVisuals()
    {
        if (puddleMaterial != null)
        {
            puddleMaterial.SetFloat("_Level", puddleLevel);
            puddleMaterial.SetFloat("_Rain", rain);
        }

        foreach (GameObject puddle in puddleObjects)
        {
            bool visible = puddleLevel > 0.01f;
            if (puddle.activeSelf != visible)
            {
                puddle.SetActive(visible);
            }
        }

        if (!rainVisuals)
        {
            return;
        }

        if (rainParticles != null)
        {
            ParticleSystem.EmissionModule emission = rainParticles.emission;
            emission.rateOverTime = rain * 3000f;
        }

        if (RaceLighting.Active)
        {
            return;
        }

        if (sun != null)
        {
            sun.intensity = sunIntensity * Mathf.Lerp(1f, rainLightFactor, cloud);
            sun.color = Color.Lerp(sunColor, new Color(0.75f, 0.8f, 0.9f), cloud);
        }

        RenderSettings.ambientIntensity = ambientIntensity * Mathf.Lerp(1f, 0.7f, cloud);
        if (skyboxCopy != null && skyboxExposure >= 0f)
        {
            skyboxCopy.SetFloat("_Exposure", skyboxExposure * Mathf.Lerp(1f, 0.5f, cloud));
        }

        if (cloud > 0.01f)
        {
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = Color.Lerp(fogWasOn ? fogColor : new Color(0.7f, 0.74f, 0.8f), new Color(0.55f, 0.58f, 0.63f), cloud);
            RenderSettings.fogDensity = Mathf.Lerp(fogWasOn ? fogDensity : 0f, maximumFogDensity, cloud);
        }
        else
        {
            RenderSettings.fog = fogWasOn;
            RenderSettings.fogColor = fogColor;
            RenderSettings.fogMode = fogMode;
            RenderSettings.fogDensity = fogDensity;
        }
    }
}
