using TMPro;
using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
public sealed class RaceHudController : MonoBehaviour
{
    [Header("Race Data")]
    [SerializeField] private ArcadeCarController playerCar;
    [SerializeField] private WheelTireWear frontLeftTire;
    [SerializeField] private WheelTireWear frontRightTire;
    [SerializeField] private WheelTireWear rearLeftTire;
    [SerializeField] private WheelTireWear rearRightTire;
    [SerializeField, Min(1)] private int totalLaps = 3;
    [SerializeField, Min(0f)] private float minimumLapTimeSeconds = 2f;
    [Tooltip("Empieza la carrera con el semáforo de salida estilo F1 (se crea solo). El tiempo de vuelta no corre hasta que se apagan las luces.")]
    [SerializeField] private bool useStartLights = true;
    [Tooltip("Oculta el HUD de carrera mientras está el semáforo y lo muestra con un fundido al apagarse las luces.")]
    [SerializeField] private bool hideHudDuringStartLights = true;
    [SerializeField, Min(0f)] private float hudFadeInSeconds = 0.5f;

    [Header("HUD References")]
    [SerializeField] private TMP_Text lapsText;
    [SerializeField] private TMP_Text lapTimeText;
    [SerializeField] private TMP_Text positionText;
    [SerializeField] private TMP_Text fuelText;
    [SerializeField] private TMP_Text tireWearText;
    [Tooltip("Texto de la velocidad. Si se deja vacío se crea uno abajo a la derecha con el estilo del texto de vueltas.")]
    [SerializeField] private TMP_Text speedText;
    [SerializeField] private Slider fuelSlider;
    [SerializeField] private Image frontLeftIndicator;
    [SerializeField] private Image frontRightIndicator;
    [SerializeField] private Image rearLeftIndicator;
    [SerializeField] private Image rearRightIndicator;

    [Header("Wear Colors")]
    [SerializeField] private Color freshTireColor = new Color(0.2f, 0.8f, 0.45f);
    [SerializeField] private Color wornTireColor = new Color(1f, 0.72f, 0.15f);
    [SerializeField] private Color criticalTireColor = new Color(0.9f, 0.2f, 0.18f);
    [SerializeField, Range(0f, 1f)] private float wornThreshold = 0.5f;
    [SerializeField, Range(0f, 1f)] private float criticalThreshold = 0.8f;

    private int currentLap = 1;
    private int currentPosition;
    private int competitorCount;
    private float currentLapTime;
    private bool raceFinished;
    private bool raceStarted;
    private CanvasGroup hudGroup;
    private float hudFadeTimer;

    public int CurrentLap => currentLap;
    public int TotalLaps => totalLaps;

    // Devuelve el HUD que está funcionando. En las escenas hay un segundo RaceHudController desactivado;
    // FindAnyObjectByType puede devolver ese según el orden de carga y entonces el HUD bueno no se entera de la salida.
    public static RaceHudController FindActive()
    {
        RaceHudController fallback = null;
        foreach (RaceHudController hud in FindObjectsByType<RaceHudController>())
        {
            if (hud.isActiveAndEnabled)
            {
                return hud;
            }

            if (fallback == null)
            {
                fallback = hud;
            }
        }

        return fallback;
    }

    private void Awake()
    {
        // Awake se ejecuta aunque el componente esté desactivado: un HUD desactivado no debe crear
        // un segundo velocímetro (se quedaba fijo en "0 km/h" encima del bueno) ni otro menú de pausa.
        if (!enabled)
        {
            return;
        }

        totalLaps = Mathf.Max(1, totalLaps);
        currentLap = Mathf.Clamp(currentLap, 1, totalLaps);
        if (speedText == null)
        {
            speedText = CreateSpeedText();
        }

        // Menú de pausa (Start / Escape): se crea solo en cada circuito.
        if (FindAnyObjectByType<PauseMenu>() == null)
        {
            gameObject.AddComponent<PauseMenu>();
        }

        RefreshHud();
    }

    private TMP_Text CreateSpeedText()
    {
        TMP_Text style = lapsText != null ? lapsText : fuelText;
        Canvas canvas = style != null ? style.canvas : GetComponentInParent<Canvas>();
        if (canvas == null)
        {
            Debug.LogWarning("RaceHudController: no hay Canvas para crear el velocímetro. Asigna un texto en 'Speed Text'.", this);
            return null;
        }

        GameObject speedObject = new GameObject("SpeedText", typeof(RectTransform));
        speedObject.transform.SetParent(canvas.transform, false);
        RectTransform rect = (RectTransform)speedObject.transform;
        rect.anchorMin = new Vector2(1f, 0f);
        rect.anchorMax = new Vector2(1f, 0f);
        rect.pivot = new Vector2(1f, 0f);
        rect.anchoredPosition = new Vector2(-40f, 30f);
        rect.sizeDelta = new Vector2(420f, 110f);

        TextMeshProUGUI text = speedObject.AddComponent<TextMeshProUGUI>();
        if (style != null)
        {
            text.font = style.font;
            text.color = style.color;
        }

        text.fontSize = style != null ? style.fontSize * 1.8f : 64f;
        text.fontStyle = FontStyles.Bold;
        text.alignment = TextAlignmentOptions.BottomRight;
        text.raycastTarget = false;
        return text;
    }

    private void RefreshSpeed()
    {
        if (speedText == null || playerCar == null)
        {
            return;
        }

        int speed = Mathf.RoundToInt(playerCar.CurrentSpeedKph);
        speedText.text = $"{speed}<size=50%> km/h</size>";
    }

