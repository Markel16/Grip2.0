using UnityEngine;

// Semáforo de salida estilo F1: se encienden 5 luces rojas, una por segundo; tras una espera al azar
// se apagan todas a la vez y empieza la carrera. Mientras tanto los coches no se pueden mover.
// RaceHudController lo crea solo si no hay uno en la escena.
[DisallowMultipleComponent]
public sealed class RaceStartLights : MonoBehaviour
{
    [Header("Secuencia")]
    [SerializeField, Range(1, 10)] private int lightCount = 5;
    [Tooltip("Segundos antes de que se encienda la primera luz.")]
    [SerializeField, Min(0f)] private float initialDelay = 1f;
    [SerializeField, Min(0.1f)] private float secondsBetweenLights = 1f;
    [Tooltip("Espera al azar con todas las luces encendidas antes de apagarlas (en F1 nadie sabe cuándo se apagan).")]
    [SerializeField, Min(0f)] private float minimumHoldSeconds = 0.4f;
    [SerializeField, Min(0f)] private float maximumHoldSeconds = 2.5f;
    [Tooltip("Segundos que sigue viéndose el semáforo apagado después de la salida.")]
    [SerializeField, Min(0f)] private float hideAfterSeconds = 1.2f;

    [Header("Aspecto")]
    [SerializeField] private Color lightOnColor = new Color(1f, 0.08f, 0.05f);
    [SerializeField] private Color lightOffColor = new Color(0.16f, 0.16f, 0.18f);
    [SerializeField] private Color housingColor = new Color(0.05f, 0.05f, 0.06f, 0.95f);

    private ArcadeCarController[] cars = System.Array.Empty<ArcadeCarController>();
    private RaceHudController raceHud;
    private float timer;
    private float holdSeconds;
    private bool lightsOut;
    private float timeSinceLightsOut;
    private Texture2D circleTexture;
    private Texture2D solidTexture;

    public bool RaceStarted => lightsOut;

    private void Start()
    {
        raceHud = FindAnyObjectByType<RaceHudController>();
        cars = FindObjectsByType<ArcadeCarController>();
        foreach (ArcadeCarController car in cars)
        {
            car.SetRaceStartHold(true);
        }

        holdSeconds = Random.Range(minimumHoldSeconds, Mathf.Max(minimumHoldSeconds, maximumHoldSeconds));
    }

    private void Update()
    {
        if (lightsOut)
        {
            timeSinceLightsOut += Time.deltaTime;
            if (timeSinceLightsOut >= hideAfterSeconds)
            {
                enabled = false;
            }

            return;
        }

        timer += Time.deltaTime;
        float allOnTime = initialDelay + secondsBetweenLights * (lightCount - 1);
        if (timer >= allOnTime + holdSeconds)
        {
            StartRace();
        }
    }

    private int LitLights
    {
        get
        {
            if (lightsOut || timer < initialDelay)
            {
                return 0;
            }

            return Mathf.Min(lightCount, 1 + Mathf.FloorToInt((timer - initialDelay) / secondsBetweenLights));
        }
    }

    private void StartRace()
    {
        lightsOut = true;
        foreach (ArcadeCarController car in cars)
        {
            if (car != null)
            {
                car.SetRaceStartHold(false);
            }
        }

        if (raceHud != null)
        {
            raceHud.StartRace();
        }
    }

    private void OnGUI()
    {
        if (!enabled)
        {
            return;
        }

        EnsureTextures();

        // Semáforo arriba en el centro: una caja negra por luz, con dos focos cada una, como en la F1.
        float unit = Mathf.Clamp(Screen.height * 0.07f, 36f, 90f);
        float gap = unit * 0.25f;
        float housingWidth = unit + gap;
        float totalWidth = lightCount * housingWidth + gap;
        float housingHeight = unit * 2f + gap * 3f;
        float left = (Screen.width - totalWidth) * 0.5f;
        float top = Screen.height * 0.06f;

        float alpha = lightsOut ? 1f - Mathf.Clamp01(timeSinceLightsOut / Mathf.Max(0.01f, hideAfterSeconds)) : 1f;
        int lit = LitLights;

        // Barra que sujeta el semáforo.
        GUI.color = new Color(housingColor.r, housingColor.g, housingColor.b, housingColor.a * alpha);
        GUI.DrawTexture(new Rect(left, top + housingHeight * 0.5f - gap * 0.5f, totalWidth, gap), solidTexture);

        for (int i = 0; i < lightCount; i++)
        {
            float x = left + gap + i * housingWidth;
            GUI.color = new Color(housingColor.r, housingColor.g, housingColor.b, housingColor.a * alpha);
            GUI.DrawTexture(new Rect(x - gap * 0.5f, top, unit + gap, housingHeight), solidTexture);

            Color bulb = i < lit ? lightOnColor : lightOffColor;
            GUI.color = new Color(bulb.r, bulb.g, bulb.b, alpha);
            GUI.DrawTexture(new Rect(x, top + gap, unit, unit), circleTexture);
            GUI.DrawTexture(new Rect(x, top + gap * 2f + unit, unit, unit), circleTexture);
        }

        GUI.color = Color.white;
    }

    private void EnsureTextures()
    {
        if (circleTexture != null)
        {
            return;
        }

        solidTexture = Texture2D.whiteTexture;
        const int size = 64;
        circleTexture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f - size * 0.5f) / (size * 0.5f);
                float dy = (y + 0.5f - size * 0.5f) / (size * 0.5f);
                float distance = Mathf.Sqrt(dx * dx + dy * dy);
                // Borde suavizado para que el círculo no quede pixelado.
                float edge = Mathf.Clamp01((1f - distance) * size * 0.5f);
                circleTexture.SetPixel(x, y, new Color(1f, 1f, 1f, edge));
            }
        }

        circleTexture.Apply();
    }

    private void OnDestroy()
    {
        if (circleTexture != null)
        {
            Destroy(circleTexture);
        }
    }
}