    private void Start()
    {
        if (!useStartLights)
        {
            raceStarted = true;
            return;
        }

        if (FindAnyObjectByType<RaceStartLights>() == null)
        {
            gameObject.AddComponent<RaceStartLights>();
        }

        if (hideHudDuringStartLights)
        {
            hudGroup = GetHudGroup();
            if (hudGroup != null)
            {
                hudGroup.alpha = 0f;
            }
        }
    }

    // Lo llama el semáforo cuando se apagan las luces.
    public void StartRace()
    {
        raceStarted = true;
        currentLapTime = 0f;
        hudFadeTimer = 0f;
    }

    // Un CanvasGroup en el Canvas del HUD permite ocultarlo entero (también el velocímetro) sin desactivar nada.
    private CanvasGroup GetHudGroup()
    {
        TMP_Text reference = lapsText != null ? lapsText : fuelText != null ? fuelText : speedText;
        Canvas canvas = reference != null ? reference.canvas : GetComponentInParent<Canvas>();
        if (canvas == null)
        {
            return null;
        }

        Canvas root = canvas.rootCanvas;
        CanvasGroup group = root.GetComponent<CanvasGroup>();
        return group != null ? group : root.gameObject.AddComponent<CanvasGroup>();
    }

    private void UpdateHudFade()
    {
        if (hudGroup == null || !raceStarted || hudGroup.alpha >= 1f)
        {
            return;
        }

        hudFadeTimer += Time.deltaTime;
        hudGroup.alpha = hudFadeInSeconds > 0f ? Mathf.Clamp01(hudFadeTimer / hudFadeInSeconds) : 1f;
    }

    private void Update()
    {
        UpdateHudFade();

        if (raceStarted && !raceFinished)
        {
            currentLapTime += Time.deltaTime;
        }

        RefreshHud();
    }

    public bool RegisterLap(ArcadeCarController car)
    {
        if (car == null || car != playerCar || raceFinished || currentLapTime < minimumLapTimeSeconds)
        {
            return false;
        }

        if (currentLap >= totalLaps)
        {
            raceFinished = true;
            if (lapsText != null)
            {
                lapsText.text = "Carrera terminada";
            }

            RefreshHud();
            return true;
        }

        currentLap++;
        currentLapTime = 0f;
        RefreshHud();
        return true;
    }

    public void SetClassification(int position, int totalCompetitors)
    {
        competitorCount = Mathf.Max(0, totalCompetitors);
        currentPosition = competitorCount > 0 ? Mathf.Clamp(position, 1, competitorCount) : 0;
        RefreshPosition();
    }

    private void RefreshHud()
    {
        if (lapsText != null && !raceFinished)
        {
            lapsText.text = lapTimeText == null || lapTimeText == lapsText
                ? $"V{currentLap}/{totalLaps} {FormatLapTime(currentLapTime)}"
                : $"Vuelta {currentLap}/{totalLaps}";
        }

        if (lapTimeText != null && lapTimeText != lapsText)
        {
            lapTimeText.text = FormatLapTime(currentLapTime);
        }

        RefreshPosition();
        RefreshFuel();
        RefreshTireWear();
        RefreshSpeed();
    }

    private void RefreshPosition()
    {
        if (positionText == null)
        {
            return;
        }

        positionText.text = currentPosition > 0
            ? $"Posicion: {currentPosition}/{competitorCount}"
            : "Posicion: --";
    }

    private void RefreshFuel()
    {
        if (playerCar == null)
        {
            return;
        }

        float capacity = Mathf.Max(0.1f, playerCar.FuelCapacityLiters);
        float remaining = Mathf.Clamp(playerCar.FuelRemainingLiters, 0f, capacity);

        if (fuelSlider != null)
        {
            fuelSlider.minValue = 0f;
            fuelSlider.maxValue = capacity;
            fuelSlider.value = remaining;
            fuelSlider.interactable = false;
        }

        if (fuelText != null)
        {
            fuelText.text = $"Gas {remaining:F1}/{capacity:F1}L";
        }
    }

    private void RefreshTireWear()
    {
        float frontLeftWear = GetWear(frontLeftTire);
        float frontRightWear = GetWear(frontRightTire);
        float rearLeftWear = GetWear(rearLeftTire);
        float rearRightWear = GetWear(rearRightTire);

        SetIndicator(frontLeftIndicator, frontLeftWear);
        SetIndicator(frontRightIndicator, frontRightWear);
        SetIndicator(rearLeftIndicator, rearLeftWear);
        SetIndicator(rearRightIndicator, rearRightWear);

        if (tireWearText != null)
        {
            float averageWear = (frontLeftWear + frontRightWear + rearLeftWear + rearRightWear) * 0.25f;
            tireWearText.text = $"Desgaste {averageWear:F0}%";
        }
    }

    private void SetIndicator(Image indicator, float wearPercent)
    {
        if (indicator == null)
        {
            return;
        }

        float wearRatio = Mathf.Clamp01(wearPercent / 100f);
        indicator.color = wearRatio >= criticalThreshold
            ? criticalTireColor
            : wearRatio >= wornThreshold
                ? wornTireColor
                : freshTireColor;
    }

    private static float GetWear(WheelTireWear tire)
    {
        return tire != null ? tire.WearPercent : 0f;
    }

    private static string FormatLapTime(float timeSeconds)
    {
        int totalHundredths = Mathf.FloorToInt(Mathf.Max(0f, timeSeconds) * 100f);
        int minutes = totalHundredths / 6000;
        int seconds = totalHundredths / 100 % 60;
        int hundredths = totalHundredths % 100;
        return $"{minutes:00}:{seconds:00}.{hundredths:00}";
    }
}